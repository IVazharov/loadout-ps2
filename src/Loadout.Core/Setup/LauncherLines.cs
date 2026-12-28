using System.Text;

namespace Loadout.Setup;

/// <summary>
/// A launcher's settings file (FreeMcBoot's, Free HDBoot's, FunTuna's, OSDMenu's, PS2BBL's) as lines, read by the
/// strict grammar <see cref="MenuFile"/> and <see cref="Ps2bblFile"/> share, and put together again from them: a line
/// the caller keeps is its bytes as they were, its line ending included. Text is Latin-1, byte for byte.
/// </summary>
/// <remarks>
/// Every one of these launchers reads its file with uLaunchELF's get_CNF_string (FreeMcBoot 1.8's launcher2.c, OSDMenu's
/// patcher/src/settings.c getCNFString, PS2BBL's and PS2BBL Extended's src/util.c; Setup/SetupFixtures/SOURCES.txt in the
/// tests cites them by line): white space and control bytes before a key are skipped; a line whose first byte is below
/// <c>A</c> is a comment; a key is letters, digits and the bytes from <c>A</c> up, and after it and any spaces must come
/// <c>=</c>, else the reader stops and reads nothing after that line; the value runs from the first byte after the spaces
/// that follow <c>=</c> (a BEL is kept, as OSDSYS's colour codes start with one) to the line's end, at a CR or an LF,
/// spaces and tabs at its end included. Loadout reads each value the same way, and a narrower grammar of lines, so
/// whatever it reads the launchers read the same: a line is blank, a comment (<c>#</c> or <c>;</c>), or a key of
/// letters, digits and <c>_</c> (not starting with a digit) with <c>=</c> after it. Any other line is one the file
/// isn't strict about, and Loadout reads up to the first such line, where the launchers' reader stops for most of them
/// (a key with no <c>=</c> after it). Only PS2BBL Extended also takes the spaces and tabs off a value's end
/// (src/loader_config.c's trim_ws_inplace); Loadout keeps them, as the others do, so such a path never reads as
/// another one that starts the same program.
/// </remarks>
internal sealed class LauncherLines
{
    // Text bytes: printable ones and those above 0x7F (another language's letters, as Latin-1 or UTF-8), tab, CR, LF and
    // BEL, as Loadout Bay's launchers.c takes them; never NUL, the other control bytes or DEL.
    private static readonly System.Buffers.SearchValues<byte> TextBytes = System.Buffers.SearchValues.Create(
        [.. Enumerable.Range(0x20, 0x5F).Select(value => (byte)value), .. Enumerable.Range(0x80, 0x80).Select(value => (byte)value), (byte)'\t', (byte)'\r', (byte)'\n', 0x07]);

    private readonly byte[] _content;

    private LauncherLines(byte[] content, IReadOnlyList<LauncherLine> lines, int stop, bool clean, string newline, int firstUnclean)
    {
        _content = content;
        Lines = lines;
        Stop = stop;
        Clean = clean;
        Newline = newline;
        FirstUnclean = firstUnclean;
    }

    /// <summary>The lines, each ending at an LF, a CRLF or a CR alone, as the launchers' reader ends them.</summary>
    public IReadOnlyList<LauncherLine> Lines { get; }

    /// <summary>
    /// The first line Loadout doesn't read past: one that is neither blank, a comment nor <c>key = value</c>, or one with a
    /// NUL (the launchers' reader's end of the file); <see cref="Lines"/>' count when there is none.
    /// </summary>
    public int Stop { get; }

    /// <summary>True when every line is blank, a comment or <c>key = value</c>, and no byte is a control byte but tab, CR, LF and BEL.</summary>
    public bool Clean { get; }

    /// <summary>The line ending new lines take: CRLF when the file has one, else LF, as <c>LauncherConfigs.AddBayEntry</c> chooses it.</summary>
    public string Newline { get; }

    /// <summary>
    /// The first line that keeps the file from being <see cref="Clean"/>: one that is neither blank, a comment nor
    /// <c>key = value</c>, or one with a control byte but tab and BEL; -1 for a clean file.
    /// </summary>
    public int FirstUnclean { get; }

