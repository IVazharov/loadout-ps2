using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// What every card image shares, whatever file holds it (<see cref="ImageFileCard"/>, <see cref="DriveCard"/>): its read
/// into rows and facts, its saves read for a copy, and its change checked before anything is written.
/// </summary>
internal static class CardImage
{
    private const string IconSysName = "icon.sys";

    private const string NotThere = "A save the change deletes isn't on the card.";

    private const string ThereAlready = "A save the change writes is on the card already.";

    private const string ChangedSince = "A save the change deletes isn't the one backed up.";

    private const string CardChangedSince = "The card isn't the one backed up.";

    /// <summary>Why a file larger than a card isn't read.</summary>
    internal const string TooLarge = "The file is larger than a memory card.";

    /// <summary>A card's file at its largest: 64 MB with ECC.</summary>
    internal const long MostFileBytes = 64L * 1024 * 1024 / McLayout.PageBytes * (McLayout.PageBytes + McLayout.SpareBytes);

    /// <summary>A card or file Loadout can't read, and why.</summary>
    internal static CardRead CantRead(string problem, string? readOnlyReason) => new(CardState.CantRead, null, null, [], null, readOnlyReason, problem);

    /// <summary>A card image's file, refused (<see cref="McFormatException"/>) when it is larger than a card.</summary>
    internal static byte[] ReadFile(string path)
    {
        return new FileInfo(path).Length > MostFileBytes ? throw new McFormatException(TooLarge) : File.ReadAllBytes(path);
    }

    /// <summary>
    /// A card image's file as <see cref="ReadFile"/> reads it, also while another program holds it open for reading and
    /// writing, as PCSX2 holds the cards in its slots while it runs (G1). Its bytes may then be part way through a write:
    /// <see cref="ImageFileCard"/> reads such a card twice, two reads that differ being one for now (<see cref="CardRead.ForNow"/>, H1).
    /// </summary>
    internal static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        if (stream.Length > MostFileBytes)
        {
            throw new McFormatException(TooLarge);
        }

