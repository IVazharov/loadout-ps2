using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.Cards;

/// <summary>
/// A memory card in a slot of the PS2, read and changed through Loadout Bay, file by file.
/// Every call opens its own connection (<c>connect</c>), which it closes again; every write first
/// lists the card's top folder anew and changes nothing when it isn't as <c>lastRead</c> found it
/// (<see cref="CardChangedException"/>, M13). A save is written as the design's "Writing a save": its folder made, each file
/// but <c>icon.sys</c> straight to its name (Loadout Bay's new card file flag), <c>icon.sys</c> last, then each file's times
/// and mode and the folder's (PATH_SETINFO), then the folder listed and every file read back and compared by SHA-256. Each
/// save has its job record (<see cref="CardJobs"/>) from before its first change until it is read back whole: a replace is
/// one record (its delete, then its write), a delete has its backup's, a format the whole-card backup's. A change Loadout Bay
/// answers with a status while the card is still in its slot is read back first: a change that is there after all goes on
/// (PCSX2's MCMAN once answered -51 to a change it made); otherwise the half-written save is deleted again, in the same job,
/// before the failure is told. Cancel does the same for the save being written. A lost connection leaves the record for the
/// next Connect, as do a card swapped (Loadout Bay's -ESTALE) or taken out (-ENODEV, or an -EIO with no card left) once a
/// change began, a folder's delete or a format included (<see cref="CardTakenOutException"/>); only a change Loadout Bay
/// refused at its look before any began changes nothing (<see cref="CardChangedException"/>). The reads stop at a card
/// swapped meanwhile, so no read mixes two cards.
/// </summary>
public sealed class RealCard : ICard
{
    /// <summary>
    /// The oldest Loadout Bay whose card writes a cut leaves at <see cref="BayWire.CardFileCuts"/>' sizes: an older one's first
    /// piece of a write had the length its build happened to give it. A write's record keeps its files' cuts
    /// (<see cref="CardJobRecord.FileCuts"/>) only through this one or a newer.
    /// </summary>
    internal const string CutsBayVersion = "0.12.0-dev.235";

    private const string IconSysName = "icon.sys";

    // For the log: the change and the card don't agree, so nothing was changed.
    private const string NotThere = "A save the change deletes isn't on the card.";

    private const string ThereAlready = "A save the change writes is on the card already.";

    private const string TopChanged = "The card's top folder isn't as Loadout read it.";

    private const string NotUnformatted = "The slot doesn't hold the card that wasn't formatted.";

    private const string NameNotTaken = "A save's name, or a name in it, is one a memory card doesn't take.";

    private const string FolderInside = "A save with a folder inside is copied only with its whole card.";

    private const string TooOld = "This Loadout Bay is too old to change the PS2's memory cards. Update Loadout Bay.";

    // The statuses Loadout Bay names beyond -1 to -12 (bay-protocol.md's table): any other is the card driver's own.
    private static readonly HashSet<int> NamedStatuses = [-13, -16, -17, -18, -19, -20, -21, -22, -24, -27, -28, -30, -32, -71, -88, -90, -91, -123, -133, -134, -138, -140];

    private readonly Func<CancellationToken, Task<LoadoutBayClient>> _connect;

    private readonly int _slot;

    private readonly CardJobs _jobs;

    private readonly Func<CardRead> _lastRead;

    // The card this one is a copy of for a job (AsRead); null for the card itself.
    private ICard? _itself;

    /// <param name="connect">Opens a new connection to Loadout Bay, which the card closes again.</param>
    /// <param name="slot">The slot: 0 for memory card 1, 1 for memory card 2.</param>
    /// <param name="source">The card, as backups and card jobs name it.</param>
    /// <param name="jobs">The card jobs' records.</param>
    /// <param name="lastRead">The card as the tab last read it, which a write's fresh listing must match.</param>
    public RealCard(Func<CancellationToken, Task<LoadoutBayClient>> connect, int slot, CardSource source, CardJobs jobs, Func<CardRead> lastRead)
    {
        ArgumentNullException.ThrowIfNull(connect);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(lastRead);
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        _connect = connect;
        _slot = slot;
        _jobs = jobs;
        _lastRead = lastRead;
        Source = source;
    }

    public CardSource Source { get; }

    public CardKind Kind => CardKind.Ps2Slot;

    /// <summary>The clock a job's record and a whole-card backup take their time from.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    private string Root => _slot == 0 ? "mc0:/" : "mc1:/";

    /// <summary>The card for a job asked by <paramref name="read"/>: a swap the tab has read since is still a card that changed (M13).</summary>
    public ICard AsRead(CardRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return new RealCard(_connect, _slot, Source, _jobs, () => read) { Clock = Clock, _itself = Itself };
    }

    /// <summary>The card the tab lists, which every copy for a job (<see cref="AsRead"/>) is of: so Copy to… tells it among its targets also on a PS2 that gives no console ID.</summary>
    public ICard Itself => _itself ?? this;

