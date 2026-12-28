using Loadout.Core;
using Loadout.Files;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The card actions' plans: what Copy to… (CardActions.Copy.cs), Add from a file…, Delete…, Restore… and Format… ask,
/// each with what its answer chooses for the card job runner, the questions of Backups on this PC's deletes
/// and of the ways out of a change that didn't finish, and the toolbar's reason (M11 to M20). Saves are named by
/// <see cref="SaveNames.Title"/>, cards in sentences by their <see cref="CardSource.SentenceName"/>. A plan's room is the
/// sum of <see cref="CardRoom.NeededKb"/> of the saves it writes, less the KB of the saves they replace, with
/// <see cref="CardRoom.RootKb"/> once on a card image, against the card's free KB. A save on the target that can't be backed
/// up to this PC first (a <see cref="SaveRow.Problem"/>, a folder inside, a save a <c>.psu</c> can't hold) is never replaced:
/// the save that would replace it is left out, with why (C13-5, <see cref="Land"/>), and Restore… onto it is off. What the
/// toolbar keeps off gives a refused plan (its <c>Refusal</c>, a message saying why, and no choice), never an exception.
/// </summary>
public static partial class CardActions
{
    // Format…'s question names this many saves, then how many more.
    private const int FormatItemsShown = 8;

    // OPL's cards' whole-card backups are named "OPL <card name>" (CardSource.FileStem).
    private const string OplStem = "OPL ";

    /// <summary>
    /// The read of a card only an open record names (C15-3; K1 for a drive's card): its file isn't there, so it can't be read,
    /// and it is only read for that change (<see cref="CardTexts.DriveNotPutRight"/>), <see cref="CardRead.Missing"/>.
    /// </summary>
    public static CardRead MissingRead { get; } =
        new(CardState.CantRead, null, null, [], null, CardTexts.DriveNotPutRight, CardTexts.DriveNotPutRight) { Missing = true };

    // What writing a save does on a card (Land).
    private enum Landing
    {
        // No save of its folder there: written new.
        New,

        // The same save there already: not written.
        Same,

        // The save there can't be backed up to this PC first, so it is never replaced (C13-5): left out.
        CantBackUp,

        // The save there is backed up first, then replaced.
        Replaces,
    }

