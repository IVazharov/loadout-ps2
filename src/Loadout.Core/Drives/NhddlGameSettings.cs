using System.Text;

namespace Loadout.Drives;

/// <summary>
/// A game's argument file for NHDDL, <c>nhddl\&lt;iso name&gt;.yaml</c> at the drive's root, named after the game's
/// file without <c>.iso</c>: <c>key: value</c> lines that NHDDL hands to Neutrino as <c>-key=value</c>, a leading
/// <c>$</c> marking a line turned off and <c>#</c> starting a comment. A path that starts with <c>/</c> is on the
/// game's own drive (NHDDL puts the drive's mount point in front). Loadout reads and adds only <c>mc0</c>, the memory
/// card in slot 1, and keeps every other line as it is. NHDDL picks the first file whose name STARTS with the game's
/// name, so a game named like the start of another (<c>Game (USA)</c> and <c>Game (USA) (Rev 1)</c>) may read the
/// other's file.
/// </summary>
public static class NhddlGameSettings
{
    /// <summary>NHDDL's folder at the drive's root, which its game scan leaves out.</summary>
    public const string Folder = "nhddl";

    public const string MemoryCardKey = "mc0";

    /// <summary>The argument file's name for a game file such as <c>Bionicle (USA).iso</c>.</summary>
    public static string FileName(string gameFileName) => Path.GetFileNameWithoutExtension(gameFileName) + ".yaml";

    /// <summary>The value of the file's <c>mc0</c> line, on or off; null when it has none.</summary>
    public static string? MemoryCard(string text) => MemoryCard(text, offToo: true);

    /// <summary>The value of the file's first <c>mc0</c> line that is on; null when it has none, or only one turned off.</summary>
    internal static string? MemoryCardOn(string text) => MemoryCard(text, offToo: false);

    private static string? MemoryCard(string text, bool offToo)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#' || (!offToo && line[0] == '$'))
            {
                continue;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                continue;
            }

            var key = line[..colon].Trim().TrimStart('$');
            if (string.Equals(key, MemoryCardKey, StringComparison.Ordinal))
            {
                var value = line[(colon + 1)..];
                var comment = value.IndexOf('#', StringComparison.Ordinal);
                return (comment < 0 ? value : value[..comment]).Trim();
            }
        }

        return null;
    }

    /// <summary>The card's value as NHDDL reads it: <c>/VMC/&lt;card&gt;.bin</c> on the game's drive.</summary>
    public static string CardPath(string cardName) => "/VMC/" + cardName + ".bin";

    /// <summary>The file's bytes with an <c>mc0</c> line for the card added at the end (LF, as NHDDL writes).</summary>
    public static byte[] WithMemoryCard(byte[] existing, string cardName)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var line = Encoding.ASCII.GetBytes(MemoryCardKey + ": " + CardPath(cardName) + "\n");
        var newline = existing.Length > 0 && existing[^1] != (byte)'\n';
        var result = new byte[existing.Length + (newline ? 1 : 0) + line.Length];
        existing.CopyTo(result, 0);
        if (newline)
        {
            result[existing.Length] = (byte)'\n';
        }

        line.CopyTo(result, result.Length - line.Length);
        return result;
    }
}
