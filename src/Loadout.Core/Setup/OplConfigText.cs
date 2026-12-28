using System.Text;

namespace Loadout.Setup;

/// <summary>
/// One of OPL's settings files (<c>conf_opl.cfg</c>, <c>conf_network.cfg</c>) as <c>key=value</c> lines, read as OPL
/// reads them and changed one line at a time: a change rewrites only its key's line, a new key goes at the end, and
/// every other byte stays as it was, line endings included. Text is Latin-1, byte for byte.
/// </summary>
/// <remarks>
/// OPL's reader, the same in OPL 1.1.0 and in 1.2's beta (commit b3a2199), which <c>Setup/SetupFixtures/SOURCES.txt</c>
/// in the tests cites by line: a line ends at an LF, and a CR just before it, or at the end of the file, is dropped
/// (<c>src/util.c</c> readFileBuffer), so a CR elsewhere is part of the line; a line whose first byte is <c>#</c> is a
/// comment, and only that (an indented <c>#</c> isn't); a UTF-8 byte order mark at the start is skipped
/// (openFileBuffer). Spaces and tabs before a key are skipped and the key is everything up to the first <c>=</c>, spaces
/// included, so <c>app_mode = 2</c> is the key <c>app_mode </c>; the value is everything after that <c>=</c>
/// (<c>src/config.c</c> splitAssignment). A key read twice keeps the value of its last line (configSetStr).
/// </remarks>
public sealed class OplConfigText
{
    /// <summary>The largest file Loadout reads as OPL's settings.</summary>
    public const int MaxBytes = 64 * 1024;

    // OPL writes its files with CRLF (config.c configWrite), so a file without any line end gets them.
    private const string OplNewline = "\r\n";

    private readonly byte[] _content;

    // Where the lines start: after a UTF-8 byte order mark, which stays where it is.
    private readonly int _start;

    private readonly IReadOnlyList<Line> _lines;

    // The file's own line ending, its first line's.
    private readonly string _newline;

    private OplConfigText(byte[] content, int start, IReadOnlyList<Line> lines, string newline)
    {
        _content = content;
        _start = start;
        _lines = lines;
        _newline = newline;
    }

    /// <summary>
    /// The file as OPL reads it; null when Loadout can't read it safely: over <see cref="MaxBytes"/>, a NUL or any
    /// other control byte than CR, LF and tab (or DEL), or a line that is neither blank, nor a comment, nor a key with
    /// <c>=</c> after it. OPL itself would skip such a line, or start a prefix for the lines after it with one that
    /// ends in <c>:</c> (config.c parsePrefix), so a file that has one isn't what Loadout would show.
    /// </summary>
    public static OplConfigText? Parse(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxBytes || content.Any(IsControl))
        {
            return null;
        }

        var start = content.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var lines = new List<Line>();
        string? newline = null;
        for (var at = start; at < content.Length;)
        {
            var lf = Array.IndexOf(content, (byte)'\n', at);
            var end = lf < 0 ? content.Length : lf;
            var textEnd = end > at && content[end - 1] == '\r' ? end - 1 : end;
            var next = lf < 0 ? content.Length : lf + 1;
            if (lf >= 0)
            {
                newline ??= textEnd < end ? "\r\n" : "\n";
            }

            if (!TryReadLine(content, at, textEnd, out var key, out var valueStart))
            {
                return null;
            }

            lines.Add(new Line(at, textEnd - at, next - textEnd, key, valueStart));
            at = next;
        }