    /// <summary>The file's lines; never throws for what the bytes hold.</summary>
    public static LauncherLines Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lines = new List<LauncherLine>();
        var stop = -1;
        var clean = true;
        var firstUnclean = -1;
        for (var at = 0; at < content.Length;)
        {
            var end = at;
            while (end < content.Length && content[end] is not ((byte)'\r' or (byte)'\n'))
            {
                end++;
            }

            var endingLength = end == content.Length ? 0
                : content[end] == '\r' && end + 1 < content.Length && content[end + 1] == '\n' ? 2
                : 1;
            var line = ReadLine(content, at, end, endingLength);
            var nul = Array.IndexOf(content, (byte)0, at, end - at) >= 0;
            if (!line.Read || content.AsSpan(at, end - at).ContainsAnyExcept(TextBytes))
            {
                firstUnclean = clean ? lines.Count : firstUnclean;
                clean = false;
            }

            if (stop < 0 && (!line.Read || nul))
            {
                stop = lines.Count;
            }

            lines.Add(line);
            at = end + endingLength;
        }

        var newline = content.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
        return new LauncherLines((byte[])content.Clone(), lines, stop < 0 ? lines.Count : stop, clean, newline, firstUnclean);
    }

    /// <summary>The file's bytes, as they were read.</summary>
    public byte[] ToBytes() => (byte[])_content.Clone();

    /// <summary>Line <paramref name="index"/>'s text as Latin-1, without its line ending.</summary>
    public string Text(int index)
    {
        var line = Lines[index];
        return Encoding.Latin1.GetString(_content, line.Start, line.Length);
    }

    /// <summary>True when line <paramref name="index"/> is a comment: a line Loadout reads with no key and more than spaces and tabs.</summary>
    public bool IsComment(int index) => Lines[index] is { Key: null, Read: true } && Text(index).AsSpan().TrimStart(" \t").Length > 0;

    /// <summary>
    /// A file of these lines in this order: a kept line's bytes as they were, a rewritten one's new text with that line's
    /// own ending, a new one's with <see cref="Newline"/>, or with the ending of the line it is <see cref="LinePiece.Like"/>.
    /// A line without an ending that is no longer last gets the next one's, so it doesn't run into it.
    /// </summary>
    public byte[] Join(IReadOnlyList<LinePiece> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        using var output = new MemoryStream(_content.Length + 128);
        for (var index = 0; index < pieces.Count; index++)
        {
            var piece = pieces[index];
            if (piece.Line >= 0 && piece.Text is null)
            {
                var line = Lines[piece.Line];
                output.Write(_content, line.Start, line.Length + line.EndingLength);
            }
            else
            {
                output.Write(Encoding.Latin1.GetBytes(piece.Text ?? string.Empty));
                if (piece.Line >= 0)
                {
                    var line = Lines[piece.Line];
                    output.Write(_content, line.Start + line.Length, line.EndingLength);
                }
                else if (piece.Like < 0 || index < pieces.Count - 1 || Lines[piece.Like].EndingLength > 0)
                {
                    output.Write(Encoding.Latin1.GetBytes(EndingOf(piece.Like)));
                }
            }

            if (piece.Line >= 0 && Lines[piece.Line].EndingLength == 0 && index < pieces.Count - 1)
            {
                output.Write(Encoding.Latin1.GetBytes(EndingOf(pieces[index + 1].Like)));
            }
        }

        return output.ToArray();
    }

    /// <summary>
    /// Line <paramref name="line"/>'s text (a <c>key = value</c> line) with <paramref name="value"/> in place of its value:
    /// its key, and the spaces before and after the key and after <c>=</c>, stay byte for byte.
    /// </summary>
    public string WithValue(int line, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Text(line)[..^Lines[line].Value.Length] + value;
    }

    /// <summary>
    /// The file with an item's or a button's <paramref name="slots"/>, in the order its launcher tries them, holding
    /// <paramref name="values"/> in their order. No more values than before go into the first lines that hold one, and the
    /// lines left over go; one more takes the slot after the last one filled (else the nearest before it), in its own line
    /// when it has one, empty until now, else in a new line right after the last of the slots' lines, written as the last
    /// one filled is. A line whose value stays, and every other line, is kept byte for byte.
    /// </summary>
    /// <exception cref="ArgumentException">No value, no slot that holds one, or more values than slots.</exception>
    public byte[] WithPaths(IReadOnlyList<PathSlot> slots, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(values);
        var filled = Enumerable.Range(0, slots.Count).Where(slot => slots[slot].Line >= 0 && Lines[slots[slot].Line].Value.Length > 0).ToList();
        if (values.Count == 0 || filled.Count == 0 || values.Count > slots.Count)
        {
            throw new ArgumentException("What starts something has one path or more, up to the launcher's own number.", nameof(values));
        }

        var free = Enumerable.Range(0, slots.Count).Except(filled).ToList();
        List<int> taken = values.Count <= filled.Count
            ? filled[..values.Count]
            : [.. filled.Concat(free.Where(slot => slot > filled[^1]).Concat(free.Where(slot => slot < filled[^1]).Reverse()).Take(values.Count - filled.Count)).Order()];
        var gone = filled.Except(taken).SelectMany(slot => slots[slot].Same.Append(slots[slot].Line)).ToHashSet();
        var written = taken.Select((slot, at) => (Slot: slots[slot], Value: values[at])).ToList();
        var changed = written.Where(each => each.Slot.Line >= 0 && Lines[each.Slot.Line].Value != each.Value).ToDictionary(each => each.Slot.Line, each => each.Value);
        var last = slots.Max(slot => slot.Line);
        var like = slots[filled[^1]].Line;
        var added = written.Where(each => each.Slot.Line < 0).Select(each => new LinePiece(-1, WithKey(like, each.Slot.Key, each.Value), last)).ToList();
        var pieces = new List<LinePiece>();
        for (var line = 0; line < Lines.Count; line++)
        {
            if (!gone.Contains(line))
            {
                pieces.Add(changed.TryGetValue(line, out var value) ? new LinePiece(line, WithValue(line, value)) : LinePiece.Kept(line));
            }

            if (line == last)
            {
                pieces.AddRange(added);
            }
        }

        return Join(pieces);
    }

    /// <summary>
    /// The paths of <paramref name="has"/> but <paramref name="paths"/>; null when it has none of them.
    /// </summary>
    /// <exception cref="InvalidOperationException">None would be left: an item or a button always keeps one.</exception>
    public static IReadOnlyList<string>? Without(IReadOnlyList<string> has, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        List<string> left = [.. has.Where(path => !paths.Contains(path, StringComparer.Ordinal))];
        return left.Count == has.Count ? null
            : left.Count > 0 ? left
            : throw new InvalidOperationException("What starts something keeps its last path.");
    }

    /// <summary>
    /// The new values of an item's or a button's lines: one it <paramref name="has"/> already as it is written there, spaces
    /// at its end too, any other as <see cref="Checked"/> takes it.
    /// </summary>
    /// <exception cref="ArgumentException">A new value the file can't hold.</exception>
    public static IReadOnlyList<string> Values(IReadOnlyList<string> values, IReadOnlyList<string> has, string parameter)
    {
        ArgumentNullException.ThrowIfNull(values, parameter);
        return [.. values.Select(value => has.Contains(value, StringComparer.Ordinal) ? value : Checked(value, parameter))];
    }

    /// <summary>A line as Loadout writes a launcher's: <c>key = value</c>, or <c>key =</c> for an empty value.</summary>
    public static string Pair(string key, string value) => value.Length == 0 ? key + " =" : key + " = " + value;

    /// <summary>
    /// A value Loadout may write on a line of its own, without the spaces and tabs at its ends, which a launcher reads back
    /// the same: no line break or other control byte (a BEL, which OSDSYS's colour codes start with, is kept), only
    /// characters Latin-1 has.
    /// </summary>
    /// <exception cref="ArgumentException">An empty value, or one with such a character.</exception>
    public static string Checked(string value, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        var trimmed = value.Trim(' ', '\t');
        if (trimmed.Length == 0 || trimmed.Any(letter => letter is (< ' ' and not '\a') or (>= '\u007F' and < '\u00A0') or > '\u00FF'))
        {
            throw new ArgumentException("This can't be written into a launcher's settings as it is.", parameter);
        }

        return trimmed;
    }

    /// <summary>The number C's atoi reads at the start of a value: an optional sign and digits; 0 for none.</summary>
    public static long Atoi(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var at = 0;
        while (at < value.Length && value[at] is ' ' or '\t')
        {
            at++;
        }

        var negative = at < value.Length && value[at] == '-';
        if (at < value.Length && value[at] is '-' or '+')
        {
            at++;
        }

        long number = 0;
        for (; at < value.Length && char.IsAsciiDigit(value[at]) && number < int.MaxValue; at++)
        {
            number = (number * 10) + (value[at] - '0');
        }

        return negative ? -number : number;
    }

    /// <summary>A whole number of digits with no leading zero, from 1 to <paramref name="max"/>, as <c>%d</c> writes it; else 0.</summary>
    public static int Number(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length is 0 or > 4 || text[0] == '0' || !text.All(char.IsAsciiDigit))
        {
            return 0;
        }

        var number = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        return number <= max ? number : 0;
    }

    // A line's text with another key and value, its spaces kept.
    private string WithKey(int line, string key, string value)
    {
        var text = WithValue(line, value);
        var own = Lines[line].Key!;
        var at = text.IndexOf(own, StringComparison.Ordinal);
        return text[..at] + key + text[(at + own.Length)..];
    }

    // The ending of a line (-1: Newline), or of the one before it when it is the file's last and has none.
    private string EndingOf(int line)
    {
        for (; line >= 0; line--)
        {
            if (Lines[line] is { EndingLength: > 0 } ended)
            {
                return Encoding.Latin1.GetString(_content, ended.Start + ended.Length, ended.EndingLength);
            }
        }

        return Newline;
    }

    private static LauncherLine ReadLine(byte[] content, int start, int end, int endingLength)
    {
        var at = start;
        while (at < end && content[at] is (byte)' ' or (byte)'\t')
        {
            at++;
        }

        if (at == end || content[at] is (byte)'#' or (byte)';')
        {
            return new LauncherLine(start, end - start, endingLength, null, string.Empty, at > start, Read: true);
        }

        var keyStart = at;
        while (at < end && (char.IsAsciiLetterOrDigit((char)content[at]) || content[at] == '_'))
        {
            at++;
        }

        var keyEnd = at;
        while (at < end && content[at] is (byte)' ' or (byte)'\t')
        {
            at++;
        }

        if (keyEnd == keyStart || char.IsAsciiDigit((char)content[keyStart]) || at == end || content[at] != '=')
        {
            return new LauncherLine(start, end - start, endingLength, null, string.Empty, keyStart > start, Read: false);
        }

        // The value as get_CNF_string reads it: the bytes up to a space after = are skipped but a BEL, and the rest of the
        // line is kept, spaces at its end too.
        var valueStart = at + 1;
        while (valueStart < end && content[valueStart] is > 0 and <= (byte)' ' and not 0x07)
        {
            valueStart++;
        }

        var value = Encoding.Latin1.GetString(content, valueStart, end - valueStart);
        return new LauncherLine(start, end - start, endingLength, Encoding.Latin1.GetString(content, keyStart, keyEnd - keyStart), value, keyStart > start, Read: true);
    }
}

