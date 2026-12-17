using System.Buffers.Binary;
using System.Text;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>A change Loadout doesn't make to a card image, and why: for the log, it names no save or file.</summary>
public sealed class McChangeException(string message) : InvalidOperationException(message);

/// <summary>
/// A card image after a change, and the parts of its file that changed: whole pages with their ECC, in order, neighbours in
/// one range, for a write in place.
/// </summary>
public sealed record McChangeResult(byte[] Image, IReadOnlyList<(long Offset, int Length)> ChangedRanges);

/// <summary>
/// Changes card images as the PS2's card driver (MCMAN) changes a card: the lowest free clusters first, a deleted entry's
/// slot taken before a folder grows, a delete that marks entries and frees their clusters and leaves the rest, and the ECC
/// of every page it writes. Each change is made on a copy, which is then read again: the card is whole, every entry not
/// changed is as it was, and every save written reads back as it was given.
/// </summary>
public static class McChange
{
    // Loadout Bay's reasons on a FreeMcBoot multi-install card (task 19b): one of FreeMcBoot's folders, and the card's root.
    private const string FreeMcBoots = "FreeMcBoot's installer put this folder on the card for several PS2 models.";

    private const string OnlySaves = "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it.";

    /// <summary>
    /// The card after the changes, made in order on a copy (the image given is never changed). Throws
    /// <see cref="McChangeException"/> when the card isn't one whose check passes, when a save doesn't fit in its free room
    /// (<see cref="McImage.FreeKb"/>), when a written save's folder is there already or has folders inside, when a deleted one
    /// isn't there or shares a cluster with another entry (a FreeMcBoot multi-install's folders), for a name a card can't
    /// hold, and on a FreeMcBoot multi-install for a change that names one of FreeMcBoot's folders or a file at the card's
    /// root (<see cref="LeaveFreeMcBoots"/>).
    /// </summary>
    public static McChangeResult Apply(byte[] image, IReadOnlyList<CardOp> ops)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(ops);
        var before = WholeCard(image);
        LeaveFreeMcBoots(before, ops);
        var writer = new McWriter((byte[])image.Clone());
        foreach (var op in ops)
        {
            switch (op)
            {
                case DeleteSave delete:
                    writer.Delete(delete.Folder);
                    break;
                case WriteSave { Save.Folders.Count: > 0 }:
                    throw new McChangeException("A save with a folder inside is copied only with its whole card.");
                case WriteSave write:
                    CheckNames([write.Save], []);
                    writer.Add(write.Save);
                    break;
                default:
                    throw new ArgumentException("A change Loadout doesn't make to a card.", nameof(ops));
            }
        }