    /// <summary>
    /// The card as it is now, as the page's read reads a slot (<see cref="Ps2CardReader.ReadAsync"/>), but without the PS2's
    /// setup, so without facts: the page's read gives those.
    /// </summary>
    public async Task<CardRead> ReadAsync(CancellationToken ct)
    {
        using var bay = await _connect(ct).ConfigureAwait(false);
        return await Ps2CardReader.ReadCardAsync(bay, _slot, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the saves one after the other over one connection (<see cref="Ps2CardReader.ReadSaveAsync"/>), each by its row of
    /// the last read: a save whose name, or a name in it, Loadout Bay can't take, one with a folder inside and one that isn't
    /// there come with their <see cref="SaveRead.Problem"/>. A card swapped meanwhile (Loadout Bay's swap status, or CARD_INFO's
    /// swap sign after each save is read) is <see cref="CardChangedException"/>, before the save it reached is given on, so
    /// no save of another card passes for this card's. While CARD_INFO fails (a look at either slot failed), the sign can't
    /// be asked and only the swap status stops it, so a swap Loadout Bay's own look took goes unseen; a delete or format
    /// that follows still checks the top folder against the last read.
    /// </summary>
    public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(eachSave);
        var rows = _lastRead().Saves;
        using var bay = await _connect(ct).ConfigureAwait(false);
        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows.FirstOrDefault(save => save.Folder == folder) ?? new SaveRow(folder, null, 0, null, [], null);
            var read = await Ps2CardReader.ReadSaveAsync(bay, _slot, row, ct).ConfigureAwait(false);
            if (read.Swapped)
            {
                throw new CardChangedException(CardTexts.SwappedWhileRead(_slot));
            }

            await ThrowIfSwappedAsync(bay).ConfigureAwait(false);
            await eachSave(read).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The whole card built as a <c>.ps2</c> with ECC (<see cref="McChange.BuildPs2"/>, 8 MB unless its files don't fit):
    /// every folder and file read over one connection, folders inside saves too, each with its mode (a save's usual one when
    /// Loadout Bay gives none) and its modified time as both times. A top folder whose name, or a name in it, Loadout Bay
    /// can't take, or that Loadout Bay fails to read, also a file in it that reads less far than it lists
    /// (<see cref="Ps2CardReader.ReadFileAsync"/>: its folder is in <see cref="WholeRead.Short"/> too), is left out and named
    /// in <see cref="WholeRead.Unread"/> with why, as is a file at the card's root. <paramref name="progress"/> gets each top folder as it is read. A card swapped meanwhile
    /// (Loadout Bay's swap status to any read, or CARD_INFO's swap sign once all is read) is <see cref="CardChangedException"/>
    /// and gives no image, so a whole-card backup never mixes two cards. While CARD_INFO fails (a look at either slot failed),
    /// the sign can't be asked and only the swap status stops the read; <see cref="FormatAsync"/> still checks the top folder
    /// against the last read before it formats. A top folder that isn't as the last read found it is <see cref="CardChangedException"/>
    /// before any save is read. Two saves of one folder name, which Loadout Bay can't tell apart, give no
    /// image either: <see cref="CardSameNamesException"/>, before any save is read.
    /// </summary>
    public async Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct)
    {
        var rows = _lastRead().Saves;
        using var bay = await _connect(ct).ConfigureAwait(false);
        ThrowIfTooOld(bay);
        IReadOnlyList<BayPathEntry> top;
        try
        {
            top = await bay.ListPathAsync(Root, allNames: true, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusStale)
        {
            throw new CardChangedException(CardTexts.SwappedWhileRead(_slot), ex);
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            throw Mapped(ex);
        }

        // The card in the slot is the one the job's question was made from, before anything of it is read or kept: a card swapped
        // since gives no backup of itself, and no busy line counts its saves.
        if (!AsListed(top, _lastRead()))
        {
            throw new CardChangedException(TopChanged);
        }

        var tops = top.Where(entry => entry.IsFolder).ToList();

        // Two saves of one name: Loadout Bay gives a save by its name, so the backup would hold the first twice.
        if (tops.GroupBy(entry => entry.Name, StringComparer.Ordinal).Any(named => named.Count() > 1))
        {
            throw new CardSameNamesException();
        }

        var folders = new List<SaveContent>();
        var unread = new List<(string Title, string Why)>();
        var cameShort = new List<(int At, string Folder)>();
        for (var i = 0; i < tops.Count; i++)
        {
            var folder = tops[i];
            var title = SaveNames.Title(rows.FirstOrDefault(row => row.Folder == folder.Name)?.Sys, folder.Name, _ => null);
            progress?.Report(new CardStep(i, tops.Count, title));
            ct.ThrowIfCancellationRequested();
            var path = Root + folder.Wire;
            if (!BayWire.IsPath(path))
            {
                unread.Add((title, CardTexts.NameUnread));
                continue;
            }

            try
            {
                if (await FolderAsync(bay, path, folder, ct).ConfigureAwait(false) is { } save)
                {
                    folders.Add(save);
                }
                else
                {
                    unread.Add((title, CardTexts.FileNameUnread));
                }
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusStale)
            {
                throw new CardChangedException(CardTexts.SwappedWhileRead(_slot), ex);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                if (ex is ShortException)
                {
                    cameShort.Add((unread.Count, folder.Name));
                }

                unread.Add((title, Mapped(ex).Message));
            }
        }

        var rootFiles = new List<SaveFile>();
        foreach (var file in top.Where(entry => !entry.IsFolder))
        {
            var path = Root + file.Wire;
            try
            {
                if (BayWire.IsPath(path))
                {
                    rootFiles.Add(await FileAsync(bay, path, file, ct).ConfigureAwait(false));
                }
                else
                {
                    unread.Add((BayWire.NameText(file.Name), CardTexts.NameUnread));
                }
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusStale)
            {
                throw new CardChangedException(CardTexts.SwappedWhileRead(_slot), ex);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                unread.Add((BayWire.NameText(file.Name), Mapped(ex).Message));
            }
        }

        await ThrowIfSwappedAsync(bay).ConfigureAwait(false);
        return new WholeRead(McChange.BuildPs2(new CardContents(folders, rootFiles), Clock.GetUtcNow()), tops.Count, unread) { Short = cameShort };
    }

    /// <summary>
    /// Makes the changes in order, a <see cref="DeleteSave"/> followed by a <see cref="WriteSave"/> of the same folder being
    /// one replace, each save with its own job record, as the class says. <paramref name="progress"/> gets each save as it
    /// starts. Throws, nothing changed: <see cref="ArgumentException"/>, nothing sent, for a replace without the replaced
    /// save's backup, or a delete of a save the read found it can't delete; <see cref="CardChangedException"/> when the card's
    /// top folder isn't as last read, a save to delete isn't there or one to write is, and for a swap or no card Loadout Bay
    /// answers at its look before any change began; <see cref="McChangeException"/> for a save with a folder inside, or a
    /// name a memory card doesn't take, to write; a Loadout Bay too old (<see cref="LoadoutBayException.NeedsNewerBay"/>);
    /// <see cref="CardReadLostException"/> for the connection lost, or a reply that never came, before the first change (J3).
    /// Throws after the saves before are done: <see cref="CardTakenOutException"/> (the record kept) for a swap or no card
    /// once a change began (an earlier save's, a folder's delete under way, an -EIO the driver tried as the card went);
    /// <see cref="CardNoRoomException"/> for a full card; Loadout Bay's failure, the half-written save deleted again (a status
    /// Loadout Bay doesn't name told as <see cref="CardTexts.CardError"/>); an <see cref="IOException"/> for a save that
    /// doesn't read back as written; the lost connection's <see cref="LoadoutBayException"/>, the record kept; and
    /// <see cref="OperationCanceledException"/> once the save being written is deleted again.
    /// </summary>
    public async Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ops);
        var read = _lastRead();
        var units = Units(ops, read);
        using var bay = await BeforeChangeAsync(() => _connect(ct)).ConfigureAwait(false);
        ThrowIfTooOld(bay);
        var top = await BeforeChangeAsync(() => TopAsync(bay, read, ct)).ConfigureAwait(false);
        Check(units, top);
        var job = new Job(top.Where(entry => entry.IsFolder).Select(entry => entry.Name))
        {
            Seen = [.. top.Where(entry => entry is { IsFolder: true, Modified: not null }).Select(entry => (entry.Name, entry.Modified!.Value))],
        };
        for (var i = 0; i < units.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new CardStep(i, units.Count, units[i].Title));
            await RunAsync(bay, units[i], job, ct).ConfigureAwait(false);
            job.Done.Add(units[i].Title);
            job.Touched.Add(units[i].Folder);
        }
    }