/// <summary>
/// A line of a launcher's settings file: where its text starts and how long it is, its line ending's length (CRLF, LF, a
/// CR alone, or none at the file's end), its key (null for a blank line, a comment or a line that isn't
/// <c>key = value</c>), its value as the launchers read it (without the spaces after <c>=</c>, with any at its end),
/// whether its key is indented, and whether
/// Loadout reads it (false for a line that is neither blank, a comment nor <c>key = value</c>).
/// </summary>
internal readonly record struct LauncherLine(int Start, int Length, int EndingLength, string? Key, string Value, bool Indented, bool Read);

/// <summary>
/// A line of a file <see cref="LauncherLines.Join"/> puts together: line <see cref="Line"/> as it was when
/// <see cref="Text"/> is null, its new text with its own ending when not, or a new line (<see cref="Line"/> -1), which
/// ends as line <see cref="Like"/> does, none at the file's end when that one has none.
/// </summary>
internal readonly record struct LinePiece(int Line, string? Text, int Like = -1)
{
    /// <summary>A line kept byte for byte.</summary>
    public static LinePiece Kept(int line) => new(line, null);

    /// <summary>A new line, with the file's line ending.</summary>
    public static LinePiece New(string text) => new(-1, text);
}

/// <summary>
/// A place for a path of an item or a button (<see cref="LauncherLines.WithPaths"/>): its key, its line (-1 when the file
/// has none, the last one where a key is there more than once, as the launchers read it), and the key's other lines.
/// </summary>
internal readonly record struct PathSlot(string Key, int Line, IReadOnlyList<int> Same);