        var result = writer.Finish();
        CheckWritten(before, result, ops);
        return new McChangeResult(result, Ranges(image, result, McLayout.PageStride(before.HasEcc)));
    }

    /// <summary>
    /// An empty card of the same size, as <see cref="VmcImage.Create"/> makes one, with ECC when the card has it; whatever
    /// the card held, damaged or not. Page 1, the second half of the superblock's cluster, is kept as it is: MCMAN doesn't
    /// read it, and PCSX2 keeps a checksum of its own there. Throws <see cref="McFormatException"/> for a file that isn't
    /// the size of a card, and <see cref="McChangeException"/> for a card whose check finds a FreeMcBoot multi-install.
    /// </summary>
    public static byte[] Format(byte[] image, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (IsMultiInstall(image))
        {
            throw new McChangeException(OnlySaves);
        }

        var (megabytes, ecc) = McSuperblock.SizeOf(image.Length);
        var card = EmptyCard(megabytes, ecc, now);
        var stride = McLayout.PageStride(ecc);
        image.AsSpan(stride, stride).CopyTo(card.AsSpan(stride));
        return card;
    }

    /// <summary>
    /// A card with ECC, as PCSX2 keeps one, holding the folders (with the folders inside them) and the root's files: 8 MB,
    /// or the smallest of 16, 32 and 64 that holds them. Throws <see cref="McChangeException"/> for contents no card holds,
    /// or a name a card can't hold.
    /// </summary>
    public static byte[] BuildPs2(CardContents contents, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(contents);
        CheckNames(contents.Folders, contents.RootFiles);

        // The root's clusters past its first, and those of everything in it, against the room an empty card has.
        var needs = Clusters(2 + contents.Folders.Count + contents.RootFiles.Count, McLayout.EntriesPerCluster) - 1
            + contents.Folders.Sum(Room) + contents.RootFiles.Sum(file => Clusters(file.Data.Length, McLayout.ClusterBytes));
        var megabytes = VmcImage.Sizes.FirstOrDefault(size => needs <= size * 1024 / 1000 * 1000);
        if (megabytes == 0)
        {
            throw new McChangeException("The card's files don't fit on a 64 MB card.");
        }

        // Page 1 as MCMAN formats a card: erased, with its ECC.
        var card = EmptyCard(megabytes, ecc: true, now);
        const int Stride = McLayout.PageBytes + McLayout.SpareBytes;
        McEcc.Compute(card.AsSpan(Stride, McLayout.PageBytes), card.AsSpan(Stride + McLayout.PageBytes, McLayout.SpareBytes));

        var writer = new McWriter(card);
        var root = writer.Root();
        foreach (var folder in contents.Folders)
        {
            writer.WriteFolder(root, folder);
        }

        foreach (var file in contents.RootFiles)
        {
            writer.WriteFile(root, file);
        }

        var built = writer.Finish();
        try
        {
            var all = ReadsWhole(built).ReadAll();
            if (Same(all.Folders, [.. contents.Folders.Select(AsWritten)], Same) && Same(all.RootFiles, [.. contents.RootFiles.Select(AsWritten)], Same))
            {
                return built;
            }
        }
        catch (McFormatException)
        {
        }

        throw new McChangeException("The card doesn't read back as it was built.");
    }

    /// <summary>The clusters a save takes: its folder's entries ("." and ".." among them), its files' bytes, and the same of the folders in it.</summary>
    internal static long Room(SaveContent save) =>
        Clusters(2 + save.Files.Count + save.Folders.Count, McLayout.EntriesPerCluster)
        + save.Files.Sum(file => Clusters(file.Data.Length, McLayout.ClusterBytes))
        + save.Folders.Sum(Room);

    /// <summary>A folder's entry for a save's mode: one that isn't a folder's is the usual.</summary>
    internal static ushort FolderMode(ushort mode) => SaveFileReader.IsFolder(mode) ? mode : SaveFileReader.UsualFolderMode;

    internal static ushort FileMode(ushort mode) => SaveFileReader.IsFile(mode) ? mode : SaveFileReader.UsualFileMode;

    /// <summary>A directory entry as MCMAN writes one: its times in Japan time, its name's bytes with 0 after them.</summary>
    internal static byte[] EntryOf(ushort mode, uint length, DateTime created, DateTime modified, uint first, uint place, string name)
    {
        var entry = new byte[McLayout.EntryBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(entry, mode);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), length);
        McLayout.WriteTime(entry.AsSpan(8), created);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(16), first);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(20), place);
        McLayout.WriteTime(entry.AsSpan(24), modified);
        Encoding.Latin1.GetBytes(name, entry.AsSpan(64));
        return entry;
    }

    private static long Clusters(long count, int perCluster) => McListing.ClustersFor(count, perCluster);

    // Refuses only what a card's format can't hold: Loadout's own rules for names on a card are CardRules'.
    private static void CheckNames(IReadOnlyList<SaveContent> folders, IReadOnlyList<SaveFile> files)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in folders.Select(folder => folder.Folder).Concat(files.Select(file => file.Name)))
        {
            if (name is null || name.Length is 0 or > McLayout.MostNameBytes || name is "." or ".." || name.Any(character => character is '/' or '\0' or > (char)0xFF))
            {
                throw new McChangeException("A name is one a card can't hold: empty, of more than 31 bytes, with a '/' or a 0 byte, or '.' or '..'.");
            }

            if (!names.Add(name))
            {
                throw new McChangeException("Two files or folders in one folder have the same name.");
            }
        }

        foreach (var folder in folders)
        {
            CheckNames(folder.Folders, folder.Files);
        }
    }

    // The card a change starts from: one whose check passes.
    private static McImage WholeCard(byte[] image)
    {
        McImage card;
        try
        {
            card = McImage.Open(image);
        }
        catch (McFormatException ex)
        {
            throw new McChangeException($"The card is only read: {ex.Message}");
        }

        return card.Check.Ok ? card : throw new McChangeException($"The card is only read: {card.Check.Problem}");
    }

    /// <summary>
    /// On a FreeMcBoot multi-install, whatever the rules above let through, FreeMcBoot's part of what Loadout Bay's guard
    /// refuses on a memory card in the PS2 (task 19b): a change (a delete, a write, so a replace too) of one of FreeMcBoot's
    /// folders in any spelling (<see cref="CardRules.IsFreeMcBoots"/>), or of a name a file at the card's root has, throws
    /// <see cref="McChangeException"/> before anything changes. Any other card, and a save beside them, as any card. Unlike
    /// the guard, it leaves OPL's settings files and the <c>OPL</c> folder alone: on a card image that folder is an ordinary
    /// save, as the rules list it there; only on a memory card in the PS2 does OPL's settings tab own it.
    /// </summary>
    private static void LeaveFreeMcBoots(McImage card, IReadOnlyList<CardOp> ops)
    {
        if (!card.Check.MultiInstall)
        {
            return;
        }

        var rootFiles = card.List(string.Empty).Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToList();
        foreach (var op in ops)
        {
            var name = op switch
            {
                DeleteSave delete => delete.Folder,
                WriteSave write => write.Save.Folder,
                _ => null,
            };
            if (name is null)
            {
                continue;
            }

            if (CardRules.IsFreeMcBoots(name))
            {
                throw new McChangeException(FreeMcBoots);
            }

            if (rootFiles.Exists(file => CardRules.SameName(name, file)))
            {
                throw new McChangeException(OnlySaves);
            }
        }
    }

    // Whether a card's check finds a FreeMcBoot multi-install; false for a file that doesn't open as a card.
    private static bool IsMultiInstall(byte[] image)
    {
        try
        {
            return McImage.Open(image).Check.MultiInstall;
        }
        catch (McFormatException)
        {
            return false;
        }
    }

    private static McImage ReadsWhole(byte[] image)
    {
        var card = McImage.Open(image);
        return card.Check.Ok ? card : throw new McFormatException(card.Check.Problem ?? "The card isn't whole.");
    }

    // The changed card is whole; what no change named is as it was, and each save written is as it was given.
    private static void CheckWritten(McImage before, byte[] result, IReadOnlyList<CardOp> ops)
    {
        var written = new Dictionary<string, SaveContent>(StringComparer.Ordinal);
        var deleted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in ops)
        {
            if (op is DeleteSave delete)
            {
                written.Remove(delete.Folder);
                deleted.Add(delete.Folder);
            }
            else if (op is WriteSave write)
            {
                written[write.Save.Folder] = write.Save;
            }
        }

        try
        {
            var after = ReadsWhole(result);
            var listed = after.List("");
            var kept = before.List("").Where(entry => !deleted.Contains(entry.Name) && !written.ContainsKey(entry.Name)).ToList();
            if (listed.Count == kept.Count + written.Count
                && kept.All(entry => listed.Contains(entry) && (entry.IsFolder
                    ? Same(before.ReadSave(entry.Name), after.ReadSave(entry.Name))
                    : before.ReadFile(entry.Name).AsSpan().SequenceEqual(after.ReadFile(entry.Name))))
                && written.All(pair => Same(AsWritten(pair.Value), after.ReadSave(pair.Key))))
            {
                return;
            }
        }
        catch (IOException)
        {
        }

        throw new McChangeException("The changed card doesn't read back as it should.");
    }

    // Whole pages that differ, neighbours together.
    private static List<(long Offset, int Length)> Ranges(byte[] before, byte[] after, int stride)
    {
        var ranges = new List<(long Offset, int Length)>();
        for (var at = 0; at < before.Length; at += stride)
        {
            if (before.AsSpan(at, stride).SequenceEqual(after.AsSpan(at, stride)))
            {
                continue;
            }

            if (ranges.Count > 0 && ranges[^1].Offset + ranges[^1].Length == at)
            {
                ranges[^1] = (ranges[^1].Offset, ranges[^1].Length + stride);
            }
            else
            {
                ranges.Add((at, stride));
            }
        }

        return ranges;
    }

    // VmcImage's card, and with ECC the ECC of each page it writes; the others are erased, their spare bytes too.
    private static byte[] EmptyCard(int megabytes, bool ecc, DateTimeOffset now)
    {
        var plain = VmcImage.Create(megabytes, now);
        if (!ecc)
        {
            return plain;
        }

        const int Stride = McLayout.PageBytes + McLayout.SpareBytes;
        var card = new byte[plain.Length / McLayout.PageBytes * Stride];
        for (var page = 0; page < plain.Length / McLayout.PageBytes; page++)
        {
            var data = plain.AsSpan(page * McLayout.PageBytes, McLayout.PageBytes);
            var spare = card.AsSpan((page * Stride) + McLayout.PageBytes, McLayout.SpareBytes);
            data.CopyTo(card.AsSpan(page * Stride));
            if (data.ContainsAnyExcept(McLayout.Erased))
            {
                McEcc.Compute(data, spare);
            }
            else
            {
                spare.Fill(McLayout.Erased);
            }
        }

        return card;
    }

    // A save as a card keeps it: modes that are a folder's and a file's, times to the second.
    private static SaveContent AsWritten(SaveContent save) =>
        new(save.Folder, FolderMode(save.Mode), Stored(save.Created), Stored(save.Modified), [.. save.Files.Select(file => AsWritten(file))])
        {
            Folders = [.. save.Folders.Select(folder => AsWritten(folder))],
        };

    private static SaveFile AsWritten(SaveFile file) => new(file.Name, file.Data, FileMode(file.Mode), Stored(file.Created), Stored(file.Modified));

    private static DateTime Stored(DateTime time)
    {
        Span<byte> field = stackalloc byte[8];
        McLayout.WriteTime(field, time);
        return McLayout.ReadTime(field);
    }

    private static bool Same(SaveContent first, SaveContent second) =>
        first.Folder == second.Folder && first.Mode == second.Mode && first.Created == second.Created && first.Modified == second.Modified
        && Same(first.Files, second.Files, Same) && Same(first.Folders, second.Folders, Same);

    private static bool Same(SaveFile first, SaveFile second) =>
        first.Name == second.Name && first.Mode == second.Mode && first.Created == second.Created && first.Modified == second.Modified
        && first.Data.AsSpan().SequenceEqual(second.Data);

    private static bool Same<T>(IReadOnlyList<T> first, IReadOnlyList<T> second, Func<T, T, bool> same) =>
        first.Count == second.Count && first.Zip(second).All(pair => same(pair.First, pair.Second));
}