    /// <summary>
    /// A card as a source or target, from its read: its picker words and why it can't take saves now, in this order: a card in
    /// its slot PCSX2 holds while it runs (<see cref="CardRead.InUse"/>) or was saving to as Loadout read it
    /// (<see cref="CardRead.ForNow"/>), by M12's reason, "PCSX2 is using it", the list's words; a read that isn't ready (<see cref="CardTexts.NotReady"/>), a card of a PS2 that gives no console key, a memory card or OPL's
    /// card on its hard disk, whose cut write couldn't be put right (C13-12, <see cref="CardTexts.UnknownPs2"/>), and the
    /// read's own <see cref="CardRead.ReadOnlyReason"/> (a multi-install's naming the card, <see cref="CardTexts.MultiInstallOn"/>);
    /// "only read" with why (<see cref="CardTexts.OnlyReadFor"/>), or "PCSX2 is running", then stands for its free room in the picker. <paramref name="where"/> is the drive
    /// an OPL card on a drive is on ("USBSTICK (X:)", also <see cref="CardTarget.Drive"/>) and a PCSX2 card's
    /// <see cref="Pcsx2Card.SlotText"/>; <paramref name="games"/> the installed games whose settings name an OPL card. The
    /// target's card goes by this read whatever the tab reads of it since (<see cref="ICard.AsRead"/>).
    /// </summary>
    public static CardTarget Target(ICard card, CardRead read, IReadOnlyList<DiscId> games, string? where = null)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(games);
        var sentence = card.Source.SentenceName;
        (string Why, string Sentence)? off =
            read.InUse || read.ForNow ? (CardTexts.Pcsx2UsingIt, CardTexts.Pcsx2Running)
            : read.State != CardState.Ready || read.Facts is null ? (CardTexts.NotReadyWhy(read.State), CardTexts.NotReady(sentence, read.State, read.Problem))
            : UnknownPs2(card) ? (CardTexts.OnlyReadFor(null), CardTexts.UnknownPs2(sentence))
            : OnlyReadReason(read) is { } reason ? (
                reason == CardTexts.Pcsx2Running ? CardTexts.Pcsx2RunningWhy : CardTexts.OnlyReadFor(reason),
                reason == CardTexts.MultiInstall ? CardTexts.MultiInstallOn(sentence) : reason)
            : null;
        var option = off is { } why ? CardTexts.TargetOptionOff(card.Source.Name, why.Why) : CardTexts.TargetOption(card.Source.Name, Place(card.Kind, where), read.FreeKb);
        return new CardTarget(card.AsRead(read), read, option, off?.Sentence, games) { Drive = card.Kind == CardKind.OplOnDrive ? where : null };
    }

    /// <summary>
    /// A card the background read hasn't read yet (OPL's card on the PS2's hard disk, listed by name and size), as Copy to…'s
    /// picker lists it: "Kingdom Hearts II · reading", with why it can't take saves now (<see cref="CardTexts.StillReading"/>),
    /// so it is listed and never picked.
    /// </summary>
    public static CardTarget Unread(ICard card, string? where)
    {
        ArgumentNullException.ThrowIfNull(card);
        var read = new CardRead(CardState.CantRead, null, null, [], null, null, CardTexts.Reading);
        return new CardTarget(card, read, CardTexts.TargetOptionOff(card.Source.Name, CardTexts.ReadingWhy), CardTexts.StillReading(card.Source.SentenceName), [])
        {
            Drive = card.Kind == CardKind.OplOnDrive ? where : null,
        };
    }

    /// <summary>
    /// A save of Backups on this PC as Copy to… takes it: a row of its newest backup (<see cref="BackedUpSave.Newest"/>), with
    /// its folder, size, when it was saved and what it holds (its ContentHash, by which the job finds that backup again),
    /// titled as Backups on this PC titles it, never by its folder.
    /// </summary>
    public static SaveRow BackupRow(BackedUpSave save)
    {
        ArgumentNullException.ThrowIfNull(save);
        var newest = save.Newest;
        var title = new IconSys(save.Title, string.Empty, [], 0, [], [], default, string.Empty, string.Empty, string.Empty);

        // A save whose backups are all of it known to be incomplete is never copied.
        return new SaveRow(save.Folder, title, newest.Kb, newest.Saved, [], newest.Incomplete ? CardTexts.MayBeIncomplete : null) { ContentHash = newest.ContentHash };
    }

    /// <summary>
    /// Add from a file…'s plan, from files already read (the App reads them off the UI thread, checking each file's size
    /// first). A card that can't take saves refuses it (<see cref="AddPlan.Refusal"/>, its <see cref="CardTarget.CantTake"/>).
    /// Behind a Busy line it reads, by <see cref="ICard.ReadSavesAsync"/>, only the card's saves whose
    /// <see cref="SaveRow.ContentHash"/> is null of a folder a file holds. Items, in the files' order: "SILENT HILL 2 · 1,203
    /// KB · from Silent Hill 2.max", with " · replaces the one there, saved …" or " · already there, the same" (not added);
    /// "left out" by the file's name for one that isn't a save Loadout reads, one whose save holds no files (C13-8) or a
    /// folder, a second file of one folder, the rules' <see cref="CardRules.LeftOut"/>, and one whose save on the card can't be
    /// backed up first (C13-5). An Error when none of the files reads, and a message when nothing is left to add; the room is
    /// checked before any question, a Warn message when they don't fit; else the question, Kind Warn with "_Add and replace"
    /// for a replace. <paramref name="isIncomplete"/> is whether a save is known to be incomplete, as
    /// <see cref="CopyFrom.IsIncomplete"/>: the part a cut copy left on the card is replaced as any save there
    /// (<see cref="SaveRead.OrKnownPart"/>). Throws <see cref="OperationCanceledException"/> when cancelled while reading, and
    /// the card's failure to read as <see cref="CardReadFailedException"/>.
    /// </summary>
    public static async Task<AddPlan> PlanAddAsync(
        CardTarget to,
        IReadOnlyList<(string FileName, SaveFileRead Read)> files,
        Func<DiscId, string?> titleOf,
        IProgress<CardNews>? progress,
        CancellationToken ct,
        Func<string, bool>? isIncomplete = null)
    {
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(titleOf);
        var card = to.Card.Source.SentenceName;
        if ((to.CantTake ?? (to.Read.Facts is null ? CardTexts.NotReady(card, to.Read.State, to.Read.Problem) : null)) is { } refusal)
        {
            return new AddPlan(CardTexts.Refused(CardTexts.AddDialogTitle(card), refusal), null, refusal);
        }

        var problems = new List<string>();
        var adds = new List<AddFile>();
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (fileName, read) in files)
        {
            if (read.Save is not { } save)
            {
                problems.Add(read.Problem ?? fileName + " isn't a PS2 save Loadout can read, or it's damaged.");
                adds.Add(new AddFile(fileName, null, string.Empty, CardTexts.NotASave));
                continue;
            }

            if (save.Files.Count == 0 && save.Folders.Count == 0)
            {
                problems.Add(CardTexts.EmptySaveFile(fileName));
                adds.Add(new AddFile(fileName, null, string.Empty, CardTexts.NoFilesInSave));
                continue;
            }

            var title = SaveNames.Title(IconOf(save), save.Folder, titleOf);
            var leftOut = save.Folders.Count > 0 ? CardTexts.HoldsFolder
                : !folders.Add(save.Folder) ? CardTexts.SameFolderTwice
                : null;
            adds.Add(new AddFile(fileName, save, title, leftOut));
        }

        if (adds.TrueForAll(add => add.Save is null))
        {
            return new AddPlan(CardTexts.AddCantRead(problems), null);
        }

        var wanted = adds
            .Where(add => add is { Save: not null, LeftOut: null } && RulesFor(to, add.Save) is null
                && There(to, add.Save.Folder) is { ContentHash: null } there && BackupProblem(there) is null)
            .Select(add => add.Save!.Folder)
            .ToList();
        var theirs = new Dictionary<string, SaveRead>(StringComparer.Ordinal);
        await ReadEachAsync(to, wanted, read => theirs[read.Folder] = read.OrKnownPart(isIncomplete), progress, ct).ConfigureAwait(false);

        var items = new List<string>();
        var writes = new List<SaveContent>();
        var titles = new List<string>();
        var needed = 0;
        var added = 0;
        var same = 0;
        var replaced = 0;
        var apart = new List<string>();
        foreach (var add in adds)
        {
            if (add.Save is not { } save)
            {
                items.Add(CardTexts.LeftOutItem(add.FileName, add.LeftOut!));
                continue;
            }

            if ((add.LeftOut ?? RulesFor(to, save)) is { } leftOut)
            {
                items.Add(CardTexts.LeftOutItem(add.FileName, leftOut));
                continue;
            }

            var item = CardTexts.AddItem(add.Title, CardRoom.SaveKb(save), add.FileName);
            var sizes = save.Files.Select(file => (file.Name, (long)file.Data.Length)).ToList();
            var read = theirs.GetValueOrDefault(save.Folder);
            var landing = Land(to, save.Folder, save.ContentHash, sizes, read);
            switch (landing.Verdict)
            {
                case Landing.New:
                    items.Add(item);
                    writes.Add(save);
                    titles.Add(add.Title);
                    added++;
                    break;
                case Landing.Same:
                    items.Add(item + CardTexts.AlreadyThere);
                    same++;
                    break;
                case Landing.CantBackUp:
                    items.Add(CardTexts.LeftOutItem(add.FileName, CardTexts.ThereNotBackedUpFor(read)));
                    break;
                default:
                    items.Add(item + Replaces(landing.There!, landing.There!.Modified > save.Modified));
                    writes.Add(save);
                    titles.Add(add.Title);
                    replaced++;
                    if (KnownIncomplete(landing.There!, read, isIncomplete))
                    {
                        apart.Add(add.Title);
                    }

                    break;
            }

            needed += landing.Kb;
        }

        if (writes.Count == 0)
        {
            var readable = adds.Count(add => add.Save is not null);
            return new AddPlan(CardTexts.AddNothing(readable, card, same == readable, items), null);
        }

        needed += Root(to, added);
        var free = to.Read.FreeKb ?? 0;
        var perGame = false;
        if (FolderRoomOf(to, [.. writes.Select(save => (save.Folder, CardRoom.SaveKb(save)))]) is { PerGame: true } room)
        {
            (needed, free, perGame) = (room.NeededKb, room.FreeKb, true);
        }

        if (needed > free)
        {
            return new AddPlan(CardTexts.AddNoRoom(writes.Count, needed, card, free, perGame), null);
        }

        return new AddPlan(CardTexts.AddQuestion(titles, card, to.Card.Kind, replaced > 0, items, apart, replaced), new AddChoice(to, writes));
    }

    /// <summary>
    /// Delete…'s plan: the saves Loadout backs up first (those that read) with their question, then those it can't back up (a
    /// save that doesn't read, or holds a folder: its own body) with the "for good" one, which is the plan's question when
    /// there are no others. What the toolbar keeps Delete… off for refuses it (<see cref="DeletePlan.Refusal"/>), so no such
    /// delete is ever planned: a card that can't be changed (its <see cref="CardTarget.CantTake"/>), a locked row selected
    /// (<see cref="CardTexts.LockedSelected"/>), a row whose <see cref="SaveRow.CanDelete"/> is false (C13-14,
    /// <see cref="CardTexts.CantDeleteSave"/>), and a folder another tab owns (its <see cref="SaveLock.DeleteOff"/>). Throws
    /// <see cref="ArgumentException"/> only with no save selected. The question tells those known to be incomplete
    /// (<paramref name="incomplete"/>, their folders), which <see cref="PlanDeleteAsync"/> finds.
    /// </summary>
    public static DeletePlan PlanDelete(CardTarget on, IReadOnlyList<SaveRow> selected, Func<DiscId, string?> titleOf, IReadOnlySet<string>? incomplete = null)
    {
        ArgumentNullException.ThrowIfNull(on);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(titleOf);
        if (selected.Count == 0)
        {
            throw new ArgumentException("Delete… deletes the saves selected, and none is.", nameof(selected));
        }

        var card = on.Card.Source.SentenceName;
        var all = Titles(selected, titleOf);
        var facts = on.Read.Facts;
        var locks = selected.Select(row => facts is null ? null : CardRules.Lock(facts, row.Folder)).ToList();
        var refusal = on.CantTake
            ?? locks.Select((lockOf, index) => lockOf?.Kind == SaveLockKind.Locked ? CardTexts.LockedSelected(all[index]) : null).FirstOrDefault(reason => reason is not null)
            ?? selected.Select((row, index) => row.CanDelete ? null : CardTexts.CantDeleteSave(all[index], row.Problem)).FirstOrDefault(reason => reason is not null)
            ?? locks.FirstOrDefault(lockOf => lockOf?.Kind == SaveLockKind.OtherTab)?.DeleteOff;
        if (refusal is not null)
        {
            var title = CardTexts.DeleteQuestion(all, card, on.Card.Kind, []).Title.TrimEnd('?');
            return new DeletePlan(CardTexts.Refused(title, refusal), null, null, refusal);
        }

        var readable = selected.Where(row => row is { Problem: null, HoldsFolder: false }).ToList();
        var forGood = selected.Where(row => row is not { Problem: null, HoldsFolder: false }).ToList();
        var apart = readable.Where(row => incomplete?.Contains(row.Folder) == true).ToList();
        var asked = readable.Count == 0 ? null : CardTexts.DeleteQuestion(Titles(readable, titleOf), card, on.Card.Kind, Items(readable, titleOf), Titles(apart, titleOf));
        // A card image's backup of the whole card, its image copied as it is, keeps every save on it; a
        // memory card's and PCSX2's folder card's is built from the saves that read, folders inside saves included, so there it
        // is offered for saves with a folder inside that read, never for one that doesn't.
        // The runner finds each save in the backup before it says the backup holds it.
        var last = forGood.Count == 0 ? null : CardTexts.DeleteForGoodQuestion(
            Titles(forGood, titleOf),
            forGood.Sum(row => row.Kb),
            forGood is [{ HoldsFolder: true }],
            Items(forGood, titleOf),
            wholeCardKeeps: on.Card.Kind is CardKind.Pcsx2File or CardKind.OplOnHdd or CardKind.OplOnDrive
                || (on.Card.Kind is CardKind.Ps2Slot or CardKind.Pcsx2Folder && forGood.TrueForAll(row => row.HoldsFolder && row.Problem is null or CardTexts.HoldsFolder)));
        var second = asked is null ? null : last;
        return new DeletePlan(asked ?? last!, second, new DeleteChoice(on, readable, forGood) { ForGoodQuestion = second, ForGoodAsked = last });
    }

    /// <summary>
    /// Delete…'s plan as <see cref="PlanDelete"/> makes it, its question telling the saves known to be incomplete, as their
    /// backups never go back. Of a save only listed, as a memory card's, that takes a read,
    /// behind its Busy line: only one whose folder was ever noted as incomplete is read (<see cref="SaveBackups.HasIncomplete"/>),
    /// and one that doesn't read is left to the delete, which then leaves it out. Throws
    /// <see cref="OperationCanceledException"/> when cancelled while reading, and the card's failure to read as
    /// <see cref="CardReadFailedException"/>.
    /// </summary>
    public static async Task<DeletePlan> PlanDeleteAsync(
        SaveBackups backups, CardTarget on, IReadOnlyList<SaveRow> selected, Func<DiscId, string?> titleOf, IProgress<CardNews>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(backups);
        var plan = PlanDelete(on, selected, titleOf);
        if (plan.Choice(0, false) is not DeleteChoice { Readable: { Count: > 0 } saves })
        {
            return plan;
        }

        bool Listed(SaveRow row) => row is { ContentHash: null, Files.Count: > 0 };
        var incomplete = saves.Where(row => !Listed(row) && backups.IsIncomplete(row.ContentHash ?? SaveContent.EmptyHash)).Select(row => row.Folder).ToHashSet(StringComparer.Ordinal);
        await ReadEachAsync(
            on,
            [.. saves.Where(row => Listed(row) && backups.HasIncomplete(row.Folder)).Select(row => row.Folder)],
            read =>
            {
                if (backups.ToKeep(read) is { } save && backups.IsIncomplete(save))
                {
                    incomplete.Add(read.Folder);
                }
            },
            progress,
            ct).ConfigureAwait(false);
        return incomplete.Count == 0 ? plan : PlanDelete(on, selected, titleOf, incomplete);
    }

    /// <summary>
    /// Restore…'s plan as <see cref="PlanRestore"/> makes it, judged by content where it can (G6): a save on the card without a
    /// <see cref="SaveRow.ContentHash"/> (a real card's, a listed OPL card's) whose saved time and size are a backup's is read,
    /// behind its Busy line, as those two alone don't say its bytes are the same; it is judged by its hash then, and one that
    /// doesn't read can't be backed up first (every backup off, with why). It is read only when that could change the plan
    /// (H2): when such a backup could go back, as it may be read from, fits, and the card can take saves and isn't refused by
    /// the rules; else the plan is made at once, as its every backup would be off or refused whatever the save holds. Throws
    /// <see cref="OperationCanceledException"/> when cancelled while reading, and the card's failure to read as
    /// <see cref="CardReadFailedException"/>.
    /// </summary>
    public static async Task<RestorePlan> PlanRestoreAsync(
        SaveBackups backups, CardTarget? card, string folder, CardSource source, Func<DiscId, string?> titleOf, IProgress<CardNews>? progress, CancellationToken ct)
    {
        var plan = Plan(backups, card, folder, source, titleOf, out var readTells);
        if (!readTells || card?.Read.Saves.FirstOrDefault(save => save.Folder == folder) is not { } row)
        {
            return plan;
        }

        SaveRead? read = null;
        await ReadEachAsync(card, [folder], each => read = each.OrKnownPart(backups.IsIncomplete), progress, ct).ConfigureAwait(false);
        var judged = read?.Save is { } save ? row with { ContentHash = save.ContentHash } : row with { Problem = read?.Problem ?? CardTexts.NotASave };
        card = card with { Read = card.Read with { Saves = [.. card.Read.Saves.Select(each => ReferenceEquals(each, row) ? judged : each)] } };
        return Plan(backups, card, folder, source, titleOf, out _, read);
    }

    /// <summary>
    /// Restore…'s plan for the save of <paramref name="folder"/> backed up from <paramref name="source"/>: its backups newest
    /// first and its first last (<see cref="SaveBackups.Of"/>), each "as on the card" when it is the card's save (by
    /// <see cref="SaveRow.ContentHash"/>; on a card without one, by its saved time and its size together, which
    /// <see cref="PlanRestoreAsync"/> reads the save for first, the runner comparing the hashes before it writes) and not
    /// pickable then, nor when its file changed since, nor when it doesn't fit
    /// (its <see cref="CardRoom.NeededKb"/>, and <see cref="CardRoom.RootKb"/> for a save not on an image, against the free KB
    /// and what the save there frees); the default the newest that may go back. The rules come first, whether or not the
    /// save is on the card: a folder they never put on it (<see cref="CardRules.LeftOut"/>: the PS2's and the launchers' own
    /// folders, OPL's settings onto a memory card in the PS2) or that is locked or owned by another tab there refuses the plan
    /// (<see cref="RestorePlan.Refusal"/>), as does no backup that fits (M15's words), and no usable backup that differs from
    /// the save on the card (<see cref="CardTexts.RestoreNoneDiffers"/>, as the toolbar says it; G6). Every backup is off, with the note,
    /// when the source is unknown, the card isn't here (<paramref name="card"/> null or another), can't be changed, or holds a
    /// save there that can't be backed up first (C13-5). Throws <see cref="ArgumentException"/> for a save with no backup
    /// from that card.
    /// </summary>
    public static RestorePlan PlanRestore(SaveBackups backups, CardTarget? card, string folder, CardSource source, Func<DiscId, string?> titleOf) =>
        Plan(backups, card, folder, source, titleOf, out _);

    /// <summary>
    /// Restore…'s plan for a save of OPL's card that the PS2 connected to doesn't have any more (<see cref="IsGoneFrom"/>): a message
    /// that says so and what to do, alone, as nothing can go back there. Throws
    /// <see cref="ArgumentException"/> for a save with no backup from that card.
    /// </summary>
    public static RestorePlan PlanRestoreGone(SaveBackups backups, string folder, CardSource source, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(titleOf);
        var list = VersionsToRestore(backups, folder, source);
        var asked = CardTexts.RestoreQuestion(SaveNames.RestoreTitle(null, list, titleOf), source.SentenceName, KindOf(source.Kind), onCard: false);
        var why = CardTexts.CardNotOnPs2(source.SentenceName);
        return new RestorePlan(CardTexts.Refused(asked.Title.TrimEnd('?'), why), list, _ => null, why);
    }

    /// <summary>
    /// True when a card that isn't listed, the source of a backup, was one of OPL's on the hard disk of the PS2 that is read
    /// (<paramref name="consoleKey"/>), whose cards were listed (<see cref="Ps2CardsRead.OplListed"/>), so it isn't there any more.
    /// </summary>
    public static bool IsGoneFrom(CardSource source, string? consoleKey, bool oplListed)
    {
        ArgumentNullException.ThrowIfNull(source);
        return oplListed && source.Kind == CardSourceKind.OplOnHdd && !string.IsNullOrEmpty(consoleKey) && source.Key.StartsWith(consoleKey + "|", StringComparison.Ordinal);
    }

    // The save's backups from that card, as Restore… offers them.
    private static IReadOnlyList<SaveBackupRecord> VersionsToRestore(SaveBackups backups, string folder, CardSource source) =>
        backups.Versions(folder, source) is { Count: > 0 } list ? list : throw new ArgumentException("Restore… is off for a save with no backup from that card.", nameof(folder));

    // PlanRestore's plan, and whether reading the save there could change it (H2): a save without a hash that a usable backup
    // that fits is the same as by its saved time and size alone, on a card that may take saves, where the rules don't refuse it.
    // A read of the save there (read) that failed as the card's own gives its why, as the runner does (10c's Minor 5).
    private static RestorePlan Plan(SaveBackups backups, CardTarget? card, string folder, CardSource source, Func<DiscId, string?> titleOf, out bool readTells, SaveRead? read = null)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(titleOf);
        readTells = false;
        var list = VersionsToRestore(backups, folder, source);
        var here = card is not null && card.Card.Source.Is(source) ? card : null;
        var row = here?.Read.Saves.FirstOrDefault(save => save.Folder == folder);
        var title = SaveNames.RestoreTitle(row, list, titleOf);
        var kind = here?.Card.Kind ?? KindOf(source.Kind);
        var name = here?.Card.Source.SentenceName ?? source.SentenceName;
        var asked = CardTexts.RestoreQuestion(title, name, kind, row is not null);
        if (here?.Read.Facts is { } facts && Never(facts, name, folder, title) is { } never)
        {
            return new RestorePlan(CardTexts.Refused(asked.Title.TrimEnd('?'), never), list, _ => null, never);
        }

        var unknown = source.Kind == CardSourceKind.Unknown;
        var off = unknown ? null
            : here is null ? CardTexts.CardNotHere(name, kind)
            : here.CantTake ?? (row is not null && BackupProblem(row) is not null ? CardTexts.LeftOutReason(CardTexts.ThereNotBackedUpFor(read)) : null);
        var from = CardTexts.BackedUpFrom(name);
        var free = (here?.Read.FreeKb ?? 0) + (row?.Kb ?? 0);
        var asOnCard = list.Select(backup => row is not null && IsOnCard(row, backup)).ToList();
        var needed = list.Select(backup => here is null ? 0 : backup.Kb + (kind == CardKind.Ps2Slot ? 1 : row is null ? Root(here, 1) : 0)).ToList();

        // On PCSX2's folder card holding more than one game sees, each backup's room is its game's (F1).
        var games = list.Select(backup => here is null ? null : FolderRoomOf(here, [(folder, backup.Kb)]) is { PerGame: true } room ? room : null).ToList();
        needed = [.. needed.Select((kb, index) => games[index]?.NeededKb ?? kb)];
        var frees = games.Select(room => room?.FreeKb ?? free).ToList();
        // A backup of a save known to be incomplete is listed, off, and never goes back.
        var could = list.Select((backup, index) => !unknown && off is null && backup.Usable && !asOnCard[index]).ToList();
        var enabled = could.Select((may, index) => may && !list[index].Incomplete && needed[index] <= frees[index]).ToList();

        // A save without a hash is the same as a backup by its time and size only as far as they tell (G6): reading it can
        // change the plan when such a backup could go back and fits (H2), and the room's words count it among those that may.
        var sure = row?.ContentHash is not null;
        readTells = row is not null && !sure && !unknown && off is null
            && list.Select((backup, index) => asOnCard[index] && backup.Usable && needed[index] <= frees[index]).Contains(true);
        var mayGo = list.Select((backup, index) => !unknown && off is null && backup.Usable && !backup.Incomplete && !(asOnCard[index] && sure)).ToList();

        // "as on the card" is told of a backup judged by its hash; by time and size alone, only where
        // that guess is all that keeps it off (a fitting, usable backup on a card that takes saves, which PlanRestoreAsync reads
        // the save for first), never beside the room's or the card's reason.
        var told = list.Select((backup, index) => asOnCard[index] && (sure || (!unknown && off is null && backup.Usable && needed[index] <= frees[index]))).ToList();

        // G6: the save read for Restore… is the one a backup holds, and no other may go back: as the toolbar says it, with its
        // own reason when the others are of a save known to be incomplete.
        var marked = list.Where((backup, index) => could[index] && backup.Incomplete).Count();
        if (sure && !unknown && off is null && !mayGo.Contains(true) && (marked > 0 || asOnCard.Contains(true)))
        {
            var none = marked > 0 ? CardTexts.RestoreOnlyIncomplete(marked) : CardTexts.RestoreNoneDiffers;
            return new RestorePlan(CardTexts.Refused(asked.Title.TrimEnd('?'), none), list, _ => null, none);
        }

        if (mayGo.Contains(true) && !mayGo.Select((may, index) => may && needed[index] <= frees[index]).Contains(true))
        {
            var least = mayGo.Select((may, index) => (May: may, Index: index)).Where(each => each.May).MinBy(each => needed[each.Index]).Index;
            var room = CardTexts.RestoreNoRoom(name, title, needed[least], frees[least], games[least] is not null);
            return new RestorePlan(room, list, _ => null, room.Body);
        }

        var first = Math.Max(0, enabled.IndexOf(true));

        CardView Show(int option, bool box)
        {
            var index = Math.Clamp(option, 0, list.Count - 1);
            var backup = list[index];
            var note = unknown ? CardTexts.RestoreSourceUnknown
                : off is not null ? from + " " + off
                : told[index] ? from + " " + CardTexts.SameAsOnCard
                : !backup.Usable ? from + " " + CardTexts.BackupChanged
                : backup.Incomplete ? from + " " + CardTexts.BackupMayBeIncomplete
                : !enabled[index] ? from + " " + CardTexts.BackupNoRoom(needed[index], frees[index], games[index] is not null, replaces: row is not null)
                : from;

            // The body says it replaces the one there, backed up first; the note is plain, muted.
            return new CardView([], note, false, enabled[index], asked.Confirm, null, null, asked.Kind, asked.CancelIsDefault);
        }

        var shown = Show(first, false);
        var question = asked with
        {
            Note = shown.Note,
            NoteWarns = shown.NoteWarns,
            Picker = new CardPicker(
                CardTexts.BackupPicker,
                BackupOptions(list, (backup, index, alike) => CardTexts.RestoreOption(backup.Saved, backup.Kb, told[index], backup.IsFirst, alike ? backup.Made : null) + (backup.Incomplete ? CardTexts.MayBeIncompleteOption : string.Empty)),
                enabled,
                first),
            Show = Show,
        };
        return new RestorePlan(question, list, option => option >= 0 && option < list.Count && enabled[option] ? new RestoreChoice(here!, list[option]) : null);
    }

    /// <summary>
    /// Put them back's plan: after a delete of several saves backed up first, each put
    /// back on <paramref name="card"/> from the backup that delete made (<paramref name="saves"/>: each folder with the
    /// <see cref="SaveContent.ContentHash"/> it backed up, found among <see cref="SaveBackups.Versions"/> from
    /// <paramref name="source"/>, its newest), as Restore… puts back a save no longer on its card. One question in Restore…'s
    /// style names how many go back and the card; its items are those saves with their KB, and each left out with why: one
    /// the rules never put on the card or that is locked there, one on the card again (never replaced), one whose backup was
    /// changed or deleted since or may be incomplete, and one past the room the saves before it leave (Restore…'s figures:
    /// a cluster more for each on a memory card in the PS2, the root's growth on a card image, a game's room on PCSX2's
    /// folder card). The other saves of that delete (<paramref name="others"/>: deleted for good, or kept apart as they may be
    /// incomplete) are counted in its title and told after them, so none is expected back. Refused with
    /// a message (OK only) saying why when the card is one Loadout doesn't know, isn't here or can't take saves now, or no save
    /// can go back.
    /// </summary>
    public static PutBackPlan PlanPutBack(
        SaveBackups backups, CardTarget? card, CardSource source, IReadOnlyList<(string Folder, string ContentHash)> saves, Func<DiscId, string?> titleOf,
        IReadOnlyList<(string Title, bool ForGood)>? others = null)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(saves);
        ArgumentNullException.ThrowIfNull(titleOf);
        var here = card is not null && card.Card.Source.Is(source) ? card : null;
        var kind = here?.Card.Kind ?? KindOf(source.Kind);
        var name = here?.Card.Source.SentenceName ?? source.SentenceName;
        var title = CardTexts.PutBackQuestion(saves.Count, saves.Count, name, kind, []).Title.TrimEnd('?');
        var off = source.Kind == CardSourceKind.Unknown ? CardTexts.RestoreSourceUnknown
            : here is null ? CardTexts.CardNotHere(name, kind)
            : here.CantTake;
        if (here is null || off is not null)
        {
            return new PutBackPlan(CardTexts.Refused(title, off!), null, off);
        }

        var going = new List<(SaveBackupRecord Record, string Title)>();
        var items = new List<string>();
        var cant = new List<string>();
        var leftOut = new List<string>();
        foreach (var (folder, hash) in saves)
        {
            var list = backups.Versions(folder, source);
            var row = There(here, folder);
            var record = list.FirstOrDefault(each => string.Equals(each.ContentHash, hash, StringComparison.OrdinalIgnoreCase));
            var saveTitle = row is not null || list.Count > 0 ? SaveNames.RestoreTitle(row, list, titleOf) : SaveNames.Title(null, folder, titleOf);
            var why = (here.Read.Facts is { } facts ? Never(facts, name, folder, saveTitle) : null)
                ?? (row is not null ? CardTexts.OnCardAgain(name)
                    : record is not { Usable: true } ? CardTexts.PutBackBackupChanged
                    : record.Incomplete ? CardTexts.PutBackBackupIncomplete
                    : null);
            if (why is null)
            {
                var before = PutBackRoom(here, [.. going.Select(each => (each.Record.Folder, each.Record.Kb))]);
                var with = PutBackRoom(here, [.. going.Select(each => (each.Record.Folder, each.Record.Kb)), (folder, record!.Kb)]);
                if (with.Needed > with.Free)
                {
                    // A game's room on PCSX2's folder card is told as the game's, the others' after those before it.
                    why = with.PerGame
                        ? CardTexts.PutBackNoRoom(with.Needed, with.Free, perGame: true)
                        : CardTexts.PutBackNoRoom(with.Needed - before.Needed, with.Free - before.Needed, perGame: false);
                }
            }

            if (why is not null)
            {
                items.Add(CardTexts.PutBackLeftOutItem(saveTitle, why));
                cant.Add(CardTexts.CantGoBack(saveTitle, why));
                leftOut.Add(CardTexts.LeftOutNow(saveTitle, why));
                continue;
            }

            going.Add((record!, saveTitle));
            items.Add(CardTexts.SaveItem(saveTitle, record!.Kb));
        }

        if (going.Count == 0)
        {
            var none = string.Join(" ", cant);
            return new PutBackPlan(CardTexts.Refused(title, none), null, none);
        }

        items.AddRange((others ?? []).Select(other => other.ForGood ? CardTexts.PutBackGoneItem(other.Title) : CardTexts.PutBackLeftOutItem(other.Title, CardTexts.PutBackBackupIncomplete)));
        return new PutBackPlan(
            CardTexts.PutBackQuestion(going.Count, saves.Count + (others?.Count ?? 0), name, kind, items),
            new PutBackChoice(here, [.. going.Select(each => each.Record)]) { LeftOut = leftOut },
            null);
    }

    // The KB the saves need written on a card where none of them is, and the KB free for them: on PCSX2's folder card holding
    // more than one game sees, its game's room (F1); else the card's free KB, with a cluster more for each on a memory card in
    // the PS2 and the root's growth on a card image, as Restore… counts one.
    private static (int Needed, int Free, bool PerGame) PutBackRoom(CardTarget target, IReadOnlyList<(string Folder, int Kb)> writes)
    {
        if (writes.Count > 0 && FolderRoomOf(target, writes) is { } room)
        {
            return (room.NeededKb, room.FreeKb, room.PerGame);
        }

        var kb = writes.Sum(write => write.Kb);
        return (kb + (target.Card.Kind == CardKind.Ps2Slot ? writes.Count : Root(target, writes.Count)), target.Read.FreeKb ?? 0, false);
    }

    // I4: a picker's backups that would read alike, by when they were saved and their size, each say
    // when they were backed up; the others don't.
    private static List<string> BackupOptions(IReadOnlyList<SaveBackupRecord> list, Func<SaveBackupRecord, int, bool, string> option)
    {
        var plain = list.Select(backup => CardTexts.RestoreOption(backup.Saved, backup.Kb, asOnCard: false, first: false)).ToList();
        return [.. list.Select((backup, index) => option(backup, index, plain.Count(other => other == plain[index]) > 1))];
    }

    /// <summary>
    /// Format…'s plan: the rules' refusal (<paramref name="verdict"/>); else, on a card of a PS2 that gives no console key, the
    /// card that isn't formatted too, its reason (C13-12: a format cut short there couldn't be put right); else a card that
    /// can't be changed refused with its reason (a card that isn't formatted aside); each shown at the control, with no
    /// question. Else the question for the card: a memory card's with its saves or none, one that isn't formatted, or OPL's
    /// or PCSX2's card's; its items the first 8 saves (the rows neither locked nor owned by another tab), "and 3 more", then
    /// the verdict's <see cref="FormatVerdict.ExtraItems"/>.
    /// </summary>
    public static FormatPlan PlanFormat(CardTarget card, FormatVerdict verdict, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(titleOf);
        if (FormatRefusal(card, verdict) is { } refusal)
        {
            return new FormatPlan(refusal, null, null);
        }

        var name = card.Card.Source.SentenceName;
        var unformatted = card.Read.State == CardState.NotFormatted;
        if (unformatted)
        {
            // PCSX2's folder card whose folder holds saves PCSX2 doesn't load: the format backs them up first (F9).
            var asked = card.Read.OnThisPcKb is { } holds && holds > 0
                ? CardTexts.FormatUnformattedHoldingQuestion(name, holds)
                : CardTexts.FormatUnformattedQuestion(name, card.Card.Kind);
            return new FormatPlan(null, asked, new FormatChoice(card, verdict));
        }

        var saves = SavesOf(card.Read);
        var items = Items([.. saves.Take(FormatItemsShown)], titleOf);
        if (saves.Count > FormatItemsShown)
        {
            items.Add(CardTexts.AndMore(saves.Count - FormatItemsShown));
        }

        items.AddRange(verdict.ExtraItems);
        var kb = saves.Sum(row => row.Kb);
        var question = card.Card.Kind == CardKind.Ps2Slot
            ? CardTexts.FormatQuestion(name, saves.Count, kb, items) with { Note = verdict.MenuMayBeOut ? FilesTexts.OnlyTheseCards(name) : string.Empty }
            : CardTexts.FormatImageQuestion(name, card.Card.Kind, saves.Count, kb, items, card.Read.TotalKb is { } total ? CardRoom.SizeMb(total) : null);
        return new FormatPlan(null, question, new FormatChoice(card, verdict));
    }

    /// <summary>
    /// Why Format… is off for <paramref name="card"/>, as <see cref="PlanFormat"/> refuses it and the right-click menu shows it
    /// under the item: the rules' refusal (<paramref name="verdict"/>); else, on a card of a PS2 that gives no console key, its
    /// reason (C13-12); else why the card can't be changed (its <see cref="CardTarget.CantTake"/>), but for a card that isn't
    /// formatted; null when it may be formatted.
    /// </summary>
    public static string? FormatRefusal(CardTarget card, FormatVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(verdict);
        return verdict.Refusal
            ?? (UnknownPs2(card.Card) ? CardTexts.UnknownPs2(card.Card.Source.SentenceName) : null)
            ?? (card.Read.State == CardState.NotFormatted ? null : card.CantTake);
    }

    /// <summary>
    /// Delete backups…'s question: the saves' backups, all of them, and which saves <paramref name="onItsCard"/> finds no
    /// longer on their cards, so these are their only copies; one such save's own backups say whether it is "its only copy".
    /// The backups kept for good, which go too, are said first.
    /// </summary>
    public static CardQuestion QuestionFor(DeleteBackupsChoice choice, Func<BackedUpSave, bool> onItsCard)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(onItsCard);
        var gone = choice.Saves.Where(save => !onItsCard(save)).ToList();
        return CardTexts.DeleteBackupsQuestion(
            [.. choice.Saves.Select(save => save.Title)],
            choice.Saves.Sum(save => save.Count),
            [.. gone.Select(save => save.Title)],
            gone is [var one] ? one.Count : null,
            choice.Saves.Sum(save => save.Kept));
    }

    /// <summary>
    /// Delete this backup…'s question, by the file's name, the card it came from and why it was made, and for one whose card is
    /// <paramref name="gone"/> from the PS2 (<see cref="CardPane.IsGone"/>), that and whether it could put it back. With <paramref name="several"/> PS2s the
    /// card is said to be of its own (<see cref="CardSource.On"/>).
    /// </summary>
    public static CardQuestion QuestionFor(DeleteWholeCardChoice choice, bool gone = false, Bay.SeveralPs2s? several = null)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return CardTexts.DeleteWholeCardQuestion(Path.GetFileName(choice.Backup.File), choice.Backup.Source.On(several).SentenceName, choice.Backup.Reason, gone, gone && OplCardBack.Of(choice.Backup) is { CanBeMade: true });
    }

    /// <summary>
    /// Delete this backup…'s question by what the tab shows of the backup (<paramref name="input"/>): whether its card is gone from the
    /// PS2, and whether the backup can put it back, which it can't once its Put it back was refused as it can't work.
    /// </summary>
    public static CardQuestion QuestionFor(DeleteWholeCardChoice choice, CardPaneInput input)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(input);
        var gone = CardPane.IsGone(input);
        return CardTexts.DeleteWholeCardQuestion(
            Path.GetFileName(choice.Backup.File), choice.Backup.Source.On(input.Several).SentenceName, choice.Backup.Reason, gone, gone && !input.PutBackRefused && OplCardBack.Of(choice.Backup) is { CanBeMade: true });
    }

    /// <summary>C13-4: the question before a drive card, or OPL's card on the PS2's hard disk, is used as it is.</summary>
    public static CardQuestion QuestionFor(AbandonChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice.Job.Kind == CardJobKind.DeleteOplHdd ? CardTexts.UseAsItIsDeleteQuestion(choice.Card.Card.Source.SentenceName)
            : choice.Card.Read.Missing
            ? CardTexts.UseAsItIsMissingQuestion(choice.Card.Card.Source.SentenceName, choice.Backup)
            : CardTexts.UseAsItIsQuestion(choice.Card.Card.Source.SentenceName);
    }

    /// <summary>
    /// C13-13: the question before a memory card's change that didn't finish is left as it is; a format's in its own words.
    /// </summary>
    public static CardQuestion QuestionFor(LeaveRecordChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice.Job.Kind == CardJobKind.FormatRealCard
            ? CardTexts.LeaveFormatAsItIsQuestion(choice.Job.Source.SentenceName)
            : CardTexts.LeaveAsItIsQuestion(choice.Job.Title, choice.Job.Source.SentenceName);
    }

    /// <summary>
    /// The toolbar's middle when a button is off for a card or its selection, in place of the count; null when none is, and
    /// for a card that isn't ready (no toolbar). In this order: why the whole card can't be changed (its
    /// <see cref="CardRead.ReadOnlyReason"/>: PCSX2 running, a multi-install before the gate, a failed check, and the rest;
    /// C13-12's card of a PS2 without a console key), shown in AppWarn; the saves folder that can't be opened (M20,
    /// <paramref name="savesFolderProblem"/> not null); a locked row selected, by its name; a save Loadout can't delete
    /// (C13-14); a folder another tab owns, by why Delete… is off. A whole-card backup has Copy to… only: a locked row alone.
    /// The reason is the whole card's, in AppWarn, when the card's <see cref="CardTarget.CantTake"/> is set. The plans refuse
    /// on their own whatever this says first.
    /// </summary>
    public static string? ToolbarReason(CardTarget card, IReadOnlyList<SaveRow> selected, string? savesFolderProblem, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(titleOf);
        if (card.Read.State != CardState.Ready)
        {
            return null;
        }

        var facts = card.Read.Facts;
        var locked = facts is null ? null
            : selected.Where(row => CardRules.Lock(facts, row.Folder).Kind == SaveLockKind.Locked).Select(row => CardTexts.LockedSelected(SaveNames.Title(row, titleOf))).FirstOrDefault();
        if (card.Card.Kind == CardKind.WholeBackup)
        {
            return locked;
        }

        return OnlyReadReason(card.Read)
            ?? (UnknownPs2(card.Card) ? CardTexts.UnknownPs2("this card") : null)
            ?? (savesFolderProblem is null ? null : CardTexts.NoSavesFolder)
            ?? locked
            ?? selected.Where(row => !row.CanDelete).Select(row => CardTexts.CantDeleteSave(SaveNames.Title(row, titleOf), row.Problem)).FirstOrDefault()
            ?? (facts is null ? null : selected.Select(row => CardRules.Lock(facts, row.Folder)).FirstOrDefault(lockOf => lockOf.Kind == SaveLockKind.OtherTab)?.DeleteOff);
    }

    /// <summary>
    /// The toolbar's middle on Backups on this PC: the saves folder that can't be opened (M20), else, with one save selected
    /// from a card Loadout doesn't know, why Restore… is off; else a locked part selected, which goes on no card
    /// (<see cref="CardRules.LeftOutOfBackup"/>), by its title, as Copy to… and Restore… are off for it; else null.
    /// </summary>
    public static string? ToolbarReason(IReadOnlyList<BackedUpSave> selected, string? savesFolderProblem)
    {
        ArgumentNullException.ThrowIfNull(selected);
        return savesFolderProblem is not null ? CardTexts.NoSavesFolder
            : selected is [{ Source.Kind: CardSourceKind.Unknown }] ? CardTexts.RestoreSourceUnknown
            : LockedBackup(selected);
    }

    /// <summary>Why Copy to… and Restore… are off for a locked part among saves of Backups on this PC, by its title; null for none.</summary>
    internal static string? LockedBackup(IReadOnlyList<BackedUpSave> selected) =>
        selected.Select(save => CardRules.LeftOutOfBackup(save.Folder) is { } leftOut ? CardTexts.LockedBackupSelected(save.Title, leftOut) : null)
            .FirstOrDefault(reason => reason is not null);

    /// <summary>
    /// The ways out of a card's changes that didn't finish, from the records <paramref name="waiting"/> on it: for a drive
    /// card or OPL's card on the PS2's hard disk only read by such a record (<see cref="CardTexts.DriveNotPutRight"/>), each
    /// of its writes <see cref="CardJobs.KeptForGood"/> says its put-right (<see cref="DriveCard.PutRightAsync"/>,
    /// <see cref="CardPutRight.FindAsync"/>) keeps until the user leaves it, the records its AbandonAsync takes
    /// (<see cref="DriveCard.AbandonAsync"/>, C13-4; <see cref="OplHddCard.AbandonAsync"/>; the caller passes the
    /// card's open records), and for a drive card only such a record names (<see cref="MissingRead"/>: its file or its
    /// <c>VMC</c> folder gone, so its put-right can neither check nor put it back), each of its writes with a backup of its own,
    /// usable or not; for OPL's card on the PS2's hard disk, Delete this card…'s record too, which a
    /// Connect keeps only when it can't check the card, as nothing is put back from it; for a memory card, each of its records of a save or a format that
    /// <see cref="CardPutRight.FindAsync"/> left waiting (a format's too, so its
    /// whole-card backup can be deleted again; the caller passes those it found nothing for).
    /// </summary>
    public static Task<IReadOnlyList<CardChoice>> WaysOutAsync(CardTarget card, CardJobs jobs, IReadOnlyList<CardJobRecord> waiting, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(waiting);
        var mine = waiting.Where(job => card.Card.Source.Is(job.Source)).ToList();
        if (card.Card.Kind == CardKind.Ps2Slot)
        {
            return Task.FromResult<IReadOnlyList<CardChoice>>(
                [.. mine.Where(job => job.Kind is CardJobKind.WriteRealCard or CardJobKind.DeleteRealCard or CardJobKind.FormatRealCard).Select(job => new LeaveRecordChoice(job))]);
        }

        CardJobKind? writes = card.Card.Kind switch
        {
            CardKind.OplOnDrive => CardJobKind.WriteDrive,
            CardKind.OplOnHdd => CardJobKind.WriteOplHdd,
            _ => null,
        };
        if (writes is null || card.Read.ReadOnlyReason != CardTexts.DriveNotPutRight)
        {
            return Task.FromResult<IReadOnlyList<CardChoice>>([]);
        }

        return Task.Run<IReadOnlyList<CardChoice>>(
            () =>
            {
                var ways = new List<CardChoice>();
                foreach (var job in mine)
                {
                    ct.ThrowIfCancellationRequested();
                    if (job.Kind == CardJobKind.DeleteOplHdd)
                    {
                        ways.Add(new AbandonChoice(card, job));
                    }
                    else if (job.Kind == writes && Unreachable(card, job, jobs))
                    {
                        // Its question says what becomes of its backup as it is now.
                        ways.Add(new AbandonChoice(card, job) { Backup = BackupNow(job) });
                    }
                    else if (job.Kind == writes && jobs.KeptForGood(job))
                    {
                        ways.Add(new AbandonChoice(card, job));
                    }
                }

                return ways;
            },
            ct);
    }

    // A job's backup as using its card as it is would find it: kept when it reads, matching or not; gone; or held now.
    private static AbandonBackup BackupNow(CardJobRecord job) => CardJobs.OwnBackup(job).State switch
    {
        OwnBackupState.Gone => AbandonBackup.Gone,
        OwnBackupState.Unreadable => AbandonBackup.Unreadable,
        _ => AbandonBackup.Kept,
    };

    // K1: a drive card only a record names, whose file can't be reached to check or put back: its write with a backup of its
    // own may be left whatever that backup is, as DriveCard.AbandonAsync takes it.
    private static bool Unreachable(CardTarget card, CardJobRecord job, CardJobs jobs) =>
        card.Read.Missing && card.Card.Kind == CardKind.OplOnDrive && jobs.HasOwnBackup(job);

    // The verdict for a save written to a card (C13-5, Copy to… and Add alike): new, the same there (not written), the one
    // there can't be backed up first (left out, with why, or empty for no words), or a replace; and the KB it adds to the
    // room the card needs (its NeededKb, less the KB of the save it replaces), the root's growth aside.
    private static (Landing Verdict, SaveRow? There, string? Problem, int Kb) Land(
        CardTarget target, string folder, string? hash, IReadOnlyList<(string Name, long Size)> files, SaveRead? read)
    {
        var real = target.Card.Kind == CardKind.Ps2Slot;
        if (There(target, folder) is not { } there)
        {
            return (Landing.New, null, null, CardRoom.NeededKb(files, real));
        }

        if ((there.ContentHash ?? read?.Save?.ContentHash) is { } thereHash && string.Equals(thereHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            return (Landing.Same, there, null, 0);
        }

        if ((BackupProblem(there) ?? read?.Problem) is { } problem)
        {
            return (Landing.CantBackUp, there, problem, 0);
        }

        return (Landing.Replaces, there, null, CardRoom.NeededKb(files, real) - there.Kb);
    }

    // Whether the save a write replaces is one known to be incomplete, by its row's hash or its read's: its backup is kept apart,
    // and never goes back.
    private static bool KnownIncomplete(SaveRow there, SaveRead? read, Func<string, bool>? isIncomplete) =>
        (there.ContentHash ?? read?.Save?.ContentHash) is { } hash && isIncomplete?.Invoke(hash) == true;

    // Why the rules never put a folder on a card, as Restore…'s refusal: never written there (CardRules.LeftOut, the folder
    // alone), else locked or owned by another tab there; null when they would.
    private static string? Never(CardFacts card, string name, string folder, string title)
    {
        if (CardRules.LeftOut(card, name, folder, [], card.Kind == CardKind.Ps2Slot) is { } leftOut)
        {
            return CardTexts.LeftOutReason(leftOut);
        }

        var lockOf = CardRules.Lock(card, folder);
        return lockOf.Kind == SaveLockKind.Locked ? CardTexts.LockedSelected(title) : lockOf.DeleteOff;
    }

    // Why the rules leave a file's save out on a card (" · left out: …"), or null.
    private static string? RulesFor(CardTarget target, SaveContent save) =>
        CardRules.LeftOut(target.Read.Facts!, target.Card.Source.SentenceName, save.Folder, [.. save.Files.Select(file => file.Name)], target.Read.Facts!.Kind == CardKind.Ps2Slot);

    // The card's save of that folder, or null.
    private static SaveRow? There(CardTarget target, string folder) => target.Read.Saves.FirstOrDefault(row => row.Folder == folder);

    // " · replaces the one there, saved 12 Oct 2026, 19:02", " · replaces a newer one, saved …" when it is newer.
    private static string Replaces(SaveRow there, bool newer) => there.Modified is { } saved ? CardTexts.ReplacesThere(saved, newer) : CardTexts.ReplacesThereUndated;

    // The room on PCSX2's folder card for these saves written (each replacing the one of its folder there), as PCSX2 loads it
    // for each game (F1, Pcsx2FolderCard.RoomFor); null for any other card, and one whose read has no facts.
    private static Pcsx2FolderCard.FolderRoom? FolderRoomOf(CardTarget target, IReadOnlyList<(string Folder, int Kb)> writes) =>
        target.Card.Kind == CardKind.Pcsx2Folder && target.Read is { Facts: { } facts, TotalKb: { } total }
            ? Pcsx2FolderCard.RoomFor(
                facts.FolderKb.Select(save => (save.Key, save.Value)),
                total,
                writes,
                [.. writes.Where(write => There(target, write.Folder) is not null).Select(write => write.Folder)])
            : null;

    // The KB a card image's root folder grows by for the saves added; none on a memory card in the PS2.
    private static int Root(CardTarget target, int added) =>
        target.Card.Kind == CardKind.Ps2Slot || added == 0 ? 0 : CardRoom.RootKb(target.Read.Saves.Count + (target.Read.Facts?.RootFiles.Count ?? 0), added);

    // Why a save on a card can't be backed up to this PC first (C13-5), as a .psu can't hold it or it doesn't read; empty for
    // a reason without words; null when it can.
    private static string? BackupProblem(SaveRow row) =>
        row.HoldsFolder ? CardTexts.HoldsFolder
        : row.Problem is { } problem ? problem
        : !row.CanDelete || !SaveFileReader.IsName(row.Folder) || row.Files.Any(file => !SaveFileReader.IsName(file.Name))
            || row.Files.DistinctBy(file => file.Name).Count() != row.Files.Count ? string.Empty
        : null;

    // Reads saves of a card behind its Busy line ("Reading memory card 1" / "1 of 2 saves"). A card's failure (found changed,
    // taken out, Loadout Bay's) names the card (CardReadFailedException), so the job tells M13 or M14 for it (F2); a cancel
    // stays a cancel.
    private static async Task ReadEachAsync(CardTarget target, List<string> folders, Action<SaveRead> each, IProgress<CardNews>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (folders.Count == 0)
        {
            return;
        }

        var card = target.Card;
        var done = 0;
        progress?.Report(CardTexts.ReadingCard(card.Source.SentenceName, 0, folders.Count));
        try
        {
            await card.ReadSavesAsync(
                folders,
                read =>
                {
                    ct.ThrowIfCancellationRequested();
                    each(read);
                    progress?.Report(CardTexts.ReadingCard(card.Source.SentenceName, ++done, folders.Count));
                    return Task.CompletedTask;
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && CardFailure.Is(ex))
        {
            throw new CardReadFailedException(target, ex);
        }

        ct.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Whether a backup is the save on the card: by its hash; on a card without one, by its saved time and size together, as
    /// Restore… and SAVE DETAILS judge it.
    /// </summary>
    internal static bool IsOnCard(SaveRow row, SaveBackupRecord backup) =>
        row.ContentHash is { } hash
            ? string.Equals(hash, backup.ContentHash, StringComparison.OrdinalIgnoreCase)
            : row.Modified == backup.Saved && row.Files.Sum(file => file.Size) == backup.Bytes;

    // The card a backup came from, by its source's kind, when the card isn't here.
    private static CardKind KindOf(CardSourceKind kind) => kind switch
    {
        CardSourceKind.Ps2Slot => CardKind.Ps2Slot,
        CardSourceKind.OplOnHdd => CardKind.OplOnHdd,
        CardSourceKind.OplOnDrive => CardKind.OplOnDrive,
        CardSourceKind.Pcsx2 => CardKind.Pcsx2File,
        _ => CardKind.WholeBackup,
    };

    // Why a card read can't be changed now: the read's reason, its lasting ones first, or, for a card PCSX2 holds that gives
    // none, M12's.
    private static string? OnlyReadReason(CardRead read) => read.ReadOnlyReason ?? (read.Pcsx2Holds ? CardTexts.Pcsx2Running : null);

    // A card's own name in Format…'s body: OPL's card's file name ("SLUS_210.05_0"), PCSX2's ("Mcd001").
    private static string CardName(CardSource source) =>
        source.FileStem.StartsWith(OplStem, StringComparison.Ordinal) ? source.FileStem[OplStem.Length..] : source.Name;

    // A picker's place words for a card: OPL's on the PS2, on a drive, PCSX2's slot.
    private static string? Place(CardKind kind, string? where) => kind switch
    {
        CardKind.OplOnHdd => CardTexts.OplOnPs2,
        CardKind.OplOnDrive when where is not null => CardTexts.OplOnDrive(where),
        CardKind.Pcsx2File or CardKind.Pcsx2Folder when where is not null => CardTexts.Pcsx2Place(where),
        _ => null,
    };

    // A card of a PS2 that gives no console key (C13-12): a memory card or OPL's card on its hard
    // disk, whose cut write couldn't be put right at the next Connect.
    internal static bool UnknownPs2(ICard card) => card.Kind is CardKind.Ps2Slot or CardKind.OplOnHdd && card.Source.Kind == CardSourceKind.Unknown;

    // The save's icon.sys, when it has one that reads.
    private static IconSys? IconOf(SaveContent save) =>
        save.Files.FirstOrDefault(file => file.Name == "icon.sys") is { } icon ? IconSys.Parse(icon.Data) : null;

    private static List<string> Titles(IReadOnlyList<SaveRow> rows, Func<DiscId, string?> titleOf) => [.. rows.Select(row => SaveNames.Title(row, titleOf))];

    // "KINGDOM HEARTS II · 27 Nov 2026" for each, in a question that takes them away.
    private static List<string> Items(IReadOnlyList<SaveRow> rows, Func<DiscId, string?> titleOf) =>
        [.. rows.Select(row => CardTexts.SaveItemDated(SaveNames.Title(row, titleOf), row.Modified))];

    // A file chosen for Add: its save and title, or why it is left out.
    private sealed record AddFile(string FileName, SaveContent? Save, string Title, string? LeftOut);
}