        return new OplConfigText((byte[])content.Clone(), start, lines, newline ?? OplNewline);
    }

    /// <summary>
    /// A new file holding these values, each as OPL writes it: <c>key=value</c> with no spaces and CRLF, in this order.
    /// </summary>
    /// <exception cref="ArgumentException">A key or value OPL's file can't hold (see <see cref="With"/>).</exception>
    public static byte[] New(IReadOnlyList<KeyValuePair<string, string>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var text = new StringBuilder();
        foreach (var (key, value) in values)
        {
            Check(key, value);
            text.Append(key).Append('=').Append(value).Append(OplNewline);
        }

        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>The keys the file sets, each once, in the order of their first line, exactly as OPL reads them.</summary>
    internal IReadOnlyList<string> Keys => [.. _lines.Select(line => line.Key).OfType<string>().Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The value OPL reads for <paramref name="key"/>, the key exactly as OPL reads it before <c>=</c> (in its case, with
    /// any space in it), from the last line that has it; null when no line has it.
    /// </summary>
    public string? Get(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var index = LastLineOf(key);
        if (index < 0)
        {
            return null;
        }

        var line = _lines[index];
        return Encoding.Latin1.GetString(_content, line.ValueStart, line.Start + line.Length - line.ValueStart);
    }

    /// <summary>
    /// The file with these changes: each key's last line (the one OPL keeps) becomes <c>key=value</c> with no spaces,
    /// keeping its line ending, and a key no line has goes at the end, in the order given, each line in the file's own
    /// line ending (its first line's; CRLF for a file without any), after a line ending for a last line without one.
    /// Every other byte stays as it was; with no changes, the bytes are the file's.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A key that is empty, starts with <c>#</c> or holds <c>=</c>, a space or a control character, or a value with a
    /// control character (a line break among them) or a character Latin-1 hasn't. The message names neither, as a value
    /// may be the SMB password.
    /// </exception>
    public byte[] With(IReadOnlyList<KeyValuePair<string, string>> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var replaced = new Dictionary<int, string>();
        var added = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in changes)
        {
            Check(key, value);
            var index = LastLineOf(key);
            var at = added.FindIndex(pair => pair.Key == key);
            if (index >= 0)
            {
                replaced[index] = key + "=" + value;
            }
            else if (at >= 0)
            {
                added[at] = KeyValuePair.Create(key, value);
            }
            else
            {
                added.Add(KeyValuePair.Create(key, value));
            }
        }

        if (replaced.Count == 0 && added.Count == 0)
        {
            return (byte[])_content.Clone();
        }

        using var output = new MemoryStream(_content.Length + 64);
        output.Write(_content, 0, _start);
        for (var index = 0; index < _lines.Count; index++)
        {
            var line = _lines[index];
            if (replaced.TryGetValue(index, out var text))
            {
                output.Write(Encoding.Latin1.GetBytes(text));
                output.Write(_content, line.Start + line.Length, line.EndingLength);
            }
            else
            {
                output.Write(_content, line.Start, line.Length + line.EndingLength);
            }
        }

        if (added.Count > 0)
        {
            var tail = new StringBuilder();
            if (_lines.Count > 0 && !EndsWithLf(_lines[^1]))
            {
                // A last line that ends in a CR alone gets its LF: OPL reads the line the same either way.
                tail.Append(_lines[^1].EndingLength > 0 ? "\n" : _newline);
            }

            foreach (var (key, value) in added)
            {
                tail.Append(key).Append('=').Append(value).Append(_newline);
            }

            output.Write(Encoding.Latin1.GetBytes(tail.ToString()));
        }

        return output.ToArray();
    }

    // A control byte OPL's settings never hold: any below a space but CR, LF and tab, and DEL. Bytes above 0x7F are
    // Latin-1 (or UTF-8) text.
    private static bool IsControl(byte value) => value is < 0x20 and not (0x09 or 0x0A or 0x0D) or 0x7F;

    // Reads a line's text (without its line ending) as OPL does: a blank line or a comment has no key; any other line
    // needs a key, after the spaces and tabs OPL skips, and an = after it (false otherwise).
    private static bool TryReadLine(byte[] content, int start, int end, out string? key, out int valueStart)
    {
        key = null;
        valueStart = end;
        if (start < end && content[start] == '#')
        {
            return true;
        }

        var at = start;
        while (at < end && content[at] is (byte)' ' or (byte)'\t')
        {
            at++;
        }

        if (at == end)
        {
            return true;
        }

        var equals = Array.IndexOf(content, (byte)'=', at, end - at);
        if (equals <= at)
        {
            return false;
        }

        key = Encoding.Latin1.GetString(content, at, equals - at);
        valueStart = equals + 1;
        return true;
    }

    // A key and a value Loadout may write on a line of its own that OPL reads back as that key and value.
    private static void Check(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        if (key.Length == 0 || key[0] == '#' || key.Any(letter => letter is <= ' ' or '=' or >= '\u007F'))
        {
            throw new ArgumentException("A setting's name can't be written into OPL's settings as it is.", nameof(key));
        }

        if (value.Any(letter => letter is < ' ' or (>= '\u007F' and < '\u00A0') or > '\u00FF'))
        {
            throw new ArgumentException("A setting's value has a character OPL's settings can't hold, such as a line break.", nameof(value));
        }
    }

    private bool EndsWithLf(Line line) => line.EndingLength > 0 && _content[line.Start + line.Length + line.EndingLength - 1] == '\n';

    private int LastLineOf(string key)
    {
        for (var index = _lines.Count - 1; index >= 0; index--)
        {
            if (string.Equals(_lines[index].Key, key, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    // A line: where its text starts and how long it is, its line ending's length (CRLF, LF, a CR at the file's end, or
    // none), its key (null for a blank line or a comment) and where its value starts.
    private readonly record struct Line(int Start, int Length, int EndingLength, string? Key, int ValueStart);
}