/// <summary>
/// A card image changed in place as MCMAN changes a card: entries, the FAT and clusters, with each page it writes noted, so
/// <see cref="Finish"/> makes their ECC again. It trusts the card's layout: it is given only a card whose check passed, or an
/// empty one.
/// </summary>
internal sealed class McWriter
{
    // The mode MCMAN gives a folder's own two entries, "." and "..".
    private const ushort OwnEntryMode = McLayout.Exists | McLayout.Mode0400 | McLayout.Folder | McLayout.Readable | McLayout.Writable | McLayout.Executable;

    private readonly byte[] _image;
    private readonly McSuperblock _card;
    private readonly int _pageStride;

    // Where each FAT cluster is, from the card's start, and which pages were written.
    private readonly int[] _fatPlaces;
    private readonly bool[] _written;

    // No cluster below it is free.
    private int _lowestFree;

    internal McWriter(byte[] image)
    {
        _image = image;
        var (megabytes, ecc) = McSuperblock.SizeOf(image.Length);
        _pageStride = McLayout.PageStride(ecc);
        _card = new McSuperblock(image[.._pageStride], megabytes, ecc);
        _fatPlaces = new int[McListing.ClustersFor(_card.Clusters, McLayout.FatEntriesPerCluster)];
        for (var i = 0; i < _fatPlaces.Length; i++)
        {
            _fatPlaces[i] = (int)Word((int)_card.Indirect[i / McLayout.FatEntriesPerCluster], i % McLayout.FatEntriesPerCluster * 4);
        }

        _written = new bool[image.Length / _pageStride];
    }