        var file = new byte[stream.Length];
        stream.ReadExactly(file);
        return file;
    }

    /// <summary>
    /// True for a file of a card's size holding nothing but erased bytes (0xFF), as PCSX2 makes a new card file before the
    /// PS2 formats it (G15): a card that isn't formatted, which holds nothing.
    /// </summary>
    internal static bool IsErased(byte[] file)
    {
        try
        {
            McSuperblock.SizeOf(file.Length);
        }
        catch (McFormatException)
        {
            return false;
        }

        return !file.AsSpan().ContainsAnyExcept((byte)0xFF);
    }

    /// <summary>A card image's file for a change: one that can't be read now throws <see cref="CardChangedException"/>.</summary>
    internal static byte[] ReadForChange(string path)
    {
        try
        {
            return ReadFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CardChangedException(ex.Message, ex);
        }
    }

    /// <summary>
    /// A card image as the tab shows it: a row for each top folder (its <c>icon.sys</c>, KB, time, files and
    /// <see cref="SaveContent.ContentHash"/>; a save with a folder inside <see cref="SaveRow.HoldsFolder"/>, and one that
    /// doesn't read whole with why; the second of two of one folder name as <see cref="SharingName"/> gives it), its facts by its
    /// own launchers' settings (<see cref="CardFacts.OfImage"/>, with each
    /// folder's KB), and why it is only read: <paramref name="readOnlyReason"/>, else the card's own lasting reasons (a check
    /// that fails, a multi-install while <see cref="CardRules.MultiInstallWritable"/> is false), else
    /// <paramref name="passingReason"/> (PCSX2 running), so the user meets the lasting one first. A file that isn't a card
    /// can't be read.
    /// </summary>
    internal static CardRead Read(byte[] file, CardKind kind, string? readOnlyReason, string? passingReason = null)
    {
        // G15: PCSX2's new card file, which its slot shows as a card that isn't formatted (M7).
        if (kind == CardKind.Pcsx2File && IsErased(file))
        {
            return new CardRead(CardState.NotFormatted, null, null, [], null, readOnlyReason ?? passingReason, null);
        }

        McImage card;
        IReadOnlyList<McEntry> root;
        try
        {
            card = McImage.Open(file);
            root = card.List(string.Empty);
        }
        catch (IOException ex)
        {
            return CantRead(ex.Message, readOnlyReason ?? passingReason);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var left = MostRowBytes;
        var rows = root.Where(entry => entry.IsFolder).Select(entry => names.Add(entry.Name) ? Row(card, entry, ref left) : SharingName(entry, kind)).ToList();
        var facts = Facts(card, kind, root, rows) with
        {
            FolderKb = rows.DistinctBy(row => row.Folder).ToDictionary(row => row.Folder, row => row.Kb, StringComparer.Ordinal),
        };
        return new CardRead(
            CardState.Ready,
            card.FreeKb,
            card.TotalKb,
            rows,
            facts,
            readOnlyReason ?? Unwritable(card, facts.MultiInstall) ?? passingReason,
            card.Check.Ok ? null : card.Check.Problem);
    }

    /// <summary>
    /// The row of the second or a later folder of one name on a card image: a card gives a save by its folder's name, so what
    /// reads is the first's. It has its own saved time alone, with why (<see cref="CardTexts.SharesNameOnImage"/>), so every
    /// action leaves it out. The card's check fails for it too, so nothing on such a card is changed.
    /// </summary>
    internal static SaveRow SharingName(McEntry folder, CardKind kind) =>
        SharingName(folder.Name, Time(folder.Modified), kind == CardKind.WholeBackup ? CardTexts.SharesName : CardTexts.SharesNameOnImage);

    /// <summary>The same for a folder of any card, with why.</summary>
    internal static SaveRow SharingName(string folder, DateTime? modified, string why) =>
        new(folder, null, 0, modified, [], why) { CanDelete = false, SharesName = true };

    /// <summary>The saves for a copy, from the card's file as it is now: each one's contents, or why it can't be copied.</summary>
    internal static IReadOnlyList<SaveRead> ReadSaves(string path, IReadOnlyList<string> folders)
    {
        byte[] file;
        try
        {
            file = ReadFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [.. folders.Select(folder => new SaveRead(folder, null, ex.Message))];
        }

        return ReadSaves(file, folders);
    }

    /// <summary>The saves for a copy, from a card's file as read: each one's contents, or why it can't be copied.</summary>
    internal static IReadOnlyList<SaveRead> ReadSaves(byte[] file, IReadOnlyList<string> folders)
    {
        McImage card;
        try
        {
            card = McImage.Open(file);
        }
        catch (IOException ex)
        {
            return [.. folders.Select(folder => new SaveRead(folder, null, ex.Message))];
        }

        return [.. folders.Select(folder => ReadSave(card, folder))];
    }

    /// <summary>A card file's <see cref="WholeRead.Sign"/>: its SHA-256, lower-case hex.</summary>
    internal static string Sign(byte[] file) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file));

    /// <summary>
    /// The card file as it is now, when it is still the one <paramref name="sign"/> was made of (null: any); else throws
    /// <see cref="CardChangedException"/>, as it changed after its whole read.
    /// </summary>
    internal static byte[] Still(byte[] file, string? sign) =>
        sign is null || string.Equals(Sign(file), sign, StringComparison.OrdinalIgnoreCase) ? file : throw new CardChangedException(CardChangedSince);

    /// <summary>
    /// Whether a card image holds anything in its top folder: a save, or a file beside them. A file that isn't a card is taken
    /// to, so it is kept before it is formatted or deleted, but for one of erased bytes alone, as PCSX2 makes a new card (G15);
    /// and so is a card whose check fails, as it may hold saves it doesn't list (<see cref="CardRead.IsEmpty"/>).
    /// </summary>
    internal static bool HoldsAnything(WholeRead whole)
    {
        if (whole.Saves > 0)
        {
            return true;
        }

        if (IsErased(whole.Image))
        {
            return false;
        }

        try
        {
            var card = McImage.Open(whole.Image);
            return !card.Check.Ok || card.List(string.Empty).Count > 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return true;
        }
    }

    /// <summary>The size of a card's file in MB, as OPL names its cards' sizes: 8, 16, 32 or 64, with ECC or without; of another size, its own, rounded.</summary>
    internal static int SizeMb(long bytes) => CardMb(bytes) ?? (int)Math.Round(bytes / (double)(1 << 20), MidpointRounding.AwayFromZero);

    /// <summary>True for a file exactly as long as a memory card's: 8, 16, 32 or 64 MB, with ECC or without. A CD's image never is: its sectors have 2,352 bytes.</summary>
    internal static bool IsCardLength(long bytes) => CardMb(bytes) is not null;

    private static int? CardMb(long bytes)
    {
        foreach (var mb in new[] { 8, 16, 32, 64 })
        {
            var plain = (long)mb << 20;
            if (bytes == plain || bytes == plain / McLayout.PageBytes * (McLayout.PageBytes + McLayout.SpareBytes))
            {
                return mb;
            }
        }

        return null;
    }

    /// <summary>A card image as it is for its whole-card backup, with its top folders counted (none for a file that isn't a card).</summary>
    internal static WholeRead Whole(byte[] file)
    {
        int saves;
        try
        {
            saves = McImage.Open(file).List(string.Empty).Count(entry => entry.IsFolder);
        }
        catch (IOException)
        {
            saves = 0;
        }

        return new WholeRead(file, saves, []);
    }

    /// <summary>
    /// The card after <paramref name="ops"/> (<see cref="McChange.Apply"/>), when it may be changed and is as it was read.
    /// Throws <see cref="CardChangedException"/> for a card that is only read now (<see cref="Writable"/>), a save to delete
    /// that isn't there, or whose contents aren't its <see cref="DeleteSave.ContentHash"/> (the one backed up), and a save
    /// to write that is there already (a replace deletes it first);
    /// <see cref="CardNoRoomException"/> for a save that doesn't fit, with the room it needs and the room free when its turn
    /// comes; <see cref="McChangeException"/> for any other change <see cref="McChange"/> refuses.
    /// </summary>
    internal static McChangeResult Change(byte[] file, IReadOnlyList<CardOp> ops)
    {
        var card = Writable(file);
        var names = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var entry in card.List(string.Empty))
        {
            names.TryAdd(entry.Name, entry.IsFolder);
        }

        foreach (var op in ops)
        {
            switch (op)
            {
                case DeleteSave delete when !names.Remove(delete.Folder, out var isFolder) || !isFolder:
                    throw new CardChangedException(NotThere);
                case WriteSave write when !names.TryAdd(write.Save.Folder, true):
                    throw new CardChangedException(ThereAlready);
            }
        }

        // A save deleted or replaced must still be the one the job backed up.
        if (ops.OfType<DeleteSave>().FirstOrDefault(delete => delete.ContentHash is { } hash
            && !string.Equals(ReadSaves(file, [delete.Folder])[0].Save?.ContentHash, hash, StringComparison.OrdinalIgnoreCase)) is not null)
        {
            throw new CardChangedException(ChangedSince);
        }

        try
        {
            return McChange.Apply(file, ops);
        }
        catch (McChangeException)
        {
            if (NoRoom(file, ops) is { } noRoom)
            {
                throw noRoom;
            }

            throw;
        }
    }

    /// <summary>
    /// The card formatted (<see cref="McChange.Format"/>), when it may be changed (<see cref="Writable"/>) and
    /// <see cref="CardRules.Format"/> allows it for the card as it is now; otherwise <see cref="CardChangedException"/> with
    /// the reason.
    /// </summary>
    internal static byte[] Formatted(byte[] file, CardKind kind, DateTimeOffset now)
    {
        // G15: PCSX2's card file that isn't formatted holds nothing the rules could keep.
        if (kind == CardKind.Pcsx2File && IsErased(file))
        {
            return McChange.Format(file, now);
        }

        var card = Writable(file);
        var root = card.List(string.Empty);
        var left = MostRowBytes;
        var rows = root.Where(entry => entry.IsFolder).Select(entry => Row(card, entry, ref left)).ToList();
        if (CardRules.Format(Facts(card, kind, root, rows), null, unformatted: false, unlistable: false, pcsx2Running: false).Refusal is { } refusal)
        {
            throw new CardChangedException(refusal);
        }

        return McChange.Format(file, now);
    }

    // The card, when it may be changed: one that reads, whose check passes, and isn't a multi-install while its gate is shut.
    private static McImage Writable(byte[] file)
    {
        McImage card;
        try
        {
            card = McImage.Open(file);
        }
        catch (McFormatException ex)
        {
            throw new CardChangedException(ex.Message, ex);
        }

        return Unwritable(card, card.Check.MultiInstall) is { } reason ? throw new CardChangedException(reason) : card;
    }

    private static string? Unwritable(McImage card, bool multiInstall) =>
        !card.Check.Ok ? CardTexts.FilesDontAddUp
        : multiInstall && !CardRules.MultiInstallWritable ? CardTexts.MultiInstall
        : null;

    // The facts of a card by its own launchers' settings, those that read.
    private static CardFacts Facts(McImage card, CardKind kind, IReadOnlyList<McEntry> root, IReadOnlyList<SaveRow> rows)
    {
        var topFolders = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            topFolders.TryAdd(row.Folder, [.. row.Files.Select(file => file.Name)]);
        }

        var rootFiles = root.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToList();
        var launcherFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in CardFacts.LauncherFilesOn(topFolders, rootFiles))
        {
            try
            {
                launcherFiles.TryAdd(file, card.ReadFile(file));
            }
            catch (IOException)
            {
                // A launcher's settings that don't read whole say nothing.
            }
        }

        return CardFacts.OfImage(kind, topFolders, rootFiles, launcherFiles, card.Check.MultiInstall);
    }

    // The most bytes read for the rows of one card, four times what the largest holds, as a multi-install's shared files count
    // for each folder: past it, a damaged card's saves name the same clusters again and again (H-M3).
    private const long MostRowBytes = 4L * 64 * 1024 * 1024;

    private const string NamedAgain = "The saves on the card say they hold more than a card can.";

    // A top folder's row: what reads of it, while its files are within the bytes left for the card's rows.
    private static SaveRow Row(McImage card, McEntry folder, ref long left)
    {
        IReadOnlyList<McEntry> inside;
        try
        {
            inside = card.List(folder.Name);
        }
        catch (IOException ex)
        {
            return new SaveRow(folder.Name, null, 0, Time(folder.Modified), [], ex.Message);
        }

        var files = inside.Where(entry => !entry.IsFolder).Select(entry => new SaveRowFile(entry.Name, entry.Size, Time(entry.Modified))).ToList();
        var holdsFolder = inside.Any(entry => entry.IsFolder);
        try
        {
            // icon.sys is read once more for the title.
            var bytes = card.SaveBytes(folder.Name) + files.Where(file => file.Name == IconSysName).Sum(file => file.Size);
            if (bytes > left)
            {
                return new SaveRow(folder.Name, null, Kb(files), Time(folder.Modified), files, NamedAgain) { HoldsFolder = holdsFolder };
            }

            left -= bytes;
        }
        catch (IOException)
        {
            // One that doesn't read whole says why below, before any of it is read.
        }

        IconSys? sys = null;
        if (files.Any(file => file.Name == IconSysName))
        {
            try
            {
                sys = IconSys.Parse(card.ReadFile(folder.Name + "/" + IconSysName));
            }
            catch (IOException)
            {
                // An icon.sys that doesn't read whole is one Loadout can't read.
            }
        }

        try
        {
            var save = card.ReadSave(folder.Name);
            return new SaveRow(folder.Name, sys, CardRoom.SaveKb(save), Time(folder.Modified), files, holdsFolder ? CardTexts.HoldsFolder : null)
            {
                ContentHash = save.ContentHash,
                HoldsFolder = holdsFolder,
            };
        }
        catch (IOException ex)
        {
            return new SaveRow(folder.Name, sys, Kb(files), Time(folder.Modified), files, ex.Message) { HoldsFolder = holdsFolder };
        }
    }

    // A save for a copy: never one with a folder inside, nor one that doesn't read whole.
    private static SaveRead ReadSave(McImage card, string folder)
    {
        try
        {
            return card.List(folder).Any(entry => entry.IsFolder)
                ? new SaveRead(folder, null, CardTexts.HoldsFolder)
                : new SaveRead(folder, card.ReadSave(folder), null);
        }
        catch (IOException ex)
        {
            return new SaveRead(folder, null, ex.Message);
        }
    }

    // The save that doesn't fit, replaying the change one save at a time: the first write the card refuses with less room
    // free than the save takes, or as much when the root needs a cluster more for its entry. Null when no write is refused
    // for its room.
    private static CardNoRoomException? NoRoom(byte[] file, IReadOnlyList<CardOp> ops)
    {
        var image = file;
        foreach (var op in ops)
        {
            try
            {
                image = McChange.Apply(image, [op]).Image;
                continue;
            }
            catch (McChangeException)
            {
                // This one is refused: why is below.
            }

            if (op is not WriteSave write)
            {
                return null;
            }

            var free = McImage.Open(image).FreeKb;
            var kb = CardRoom.SaveKb(write.Save);
            return kb < free ? null : new CardNoRoomException(TitleOf(write), kb > free ? kb : free + 1, free);
        }

        return null;
    }

    // A written save's title for its news: the job's, else its icon.sys title, else its folder's name.
    private static string TitleOf(WriteSave write)
    {
        if (write.Title.Length > 0)
        {
            return write.Title;
        }

        var iconSys = write.Save.Files.FirstOrDefault(file => file.Name == IconSysName);
        return SaveNames.Title(iconSys is null ? null : IconSys.Parse(iconSys.Data), write.Save.Folder, _ => null);
    }

    // The KB of a folder's files as listed, for a save that doesn't read whole; a damaged card's listing may say more than
    // any card holds.
    private static int Kb(IReadOnlyList<SaveRowFile> files)
    {
        try
        {
            return CardRoom.SaveKb([.. files.Select(file => (file.Name, file.Size))]);
        }
        catch (OverflowException)
        {
            return int.MaxValue;
        }
    }

    private static DateTime? Time(DateTime time) => time == BayWire.PathEpoch ? null : time;
}
