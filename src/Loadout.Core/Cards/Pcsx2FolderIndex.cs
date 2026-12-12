using System.Globalization;
using System.Numerics;
using System.Text;

namespace Loadout.Cards;

/// <summary>
/// PCSX2's <c>_pcsx2_index</c> in each folder of a folder card (<see cref="Pcsx2FolderCard"/>): the folder's own times under
/// <c>$ROOT</c> (older <c>%ROOT</c>), and each file's <c>order</c> and times under its host name, the times Japan time
/// written as seconds since 1970. Read as a YAML map of maps as PCSX2's builds have written it: block style (LF or CRLF,
/// keys plain, single- or double-quoted) or flow style on one line, its keys trimmed of the NUL bytes some builds pad them
/// with; one that doesn't read, or nests deeper than a map of maps, counts as none, as PCSX2 counts it. Written in PCSX2
/// 2.8.2's own flow style on one line, every key single-quoted.
/// </summary>
internal static class Pcsx2FolderIndex
{
    // An index larger than this is no index PCSX2 wrote.
    private const long MostIndexBytes = 1024 * 1024;

    private static readonly long JapanSeconds = (long)McLayout.JapanTime.TotalSeconds;

    /// <summary>The index in the file at <paramref name="path"/>; null for none, and for one that doesn't read.</summary>
    public static IndexData? Read(string path)
    {
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MostIndexBytes)
            {
                return null;
            }

            // As File.ReadAllText reads it, also while PCSX2 holds it open (G1).
            using var reader = new StreamReader(new MemoryStream(Pcsx2FolderCard.ReadShared(path)), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (YamlMap.Parse(text) is not { Count: > 0 } map)
        {
            return null;
        }

        IndexEntry? root = null;
        var files = new Dictionary<string, IndexEntry>(StringComparer.Ordinal);
        foreach (var (key, value) in map)
        {
            if (value is not Dictionary<string, object> fields)
            {
                continue;
            }

            var entry = new IndexEntry(Number<ulong>(fields, "order"), Number<long>(fields, "timeCreated"), Number<long>(fields, "timeModified"));
            if (key is "$ROOT" or "%ROOT")
            {
                root = key == "$ROOT" || root is null ? entry : root;
            }
            else
            {
                files[key] = entry;
            }
        }

        return new IndexData(root, files);
    }