    /// <summary>The root folder: its "." keeps how many entries it has.</summary>
    internal Folder Root()
    {
        var first = _card.Root;
        return new Folder(first, Chain(first), (int)BinaryPrimitives.ReadUInt32LittleEndian(Entry(new Slot((int)first, 0))[4..]), new Slot((int)first, 0));
    }

    /// <summary>
    /// Writes a save in the root as a new folder; throws <see cref="McChangeException"/> when the root has an entry of its
    /// name or the card's free room is less than the save takes (with a cluster for the root, when its entry needs one).
    /// </summary>
    internal void Add(SaveContent save)
    {
        var root = Root();
        if (Find(root, save.Folder) is not null)
        {
            throw new McChangeException("The card has a save or file of that name already.");
        }

        if (McChange.Room(save) + (NeedsCluster(root) ? 1 : 0) > FreeClusters())
        {
            throw new McChangeException("The save doesn't fit in the card's free room.");
        }

        WriteFolder(root, save);
    }

    /// <summary>
    /// Deletes a save in the root as MCMAN deletes a folder: its entries and theirs marked deleted, each keeping its name and
    /// first cluster, and each cluster no entry left uses freed (its FAT entry's bit 31 cleared, its link kept). Throws
    /// <see cref="McChangeException"/> when the root has no folder of that name, and, before anything changes, when a cluster
    /// of the folder or of anything in it is one another entry uses too, as a FreeMcBoot multi-install's folders and files
    /// share theirs: the folder another entry has too would keep a "." naming the deleted one's slot, which the next save
    /// takes, and a file it shares would lose its entry there.
    /// </summary>
    internal void Delete(string folder)
    {
        var root = Root();
        if (Find(root, folder) is not { } slot || (Mode(slot) & McLayout.Folder) == 0)
        {
            throw new McChangeException("The card has no save of that name.");
        }

        var used = Used();
        var left = Used(slot);
        if (Inside(Open(slot)).Any(cluster => cluster < left.Length && left[cluster]))
        {
            throw new McChangeException("The folder shares clusters with another, as a FreeMcBoot multi-install's do, so deleting it could lose files.");
        }

        SetMode(slot, (ushort)(Mode(slot) & ~McLayout.Exists));
        DeleteInside(Open(slot), left);
        for (var cluster = 0; cluster < used.Length; cluster++)
        {
            if (used[cluster] && !left[cluster])
            {
                SetFat(cluster, Fat(cluster) & ~McLayout.InUse);
                _lowestFree = Math.Min(_lowestFree, cluster);
            }
        }
    }

