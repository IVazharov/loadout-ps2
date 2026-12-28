using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>Copy to…'s plan (<see cref="PlanCopyAsync"/>).</summary>
public static partial class CardActions
{
    /// <summary>
    /// Copy to…'s plan. The picker lists every card but the source (a whole-card backup's own card stays, as its saves may go
    /// back to it): the OPL cards of the selected saves' own games first, on the PS2 then on drives, the
    /// memory cards (memory card 1 first), the other OPL cards on the PS2, those on drives, then PCSX2's; a card that can't
    /// take saves listed with why, and never picked; another game's OPL card warns that the saves' game won't see them there
    /// (<see cref="CardTexts.OtherGamesCard"/>). The default is the card last copied to (<paramref name="lastCopiedTo"/>) where
    /// the saves' games can use it, a memory card, a card of PCSX2's or the OPL card of those games themselves; else the first
    /// such card in that order, so their own OPL card on the PS2 before a memory card; else, with none, the first card that can
    /// take them. One save of Backups on this PC (<see cref="CopyFrom.BackedUp"/>) has a
    /// "Backup" picker over its backups (<see cref="CardQuestion.FirstPicker"/>), whose pick is copied
    /// (<see cref="CopyPlan.ChoiceWith"/>). Ticked, the box moves the saves: "Move … to another card", "_Move", and with every
    /// save on the card picked already, the same, "_Delete from memory card 1". Behind a Busy line ("Reading memory card 1") it reads, by
    /// <see cref="ICard.ReadSavesAsync"/>, only the saves whose <see cref="SaveRow.ContentHash"/> is null of a folder chosen
    /// and on a card that can take them, on both sides, so each option's items are known: new, "replaces the one there,
    /// saved …", "already there, the same" (not written), or "left out" with why (a save with a folder inside or that doesn't
    /// read, the rules' <see cref="CardRules.LeftOut"/>, one the target's can't be backed up first, a second save of one
    /// folder, and from Backups on this PC or a whole-card backup a part that starts the PS2,
    /// <see cref="CardRules.LeftOutOfBackup"/>). From Backups on this PC each save is its newest backup, read for its files.
    /// The box (moving) is off with the source's reason when it can't be changed or a folder another tab owns is chosen, and
    /// not there from Backups on this PC or a whole-card backup. A locked row chosen on a card refuses the plan
    /// (<see cref="CopyPlan.Refusal"/>, <see cref="CardTexts.LockedSelected"/>). A target whose read fails (the PS2 shown
    /// from an earlier Connect that is gone now, a card taken out or swapped) is listed with why and never picked, "Memory
    /// card 1 · can't be read right now" ("· no card" for a memory card taken out), and the copy to the others goes on (H8).
    /// Throws <see cref="OperationCanceledException"/> when cancelled while reading (no plan), and the source's failure to
    /// read as <see cref="CardReadFailedException"/>, naming it.
    /// </summary>
    public static async Task<CopyPlan> PlanCopyAsync(
        CopyFrom from,
        IReadOnlyList<SaveRow> selected,
        IReadOnlyList<CardTarget> targets,
        CardSource? lastCopiedTo,
        IReadOnlyList<CardGame> installed,
        Func<DiscId, string?> titleOf,
        IProgress<CardNews>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(titleOf);
        if ((from.Card is null) == (from.Backups is null))
        {
            throw new ArgumentException("Copy to… copies from a card or from Backups on this PC.", nameof(from));
        }

        var source = from.Card;
        var saves = Sources(source, selected, titleOf, from.IsIncomplete);
        var titles = saves.Select(save => save.Title).ToList();
        if (source is { Card.Kind: not CardKind.WholeBackup, Read.Facts: { } sourceFacts }
            && saves.FirstOrDefault(save => CardRules.Lock(sourceFacts, save.Row.Folder).Kind == SaveLockKind.Locked) is { } locked)
        {
            var reason = CardTexts.LockedSelected(locked.Title);
            return new CopyPlan(CardTexts.Refused(CardTexts.CopyTitle(titles), reason), [], (_, _) => null, reason);
        }

        // One save of Backups on this PC copies the backup picked of it, its backups from its card listed as
        // Restore… lists them (newest first, its first last), the newest whole one the default, each read for its files; one
        // whose file changed, or of a save known to be incomplete, can't be picked. Several: the newest backup of each.
        var versions = new List<SaveBackupRecord>();
        var sets = new List<List<SourceSave>>();
        if (from.Backups is { } backups)
        {
            if (selected.Count == 1 && from.BackedUp is [var one] && one.Folder == selected[0].Folder)
            {
                versions = await Task.Run(() => backups.Versions(one.Folder, one.Source).ToList(), ct).ConfigureAwait(false);
            }

            foreach (var version in versions)
            {
                sets.Add([await VersionAsync(backups, saves[0], version, ct).ConfigureAwait(false)]);
            }

            if (versions.Count == 0)
            {
                await FromBackupsAsync(backups, saves, ct).ConfigureAwait(false);
            }
        }

        var firstVersion = Math.Max(0, versions.FindIndex(version => version.Usable && !version.Incomplete));
        if (sets.Count == 0)
        {
            sets.Add(saves);
        }

        var discs = selected.Select(row => SaveNames.DiscIdOf(row.Folder)).ToList();
        var picked = Ordered(targets.Where(target => !IsSource(source, target)), discs);
        var open = picked.Where(target => target.CantTake is null).ToList();
        if (source is not null)
        {
            // One known to be incomplete is read too: a part the card never reads to its end is no save to copy, which is then said here.
            var unknown = saves.Where(save => save.Problem is null && save.Hash is null && (save.Row.Incomplete || open.Any(target => There(target, save.Row.Folder) is not null))).ToList();
            await ReadEachAsync(source, [.. unknown.Select(save => save.Row.Folder)], read => unknown.First(save => save.Row.Folder == read.Folder).Take(read.OrWhyPart(from.IsIncomplete)), progress, ct)
                .ConfigureAwait(false);
        }

        var theirs = new Dictionary<(CardTarget, string), SaveRead>();
        var unread = new List<CardTarget>();
        var readAgain = new List<CardTarget>();
        for (var at = 0; at < picked.Count; at++)
        {
            var target = picked[at];
            if (target.CantTake is not null)
            {
                continue;
            }

            // The saves there to tell from each version's (one folder for the backup picker's).
            var wanted = sets
                .SelectMany(set => set.Where(save => save.Problem is null && Rules(target, save) is null && There(target, save.Row.Folder) is { ContentHash: null } there && BackupProblem(there) is null))
                .Select(save => save.Row.Folder)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            try
            {
                await ReadEachAsync(target, wanted, read => theirs[(target, read.Folder)] = read.OrKnownPart(from.IsIncomplete), progress, ct).ConfigureAwait(false);
            }
            catch (CardReadFailedException failed) when (ReferenceEquals(failed.Card, target))
            {
                // H8: a card that can't be read now is listed with why, as one that can't take saves, and never picked;
                // the copy to the others goes on.
                var why = failed.InnerException ?? failed;
                picked[at] = Unreadable(target, why);
                unread.Add(picked[at]);

                // J4: one found swapped or taken out is read again once the job ends, so the list never keeps its old saves.
                if (why is CardChangedException or CardTakenOutException)
                {
                    readAgain.Add(picked[at]);
                }
            }
        }

        var viewsBy = sets.Select(set => picked.Select(target => ViewOf(target, set, theirs, from.IsIncomplete)).ToList()).ToList();
        var off = source is null || source.Card.Kind == CardKind.WholeBackup ? null : source.CantTake ?? OtherTab(source, selected);
        var check = source is null || source.Card.Kind == CardKind.WholeBackup
            ? null
            : new CardCheck(CardTexts.DeleteAfterBox(selected.Count, source.Card.Source.SentenceName), off is null, off);

        // Those of a card's saves known to be incomplete: the copies are no better. From a backup none is copied.
        List<string> incomplete = source is null || source.Card.Kind == CardKind.WholeBackup ? []
            : [.. saves.Where(save => save.Problem is null && (save.Row.Incomplete || (save.Hash is { } hash && from.IsIncomplete?.Invoke(hash) == true))).Select(save => save.Title)];

        // A move's body says once what both its cards need, the target's too, so its note doesn't. While PCSX2 runs, a
        // copy to its card says to leave that card out of its slots, as the busy line does, a move's body too; a PCSX2 card
        // that can't take the saves says why in its note alone.
        string Body(bool moving, CardTarget? to = null)
        {
            var toPcsx2 = to?.Card.Kind is CardKind.Pcsx2File or CardKind.Pcsx2Folder;
            var running = from.Pcsx2Running && !(toPcsx2 && to?.CantTake is not null);
            var body = source is null ? (versions.Count > 0 ? CardTexts.CopyChosenBackupBody : CardTexts.CopyFromBackupsBody(selected.Count))
                : source.Card.Kind == CardKind.WholeBackup ? CardTexts.CopyFromWholeBody(selected.Count)
                : CardTexts.CopyBody(selected.Count, source.Card.Source.SentenceName, source.Card.Kind, moving, to?.Card.Source.SentenceName, to?.Card.Kind, running, incomplete);
            return !moving && running && toPcsx2 ? body + " " + CardTexts.LeaveOutOfPcsx2Slots : body;
        }

        // On another game's OPL card, that the saves' game won't see them there, and how it gets its own;
        // only where Loadout knows which games use the card (an installed game's settings name it).
        string? OtherGame(CardTarget target)
        {
            if (target.Card.Kind is not (CardKind.OplOnHdd or CardKind.OplOnDrive) || target.Games.Count == 0)
            {
                return null;
            }

            var outside = discs.OfType<DiscId>().Where(disc => !target.Games.Contains(disc)).ToList();
            if (outside.Count == 0)
            {
                return null;
            }

            var games = outside.Distinct().ToList();
            // I2 and J1: the card's games as the card list names them, by the installed game's name first; the saves' games by
            // their titles; a game with no name whose save has a title is "the save's game", as that title may be none of the game's.
            var names = games.Select(disc => titleOf(disc) ?? InstalledName(disc) ?? (TitledSave(disc) ? null : CardTexts.TheGame(disc))).ToList();
            var give = games is [var only] && installed.Where(game => game.Id == only).ToList() is { Count: > 0 } mine && mine.TrueForAll(game => game.NamedCard is null) ? names[0] : null;
            // A card one game uses is named as the card list names it (a drive's card by the drive's own games,
            // which Copy to… isn't given); else each game as above, the installed game's name first.
            IReadOnlyList<string> users = target.Games is [_] && ListedName(target) is { } listed
                ? [listed]
                : [.. target.Games.Select(disc => InstalledName(disc) ?? titleOf(disc) ?? CardTexts.TheGame(disc))];
            return CardTexts.OtherGamesCard(users, names, outside.Count, give);
        }

        // The card list's name of an OPL card (CardNames.OplCard), its slot left out; null for its own file name, which the list
        // gives a card whose game it has no name for.
        static string? ListedName(CardTarget target)
        {
            var source = target.Card.Source;
            var own = source.FileStem.StartsWith("OPL ", StringComparison.Ordinal) ? source.FileStem[4..] : null;
            var name = source.Name.EndsWith(CardNames.SlotTwoSuffix, StringComparison.Ordinal) ? source.Name[..^CardNames.SlotTwoSuffix.Length] : source.Name;
            return string.IsNullOrWhiteSpace(name) || name == own || source.Name == own ? null : name;
        }

        // Whether a chosen save of the game has a title, not only its folder's name.
        bool TitledSave(DiscId disc) => saves.Where((save, at) => discs[at] == disc && save.Title != Bay.BayWire.NameText(save.Row.Folder)).Any();

        string? InstalledName(DiscId disc) =>
            installed.Where(game => game.Id == disc && !string.IsNullOrWhiteSpace(game.Title)).Select(game => game.Title).OrderBy(title => title, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault();

        CardView Show(int version, int option, bool box)
        {
            var moving = box && check is { Enabled: true };
            var title = moving ? CardTexts.MoveTitle(titles) : null;
            if (option < 0 || option >= picked.Count)
            {
                // The tick says whether the saves stay here, whatever card is chosen after it.
                return new CardView(
                    [],
                    picked.Count == 0 ? CardTexts.NoTargets : CardTexts.ChooseCardNote(discs.Distinct().Count()),
                    false,
                    false,
                    moving ? CardTexts.MoveConfirm : CardTexts.CopyConfirm,
                    title,
                    Body(moving),
                    moving ? CardQuestionKind.Warn : CardQuestionKind.Question,
                    moving);
            }

            var target = picked[option];
            var view = viewsBy[Math.Clamp(version, 0, viewsBy.Count - 1)][option];
            var (needed, free, perGame) = view.Room is { PerGame: true } room
                ? (room.NeededKb, room.FreeKb, true)
                : (view.NeededKb, target.Read.FreeKb ?? 0, false);
            var allThere = view.Writes.Count == 0 && view.Same.Count == selected.Count;
            var cantTake = target.CantTake ?? (view.Writes.Count == 0 && !allThere ? CardTexts.NoneGo(target.Card.Source.SentenceName, selected.Count) : null);

            // Ticked, with every save on the card picked already, the same, only the delete at the source is
            // left (backed up first, as any move's), never a dead end.
            var deletesOnly = moving && allThere && target.CantTake is null;
            var other = target.CantTake is null && !deletesOnly ? OtherGame(target) : null;

            // G4: the saves' KB as the list shows them while they fit; the room the write needs when they don't.
            var said = !perGame && needed <= free ? Math.Min(view.ShownKb, needed) : needed;
            var (note, warns) = deletesOnly
                ? (string.Empty, false)
                : CardTexts.CopyNote(
                    allThere ? view.Same.Count : view.Writes.Count,
                    Math.Max(0, said),
                    target.Card.Source.SentenceName,
                    target.Card.Kind,
                    free,
                    view.Replaces,
                    view.SavedLater,
                    cantTake,
                    allThere,
                    other,
                    perGame,
                    stay: !moving,
                    apart: view.Apart,
                    replaced: view.Replaced);
            var warn = (view.Replaces && target.CantTake is null) || moving || other is not null;

            // Top 1: Copy says so when what it replaces there is newer; ticked, it moves (call 8).
            var confirm = moving ? (deletesOnly ? CardTexts.DeleteFromConfirm(source!.Card.Source.SentenceName) : CardTexts.MoveConfirm)
                : view.SavedLater.Count > 0 && target.CantTake is null ? CardTexts.ReplaceNewerConfirm(view.SavedLater.Count)
                : CardTexts.CopyConfirm;
            return new CardView(
                unread.Contains(target) ? [] : view.Items,
                note,
                warns,
                target.CantTake is null && ((view.Writes.Count > 0 && needed <= free) || deletesOnly),
                confirm,
                title,
                deletesOnly ? CardTexts.MoveAllThereBody(selected.Count, source!.Card.Source.SentenceName, source.Card.Kind, target.Card.Source.SentenceName) : Body(moving, target),
                warn ? CardQuestionKind.Warn : CardQuestionKind.Question,
                warn);
        }

        CardChoice? ChoiceOf(int version, int option, bool box)
        {
            if (option < 0 || option >= picked.Count || version < 0 || version >= sets.Count || !Show(version, option, box).CanConfirm)
            {
                return null;
            }

            var view = viewsBy[version][option];
            return new CopyChoice(from, picked[option], view.Writes, box && check is { Enabled: true })
            {
                AlreadyThere = view.Same,
                Backup = versions.Count > 0 ? versions[version] : null,
            };
        }

        var first = Default(picked, discs, lastCopiedTo);
        var shown = Show(firstVersion, first, false);
        var question = CardTexts.CopyQuestion(titles, shown.Body ?? Body(false)) with
        {
            Confirm = shown.Confirm,
            Kind = shown.Kind,
            CancelIsDefault = shown.CancelIsDefault,
            Items = shown.Items,
            Note = shown.Note,
            NoteWarns = shown.NoteWarns,
            Picker = new CardPicker(CardTexts.ToPicker, [.. picked.Select(target => target.Option)], [.. picked.Select(target => target.CantTake is null)], first) { Placeholder = CardTexts.ChooseCard },
            Check = check,
            Show = (option, box) => Show(firstVersion, option, box),
            FirstPicker = versions.Count == 0
                ? null
                : new CardPicker(
                    CardTexts.BackupPicker,
                    BackupOptions(versions, (version, _, alike) => CardTexts.RestoreOption(version.Saved, version.Kb, asOnCard: false, version.IsFirst, alike ? version.Made : null) + (version.Incomplete ? CardTexts.MayBeIncompleteOption : string.Empty)),
                    [.. versions.Select(version => version.Usable && !version.Incomplete)],
                    firstVersion),
            ShowWith = versions.Count == 0 ? null : Show,
        };
        return new CopyPlan(question, picked, (option, box) => ChoiceOf(firstVersion, option, box), null, versions.Count == 0 ? null : ChoiceOf)
        {
            ReadAgain = readAgain,
        };
    }

    // One backup of a save of Backups on this PC as Copy to…'s backup picker copies it (call 1): the save's row with the
    // backup's size, saved time and hash, read for its files; why it can't go: the save's own reason (a part that starts the
    // PS2), one known to be incomplete, or a file changed since.
    private static Task<SourceSave> VersionAsync(SaveBackups backups, SourceSave save, SaveBackupRecord version, CancellationToken ct) => Task.Run(
        () =>
        {
            var row = save.Row with { Kb = version.Kb, Modified = version.Saved, ContentHash = version.ContentHash, Problem = null };
            var problem = CardRules.LeftOutOfBackup(row.Folder) ?? (version.Incomplete ? CardTexts.MayBeIncomplete : null);
            var each = new SourceSave(row, save.Title, problem, CardTexts.BackupChanged);
            if (problem is null)
            {
                try
                {
                    each.Take(new SaveRead(row.Folder, version.Usable ? backups.Read(version) : null, CardTexts.BackupChanged));
                }
                catch (InvalidDataException ex)
                {
                    each.Problem = ex.Message;
                }
            }

            return each;
        },
        ct);

    // The saves chosen, each with its title and why it can't be copied: a problem, a folder inside, a second of one folder,
    // and from Backups on this PC (no source) or a whole-card backup, a part that starts the PS2; from a whole-card backup,
    // a save known to be incomplete (by its hash, as incomplete tells it), as Restore… refuses its backup.
    private static List<SourceSave> Sources(CardTarget? source, IReadOnlyList<SaveRow> selected, Func<DiscId, string?> titleOf, Func<string, bool>? incomplete)
    {
        var backup = source is null || source.Card.Kind == CardKind.WholeBackup;
        var whole = source?.Card.Kind == CardKind.WholeBackup;
        var folders = new HashSet<string>(StringComparer.Ordinal);
        return
        [
            .. selected.Select(row => new SourceSave(
                row,
                SaveNames.Title(row, titleOf),
                row.Problem
                    ?? (row.HoldsFolder ? CardTexts.HoldsFolder : null)
                    ?? (backup ? CardRules.LeftOutOfBackup(row.Folder, source?.Read.Facts) : null)
                    ?? (whole && row.ContentHash is { } hash && incomplete?.Invoke(hash) == true ? CardTexts.MayBeIncomplete : null)
                    ?? (folders.Add(row.Folder) ? null : CardTexts.SameFolderTwice),
                source is null ? CardTexts.BackupChanged : CardTexts.NotASave)),
        ];
    }

    // From Backups on this PC: each save's newest backup, by its folder and hash, read for its files.
    private static Task FromBackupsAsync(SaveBackups backups, List<SourceSave> saves, CancellationToken ct) => Task.Run(
        () =>
        {
            var all = backups.AllSaves();
            foreach (var save in saves.Where(save => save.Problem is null))
            {
                ct.ThrowIfCancellationRequested();
                var newest = all.FirstOrDefault(each => each.Folder == save.Row.Folder
                    && (save.Row.ContentHash is null || string.Equals(each.Newest.ContentHash, save.Row.ContentHash, StringComparison.OrdinalIgnoreCase)));
                try
                {
                    save.Take(new SaveRead(save.Row.Folder, newest is null ? null : backups.Read(newest.Newest), null));
                }
                catch (InvalidDataException ex)
                {
                    save.Problem = ex.Message;
                }
            }
        },
        ct);

    // The targets in the picker's order: the OPL cards of the saves' own game first, those a game of every save uses, on the
    // PS2 then on drives, then the memory cards (by name), the other OPL cards on the PS2, on drives, then
    // PCSX2's, each group as given.
    private static List<CardTarget> Ordered(IEnumerable<CardTarget> targets, List<DiscId?> discs) =>
    [
        .. targets
            .OrderBy(target => target.Card.Kind switch
            {
                CardKind.OplOnHdd when Own(target, discs) => 0,
                CardKind.OplOnDrive when Own(target, discs) => 1,
                CardKind.Ps2Slot => 2,
                CardKind.OplOnHdd => 3,
                CardKind.OplOnDrive => 4,
                CardKind.Pcsx2File or CardKind.Pcsx2Folder => 5,
                _ => 6,
            })
            .ThenBy(target => target.Card.Kind == CardKind.Ps2Slot ? target.Card.Source.Name : string.Empty, StringComparer.Ordinal),
    ];

    // True for an OPL card the game of every save uses (each save's disc ID one of the card's games).
    private static bool Own(CardTarget target, List<DiscId?> discs) =>
        discs.Count > 0 && discs.TrueForAll(disc => disc is { } id && target.Games.Contains(id));

    // True for the OPL card made for the game of every save (SLUS_210.05_0.bin) which no installed game's settings name, as after the game's removal.
    private static bool Named(CardTarget target, List<DiscId?> discs) =>
        target.Games.Count == 0
        && target.Card.Source.FileStem is var stem && CardNames.GroupOf(stem.StartsWith("OPL ", StringComparison.Ordinal) ? stem[4..] : stem) is { } group
        && DiscId.TryParse(group, out var game) && discs.Count > 0 && discs.TrueForAll(disc => disc == game);

    // The source among the targets: the same card, whatever read either is frozen to,
    // or the same source but for a whole-card backup's own card.
    internal static bool IsSource(CardTarget? source, CardTarget target) =>
        source is not null
        && (ReferenceEquals(source.Card.Itself, target.Card.Itself) || (source.Card.Kind != CardKind.WholeBackup && source.Card.Source.Is(target.Card.Source)));

    // A target whose plan's read failed, as the picker lists it (H8): off with why, "Memory card 1 · can't be read right now"
    // and "Loadout couldn't read memory card 1: …"; a memory card taken out, "· no card" and M5's words; a drive's card whose
    // drive was taken out, "· USBSTICK (X:) was taken out" and M19's (J4).
    private static CardTarget Unreadable(CardTarget target, Exception why)
    {
        var card = target.Card.Source;
        return why switch
        {
            CardTakenOutException when card.Slot is not null => target with
            {
                Option = CardTexts.TargetOptionOff(card.Name, CardTexts.NotReadyWhy(CardState.NoCard)),
                CantTake = CardTexts.NotReady(card.SentenceName, CardState.NoCard, null),
            },
            CardTakenOutException { BeforeChange: true } when target.Card.Kind == CardKind.OplOnDrive => target with
            {
                Option = CardTexts.TargetOptionOff(card.Name, CardTexts.DriveTakenOutWhy(target.Drive ?? card.SentenceName)),
                CantTake = CardTexts.DriveTakenOutNote(target.Drive ?? card.SentenceName),
            },
            _ => target with
            {
                Option = CardTexts.TargetOptionOff(card.Name, CardTexts.CantBeReadNow),
                CantTake = CardTexts.CardNotRead(card.SentenceName, why),
            },
        };
    }

    // The picker's default among those that can take saves now: the card last copied to, where the saves' games can use it; the
    // first such card as the picker lists them (Ordered: the games' own OPL cards, then the memory cards). Where only other games' cards could
    // take them, none (-1): a save copied there, and deleted here after, would seem lost, so the person chooses. Where no card can, the first,
    // whose view says why.
    private static int Default(List<CardTarget> picked, List<DiscId?> discs, CardSource? lastCopiedTo)
    {
        int? Pick(Func<CardTarget, bool> rule) => picked.FindIndex(target => target.CantTake is null && rule(target)) is var at and >= 0 ? at : null;

        // A memory card and PCSX2's cards serve any game; an OPL card only the games whose settings name it, or, where no installed game's do, the
        // one OPL named its file for.
        bool Usable(CardTarget target) => target.Card.Kind is not (CardKind.OplOnHdd or CardKind.OplOnDrive) || Own(target, discs) || Named(target, discs);
        return (lastCopiedTo is null ? null : Pick(target => Usable(target) && target.Card.Source.Is(lastCopiedTo)))
            ?? Pick(Usable)
            ?? (Pick(_ => true) is null ? 0 : -1);
    }

    // Why the box is off for a folder another tab owns among those chosen, or null.
    private static string? OtherTab(CardTarget source, IReadOnlyList<SaveRow> selected) =>
        source.Read.Facts is { } facts
            ? selected.Select(row => CardRules.Lock(facts, row.Folder)).FirstOrDefault(lockOf => lockOf.Kind == SaveLockKind.OtherTab)?.DeleteOff
            : null;

    // Copy to… on one card: each save's item, by the rules and Land's verdict, and the room it needs.
    private static CopyView ViewOf(CardTarget target, List<SourceSave> saves, Dictionary<(CardTarget, string), SaveRead> theirs, Func<string, bool>? isIncomplete)
    {
        var items = new List<string>();
        var writes = new List<SaveRow>();
        var savedLater = new List<(string Title, DateTime There, DateTime Ours)>();
        var same = new List<SaveRow>();
        var needed = 0;
        var shown = 0;
        var added = 0;
        var replaced = 0;
        var apart = new List<string>();
        var sizes = new List<(string Folder, int Kb)>();
        foreach (var save in saves)
        {
            if (save.Problem is { } problem)
            {
                items.Add(CardTexts.LeftOutBecause(save.Title, problem));
                continue;
            }

            if (Rules(target, save) is { } leftOut)
            {
                items.Add(CardTexts.LeftOutItem(save.Title, leftOut));
                continue;
            }

            var item = CardTexts.SaveItem(save.Title, save.Row.Kb);
            var read = theirs.GetValueOrDefault((target, save.Row.Folder));
            var landing = Land(target, save.Row.Folder, save.Hash, save.Files, read);
            switch (landing.Verdict)
            {
                case Landing.New:
                    items.Add(item);
                    writes.Add(save.Row);
                    added++;
                    break;
                case Landing.Same:
                    items.Add(save.Title + CardTexts.AlreadyThere);
                    same.Add(save.Row);
                    break;
                case Landing.CantBackUp:
                    items.Add(CardTexts.LeftOutItem(save.Title, CardTexts.ThereNotBackedUpFor(read)));
                    break;
                default:
                    var newer = landing.There!.Modified > save.Row.Modified;
                    items.Add(item + Replaces(landing.There!, newer));
                    writes.Add(save.Row);
                    replaced++;
                    if (KnownIncomplete(landing.There!, read, isIncomplete))
                    {
                        apart.Add(save.Title);
                    }

                    if (newer)
                    {
                        savedLater.Add((save.Title, landing.There!.Modified!.Value, save.Row.Modified!.Value));
                    }

                    break;
            }

            needed += landing.Kb;
            if (landing.Verdict is Landing.New or Landing.Replaces)
            {
                sizes.Add((save.Row.Folder, CardRoom.SaveKb(save.Files)));
                shown += save.Row.Kb - (landing.There?.Kb ?? 0);
            }
        }

        return new CopyView(items, writes, replaced > 0, savedLater, needed + Root(target, added), same) { Room = FolderRoomOf(target, sizes), ShownKb = shown, Replaced = replaced, Apart = apart };
    }

    // Why the rules leave a save out on a card (" · left out: …"), or null; none for a card not read.
    private static string? Rules(CardTarget target, SourceSave save) =>
        target.Read.Facts is { } facts
            ? CardRules.LeftOut(facts, target.Card.Source.SentenceName, save.Row.Folder, [.. save.Files.Select(file => file.Name)], facts.Kind == CardKind.Ps2Slot)
            : null;

    // A save chosen for Copy to…: its row and title, why it can't be copied, its hash, and its files once known. A read that
    // gives neither a save nor a problem is left out for the source's reason (unread).
    private sealed class SourceSave(SaveRow row, string title, string? problem, string unread)
    {
        public SaveRow Row { get; } = row;

        public string Title { get; } = title;

        public string? Problem { get; set; } = problem;

        public string? Hash { get; set; } = row.ContentHash;

        public IReadOnlyList<(string Name, long Size)> Files { get; set; } = [.. row.Files.Select(file => (file.Name, file.Size))];

        // A read of the save: its contents' hash and files, or why it can't be copied.
        public void Take(SaveRead read)
        {
            if (read.Save is { } save)
            {
                Hash = save.ContentHash;
                Files = [.. save.Files.Select(file => (file.Name, (long)file.Data.Length))];
            }
            else
            {
                Problem = read.Problem ?? unread;
            }
        }
    }

    // What Copy to… does on one card: its items, the saves it writes, whether one is replaced, those there saved later, the
    // room it needs, and the saves there already, the same.
    private sealed record CopyView(
        IReadOnlyList<string> Items, IReadOnlyList<SaveRow> Writes, bool Replaces, IReadOnlyList<(string Title, DateTime There, DateTime Ours)> SavedLater, int NeededKb, IReadOnlyList<SaveRow> Same)
    {
        // How many saves it replaces, and those of them known to be incomplete, by title.
        public int Replaced { get; init; }

        public IReadOnlyList<string> Apart { get; init; } = [];

        // On PCSX2's folder card, its room as PCSX2 loads it for each game (F1); null on any other card.
        public Pcsx2FolderCard.FolderRoom? Room { get; init; }

        // G4: the KB the saves it writes take as the list shows them, less those of the saves they replace: what the note says
        // while they fit, the card's own clusters beside them (Loadout Bay's beside each write on a memory card, its root
        // folder's on a card image) counting only in whether they do.
        public int ShownKb { get; init; }
    }
}