    /// <summary>
    /// Formats the card with Loadout Bay's CARD_FORMAT and a yes from the user, once its top folder is as last read (a card that
    /// wasn't formatted: CARD_INFO still says so), its record naming <paramref name="backupFile"/>, the whole-card backup
    /// made before; then lists it empty and closes the record. No Cancel once it starts. Throws, nothing sent,
    /// <see cref="ArgumentException"/> for a card with saves and no <paramref name="backupFile"/>; then, nothing sent,
    /// <see cref="CardReadLostException"/> for the connection lost, or a reply that never came, before its record opens (J3);
    /// <see cref="CardChangedException"/> for a card changed since its read; <see cref="BayGuardException"/> when Loadout
    /// Bay's own rule refuses it, nothing changed; <see cref="CardTakenOutException"/>, the record kept, for a card gone or
    /// swapped once CARD_FORMAT was sent (mcFormat's own failures come so too); for a card left not formatted, Loadout Bay's
    /// failure as <see cref="CardTexts.FormatDidntFinish"/>, the record kept; Loadout Bay's failure, the record kept unless
    /// the card is as it was; the lost connection's, the record kept.
    /// </summary>
    public async Task FormatAsync(string? backupFile, CancellationToken ct)
    {
        var read = _lastRead();
        if (backupFile is null && read is { State: CardState.Ready, Saves.Count: > 0 })
        {
            throw new ArgumentException("A memory card with saves is formatted only once its whole-card backup is made.", nameof(backupFile));
        }

        using var bay = await BeforeChangeAsync(() => _connect(ct)).ConfigureAwait(false);
        ThrowIfTooOld(bay);
        IReadOnlyList<BayPathEntry> top = read.State == CardState.NotFormatted ? [] : await BeforeChangeAsync(() => TopAsync(bay, read, ct)).ConfigureAwait(false);
        IReadOnlyList<string> folders = read.State == CardState.NotFormatted
            ? await BeforeChangeAsync(() => UnformattedAsync(bay)).ConfigureAwait(false)
            : [.. top.Where(entry => entry.IsFolder).Select(entry => entry.Name)];
        ct.ThrowIfCancellationRequested();

        // The top folders with their times prove the card to the put-right before its Warn.
        var record = _jobs.Open(
            new CardJobRecord(0, CardJobKind.FormatRealCard, Source, string.Empty, string.Empty, string.Empty, false, null, null, backupFile, [], folders, Clock.GetUtcNow())
            {
                CardTimes = [.. top.Where(entry => entry is { IsFolder: true, Modified: not null }).Select(entry => (entry.Name, entry.Modified!.Value))],
            },
            null,
            null);
        LoadoutBayException? failed = null;
        try
        {
            await bay.FormatCardAsync(_slot, confirmed: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (BayGuardException)
        {
            // Loadout Bay's own rule refuses the card before it formats anything.
            _jobs.Close(record);
            throw;
        }
        catch (LoadoutBayException ex) when (Away(ex))
        {
            // The card went, or another was put in, as it was to be formatted; but mcFormat's own failures come as no card too,
            // and CARD_INFO then shows it in its slot still: that format failed, and is read back as any. The format may have
            // begun either way, so the record stays for the next Connect.
            var there = ex.Status == BayWire.StatusStale ? null : await SlotAsync(bay).ConfigureAwait(false);
            if (there is { Kind: BayCardKind.Ps2 or BayCardKind.Ps2Unformatted, Swapped: false })
            {
                failed = new LoadoutBayException(CardTexts.CardError(_slot), ex.Status, ex);
            }
            else
            {
                if (ex.Status == BayWire.StatusStale || there is not null)
                {
                    _jobs.NoteEnded(record, CardJobEnd.TakenOut);
                }

                throw new CardTakenOutException([], Source.SentenceName, ex);
            }
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            failed = ex;
        }

        // Read back: the card lists empty, even after a failure (the change may be made all the same).
        IReadOnlyList<BayPathEntry>? after = null;
        LoadoutBayException? unlisted = null;
        try
        {
            after = await bay.ListPathAsync(Root, allNames: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            unlisted = ex;
        }

        if (after is { Count: 0 })
        {
            _jobs.Close(record);
            return;
        }

        // Not empty, or not listed: CARD_INFO tells a card gone or swapped from one still there, formatted or not.
        var slot = await SlotAsync(bay).ConfigureAwait(false);
        var cause = failed ?? unlisted;
        if (slot is null ? unlisted is not null && Away(unlisted) : slot is not { Kind: BayCardKind.Ps2 or BayCardKind.Ps2Unformatted, Swapped: false })
        {
            _jobs.NoteEnded(record, CardJobEnd.TakenOut);
            throw new CardTakenOutException([], Source.SentenceName, cause);
        }

        _jobs.NoteEnded(record, CardJobEnd.Failed);
        if (slot is { Kind: BayCardKind.Ps2Unformatted })
        {
            // Still in its slot, with no file system now: the format didn't finish. The record stays.
            throw cause is null ? new IOException(CardTexts.FormatDidntFinish(_slot)) : (Exception)new LoadoutBayException(CardTexts.FormatDidntFinish(_slot), cause.Status, cause);
        }

        if (failed is null)
        {
            throw unlisted is null ? new IOException(CardTexts.NotFormattedWhole(_slot)) : (Exception)Mapped(unlisted);
        }

        if (after is not null && Ordered(after.Where(entry => entry.IsFolder).Select(entry => entry.Name)).SequenceEqual(Ordered(folders)))
        {
            // Nothing changed: the card is as it was.
            _jobs.Close(record);
        }

        throw Mapped(failed);
    }

    // The changes as the saves they are: a delete followed by a write of the same folder is one replace. Each save is checked
    // first: a name Loadout Bay can't take (in the wire form, or one a card can't make) or a folder inside refuses the change.
    private static List<Unit> Units(IReadOnlyList<CardOp> ops, CardRead read)
    {
        var units = new List<Unit>();
        for (var i = 0; i < ops.Count; i++)
        {
            switch (ops[i])
            {
                case DeleteSave delete when i + 1 < ops.Count && ops[i + 1] is WriteSave write && write.Save.Folder == delete.Folder:
                    // The card has neither between the delete and the write's end; this PC must have both.
                    units.Add(delete.BackupFile is not null
                        ? new Unit(TitleOf(write, delete, read), delete, write, RowOf(read, delete.Folder))
                        : throw new ArgumentException("A save is replaced only once its backup on this PC is made.", nameof(ops)));
                    i++;
                    break;
                case DeleteSave delete:
                    units.Add(new Unit(TitleOf(null, delete, read), delete, null, RowOf(read, delete.Folder)));
                    break;
                case WriteSave write:
                    units.Add(new Unit(TitleOf(write, null, read), null, write, null));
                    break;
                default:
                    throw new ArgumentException("A change Loadout doesn't make to a card.", nameof(ops));
            }
        }

        foreach (var unit in units)
        {
            if (unit is { Delete: not null, Row.CanDelete: false })
            {
                throw new ArgumentException("Loadout doesn't delete a save its read found it can't delete.", nameof(ops));
            }

            if (PathOf("mc0:/", unit.Folder) is not { } folder
                || (unit.Write is { } write && (!CardRules.CardCanName(write.Save.Folder)
                    || write.Save.Files.Any(file => !CardRules.CardCanName(file.Name) || PathOf(folder + "/", file.Name) is null))))
            {
                throw new McChangeException(NameNotTaken);
            }

            if (unit.Write is { Save.Folders.Count: > 0 })
            {
                throw new McChangeException(FolderInside);
            }
        }

        return units;
    }

    // The changes against the top folder as listed now: a save to delete is a folder there, one to write isn't there.
    private static void Check(IReadOnlyList<Unit> units, IReadOnlyList<BayPathEntry> top)
    {
        var names = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var entry in top)
        {
            names.TryAdd(entry.Name, entry.IsFolder);
        }

        foreach (var unit in units)
        {
            if (unit.Delete is { } delete && (!names.Remove(delete.Folder, out var isFolder) || !isFolder))
            {
                throw new CardChangedException(NotThere);
            }

            if (unit.Write is { } write && !names.TryAdd(write.Save.Folder, true))
            {
                throw new CardChangedException(ThereAlready);
            }
        }
    }

    private static SaveRow? RowOf(CardRead read, string folder) => read.Saves.FirstOrDefault(row => row.Folder == folder);

    // A save's title for its record and the news: the change's own, else its icon.sys title, else its folder's name.
    private static string TitleOf(WriteSave? write, DeleteSave? delete, CardRead read)
    {
        if (write is { Title.Length: > 0 })
        {
            return write.Title;
        }

        if (delete is { Title.Length: > 0 })
        {
            return delete.Title;
        }

        if (write is not null)
        {
            var iconSys = write.Save.Files.FirstOrDefault(file => file.Name == IconSysName);
            return SaveNames.Title(iconSys is null ? null : IconSys.Parse(iconSys.Data), write.Save.Folder, _ => null);
        }

        return SaveNames.Title(RowOf(read, delete!.Folder)?.Sys, delete.Folder, _ => null);
    }

    // A save's files in the order they are written: icon.sys last, so the PS2's browser shows a half-written save as
    // Corrupted Data, never as a good save.
    private static IEnumerable<SaveFile> WriteOrder(SaveContent save) =>
        save.Files.Where(file => file.Name != IconSysName).Concat(save.Files.Where(file => file.Name == IconSysName));

    // A path to a name (its bytes, one character each) in a folder ending in '/', or null for one no path may carry.
    private static string? PathOf(string folder, string name)
    {
        if (name.Length == 0 || name.Any(character => character > (char)0xFF))
        {
            return null;
        }

        var path = folder + BayWire.EscapeName(name);
        return BayWire.IsPath(path) ? path : null;
    }

    private static IEnumerable<string> Ordered(IEnumerable<string> names) => names.Order(StringComparer.Ordinal);

    private static IEnumerable<(string Name, DateTime? Modified)> Ordered(IEnumerable<(string Name, DateTime? Modified)> folders) =>
        folders.OrderBy(folder => folder.Name, StringComparer.Ordinal).ThenBy(folder => folder.Modified);

    private static IEnumerable<(string Name, long Size)> Ordered(IEnumerable<(string Name, long Size)> files) =>
        files.OrderBy(file => file.Name, StringComparer.Ordinal).ThenBy(file => file.Size);

    // The card is another, or not there: Loadout Bay's swap status, or no formatted card in the slot.
    private static bool Away(LoadoutBayException ex) => ex.Status is BayWire.StatusStale or BayWire.StatusNoDevice;

    // A change Loadout Bay refused or failed with a status, the connection still in step and the card still the one read.
    private static bool Failed(LoadoutBayException ex) => ex.Status != 0 && !Away(ex);

    private static bool Program(string name) =>
        CardRules.ProgramKinds.Any(kind => name.EndsWith(kind[1..], StringComparison.OrdinalIgnoreCase));

    private static void ThrowIfTooOld(LoadoutBayClient bay)
    {
        if (Ps2CardReader.TooOld(bay.Hello))
        {
            throw new LoadoutBayException(TooOld) { NeedsNewerBay = true };
        }
    }

    // A time as a memory card keeps it (whole seconds since 2000, as PATH_SETINFO sends it), or null for one it can't hold,
    // which PATH_SETINFO leaves as it is.
    private static DateTime? CardTime(DateTime time)
    {
        var seconds = Math.Floor((time.ToUniversalTime() - BayWire.PathEpoch).TotalSeconds);
        return seconds >= 1 && seconds <= uint.MaxValue ? BayWire.PathEpoch.AddSeconds(seconds) : null;
    }

    // J3: a look before any change (the connection, the top folder, CARD_INFO) whose connection was lost or whose reply never
    // came: nothing was sent and no record opened, which the job tells so (CardReadLostException); a Loadout Bay too old isn't
    // one, nor another PS2 at the address, which answered.
    private static async Task<T> BeforeChangeAsync<T>(Func<Task<T>> look)
    {
        try
        {
            return await look().ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (Ps2CardReader.Lost(ex) && !ex.NeedsNewerBay && ex is not OtherPs2Exception)
        {
            throw new CardReadLostException(ex);
        }
    }

    // The top folder listed anew, which must be as the last read found it: nothing is written otherwise.
    private async Task<IReadOnlyList<BayPathEntry>> TopAsync(LoadoutBayClient bay, CardRead read, CancellationToken ct)
    {
        IReadOnlyList<BayPathEntry> top;
        try
        {
            top = await bay.ListPathAsync(Root, allNames: true, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (Away(ex))
        {
            throw new CardChangedException(await AwayTextAsync(bay, ex).ConfigureAwait(false), ex);
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            throw Mapped(ex);
        }

        return AsListed(top, read) ? top : throw new CardChangedException(TopChanged);
    }

    // True when a top folder listed anew is as the read found it: its folders, each with its time.
    private static bool AsListed(IReadOnlyList<BayPathEntry> top, CardRead read) =>
        read.State == CardState.Ready
        && Ordered(top.Where(entry => entry.IsFolder).Select(entry => (entry.Name, entry.Modified))).SequenceEqual(Ordered(read.Saves.Select(row => (row.Folder, row.Modified))));

    // A card read as not formatted, which CARD_INFO must still say: its top folder (none).
    private async Task<IReadOnlyList<string>> UnformattedAsync(LoadoutBayClient bay)
    {
        IReadOnlyList<BayCardSlot> slots;
        try
        {
            slots = await bay.GetCardInfoAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            throw new CardChangedException(CardTexts.CouldntLook(_slot), ex);
        }

        return slots[_slot] is { Kind: BayCardKind.Ps2Unformatted, Swapped: false } ? [] : throw new CardChangedException(NotUnformatted);
    }

    // One save's change, its record open from before its first change; see the class.
    private async Task RunAsync(LoadoutBayClient bay, Unit unit, Job job, CancellationToken ct)
    {
        var record = _jobs.Open(RecordOf(unit, job, cutsKnown: !BayVersions.IsOlder(bay.Hello, CutsBayVersion)), null, null);
        try
        {
            if (unit.Delete is not null)
            {
                await DeleteAsync(bay, unit, job, record).ConfigureAwait(false);
            }

            if (unit.Write is { } write)
            {
                await WriteAsync(bay, unit, write.Save, job, record, ct).ConfigureAwait(false);
            }

            _jobs.Close(record);
        }
        catch (LoadoutBayException ex) when (Away(ex))
        {
            // Once a change has begun (an earlier one done, a folder's delete under way, an -EIO the driver tried as the card
            // went), the record stays for the next Connect; only a change Loadout Bay refused at its look changed nothing.
            if (job.Changed || ex is GoneException)
            {
                _jobs.NoteEnded(record, CardJobEnd.TakenOut);
                throw new CardTakenOutException([.. job.Done], unit.Title, ex);
            }

            _jobs.Close(record);
            throw new CardChangedException(await AwayTextAsync(bay, ex).ConfigureAwait(false), ex);
        }
        catch (Exception ex) when (!(ex is LoadoutBayException lost && Ps2CardReader.Lost(lost)))
        {
            // It failed, or was cancelled, with the card there and the connection up, its clean-up too where the record is
            // still open; a record closed is left as it is.
            _jobs.NoteEnded(record, CardJobEnd.Failed);
            throw;
        }
    }

    // A save's record: its folder and title, whether it replaces one and the replaced or deleted save's backup, the files
    // written in their order (or, for a delete, the ones the read listed), the top folder's folders with the save's own,
    // and a written save's ContentHash as its NewHash, each file's SHA-256 and those of what a cut may leave of it (none where the
    // Loadout Bay connected cuts them elsewhere, CutsBayVersion), for the put-right to tell the whole save and its own remnant. Both kinds keep the other top folders with their times as this job saw them, those it changed itself
    // left out: what proves the card to the put-right.
    private CardJobRecord RecordOf(Unit unit, Job job, bool cutsKnown)
    {
        IReadOnlyList<string> folders = job.Folders.Contains(unit.Folder) ? [.. job.Folders] : [.. job.Folders, unit.Folder];
        IReadOnlyList<(string Name, DateTime Modified)> cardTimes = [.. job.Seen.Where(seen => seen.Name != unit.Folder && !job.Touched.Contains(seen.Name))];
        return unit.Write is { } write
            ? new CardJobRecord(
                0,
                CardJobKind.WriteRealCard,
                Source,
                string.Empty,
                unit.Folder,
                unit.Title,
                unit.Delete is not null,
                null,
                write.Save.ContentHash,
                unit.Delete?.BackupFile,
                [.. WriteOrder(write.Save).Select(file => (file.Name, (long)file.Data.Length))],
                folders,
                Clock.GetUtcNow())
            {
                Restores = write.Restores,
                Times = [(string.Empty, write.Save.Created, write.Save.Modified), .. write.Save.Files.Select(file => (file.Name, file.Created, file.Modified))],
                CardTimes = cardTimes,
                FileHashes = [.. write.Save.Files.Select(file => (file.Name, Convert.ToHexStringLower(SHA256.HashData(file.Data))))],
                FileCuts = cutsKnown ? [.. write.Save.Files.SelectMany(CutsOf)] : null,
            }
            : new CardJobRecord(
                0,
                CardJobKind.DeleteRealCard,
                Source,
                string.Empty,
                unit.Folder,
                unit.Title,
                false,
                null,
                null,
                unit.Delete!.BackupFile,
                [.. (unit.Row?.Files ?? []).Select(file => (file.Name, file.Size))],
                folders,
                Clock.GetUtcNow())
            {
                CardTimes = cardTimes,
            };
    }

    // The sizes a cut may leave a file being written at (BayWire.CardFileCuts), each with the SHA-256 of so much of it.
    private static IEnumerable<(string Name, long Length, string Hash)> CutsOf(SaveFile file)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var hashed = 0;
        foreach (var cut in BayWire.CardFileCuts(file.Data.Length))
        {
            sha.AppendData(file.Data, hashed, cut - hashed);
            hashed = cut;
            yield return (file.Name, cut, Convert.ToHexStringLower(sha.GetCurrentHash()));
        }
    }

    // A save deleted (with a yes from the user; no backup is made here), then read back gone from the top folder. A delete that
    // failed, or a folder still there, is judged by what is left: nothing gone closes the record, part of it gone keeps it
    // for the next Connect's question.
    private async Task DeleteAsync(LoadoutBayClient bay, Unit unit, Job job, CardJobRecord record)
    {
        var folder = unit.Delete!.Folder;
        LoadoutBayException? failed = null;
        try
        {
            var path = Root + BayWire.EscapeName(folder);
            var items = unit.Row?.Tree?.Count ?? unit.Row?.Files.Count ?? 0;
            await bay.DeletePathAsync(path, confirmed: true, BayWaits.Delete(path, items, 0), CancellationToken.None).ConfigureAwait(false);
            job.Changed = true;
        }
        catch (LoadoutBayException ex) when (Away(ex))
        {
            // A folder's delete is a walk over its files: the card going, or another put in, may have cut it partway.
            job.Changed = true;
            throw;
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            if (await GoneAsync(bay, ex).ConfigureAwait(false))
            {
                throw new GoneException(ex);
            }

            // The delete was sent and may have walked part of the folder (MCMAN answered -51 to a change it made): it has
            // begun, so a card that goes as it is read back keeps the record. All of it left still closes it.
            job.Changed = true;
            failed = ex;
        }

        var left = await LeftAsync(bay, unit).ConfigureAwait(false);
        if (left == Left.Nothing)
        {
            job.Changed = true;
            job.Folders.Remove(folder);
            return;
        }

        if (left == Left.All)
        {
            _jobs.Close(record);
        }
        else
        {
            job.Changed = true;
        }

        if (failed is null)
        {
            throw new IOException(CardTexts.StillThere(unit.Title, _slot, kept: left != Left.All));
        }

        throw Mapped(failed);
    }

    // What of a deleted save is left: nothing, all of it (its files as the read listed them), or a part.
    private async Task<Left> LeftAsync(LoadoutBayClient bay, Unit unit)
    {
        var folder = unit.Delete!.Folder;
        IReadOnlyList<BayPathEntry> top;
        try
        {
            top = await bay.ListPathAsync(Root, allNames: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            throw Mapped(ex);
        }

        if (!top.Any(entry => entry.IsFolder && entry.Name == folder))
        {
            return Left.Nothing;
        }

        IReadOnlyList<BayPathEntry> inside;
        try
        {
            inside = await bay.ListPathAsync(Root + BayWire.EscapeName(folder), allNames: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            return Left.Part;
        }

        var files = Ordered(inside.Where(entry => !entry.IsFolder).Select(entry => (entry.Name, (long)entry.Size)));
        return unit.Row is { } row
            && row.HoldsFolder == inside.Any(entry => entry.IsFolder)
            && files.SequenceEqual(Ordered(row.Files.Select(file => (file.Name, file.Size))))
                ? Left.All
                : Left.Part;
    }

    // A save written as the class says, then read back; the job's top folder gains it.
    private async Task WriteAsync(LoadoutBayClient bay, Unit unit, SaveContent save, Job job, CardJobRecord record, CancellationToken ct)
    {
        var folder = Root + BayWire.EscapeName(save.Folder);
        var made = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            await StepAsync(
                bay, unit, record, made, () => bay.MakeFolderAsync(folder, confirmed: true, CancellationToken.None), () => FolderThereAsync(bay, save.Folder)).ConfigureAwait(false);
            made = true;
            job.Changed = true;
            job.Folders.Add(save.Folder);
            foreach (var file in WriteOrder(save))
            {
                ct.ThrowIfCancellationRequested();
                var path = folder + "/" + BayWire.EscapeName(file.Name);
                await StepAsync(bay, unit, record, made, () => WriteFileAsync(bay, path, file, ct), () => FileThereAsync(bay, folder, file)).ConfigureAwait(false);
            }

            foreach (var file in WriteOrder(save))
            {
                ct.ThrowIfCancellationRequested();
                await SetInfoAsync(bay, unit, record, folder + "/" + BayWire.EscapeName(file.Name), folder, file.Name, file.Created, file.Modified, file.Mode).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            await SetInfoAsync(bay, unit, record, folder, Root, save.Folder, save.Created, save.Modified, save.Mode).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancel removes the save being written, in the same job; the saves before it stay.
            if (!made || await RemoveAsync(bay, save.Folder, save.Files.Count).ConfigureAwait(false))
            {
                job.Folders.Remove(save.Folder);
                _jobs.Close(record);
            }

            throw;
        }

        if (!await JudgedAsync(() => WrittenAsync(bay, folder, save)).ConfigureAwait(false))
        {
            var removed = await RemoveAsync(bay, save.Folder, save.Files.Count).ConfigureAwait(false);
            if (removed)
            {
                job.Folders.Remove(save.Folder);
                _jobs.Close(record);
            }

            throw new IOException(CardTexts.NotAsWritten(unit.Title, _slot, removed));
        }

        await ListedAsync(bay, folder, unit).ConfigureAwait(false);
    }

    // A save known to be incomplete is told as this card lists it, once it read back whole, so the copy is known for one here too. A
    // listing that fails then loses that alone.
    private static async Task ListedAsync(LoadoutBayClient bay, string folder, Unit unit)
    {
        if (unit.Write?.Listed is { } listed)
        {
            try
            {
                listed(Ps2CardReader.ListedKeyOf(unit.Write.Save.Folder, await bay.ListPathAsync(folder, allNames: true, CancellationToken.None).ConfigureAwait(false)));
            }
            catch (LoadoutBayException ex) when (Failed(ex))
            {
                // Written whole all the same.
            }
        }
    }

    // A file straight to its name. While a launcher's settings couldn't be read, Loadout Bay refuses a program or driver so
    // (-EINVAL), which is that save's failure, told as the copy's "left out" item tells it (C12-3).
    private static async Task WriteFileAsync(LoadoutBayClient bay, string path, SaveFile file, CancellationToken ct)
    {
        try
        {
            await bay.WriteNewCardFileAsync(path, file.Data, confirmed: true, null, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusInvalid && Program(file.Name))
        {
            throw new LoadoutBayException(CardTexts.NoProgramOnCard, ex.Status, ex);
        }
    }

    // An entry's times and mode, the mode's permission bits only (none leaves it). A mode Loadout Bay refuses (-EACCES: a
    // place more than the card's question, or a folder holding one) is left as the card made it: the times go again alone.
    private async Task SetInfoAsync(
        LoadoutBayClient bay, Unit unit, CardJobRecord record, string path, string parent, string name, DateTime created, DateTime modified, ushort mode)
    {
        var bits = (ushort)(mode & BayWire.CardPermissionBits);
        var refused = false;
        await StepAsync(
            bay,
            unit,
            record,
            made: true,
            async () =>
            {
                try
                {
                    await bay.SetPathInfoAsync(path, created, modified, bits, confirmed: true, CancellationToken.None).ConfigureAwait(false);
                }
                catch (BayGuardException ex) when (ex.Status == BayWire.StatusAccessDenied && bits != 0)
                {
                    refused = true;
                }
            },
            () => InfoThereAsync(bay, parent, name, modified, bits)).ConfigureAwait(false);
        if (refused)
        {
            await StepAsync(
                bay,
                unit,
                record,
                made: true,
                () => bay.SetPathInfoAsync(path, created, modified, 0, confirmed: true, CancellationToken.None),
                () => InfoThereAsync(bay, parent, name, modified, 0)).ConfigureAwait(false);
        }
    }

    // One change of a save's write. When Loadout Bay answers it with a status, the card still in its slot (an -EIO is asked
    // of CARD_INFO first), it is read back: a change that is there after all is done (C12-8); otherwise the save's folder,
    // once made, is deleted again and read back gone, the record closed then (else kept for the next Connect), and the
    // failure told.
    private async Task StepAsync(LoadoutBayClient bay, Unit unit, CardJobRecord record, bool made, Func<Task> change, Func<Task<bool>> there)
    {
        LoadoutBayException failed;
        try
        {
            await change().ConfigureAwait(false);
            return;
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            if (await GoneAsync(bay, ex).ConfigureAwait(false))
            {
                throw new GoneException(ex);
            }

            failed = ex;
        }

        // The change was sent: a card that goes, or is swapped, as it is read back or cleaned up may have taken it, so it has
        // begun, and its record stays (GoneException).
        try
        {
            if (await JudgedAsync(there).ConfigureAwait(false))
            {
                return;
            }

            if (!made || await RemoveAsync(bay, unit.Folder, unit.Write?.Save.Files.Count ?? 0).ConfigureAwait(false))
            {
                _jobs.Close(record);
            }
        }
        catch (LoadoutBayException ex) when (Away(ex))
        {
            throw new GoneException(ex);
        }

        if (failed.Status == BayWire.StatusNoSpace && unit.Write is { } write)
        {
            throw await NoRoomAsync(bay, unit, write.Save).ConfigureAwait(false);
        }

        throw Mapped(failed);
    }

    // A read-back's answer, false when Loadout Bay fails it with a status.
    private static async Task<bool> JudgedAsync(Func<Task<bool>> there)
    {
        try
        {
            return await there().ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            return false;
        }
    }

    private async Task<bool> FolderThereAsync(LoadoutBayClient bay, string name) =>
        (await bay.ListPathAsync(Root, allNames: true, CancellationToken.None).ConfigureAwait(false)).Any(entry => entry.IsFolder && entry.Name == name);

    // A file whole in its folder: listed at its size, and its bytes those written.
    private static async Task<bool> FileThereAsync(LoadoutBayClient bay, string folder, SaveFile file)
    {
        var entry = (await bay.ListPathAsync(folder, allNames: true, CancellationToken.None).ConfigureAwait(false))
            .FirstOrDefault(entry => !entry.IsFolder && entry.Name == file.Name);
        return entry is not null
            && entry.Size == (uint)file.Data.Length
            && SHA256.HashData(await Ps2CardReader.ReadFileAsync(bay, folder + "/" + entry.Wire, entry.Size, CancellationToken.None).ConfigureAwait(false)).AsSpan().SequenceEqual(SHA256.HashData(file.Data));
    }

    // An entry's modified time as set (one a card can't hold is left), and its mode's permission bits when asked and listed.
    private static async Task<bool> InfoThereAsync(LoadoutBayClient bay, string parent, string name, DateTime modified, ushort bits)
    {
        var entry = (await bay.ListPathAsync(parent, allNames: true, CancellationToken.None).ConfigureAwait(false)).FirstOrDefault(entry => entry.Name == name);
        return entry is not null
            && (CardTime(modified) is not { } time || entry.Modified == time)
            && (bits == 0 || entry.Mode == 0 || (entry.Mode & BayWire.CardPermissionBits) == bits);
    }

    // The save's folder read back: its files exactly those written, each read and compared by SHA-256.
    private static async Task<bool> WrittenAsync(LoadoutBayClient bay, string folder, SaveContent save)
    {
        var inside = await bay.ListPathAsync(folder, allNames: true, CancellationToken.None).ConfigureAwait(false);
        if (inside.Count != save.Files.Count || inside.Any(entry => entry.IsFolder))
        {
            return false;
        }

        foreach (var entry in inside)
        {
            if (save.Files.FirstOrDefault(file => file.Name == entry.Name) is not { } file
                || entry.Size != (uint)file.Data.Length
                || !BayWire.IsPath(folder + "/" + entry.Wire))
            {
                return false;
            }

            var data = await Ps2CardReader.ReadFileAsync(bay, folder + "/" + entry.Wire, entry.Size, CancellationToken.None).ConfigureAwait(false);
            if (!SHA256.HashData(data).AsSpan().SequenceEqual(SHA256.HashData(file.Data)))
            {
                return false;
            }
        }

        return true;
    }

    // A half-written save's folder deleted, as part of the job the user said yes to, and read back gone; false when it is
    // still there or can't be listed, so its record stays for the next Connect. files, those of the whole save, say how long it may take.
    private async Task<bool> RemoveAsync(LoadoutBayClient bay, string name, int files)
    {
        try
        {
            var path = Root + BayWire.EscapeName(name);
            await bay.DeletePathAsync(path, confirmed: true, BayWaits.Delete(path, files, 0), CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (Failed(ex))
        {
            // The listing tells whether it went.
        }

        return await JudgedAsync(async () => !await FolderThereAsync(bay, name).ConfigureAwait(false)).ConfigureAwait(false);
    }

    // True when an -EIO came as the card went: CARD_INFO shows no PS2 card in the slot, or another one put in. When CARD_INFO
    // can't tell, the read-back does.
    private async Task<bool> GoneAsync(LoadoutBayClient bay, LoadoutBayException ex) =>
        ex.Status == BayWire.StatusIo && await SlotAsync(bay).ConfigureAwait(false) is { } slot && slot is not { Kind: BayCardKind.Ps2, Swapped: false };

    // The slot as CARD_INFO sees it now, or null when CARD_INFO fails with a status or answers in another form.
    private async Task<BayCardSlot?> SlotAsync(LoadoutBayClient bay)
    {
        try
        {
            return (await bay.GetCardInfoAsync(CancellationToken.None).ConfigureAwait(false))[_slot];
        }
        catch (LoadoutBayException look) when (look.Status != 0 || look.InnerException is InvalidDataException)
        {
            return null;
        }
    }

    // A read that a swap may have reached stops when CARD_INFO shows the slot's swap sign: Loadout Bay never refuses a read,
    // and its own look at a command may take the driver's "another card", so the sign is where a swap shows.
    private async Task ThrowIfSwappedAsync(LoadoutBayClient bay)
    {
        if (await SlotAsync(bay).ConfigureAwait(false) is { Swapped: true })
        {
            throw new CardChangedException(CardTexts.SwappedWhileRead(_slot));
        }
    }

    // A swap's text by CARD_INFO (C12-14): the swap Loadout Bay signed, or, when CARD_INFO fails too, a look at the slot that
    // failed as the setup was found. No card: Loadout Bay's own words.
    private async Task<string> AwayTextAsync(LoadoutBayClient bay, LoadoutBayException ex)
    {
        if (ex.Status != BayWire.StatusStale)
        {
            return ex.Message;
        }

        try
        {
            await bay.GetCardInfoAsync(CancellationToken.None).ConfigureAwait(false);
            return CardTexts.ChangedSinceRead(_slot);
        }
        catch (LoadoutBayException look)
        {
            return look.Status != 0 ? CardTexts.CouldntLook(_slot) : CardTexts.ChangedSinceRead(_slot);
        }
    }

    // A full card: the save, the KB it needs and the KB free now by CARD_INFO (the last read's when CARD_INFO can't tell), as
    // a card image's is told (one KB more than free when the free room would seem to hold it).
    private async Task<CardNoRoomException> NoRoomAsync(LoadoutBayClient bay, Unit unit, SaveContent save)
    {
        var needed = CardRoom.NeededKb([.. save.Files.Select(file => (file.Name, (long)file.Data.Length))], realCard: true);
        int? free;
        try
        {
            free = (await bay.GetCardInfoAsync(CancellationToken.None).ConfigureAwait(false))[_slot] is { Kind: BayCardKind.Ps2 } slot ? slot.FreeKb : null;
        }
        catch (LoadoutBayException)
        {
            free = null;
        }

        var kb = free ?? _lastRead().FreeKb ?? 0;
        return new CardNoRoomException(unit.Title, needed > kb ? needed : kb + 1, kb);
    }

    // Loadout Bay's failure as it is told: a status it doesn't name as the card's own error (C12-8).
    private LoadoutBayException Mapped(LoadoutBayException ex) =>
        ex.Status is >= -12 and <= -1 || NamedStatuses.Contains(ex.Status) ? ex : new LoadoutBayException(CardTexts.CardError(_slot), ex.Status, ex);

    // A folder of the card read whole, the folders in it too, with its mode and time from its parent's listing; null when a
    // name in it is one Loadout Bay can't take.
    private async Task<SaveContent?> FolderAsync(LoadoutBayClient bay, string path, BayPathEntry folder, CancellationToken ct)
    {
        var inside = await bay.ListPathAsync(path, allNames: true, ct).ConfigureAwait(false);
        if (inside.Any(entry => !BayWire.IsPath(path + "/" + entry.Wire)))
        {
            return null;
        }

        var files = new List<SaveFile>();
        var folders = new List<SaveContent>();
        foreach (var entry in inside)
        {
            if (!entry.IsFolder)
            {
                files.Add(await FileAsync(bay, path + "/" + entry.Wire, entry, ct).ConfigureAwait(false));
            }
            else if (await FolderAsync(bay, path + "/" + entry.Wire, entry, ct).ConfigureAwait(false) is { } inner)
            {
                folders.Add(inner);
            }
            else
            {
                return null;
            }
        }

        var time = folder.Modified ?? BayWire.PathEpoch;
        return new SaveContent(folder.Name, folder.Mode == 0 ? SaveFileReader.UsualFolderMode : folder.Mode, time, time, files) { Folders = folders };
    }

    // A file read whole, its mode as listed (a save's usual one when Loadout Bay gives none), its modified time as both times.
    // One that reads less far than it lists is a failure of the card's, as a status would be: it isn't in the whole card.
    private async Task<SaveFile> FileAsync(LoadoutBayClient bay, string path, BayPathEntry file, CancellationToken ct)
    {
        var time = file.Modified ?? BayWire.PathEpoch;
        var data = await Ps2CardReader.ReadFileAsync(bay, path, file.Size, ct).ConfigureAwait(false);
        if (data.Length < file.Size)
        {
            throw new ShortException(CardTexts.ReadShort(_slot));
        }

        return new SaveFile(file.Name, data, file.Mode == 0 ? SaveFileReader.UsualFileMode : file.Mode, time, time);
    }

    // A file that reads less far than it lists.
    private sealed class ShortException(string message) : LoadoutBayException(message, BayWire.StatusIo);

    // An -EIO that came as the card went (CARD_INFO finds no PS2 card in the slot, or another one put in): the driver tried
    // the change, so it has begun, told as a card taken out (-ENODEV).
    private sealed class GoneException(LoadoutBayException failure) : LoadoutBayException(failure.Message, BayWire.StatusNoDevice, failure);

    // One save of a change: a write, a delete, or both (a replace), with its title and the last read's row of a deleted one.
    private sealed record Unit(string Title, DeleteSave? Delete, WriteSave? Write, SaveRow? Row)
    {
        public string Folder => Write?.Save.Folder ?? Delete!.Folder;
    }

    // A write job under way: the saves done, the folders in the card's top folder now, and whether anything changed yet.
    private sealed class Job(IEnumerable<string> folders)
    {
        public List<string> Done { get; } = [];

        // The top folders with their times as the job found them, and the folders its saves done so far changed.
        public IReadOnlyList<(string Name, DateTime Modified)> Seen { get; init; } = [];

        public HashSet<string> Touched { get; } = new(StringComparer.Ordinal);

        public List<string> Folders { get; } = [.. folders];

        public bool Changed { get; set; }
    }

    // What of a deleted save is left on the card.
    private enum Left
    {
        Nothing,
        All,
        Part,
    }
}