    /// <summary>
    /// Makes a folder in another, as MCMAN's mkdir does, with its files and the folders in it: its entry (with a cluster
    /// for the parent when its last one is full), then its own cluster with "." and "..", then each file and folder.
    /// </summary>
    internal void WriteFolder(Folder parent, SaveContent save)
    {
        var index = NewSlot(parent);
        var first = Alloc();
        var at = SlotOf(parent, index);

        // "." names the parent's first cluster and this folder's slot in it; ".." is the parent's own ".". Both keep the
        // time they were made.
        var parentsOwn = Entry(new Slot((int)parent.First, 0));
        var up = McChange.EntryOf(OwnEntryMode, 0, default, default, BinaryPrimitives.ReadUInt32LittleEndian(parentsOwn[16..]), BinaryPrimitives.ReadUInt32LittleEndian(parentsOwn[20..]), "..");
        parentsOwn.Slice(8, 8).CopyTo(up.AsSpan(8));
        parentsOwn.Slice(8, 8).CopyTo(up.AsSpan(24));
        WriteCluster(first, new byte[McLayout.ClusterBytes]);
        WriteEntry(new Slot(first, 0), McChange.EntryOf(OwnEntryMode, 0, save.Created, save.Created, parent.First, (uint)index, "."));
        WriteEntry(new Slot(first, 1), up);

        var folder = new Folder((uint)first, [first], 2, at);
        WriteEntry(at, McChange.EntryOf(McChange.FolderMode(save.Mode), 2, save.Created, save.Modified, (uint)first, 0, save.Folder));
        foreach (var file in save.Files)
        {
            WriteFile(folder, file);
        }

        foreach (var inside in save.Folders)
        {
            WriteFolder(folder, inside);
        }
    }

