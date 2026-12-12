using System.Diagnostics;
using System.Globalization;

namespace Loadout.Cards;

/// <summary>
/// A PCSX2 memory card: its file or folder, its name as PCSX2's settings list it (the file or folder name without
/// <c>.ps2</c>: "Mcd001"), and the words for its slot ("Slot 1", "Multitap 1, slot 2", "Not in a slot"; a folder card's
/// start "Folder card · ").
/// </summary>
public sealed record Pcsx2Card(string Path, bool IsFolder, string Name, string SlotText)
{
    /// <summary>
    /// True for a card PCSX2's settings put in a slot, which PCSX2 holds open, and may write, while it runs (H1): such a card
    /// is read twice then, and a read stands only when both are the same.
    /// </summary>
    public bool InSlot { get; init; }
}

/// <summary>PCSX2's memory card folder and the cards in it, by name.</summary>
public sealed record Pcsx2Setup(string Folder, IReadOnlyList<Pcsx2Card> Cards);

/// <summary>
/// PCSX2's memory cards, found by its settings in <c>Documents\PCSX2\inis\PCSX2.ini</c>: <c>[Folders] MemoryCards</c> is
/// the card folder, relative to <c>Documents\PCSX2</c> (<c>memcards</c> when it isn't set) or a full path, and
/// <c>[MemoryCards] Slot1_Filename</c>, <c>Slot2_Filename</c> and <c>Multitap1_Slot2_Filename</c> to
/// <c>Multitap2_Slot4_Filename</c> name the card in each slot. A portable PCSX2 isn't found.
/// </summary>
public static class Pcsx2Cards
{
    private const string CardExtension = ".ps2";

    // What PCSX2 keeps in a folder card's top folder; a folder without it is a card only when a slot names it.
    private const string FolderCardMark = "_pcsx2_superblock";

    /// <summary>
    /// PCSX2's card folder and its cards: every <c>.ps2</c> file and folder card in it, and whatever a slot names that is
    /// there, each with its slot. Null when PCSX2's settings aren't found; no cards when its card folder isn't there.
    /// </summary>
    public static Pcsx2Setup? Find(string documentsFolder)
    {
        ArgumentNullException.ThrowIfNull(documentsFolder);
        if (SlotsNow(documentsFolder) is not (var folder, var slots))
        {
            return null;
        }

        var cards = new List<Pcsx2Card>();
        try
        {
            if (Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    if (file.EndsWith(CardExtension, StringComparison.OrdinalIgnoreCase) || slots.ContainsKey(file))
                    {
                        cards.Add(Card(file, false, slots));
                    }
                }

                foreach (var card in Directory.EnumerateDirectories(folder))
                {
                    if (File.Exists(Path.Combine(card, FolderCardMark)) || slots.ContainsKey(card))
                    {
                        cards.Add(Card(card, true, slots));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            cards.Clear();
        }

        return new Pcsx2Setup(folder, [.. cards.OrderBy(card => card.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>
    /// Whether PCSX2's settings put the card at <paramref name="path"/> in one of its slots now, read again each time (the
    /// owner's call 7): true when a slot names it, and when the settings can't be read, as then Loadout can't tell.
    /// </summary>
    public static bool InSlotNow(string documentsFolder, string path)
    {
        ArgumentNullException.ThrowIfNull(documentsFolder);
        ArgumentNullException.ThrowIfNull(path);
        return SlotsNow(documentsFolder) is not (_, var slots) || FullPath(string.Empty, path) is not { } full || slots.ContainsKey(full);
    }

    // PCSX2's card folder and what each slot names in it (a full path, in any case, with its words), as its settings say now;
    // null when they can't be read, or name a card folder no path can be made of.
    private static (string Folder, Dictionary<string, string> Slots)? SlotsNow(string documentsFolder)
    {
        var home = Path.Combine(documentsFolder, "PCSX2");
        var ini = Path.Combine(home, "inis", "PCSX2.ini");
        Dictionary<(string Section, string Key), string> settings;
        try
        {
            if (!File.Exists(ini))
            {
                return null;
            }

            settings = Read(File.ReadAllLines(ini));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        // A card folder no path can be made of is no folder PCSX2 uses; a slot naming such a file names no card.
        var named = settings.GetValueOrDefault(("Folders", "MemoryCards"));
        if (FullPath(home, string.IsNullOrWhiteSpace(named) ? "memcards" : named) is not { } folder)
        {
            return null;
        }

        var slots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, words) in Slots())
        {
            if (settings.GetValueOrDefault(("MemoryCards", key)) is { Length: > 0 } file && FullPath(folder, file) is { } path)
            {
                slots.TryAdd(path, words);
            }
        }

        return (folder, slots);
    }

    /// <summary>True while PCSX2 runs: a process named <c>pcsx2-qt</c> or <c>pcsx2</c> (or another of PCSX2's builds).</summary>
    public static bool IsRunning()
    {
        var processes = Process.GetProcesses();
        try
        {
            return processes.Any(process => IsPcsx2(process.ProcessName));
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>True for a process name of PCSX2's: <c>pcsx2-qt</c>, <c>pcsx2</c>, and the builds named after them, in any case.</summary>
    internal static bool IsPcsx2(string processName)
    {
        ArgumentNullException.ThrowIfNull(processName);
        return processName.StartsWith("pcsx2", StringComparison.OrdinalIgnoreCase);
    }

    // A path in a folder (or a full one), or null for one Windows can't take.
    private static string? FullPath(string folder, string path)
    {
        try
        {
            return Path.GetFullPath(Path.Combine(folder, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static Pcsx2Card Card(string path, bool isFolder, Dictionary<string, string> slots)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(CardExtension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^CardExtension.Length];
        }

        var slot = slots.GetValueOrDefault(path) ?? "Not in a slot";
        return new Pcsx2Card(path, isFolder, name, isFolder ? "Folder card · " + char.ToLowerInvariant(slot[0]) + slot[1..] : slot) { InSlot = slots.ContainsKey(path) };
    }

    // The settings' slot keys in PCSX2's order, each with its words: the two slots, then each multitap's slots 2 to 4.
    private static IEnumerable<(string Key, string Words)> Slots()
    {
        yield return ("Slot1_Filename", "Slot 1");
        yield return ("Slot2_Filename", "Slot 2");
        foreach (var tap in new[] { 1, 2 })
        {
            foreach (var slot in new[] { 2, 3, 4 })
            {
                yield return (
                    string.Create(CultureInfo.InvariantCulture, $"Multitap{tap}_Slot{slot}_Filename"),
                    string.Create(CultureInfo.InvariantCulture, $"Multitap {tap}, slot {slot}"));
            }
        }
    }

    // An ini's values by section and key, both in any case; the first of a key given twice.
    private static Dictionary<(string Section, string Key), string> Read(IEnumerable<string> lines)
    {
        var values = new Dictionary<(string Section, string Key), string>(new SectionKeyComparer());
        var section = string.Empty;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[' && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                values.TryAdd((section, line[..equals].Trim()), line[(equals + 1)..].Trim());
            }
        }

        return values;
    }

    private sealed class SectionKeyComparer : IEqualityComparer<(string Section, string Key)>
    {
        public bool Equals((string Section, string Key) x, (string Section, string Key) y) =>
            string.Equals(x.Section, y.Section, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Key, y.Key, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Section, string Key) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Section), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Key));
    }
}