    /// <summary>
    /// An index's text for a folder of <paramref name="created"/> and <paramref name="modified"/> (UTC) and its files in order
    /// (each by its host name, with its times), their orders from 1, every key single-quoted, no line end.
    /// </summary>
    public static string Text(DateTime created, DateTime modified, IReadOnlyList<(string Host, DateTime Created, DateTime Modified)> files)
    {
        var index = new StringBuilder();
        index.Append(CultureInfo.InvariantCulture, $"{{'$ROOT': {{timeCreated: {Seconds(created)},timeModified: {Seconds(modified)}}}");
        for (var i = 0; i < files.Count; i++)
        {
            var (host, fileCreated, fileModified) = files[i];
            index.Append(CultureInfo.InvariantCulture, $",'{host.Replace("'", "''", StringComparison.Ordinal)}': {{order: {i + 1},timeCreated: {Seconds(fileCreated)},timeModified: {Seconds(fileModified)}}}");
        }

        return index.Append('}').ToString();
    }

    /// <summary>An index's time: Japan time written as seconds since 1970, as UTC; the epoch for one out of range.</summary>
    public static DateTime Time(long seconds)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(checked(seconds - JapanSeconds)).UtcDateTime;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            return Loadout.Bay.BayWire.PathEpoch;
        }
    }

    /// <summary>A UTC time as an index writes it: Japan time as seconds since 1970.</summary>
    public static long Seconds(DateTime utc) => new DateTimeOffset(utc).ToUnixTimeSeconds() + JapanSeconds;

    private static T? Number<T>(Dictionary<string, object> fields, string key)
        where T : struct, INumber<T> =>
        fields.GetValueOrDefault(key) is string text && T.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>A file's entry, or the folder's own (<c>$ROOT</c>): its order and its times as the index writes them, each when given.</summary>
    internal sealed record IndexEntry(ulong? Order, long? Created, long? Modified);

    /// <summary>An index: the folder's own entry, and each file's by its host name.</summary>
    internal sealed record IndexData(IndexEntry? Root, Dictionary<string, IndexEntry> Files);

    /// <summary>
    /// The YAML of an index: a map whose values are maps or scalars, in block or flow style, two maps deep at most. Anything
    /// else (a list, an anchor, a scalar spread over lines, a map in a map in a map) fails, and the index counts as none.
    /// </summary>
    private sealed class YamlMap
    {
        // An index is a map of maps: the deepest a map is.
        private const int MostDepth = 2;

        private readonly string _text;
        private int _at;

        private YamlMap(string text) => _text = text;

        private bool AtEnd => _at >= _text.Length;

        private char Next => _at < _text.Length ? _text[_at] : '\0';

        public static Dictionary<string, object>? Parse(string text)
        {
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (text.StartsWith('\uFEFF'))
            {
                text = text[1..];
            }

            var yaml = new YamlMap(text);
            try
            {
                yaml.SkipBlankLines();
                if (yaml._text.AsSpan(yaml._at).StartsWith("---", StringComparison.Ordinal))
                {
                    yaml._at += 3;
                    yaml.SkipBlankLines();
                }

                if (yaml.AtEnd)
                {
                    return null;
                }

                Dictionary<string, object> map;
                if (yaml.Next == '{')
                {
                    map = yaml.FlowMap(1);
                    yaml.SkipSpace(newLines: true);
                }
                else
                {
                    map = yaml.BlockMap(yaml.Indent(), 1);
                    yaml.SkipBlankLines();
                }

                return yaml.AtEnd ? map : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        // Keys are trimmed of the NUL bytes and spaces they may be padded with.
        private static string KeyOf(string key) => key.TrimEnd('\0', ' ', '\t').TrimEnd('\0');

        private static FormatException Bad() => new("The index isn't YAML Loadout reads.");

        // The depth of a map in a map at <paramref name="depth"/>: an index is a map of maps, so none deeper, however its text nests.
        private static int Deeper(int depth) => depth < MostDepth ? depth + 1 : throw Bad();

        // Lines of nothing but spaces, or a comment, skipped; the position at the start of the next line.
        private void SkipBlankLines()
        {
            while (!AtEnd)
            {
                var line = _at;
                SkipSpace(newLines: false);
                if (Next == '#')
                {
                    while (!AtEnd && Next != '\n')
                    {
                        _at++;
                    }
                }

                if (AtEnd)
                {
                    return;
                }

                if (Next != '\n')
                {
                    _at = line;
                    return;
                }

                _at++;
            }
        }

        private void SkipSpace(bool newLines)
        {
            while (!AtEnd && (Next is ' ' or '\t' || (newLines && Next == '\n')))
            {
                _at++;
            }
        }

        private int Indent()
        {
            var indent = 0;
            while (_at + indent < _text.Length && _text[_at + indent] == ' ')
            {
                indent++;
            }

            return indent;
        }

        private Dictionary<string, object> BlockMap(int indent, int depth)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            while (true)
            {
                SkipBlankLines();
                if (AtEnd)
                {
                    return map;
                }

                var at = Indent();
                if (at < indent)
                {
                    return map;
                }

                if (at > indent)
                {
                    throw Bad();
                }

                _at += at;
                var key = Key(flow: false);
                SkipSpace(newLines: false);
                object value;
                if (AtEnd || Next is '\n' or '#')
                {
                    EndLine();
                    SkipBlankLines();
                    value = !AtEnd && Indent() > indent ? BlockMap(Indent(), Deeper(depth)) : string.Empty;
                }
                else if (Next == '{')
                {
                    value = FlowMap(Deeper(depth));
                    EndLine();
                }
                else
                {
                    value = Scalar(flow: false);
                    EndLine();
                }

                map[key] = value;
            }
        }

        // The rest of a line: spaces and a comment only.
        private void EndLine()
        {
            SkipSpace(newLines: false);
            if (Next == '#')
            {
                while (!AtEnd && Next != '\n')
                {
                    _at++;
                }
            }

            if (!AtEnd && Next != '\n')
            {
                throw Bad();
            }

            if (!AtEnd)
            {
                _at++;
            }
        }

        private Dictionary<string, object> FlowMap(int depth)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            _at++;
            SkipSpace(newLines: true);
            if (Next == '}')
            {
                _at++;
                return map;
            }

            while (true)
            {
                SkipSpace(newLines: true);
                var key = Key(flow: true);
                SkipSpace(newLines: true);
                map[key] = Next == '{' ? FlowMap(Deeper(depth)) : Scalar(flow: true);
                SkipSpace(newLines: true);
                if (Next == ',')
                {
                    _at++;
                    SkipSpace(newLines: true);
                    if (Next != '}')
                    {
                        continue;
                    }
                }

                if (Next != '}')
                {
                    throw Bad();
                }

                _at++;
                return map;
            }
        }

        // A key and its colon: quoted, or plain up to a colon followed by a space, a line's end or the end.
        private string Key(bool flow)
        {
            if (Next is '\'' or '"')
            {
                var quoted = Quoted();
                SkipSpace(newLines: flow);
                if (Next != ':')
                {
                    throw Bad();
                }

                _at++;
                return KeyOf(quoted);
            }

            var start = _at;
            while (!AtEnd && !(Next == ':' && (_at + 1 >= _text.Length || _text[_at + 1] is ' ' or '\t' or '\n' or '{')))
            {
                if (Next == '\n' || (flow && Next is ',' or '{' or '}' or '[' or ']'))
                {
                    throw Bad();
                }

                _at++;
            }

            if (AtEnd || _at == start)
            {
                throw Bad();
            }

            var key = _text[start.._at];
            _at++;
            return KeyOf(key);
        }

        // A value: quoted, or plain up to the line's end (a comment aside), or in a flow map up to a comma or the map's end.
        private string Scalar(bool flow)
        {
            if (Next is '\'' or '"')
            {
                return Quoted();
            }

            var start = _at;
            while (!AtEnd && Next != '\n' && !(flow && Next is ',' or '}') && !(Next == '#' && _at > start && _text[_at - 1] is ' ' or '\t'))
            {
                if (flow && Next is '{' or '[' or ']')
                {
                    throw Bad();
                }

                _at++;
            }

            return _text[start.._at].TrimEnd(' ', '\t');
        }

        private string Quoted()
        {
            var quote = Next;
            _at++;
            var value = new StringBuilder();
            while (true)
            {
                if (AtEnd)
                {
                    throw Bad();
                }

                var character = Next;
                _at++;
                if (character == quote)
                {
                    if (quote == '\'' && Next == '\'')
                    {
                        value.Append('\'');
                        _at++;
                        continue;
                    }

                    return value.ToString();
                }

                if (quote == '"' && character == '\\')
                {
                    value.Append(Escape());
                    continue;
                }

                value.Append(character);
            }
        }

        // A double-quoted string's escape, after its backslash.
        private string Escape()
        {
            if (AtEnd)
            {
                throw Bad();
            }

            var character = Next;
            _at++;
            return character switch
            {
                '0' => "\0",
                'a' => "\a",
                'b' => "\b",
                't' or '\t' => "\t",
                'n' => "\n",
                'v' => "\v",
                'f' => "\f",
                'r' => "\r",
                'e' => "\u001B",
                'N' => "\u0085",
                '_' => "\u00A0",
                'L' => "\u2028",
                'P' => "\u2029",
                'x' => Hex(2),
                'u' => Hex(4),
                'U' => Hex(8),
                _ => character.ToString(),
            };
        }

        private string Hex(int digits)
        {
            if (_at + digits > _text.Length || !int.TryParse(_text.AsSpan(_at, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                || code is < 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF))
            {
                throw Bad();
            }

            _at += digits;
            return char.ConvertFromUtf32(code);
        }
    }
}