    /// <summary>Writes a file as MCMAN does: its slot first, then a cluster for each 1,024 bytes, the rest of the last as it was.</summary>
    internal void WriteFile(Folder folder, SaveFile file)
    {
        var index = NewSlot(folder);
        var first = McLayout.EndOfChain;
        var previous = -1;
        for (var at = 0; at < file.Data.Length; at += McLayout.ClusterBytes)
        {
            var cluster = Alloc();
            if (previous < 0)
            {
                first = (uint)cluster;
            }
            else
            {
                SetFat(previous, McLayout.InUse | (uint)cluster);
            }

            WriteCluster(cluster, file.Data.AsSpan(at, Math.Min(McLayout.ClusterBytes, file.Data.Length - at)));
            previous = cluster;
        }

        WriteEntry(SlotOf(folder, index), McChange.EntryOf(McChange.FileMode(file.Mode), (uint)file.Data.Length, file.Created, file.Modified, first, 0, file.Name));
    }

    /// <summary>The card, with the ECC of each page written made again.</summary>
    internal byte[] Finish()
    {
        for (var page = 0; _pageStride > McLayout.PageBytes && page < _written.Length; page++)
        {
            if (_written[page])
            {
                var at = page * _pageStride;
                McEcc.Compute(_image.AsSpan(at, McLayout.PageBytes), _image.AsSpan(at + McLayout.PageBytes, McLayout.SpareBytes));
            }
        }

        return _image;
    }

    // A slot for a new entry: the first deleted one, or one past the folder's last, with a new cluster when its last is full.
    // A folder's length and clusters never shrink.
    private int NewSlot(Folder folder)
    {
        for (var index = 2; index < folder.Length; index++)
        {
            if ((Mode(SlotOf(folder, index)) & McLayout.Exists) == 0)
            {
                return index;
            }
        }

        if (folder.Length / McLayout.EntriesPerCluster >= folder.Chain.Count)
        {
            var cluster = Alloc();
            SetFat(folder.Chain[^1], McLayout.InUse | (uint)cluster);
            folder.Chain.Add(cluster);
        }

        folder.Length++;
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)folder.Length);
        Write(_card.FirstCluster + folder.LengthAt.Cluster, (folder.LengthAt.Index * McLayout.EntryBytes) + 4, length);
        return folder.Length - 1;
    }

    private bool NeedsCluster(Folder folder) =>
        folder.Length / McLayout.EntriesPerCluster >= folder.Chain.Count
        && !Enumerable.Range(2, Math.Max(0, folder.Length - 2)).Any(index => (Mode(SlotOf(folder, index)) & McLayout.Exists) == 0);

    // The lowest free cluster MCMAN takes from, as the last of its chain.
    private int Alloc()
    {
        for (var cluster = _lowestFree; cluster < _card.Allocatable; cluster++)
        {
            if ((Fat(cluster) & McLayout.InUse) == 0)
            {
                SetFat(cluster, McLayout.EndOfChain);
                _lowestFree = cluster + 1;
                return cluster;
            }
        }

        throw new McChangeException("The card is full.");
    }

    private int FreeClusters() => Enumerable.Range(0, _card.Allocatable).Count(cluster => (Fat(cluster) & McLayout.InUse) == 0);

    // Each cluster an entry that isn't deleted uses, from the root down: its chain, and a folder's entries' (once for a
    // folder two entries have); with skip, as if that entry were deleted.
    private bool[] Used(Slot? skip = null)
    {
        var used = new bool[_card.Clusters];
        var root = Root();
        var seen = new HashSet<uint> { root.First };
        var folders = new Stack<Folder>([root]);
        while (folders.TryPop(out var folder))
        {
            folder.Chain.ForEach(cluster => used[cluster] = true);
            foreach (var slot in Slots(folder).Where(slot => (Mode(slot) & McLayout.Exists) != 0 && slot != skip))
            {
                if ((Mode(slot) & McLayout.Folder) == 0)
                {
                    Chain(First(slot)).ForEach(cluster => used[cluster] = true);
                }
                else if (seen.Add(First(slot)))
                {
                    folders.Push(Open(slot));
                }
            }
        }

        return used;
    }

    // The clusters a folder uses, with those of every file and folder in it (each folder once).
    private List<int> Inside(Folder folder)
    {
        var clusters = new List<int>();
        var seen = new HashSet<uint> { folder.First };
        var folders = new Stack<Folder>([folder]);
        while (folders.TryPop(out var each))
        {
            clusters.AddRange(each.Chain);
            foreach (var slot in Slots(each).Where(slot => (Mode(slot) & McLayout.Exists) != 0))
            {
                if ((Mode(slot) & McLayout.Folder) == 0)
                {
                    clusters.AddRange(Chain(First(slot)));
                }
                else if (seen.Add(First(slot)))
                {
                    folders.Push(Open(slot));
                }
            }
        }

        return clusters;
    }

    // Marks deleted what is in a folder no entry has any more, and in the folders in it.
    private void DeleteInside(Folder folder, bool[] used)
    {
        if (folder.First < used.Length && used[folder.First])
        {
            return;
        }

        foreach (var slot in Slots(folder).Where(slot => (Mode(slot) & McLayout.Exists) != 0))
        {
            SetMode(slot, (ushort)(Mode(slot) & ~McLayout.Exists));
            if ((Mode(slot) & McLayout.Folder) != 0)
            {
                DeleteInside(Open(slot), used);
            }
        }
    }

    // The entry of that name that isn't deleted.
    private Slot? Find(Folder folder, string name)
    {
        foreach (var slot in Slots(folder))
        {
            if ((Mode(slot) & McLayout.Exists) != 0 && McLayout.ReadName(Entry(slot)) == name)
            {
                return slot;
            }
        }

        return null;
    }

    // The entries of a folder after its own two.
    private static IEnumerable<Slot> Slots(Folder folder) => Enumerable.Range(2, Math.Max(0, folder.Length - 2)).Select(index => SlotOf(folder, index));

    private Folder Open(Slot entry) => new(First(entry), Chain(First(entry)), (int)BinaryPrimitives.ReadUInt32LittleEndian(Entry(entry)[4..]), entry);

    private static Slot SlotOf(Folder folder, int index) => new(folder.Chain[index / McLayout.EntriesPerCluster], index % McLayout.EntriesPerCluster);

    // A file's or folder's clusters, to the end of its chain.
    private List<int> Chain(uint first)
    {
        var chain = new List<int>();
        for (var cluster = first; cluster < _card.Clusters && chain.Count < _card.Clusters;)
        {
            chain.Add((int)cluster);
            var next = Fat((int)cluster);
            if (next == McLayout.EndOfChain || (next & McLayout.InUse) == 0)
            {
                break;
            }

            cluster = next & ~McLayout.InUse;
        }

        return chain;
    }

    private uint First(Slot slot) => BinaryPrimitives.ReadUInt32LittleEndian(Entry(slot)[16..]);

    private ushort Mode(Slot slot) => BinaryPrimitives.ReadUInt16LittleEndian(Entry(slot));

    private void SetMode(Slot slot, ushort mode)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, mode);
        Write(_card.FirstCluster + slot.Cluster, slot.Index * McLayout.EntryBytes, bytes);
    }

    private ReadOnlySpan<byte> Entry(Slot slot) => _image.AsSpan(Offset(_card.FirstCluster + slot.Cluster, slot.Index * McLayout.EntryBytes), McLayout.EntryBytes);

    private void WriteEntry(Slot slot, ReadOnlySpan<byte> entry) => Write(_card.FirstCluster + slot.Cluster, slot.Index * McLayout.EntryBytes, entry);

    // Bytes from the start of a cluster counted from the first that files use; the rest of it as it was.
    private void WriteCluster(int cluster, ReadOnlySpan<byte> bytes) => Write(_card.FirstCluster + cluster, 0, bytes);

    private uint Fat(int cluster) => Word(_fatPlaces[cluster / McLayout.FatEntriesPerCluster], cluster % McLayout.FatEntriesPerCluster * 4);

    private void SetFat(int cluster, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        Write(_fatPlaces[cluster / McLayout.FatEntriesPerCluster], cluster % McLayout.FatEntriesPerCluster * 4, bytes);
    }

    // A word of a cluster, from the card's start.
    private uint Word(int cluster, int at) => BinaryPrimitives.ReadUInt32LittleEndian(_image.AsSpan(Offset(cluster, at)));

    // Writes bytes in a cluster counted from the card's start, a page at a time, noting each page.
    private void Write(int cluster, int at, ReadOnlySpan<byte> bytes)
    {
        while (bytes.Length > 0)
        {
            var part = Math.Min(bytes.Length, McLayout.PageBytes - (at % McLayout.PageBytes));
            bytes[..part].CopyTo(_image.AsSpan(Offset(cluster, at)));
            _written[(cluster * McLayout.PagesPerCluster) + (at / McLayout.PageBytes)] = true;
            bytes = bytes[part..];
            at += part;
        }
    }

    private int Offset(int cluster, int at) => (((cluster * McLayout.PagesPerCluster) + (at / McLayout.PageBytes)) * _pageStride) + (at % McLayout.PageBytes);

    /// <summary>An entry's place: a cluster counted from the first that files use, and the first or second entry in it.</summary>
    internal readonly record struct Slot(int Cluster, int Index);

    /// <summary>A folder being changed: its first cluster, its chain, how many entries it has, and the entry that keeps that.</summary>
    internal sealed class Folder(uint first, List<int> chain, int length, Slot lengthAt)
    {
        internal uint First { get; } = first;

        internal List<int> Chain { get; } = chain;

        internal int Length { get; set; } = length;

        internal Slot LengthAt { get; } = lengthAt;
    }
}
