using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The selected card's toolbar and SAVE DETAILS: the three layouts, plain buttons
/// off with their reasons and never hidden, the middle's count or the reason a button is off (AppWarn for the whole card),
/// the locked selection (C16-1), M20's backup-first actions (C16-2), and SAVE DETAILS for one save, a locked row, several,
/// none, and a save of Backups on this PC.
/// </summary>
public sealed class SavePaneTests
{
    private const string Kh2 = "BASLUS-21005KH2S00";

    private const string Ffx = "BASLUS-20312FFX001";

    private const string Fmcb = "BAEXEC-SYSTEM";

    private static readonly DateTime Saved = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CardSource Slot1 = CardSource.OfSlot("c0ffee", 0);

    private static readonly Func<DiscId, string?> Titles = disc => disc.Canonical == "SLUS-21005" ? "Kingdom Hearts II" : null;

    [Fact]
    public void AnyCardHasItsFourButtonsAndAddFromAFileOffWithoutASelectionButAdd()
    {
        var view = SavePane.Of(Card(Ready()));

        Assert.Equal(SaveToolbarLayout.Card, view.Toolbar.Layout);
        Assert.Equal(
            [
                new CardCommandState(CardCommand.BackUp, "_Back up", CardTexts.BackUpTip, false, null),
                new CardCommandState(CardCommand.CopyTo, "Co_py to…", CardTexts.CopyToTip, false, null),
                new CardCommandState(CardCommand.Restore, "_Restore…", CardTexts.RestoreTip, false, null),
                new CardCommandState(CardCommand.Delete, "_Delete…", CardTexts.DeleteTip, false, null),
            ],
            view.Toolbar.Left);
        Assert.Equal(new CardCommandState(CardCommand.AddFromFile, "_Add from a file…", CardTexts.AddTip, true, null), view.Toolbar.Right);
        Assert.Equal(((string?)null, false), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn));
    }

    [Fact]
    public void OneSaveSelectedHasEveryButtonOnAndRestoreOnlyWithABackupThatDiffers()
    {
        var read = Ready();
        var row = Rows(read)[1];

        var differs = SavePane.Of(Card(read, [row], [Backup(Kh2, "other", Saved.AddDays(-1))])).Toolbar;
        Assert.All(differs.Left, button => Assert.True(button.IsEnabled));
        Assert.Null(differs.Middle);

        // The one backup is the save on the card, by its hash.
        var hashed = Rows(read with { Saves = [.. read.Saves.Select(save => save with { ContentHash = save.Folder == Kh2 ? "same" : null })] })[1];
        var same = SavePane.Of(Card(read, [hashed], [Backup(Kh2, "same", Saved, bytes: 1_000)])).Toolbar;
        Assert.Equal((false, "No backup of this save differs from the one on the card."), Restore(same));
        Assert.Equal((false, CardTexts.RestoreNoneDiffers), Restore(same));

        // No backup from this card (it may have one from another, as after a move) says so, as SAVE DETAILS does.
        Assert.Equal((false, "No backup from this card yet."), Restore(SavePane.Of(Card(read, [row], [])).Toolbar));

        // G6: a real card's save has no hash, and its saved time and size alone never say the bytes are the same: Restore…
        // reads the save before it judges.
        var sameTimeAndSize = SavePane.Of(Card(read, [row], [Backup(Kh2, "same", Saved, bytes: 1_000)]));
        Assert.Equal((true, (string?)null), Restore(sameTimeAndSize.Toolbar));
        Assert.True(sameTimeAndSize.Details.ShowsRestore);

        // A backup whose file changed since isn't offered.
        Assert.False(Restore(SavePane.Of(Card(read, [row], [Backup(Kh2, "changed", Saved.AddDays(-1)) with { Usable = false }])).Toolbar).IsEnabled);

        // While its backups are read.
        Assert.Equal((false, (string?)null), Restore(SavePane.Of(Card(read, [row], null)).Toolbar));
    }

    [Fact]
    public void RestoreIsOffWhenTheOnlyBackupThatDiffersMayBeIncomplete()
    {
        // A whole save copied over the part a cut copy left, whose backup is marked: no
        // dead end, and a reason of its own, as a backup does differ.
        const string Why = "The only other backup may be incomplete, so Loadout doesn't offer it.";
        var read = Ready();
        var hashed = Rows(read with { Saves = [.. read.Saves.Select(save => save with { ContentHash = save.Folder == Kh2 ? "whole" : null })] })[1];
        var part = Backup(Kh2, "part", Saved.AddDays(-1)) with { Incomplete = true };
        var whole = Backup(Kh2, "whole", Saved, bytes: 1_000) with { IsFirst = true };

        foreach (var backups in new SaveBackupRecord[][] { [part], [whole, part] })
        {
            var view = SavePane.Of(Card(read, [hashed], backups));
            Assert.Equal((false, Why), Restore(view.Toolbar));
            Assert.False(view.Details.ShowsRestore);
        }

        // Two of them.
        Assert.Equal(
            (false, "The other backups may be incomplete, so Loadout doesn't offer them."),
            Restore(SavePane.Of(Card(read, [hashed], [whole, part, Backup(Kh2, "part 2", Saved.AddDays(-2)) with { Incomplete = true }])).Toolbar));

        // The part itself is the save on the card: no backup differs, as before.
        var onCard = Rows(read with { Saves = [.. read.Saves.Select(save => save with { ContentHash = save.Folder == Kh2 ? "part" : null })] })[1];
        Assert.Equal((false, CardTexts.RestoreNoneDiffers), Restore(SavePane.Of(Card(read, [onCard], [part])).Toolbar));

        // A whole backup that differs keeps it on, also on a memory card, whose save has no hash; a marked one alone doesn't.
        Assert.True(Restore(SavePane.Of(Card(read, [hashed], [part, Backup(Kh2, "older", Saved.AddDays(-3))])).Toolbar).IsEnabled);
        Assert.True(Restore(SavePane.Of(Card(read, [Rows(read)[1]], [part, whole])).Toolbar).IsEnabled);
        Assert.Equal((false, Why), Restore(SavePane.Of(Card(read, [Rows(read)[1]], [part])).Toolbar));
    }

    [Fact]
    public void SeveralSelectedShowTheirCountAndKbAndRestoreWantsOne()
    {
        var read = Ready();
        var view = SavePane.Of(Card(read, [Rows(read)[1], Rows(read)[2]]));

        Assert.Equal(("2 selected · 596 KB", false), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn));
        Assert.Equal((false, "Select one save to choose which backup goes back."), Restore(view.Toolbar));
        Assert.True(view.Toolbar.Left.Single(button => button.Command == CardCommand.Delete).IsEnabled);
    }

    [Fact]
    public void ALockedRowSelectedKeepsCopyRestoreAndDeleteOffWithWhyButBackUpOn()
    {
        var read = Ready();
        var view = SavePane.Of(Card(read, [Rows(read)[0], Rows(read)[1]]));
        const string Why = "Free McBoot must stay on this card as it is. Leave it out of the selection.";

        Assert.Equal((true, (string?)null), State(view.Toolbar, CardCommand.BackUp));
        Assert.Equal((false, Why), State(view.Toolbar, CardCommand.CopyTo));
        Assert.Equal((false, Why), State(view.Toolbar, CardCommand.Restore));
        Assert.Equal((false, Why), State(view.Toolbar, CardCommand.Delete));
        Assert.Equal((Why, false), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn));
    }

    [Fact]
    public void AFolderAnotherTabOwnsCanBeCopiedButNotDeleted()
    {
        var read = Ready();
        var view = SavePane.Of(Card(read, [Rows(read)[3]]));
        const string Why = "OPL keeps its settings in this folder. The OPL's settings tab changes them.";

        Assert.True(State(view.Toolbar, CardCommand.CopyTo).IsEnabled);
        Assert.Equal((false, Why), State(view.Toolbar, CardCommand.Delete));
        Assert.Equal(Why, view.Toolbar.Middle);
    }

    [Fact]
    public void WhileTheSavesFolderCantBeUsedEveryBackupFirstActionIsOff()
    {
        var read = Ready();
        var view = SavePane.Of(Card(read, [Rows(read)[1]], [Backup(Kh2, "other", Saved.AddDays(-1))]) with { SavesFolderProblem = "Access is denied." });

        // Add from a file… too, with the one reason, in AppWarn as the whole card's.
        Assert.Equal((false, CardTexts.NoSavesFolder), State(view.Toolbar, CardCommand.BackUp));
        Assert.Equal((false, CardTexts.NoSavesFolder), State(view.Toolbar, CardCommand.Restore));
        Assert.Equal((false, CardTexts.NoSavesFolder), State(view.Toolbar, CardCommand.Delete));
        Assert.True(State(view.Toolbar, CardCommand.CopyTo).IsEnabled);
        Assert.Equal((false, CardTexts.NoSavesFolder), (view.Toolbar.Right!.IsEnabled, view.Toolbar.Right.Reason));
        Assert.Equal((CardTexts.NoSavesFolder, true), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn));

        // With nothing selected, the reason still shows.
        Assert.Equal(CardTexts.NoSavesFolder, SavePane.Of(Card(read) with { SavesFolderProblem = "Access is denied." }).Toolbar.Middle);
    }

    [Fact]
    public void AWholeCardThatCantBeChangedKeepsDeleteRestoreAndAddOffWithOneReasonInAppWarn()
    {
        var read = Ready() with { ReadOnlyReason = CardTexts.Pcsx2Running };
        var view = SavePane.Of(Card(read, [Rows(read)[1]], [Backup(Kh2, "other", Saved.AddDays(-1))]));

        Assert.Equal((true, (string?)null), State(view.Toolbar, CardCommand.BackUp));
        Assert.Equal((true, (string?)null), State(view.Toolbar, CardCommand.CopyTo));
        Assert.Equal((false, CardTexts.Pcsx2Running), State(view.Toolbar, CardCommand.Restore));
        Assert.Equal((false, CardTexts.Pcsx2Running), State(view.Toolbar, CardCommand.Delete));
        Assert.Equal((false, CardTexts.Pcsx2Running), (view.Toolbar.Right!.IsEnabled, view.Toolbar.Right.Reason));
        Assert.Equal((CardTexts.Pcsx2Running, true, true), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn, view.Toolbar.MiddleIsReason));
    }

    [Fact]
    public void APcsx2CardWhileItRunsLeavesItsReasonToTheHeadingAndAReasonIsntACount()
    {
        // M12's line under the heading says it, so the toolbar's middle doesn't again; the buttons keep
        // it as their tooltips. A count is told apart from a reason, which shows on a line of its own.
        var read = Ready() with { ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true };
        var input = Card(read, [Rows(read)[1]]) with { Kind = CardItemKind.Pcsx2, Card = new FakeCard(Slot1 with { Kind = CardSourceKind.Pcsx2 }, CardKind.Pcsx2File) };

        var view = SavePane.Of(input);

        Assert.Equal(((string?)null, false, false), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn, view.Toolbar.MiddleIsReason));
        Assert.Equal((false, CardTexts.Pcsx2Running), State(view.Toolbar, CardCommand.Delete));
        var two = SavePane.Of(input with { Selected = [Rows(read)[1], Rows(read)[2]] });
        Assert.Equal(("2 selected · 596 KB", false), (two.Toolbar.Middle, two.Toolbar.MiddleIsReason));

        // A lasting reason comes first in the read's reason: the toolbar says it, as it stays once PCSX2 is closed; a read that
        // gives no reason but that PCSX2 holds the card keeps every change off all the same.
        var lasting = SavePane.Of(input with { Read = read with { ReadOnlyReason = CardTexts.FilesDontAddUp } });
        Assert.Equal((CardTexts.FilesDontAddUp, true), (lasting.Toolbar.Middle, lasting.Toolbar.MiddleIsWarn));
        var held = SavePane.Of(input with { Read = read with { ReadOnlyReason = null } });
        Assert.Equal((false, CardTexts.Pcsx2Running), State(held.Toolbar, CardCommand.Delete));
        Assert.Equal((false, CardTexts.Pcsx2Running), (held.Toolbar.Right!.IsEnabled, held.Toolbar.Right.Reason));
    }

    [Fact]
    public void ACardBeingReadHasItsToolbarOffAndACardThatIsntReadyHasNone()
    {
        var reading = SavePane.Of(new SavePaneInput { Kind = CardItemKind.MemoryCard, Card = new FakeCard(Slot1, CardKind.Ps2Slot) });
        Assert.Equal(SaveToolbarLayout.Card, reading.Toolbar.Layout);
        Assert.All(reading.Toolbar.Left.Append(reading.Toolbar.Right!), button => Assert.Equal((false, CardTexts.Reading), (button.IsEnabled, button.Reason)));

        var noCard = new CardRead(CardState.NoCard, null, null, [], null, null, null);
        Assert.Equal(SaveToolbarLayout.None, SavePane.Of(Card(noCard)).Toolbar.Layout);
        Assert.Equal(SaveToolbarLayout.None, SavePane.Of(new SavePaneInput { Kind = CardItemKind.ThePs2 }).Toolbar.Layout);
        Assert.Equal(SaveToolbarLayout.None, SavePane.Of(new SavePaneInput { Kind = CardItemKind.Pcsx2 }).Toolbar.Layout);
    }

    [Fact]
    public void OplsCardThatOnlyARecordListsHasItsToolbarOffWithWhyInAppWarn()
    {
        var oplCard = new CardSource(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");
        var view = SavePane.Of(new SavePaneInput { Kind = CardItemKind.OplOnHdd, Card = new FakeCard(oplCard, CardKind.OplOnHdd), Missing = true });

        Assert.Equal(SaveToolbarLayout.Card, view.Toolbar.Layout);
        Assert.All(view.Toolbar.Left.Append(view.Toolbar.Right!), button => Assert.Equal((false, CardTexts.DriveNotPutRight), (button.IsEnabled, button.Reason)));
        Assert.Equal((CardTexts.DriveNotPutRight, true), (view.Toolbar.Middle, view.Toolbar.MiddleIsWarn));
    }

    [Fact]
    public void BackupsOnThisPcHaveRestoreCopyToAndDeleteBackups()
    {
        var known = BackupRow(Kh2, "KINGDOM HEARTS II", Slot1);
        var unknown = BackupRow(Ffx, "FFX Save 01", CardSource.Unknown);

        var none = SavePane.Of(Backups()).Toolbar;
        Assert.Equal(SaveToolbarLayout.Backups, none.Layout);
        Assert.Equal(
            [
                new CardCommandState(CardCommand.Restore, "_Restore…", CardTexts.RestoreTip, false, null),
                new CardCommandState(CardCommand.CopyTo, "Co_py to…", CardTexts.CopyToTip, false, null),
                new CardCommandState(CardCommand.DeleteBackups, "Delete _backups…", CardTexts.DeleteBackupsTip, false, null),
            ],
            none.Left);
        Assert.Null(none.Right);

        // G7: like every other button, it says what it does.
        Assert.Equal(
            "Deletes every backup of the selected saves from this PC, for good. The saves on their cards stay as they are.",
            CardTexts.DeleteBackupsTip);

        var one = SavePane.Of(Backups(known)).Toolbar;
        Assert.All(one.Left, button => Assert.True(button.IsEnabled));

        var fromUnknown = SavePane.Of(Backups(unknown)).Toolbar;
        Assert.Equal((false, CardTexts.RestoreSourceUnknown), State(fromUnknown, CardCommand.Restore));
        Assert.Equal(CardTexts.RestoreSourceUnknown, fromUnknown.Middle);

        // A save with no whole backup: its question would have nothing to choose.
        var part = SaveList.OfBackups([new BackedUpSave(Kh2, "KINGDOM HEARTS II", Slot1, Backup(Kh2, "part", Saved) with { Incomplete = true }, 1)])[0];
        var parts = SaveList.OfBackups([new BackedUpSave(Kh2, "KINGDOM HEARTS II", Slot1, Backup(Kh2, "part", Saved) with { Incomplete = true }, 2)])[0];
        Assert.Equal((false, "The only other backup may be incomplete, so Loadout doesn't offer it."), State(SavePane.Of(Backups(part)).Toolbar, CardCommand.Restore));
        Assert.Equal((false, "The other backups may be incomplete, so Loadout doesn't offer them."), State(SavePane.Of(Backups(parts)).Toolbar, CardCommand.Restore));
        Assert.True(State(SavePane.Of(Backups(part)).Toolbar, CardCommand.DeleteBackups).IsEnabled);

        // Nor does SAVE DETAILS offer it.
        Assert.False(SavePane.Of(Backups(part)).Details.ShowsRestore);
        Assert.True(SavePane.Of(Backups(known)).Details.ShowsRestore);

        var two = SavePane.Of(Backups(known, unknown)).Toolbar;
        Assert.Equal("2 selected", two.Middle);
        Assert.Equal((false, CardTexts.RestoreOneSave), State(two, CardCommand.Restore));
        Assert.True(State(two, CardCommand.DeleteBackups).IsEnabled);
    }

    [Fact]
    public void ExportIsInTheMenuOfEveryListOnWheneverBackUpIs()
    {
        // No button of the toolbar; on and off as Back up is, with its reasons, a locked row and a
        // save that can't be read alike (the job names what it leaves out).
        const string Tip = "Saves each selected save as a .psu file where you choose, to keep or to share. It isn't a backup: Backups on this PC doesn't list it.";
        var read = Ready();
        var on = new CardCommandState(CardCommand.Export, "_Export…", Tip, true, null);
        Assert.Equal(on, Export(SavePane.Of(Card(read, [Rows(read)[1]]))));
        Assert.DoesNotContain(SavePane.Of(Card(read, [Rows(read)[1]])).Toolbar.Left, button => button.Command == CardCommand.Export);

        SavePaneInput[] inputs =
        [
            Card(read), Card(read, [Rows(read)[0]]), Card(read, [Rows(read)[1], Rows(read)[3]]), Card(read, [Rows(read)[1]]) with { SavesFolderProblem = "No folder." },
            Card(read, [Rows(read)[1]]) with { Busy = CardTexts.WaitForPage }, Card(read with { ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true }, [Rows(read)[1]]),
            new SavePaneInput { Kind = CardItemKind.MemoryCard, Card = new FakeCard(Slot1, CardKind.Ps2Slot) },
            new SavePaneInput { Kind = CardItemKind.OplOnHdd, Card = new FakeCard(Slot1, CardKind.OplOnHdd), Missing = true },
        ];
        foreach (var view in inputs.Select(SavePane.Of))
        {
            var backUp = view.Toolbar.Left.Single(button => button.Command == CardCommand.BackUp);
            Assert.Equal((backUp.IsEnabled, backUp.Reason), (Export(view).IsEnabled, Export(view).Reason));
        }

        // Backups on this PC and a whole-card backup have no Back up: on with a selection, also a locked part, off while a job runs.
        var whole = new SavePaneInput { Kind = CardItemKind.WholeCard, Card = new FakeCard(Slot1, CardKind.WholeBackup), Read = read with { ReadOnlyReason = CardTexts.WholeBackup }, TitleOf = Titles };
        foreach (var (none, some) in new[]
                 {
                     (Backups(), Backups(BackupRow(Kh2, "KINGDOM HEARTS II", Slot1), BackupRow(Fmcb, "Free McBoot", Slot1))), (whole, whole with { Selected = [Rows(read)[0], Rows(read)[1]] }),
                 })
        {
            Assert.Equal(on with { IsEnabled = false }, Export(SavePane.Of(none)));
            Assert.Equal(on, Export(SavePane.Of(some)));
            Assert.Equal((false, CardTexts.WaitForPage), (Export(SavePane.Of(some with { Busy = CardTexts.WaitForPage })).IsEnabled, Export(SavePane.Of(some with { Busy = CardTexts.WaitForPage })).Reason));
        }

        // No list, no menu: the saves folder that can't be opened, and a card that isn't ready.
        Assert.Empty(SavePane.Of(Backups() with { SavesFolderProblem = "No folder." }).MenuOnly);
        Assert.Empty(SavePane.Of(Card(new CardRead(CardState.NoCard, null, null, [], null, null, null))).MenuOnly);
    }

    [Fact]
    public void KeepABackupIsInTheMenuOfOneSaveThatHasBackups()
    {
        // On a card, the save's own backups from that card; off with why while none can be kept for good.
        static CardCommandState? Keep(SavePaneView view) => view.MenuOnly.SingleOrDefault(item => item.Command == CardCommand.KeepBackup);
        var read = Ready();
        var first = Backup(Kh2, "first", Saved.AddDays(-9)) with { IsFirst = true };
        var other = Backup(Kh2, "other", Saved.AddDays(-1));
        var on = new CardCommandState(CardCommand.KeepBackup, "_Keep a backup…", "Chooses a backup of this save that Loadout never deletes by itself, or lets one go again.", true, null);
        Assert.Equal(on, Keep(SavePane.Of(Card(read, [Rows(read)[1]], [other, first]))));
        Assert.Equal(on, Keep(SavePane.Of(Card(read, [Rows(read)[1]], [other with { Kept = true }, first]))));
        Assert.Equal(on with { IsEnabled = false, Reason = "The oldest backup is always kept." }, Keep(SavePane.Of(Card(read, [Rows(read)[1]], [first]))));
        Assert.Equal((false, "This backup may be incomplete."), Keep(SavePane.Of(Card(read, [Rows(read)[1]], [other with { Incomplete = true }]))) is { } part ? (part.IsEnabled, part.Reason) : default);
        Assert.Equal((false, CardTexts.WaitForPage), Keep(SavePane.Of(Card(read, [Rows(read)[1]], [other, first]) with { Busy = CardTexts.WaitForPage })) is { } busy ? (busy.IsEnabled, busy.Reason) : default);

        // Not there without backups, while they are read, with several saves or none, nor on a whole-card backup.
        Assert.Null(Keep(SavePane.Of(Card(read, [Rows(read)[1]], []))));
        Assert.Null(Keep(SavePane.Of(Card(read, [Rows(read)[1]], null))));
        Assert.Null(Keep(SavePane.Of(Card(read, [Rows(read)[1], Rows(read)[2]], [other, first]))));
        Assert.Null(Keep(SavePane.Of(Card(read))));
        Assert.Null(Keep(SavePane.Of(Card(read, [Rows(read)[1]], [other, first]) with { Kind = CardItemKind.WholeCard, Card = new FakeCard(Slot1, CardKind.WholeBackup) })));

        // Backups on this PC: one save selected, by what its listing found.
        var row = BackupRow(Kh2, "KINGDOM HEARTS II", Slot1, 4);
        Assert.Equal(on, Keep(SavePane.Of(Backups(row))));
        var alone = row with { Backup = row.Backup! with { KeepOff = CardTexts.KeepOldest } };
        Assert.Equal((false, CardTexts.KeepOldest), Keep(SavePane.Of(Backups(alone))) is { } off ? (off.IsEnabled, off.Reason) : default);
        Assert.Null(Keep(SavePane.Of(Backups(row, BackupRow(Ffx, "FFX", Slot1)))));
        Assert.Null(Keep(SavePane.Of(Backups())));
    }

    // Show in Files: a save on a memory card in the PS2, one at a time; OPL's game card on its hard disk whatever is selected, as the card is one file.
    [Fact]
    public void ShowInFilesIsForWhatIsOnThePs2()
    {
        static bool Has(SavePaneInput input) => SavePane.Of(input).MenuOnly.Any(item => item is { Command: CardCommand.ShowInFiles, IsEnabled: true, Label: "_Show in Files" });
        var read = Ready();
        var one = Card(read);
        Assert.False(Has(one));
        Assert.True(Has(one with { Selected = [Rows(read)[1]] }));
        Assert.False(Has(one with { Selected = [Rows(read)[1], Rows(read)[2]] }));
        Assert.True(Has(one with { Kind = CardItemKind.OplOnHdd }));
        Assert.False(Has(one with { Kind = CardItemKind.OplOnHdd, Missing = true }));
        foreach (var kind in new[] { CardItemKind.OplOnDrive, CardItemKind.Pcsx2, CardItemKind.WholeCard })
        {
            Assert.False(Has(one with { Kind = kind, Selected = [Rows(read)[1]] }));
        }
    }

    private static CardCommandState Export(SavePaneView view) => view.MenuOnly.Single(item => item.Command == CardCommand.Export);

    [Fact]
    public void ALockedPartOnBackupsOnThisPcGoesOnNoCard()
    {
        var view = SavePane.Of(Backups(BackupRow(Fmcb, "Free McBoot", Slot1), BackupRow(Kh2, "KINGDOM HEARTS II", Slot1))).Toolbar;
        const string Why = "Free McBoot stays on this PC: Loadout never puts files that start the PS2 on a card. Leave it out of the selection.";

        Assert.Equal((false, Why), State(view, CardCommand.CopyTo));
        Assert.Equal((false, Why), State(view, CardCommand.Restore));
        Assert.True(State(view, CardCommand.DeleteBackups).IsEnabled);
        Assert.Equal(Why, view.Middle);
    }

    [Fact]
    public void AWholeCardBackupsLinksToolbarAndShowAllEachHaveTheirOwnAccessKey()
    {
        // With a filter that matched nothing, Alt+S only moved the keyboard between Show in folder and Show all.
        var read = Ready() with { ReadOnlyReason = CardTexts.WholeBackup };
        var whole = new SavePaneInput { Kind = CardItemKind.WholeCard, Card = new FakeCard(Slot1, CardKind.WholeBackup), Read = read, TitleOf = Titles };
        var record = new WholeCardRecord(@"C:\PS2 Saves\Whole cards\Memory card 1 · 2026-11-27 14.05.ps2", "Memory card 1", DateTimeOffset.Now, 2, WholeCardReason.Asked, CardSource.OfSlot("c0ffee", 0), null);

        // One of OPL's card has Put it back… too.
        record = record with { Source = Loadout.Bay.BayMemoryCards.SourceOf("c0ffee", "SLUS_210.05_0", "Kingdom Hearts II") };
        var pane = CardPane.Of(new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Kingdom Hearts II, 27 Nov 2026", WholeCard = record });
        Assert.Contains(CardTexts.PutCardBackItem, pane.Links.Select(link => link.Label));

        foreach (var selected in new IReadOnlyList<SaveListRow>[] { [], [Rows(read)[0]] })
        {
            var view = SavePane.Of(whole with { Selected = selected });
            List<string> labels =
            [
                .. pane.Links.Select(link => link.Label),
                .. view.Toolbar.Left.Select(button => button.Label),
                .. view.Toolbar.Right is { } right ? new[] { right.Label } : [],
                CardTexts.ShowAllLink,
                CardTexts.ShowTheBackupsButton,
            ];
            Assert.Contains(CardTexts.ShowInFolderLink, labels);
            var keys = labels.Select(QuestionKeys.Of).OfType<char>().ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
    }

    [Fact]
    public void AWholeCardBackupHasCopyToAloneOffForALockedRow()
    {
        var read = Ready() with { ReadOnlyReason = CardTexts.WholeBackup };
        var whole = new SavePaneInput { Kind = CardItemKind.WholeCard, Card = new FakeCard(Slot1, CardKind.WholeBackup), Read = read, TitleOf = Titles };

        var one = SavePane.Of(whole with { Selected = [Rows(read)[1]] }).Toolbar;
        Assert.Equal(SaveToolbarLayout.WholeCard, one.Layout);
        Assert.Equal(new CardCommandState(CardCommand.CopyTo, "Co_py to…", CardTexts.CopyToTip, true, null), Assert.Single(one.Left));
        Assert.Equal(((string?)null, false), (one.Middle, one.MiddleIsWarn));

        // C16-1: a locked row keeps Copy to… off, as the toolbar's rule says.
        var locked = SavePane.Of(whole with { Selected = [Rows(read)[0], Rows(read)[1]] }).Toolbar;
        Assert.Equal((false, "Free McBoot must stay on this card as it is. Leave it out of the selection."), State(locked, CardCommand.CopyTo));

        Assert.Equal("2 selected", SavePane.Of(whole with { Selected = [Rows(read)[1], Rows(read)[2]] }).Toolbar.Middle);
    }

    // On a real card the icon comes seconds after the save is selected: its background alone looked like a broken picture.
    [Theory]
    [InlineData(SaveDetailsKind.One, true, SaveDetailsPicture.Icon)]
    [InlineData(SaveDetailsKind.One, false, SaveDetailsPicture.PlainCard)]
    [InlineData(SaveDetailsKind.Locked, true, SaveDetailsPicture.Icon)]
    [InlineData(SaveDetailsKind.Locked, false, SaveDetailsPicture.PlainCard)]
    [InlineData(SaveDetailsKind.Several, false, SaveDetailsPicture.None)]
    [InlineData(SaveDetailsKind.None, false, SaveDetailsPicture.None)]
    public void TheIconsBackgroundShowsOnlyWithTheIcon(SaveDetailsKind kind, bool iconThere, SaveDetailsPicture shown) =>
        Assert.Equal(shown, new SaveDetailsView(kind, "KINGDOM HEARTS II", null, [], null, null, false, false).PictureWith(iconThere));

    [Fact]
    public void SaveDetailsOfOneSaveShowItsTitleGameSizeFolderAndBackups()
    {
        var read = Ready();
        var row = Rows(read)[1];

        var details = SavePane.Of(Card(read, [row], [Backup(Kh2, "newer", Saved.AddDays(-1)), Backup(Kh2, "older", Saved.AddDays(-3)) with { IsFirst = true }])).Details;

        Assert.Equal((SaveDetailsKind.One, "KINGDOM HEARTS II", "System Data", (string?)null), (details.Kind, details.Title, details.Title2, details.Reason));
        Assert.Equal(
            [
                "Kingdom Hearts II · SLUS-21005",
                "184 KB · saved " + CardTexts.When(Saved) + " · folder " + Kh2,
                "2 backups on this PC, the newest saved " + CardTexts.When(Saved.AddDays(-1)),
            ],
            details.Lines);
        Assert.Equal((true, true), (details.ShowsBackups, details.ShowsRestore));
        Assert.Same(row.Row!.Sys, details.Sys);

        var none = SavePane.Of(Card(read, [row], [])).Details;
        Assert.Equal("No backup from this card yet: Back up makes one.", none.Lines[^1]);
        Assert.Equal((false, false), (none.ShowsBackups, none.ShowsRestore));

        // While its backups are read, no line for them yet.
        Assert.Equal(2, SavePane.Of(Card(read, [row], null)).Details.Lines.Count);
    }

    [Fact]
    public void SaveDetailsOfALockedRowGiveItsReasonInFullAndKeepTheBackupsLine()
    {
        var read = Ready();
        var details = SavePane.Of(Card(read, [Rows(read)[0]], [Backup(Fmcb, "fmcb", Saved.AddDays(-1))])).Details;

        Assert.Equal((SaveDetailsKind.Locked, "Free McBoot"), (details.Kind, details.Title));
        Assert.Equal("FreeMcBoot starts the PS2 from this card, so Loadout never changes, moves or deletes it. It's copied to this PC with the card.", details.Reason);
        Assert.Equal(["1 backup on this PC, saved " + CardTexts.When(Saved.AddDays(-1))], details.Lines);
        Assert.Equal((true, false), (details.ShowsBackups, details.ShowsRestore));
    }

    [Fact]
    public void SaveDetailsSayBackUpMakesOneOnlyWhereBackUpCanMakeIt()
    {
        // A saves folder that can't be used keeps Back up off, so it doesn't say Back up makes one; a save of its own with no
        // backup does, and a locked row too, as Back up works on it.
        var read = Ready();
        Assert.Equal(["No backup from this card yet: Back up makes one."], SavePane.Of(Card(read, [Rows(read)[0]], [])).Details.Lines);
        Assert.Equal("No backup from this card yet.", SavePane.Of(Card(read, [Rows(read)[1]], []) with { SavesFolderProblem = "No folder." }).Details.Lines[^1]);
        Assert.Equal("No backup from this card yet: Back up makes one.", SavePane.Of(Card(read, [Rows(read)[1]], [])).Details.Lines[^1]);
    }

    [Fact]
    public void SaveDetailsSayABackupKeptApartMayBeIncomplete()
    {
        // A save known to be incomplete is backed up marked so, kept apart, and SAVE DETAILS
        // says so of the newest backup when it is one.
        var read = Ready();
        var row = Rows(read)[1];
        var part = Backup(Kh2, "part", Saved) with { Incomplete = true };
        Assert.Equal(
            "1 backup on this PC, saved " + CardTexts.When(Saved) + "; it may be incomplete, so Restore… won't use it",
            SavePane.Of(Card(read, [row], [part])).Details.Lines[^1]);
        Assert.Equal(
            "2 backups on this PC, the newest saved " + CardTexts.When(Saved) + "; that one may be incomplete, so Restore… won't use it",
            SavePane.Of(Card(read, [row], [part, Backup(Kh2, "whole", Saved.AddDays(-1)) with { IsFirst = true }])).Details.Lines[^1]);

        // A whole backup newer than it is told as before.
        Assert.Equal(
            "2 backups on this PC, the newest saved " + CardTexts.When(Saved.AddDays(1)),
            SavePane.Of(Card(read, [row], [part, Backup(Kh2, "whole", Saved.AddDays(1)) with { Made = new DateTimeOffset(Saved.AddDays(1)) }])).Details.Lines[^1]);

        // On Backups on this PC, a save whose only backups are kept apart says so too.
        var backedUp = SaveList.OfBackups([new BackedUpSave(Kh2, "KINGDOM HEARTS II", Slot1, part with { Title = "KINGDOM HEARTS II" }, 1)])[0];
        Assert.Equal("1 backup on this PC, saved " + CardTexts.When(Saved) + "; it may be incomplete, so Restore… won't use it", SavePane.Of(Backups(backedUp)).Details.Lines[^1]);
    }

    // In a window lower than 800, SAVE DETAILS is three lines high: the save's name on one, its folder's line
    // and its backups', then its game's; by the window's height alone.
    [Fact]
    public void ALowWindowsSaveDetailsHaveTheNameTheFolderAndTheBackupsFirst()
    {
        Assert.Equal(
            (true, true, false, false, false),
            (SaveDetailsRoom.IsLow(640), SaveDetailsRoom.IsLow(799.4), SaveDetailsRoom.IsLow(799.6), SaveDetailsRoom.IsLow(800), SaveDetailsRoom.IsLow(1080)));
        Assert.Equal((96.0, 200.0), (SaveDetailsRoom.LowHeight, SaveDetailsRoom.Height));

        var read = Ready();
        var row = Rows(read)[1];
        var details = SavePane.Of(Card(read, [row], [Backup(Kh2, "x", Saved)])).Details;
        Assert.Equal([row.Name, "Folder " + Kh2, details.Lines[2], details.Lines[0]], details.Low);
        Assert.StartsWith("1 backup on this PC", details.Low[2], StringComparison.Ordinal);

        // A locked one: why, then its backups. Several, and none: what the panel says of them.
        var locked = Rows(read).Single(each => each.IsLocked);
        details = SavePane.Of(Card(read, [locked], [])).Details;
        Assert.Equal([locked.Name, details.Reason!, details.Lines[0]], details.Low);
        details = SavePane.Of(Card(read, [Rows(read)[1], Rows(read)[2]])).Details;
        Assert.Equal([details.Title, details.Lines[0]], details.Low);
        Assert.Equal(["Select a save to see it here."], SavePane.Of(Card(read)).Details.Low);

        // On Backups on this PC, where it came from stands for its folder.
        details = SavePane.Of(Backups(BackupRow(Kh2, "KINGDOM HEARTS II", Slot1))).Details;
        Assert.Equal(["KINGDOM HEARTS II", "From memory card 1 of the PS2", details.Lines[^1], "Kingdom Hearts II · SLUS-21005"], details.Low);
    }

    // Which change "Leave it as it is…" is of, in AppWarn under the toolbar, beside any reason of the buttons'.
    [Fact]
    public void AChangeThatWaitsIsNamedUnderTheToolbar()
    {
        static CardJobRecord Waits(CardJobKind kind, string title) => new(0, kind, Slot1, string.Empty, "LOADOUT-44", title, false, null, null, null, [], [], DateTimeOffset.UnixEpoch);
        var read = Ready();
        string? Note(params CardJobRecord[] waiting) => SavePane.Of(Card(read) with { Waiting = waiting }).Toolbar.Note;

        Assert.Null(Note());
        Assert.Equal("A change to Loadout test 44 didn't finish, so it may be incomplete.", Note(Waits(CardJobKind.WriteRealCard, "Loadout test 44")));
        Assert.Equal(
            "Changes to Loadout test 44 and Loadout test 45 didn't finish, so they may be incomplete.",
            Note(Waits(CardJobKind.DeleteRealCard, "Loadout test 44"), Waits(CardJobKind.WriteRealCard, "Loadout test 45")));
        Assert.Equal("A change to Loadout test 44 didn't finish, so it may be incomplete.", Note(Waits(CardJobKind.DeleteRealCard, "Loadout test 44"), Waits(CardJobKind.WriteRealCard, "Loadout test 44")));
        Assert.Equal("Formatting this card didn't finish, and Loadout can't tell what it left.", Note(Waits(CardJobKind.FormatRealCard, string.Empty)));

        // A locked row selected keeps its reason beside it.
        var locked = SavePane.Of(Card(read, [Rows(read).Single(each => each.IsLocked)], []) with { Waiting = [Waits(CardJobKind.WriteRealCard, "Loadout test 44")] }).Toolbar;
        Assert.NotNull(locked.Note);
        Assert.True(locked.MiddleIsReason);
    }

    [Fact]
    public void SaveDetailsOfSeveralAndOfNone()
    {
        var read = Ready();
        var several = SavePane.Of(Card(read, [Rows(read)[1], Rows(read)[2], Rows(read)[3]])).Details;
        Assert.Equal((SaveDetailsKind.Several, "3 saves · 599 KB"), (several.Kind, several.Title));
        Assert.Equal(["Back up, Copy to… and Delete… work on all of them."], several.Lines);
        Assert.Equal((false, false), (several.ShowsBackups, several.ShowsRestore));

        var none = SavePane.Of(Card(read)).Details;
        Assert.Equal((SaveDetailsKind.None, string.Empty), (none.Kind, none.Title));
        Assert.Equal(["Select a save to see it here."], none.Lines);

        Assert.Equal([CardTexts.DetailsSeveralWorkBackups], SavePane.Of(Backups(BackupRow(Kh2, "KINGDOM HEARTS II", Slot1), BackupRow(Ffx, "FFX", Slot1))).Details.Lines);
    }

    [Fact]
    public void SaveDetailsOfSeveralWithALockedOneSayWhatWorks()
    {
        var read = Ready();
        var card = SavePane.Of(Card(read, [Rows(read)[0], Rows(read)[1]])).Details;
        Assert.Equal((SaveDetailsKind.Several, "2 saves · 1.7 MB"), (card.Kind, card.Title));
        Assert.Equal(["Back up works on all of them. Copy to… and Delete… work once the locked ones are left out."], card.Lines);

        var wholeRead = read with { ReadOnlyReason = CardTexts.WholeBackup };
        var whole = new SavePaneInput { Kind = CardItemKind.WholeCard, Card = new FakeCard(Slot1, CardKind.WholeBackup), Read = wholeRead, TitleOf = Titles };
        Assert.Equal(
            ["Copy to… works once the locked ones are left out."],
            SavePane.Of(whole with { Selected = [Rows(wholeRead)[0], Rows(wholeRead)[1]] }).Details.Lines);

        Assert.Equal(
            ["Delete backups… works on all of them. Copy to… works once the locked ones are left out."],
            SavePane.Of(Backups(BackupRow(Fmcb, "Free McBoot", Slot1), BackupRow(Kh2, "KINGDOM HEARTS II", Slot1))).Details.Lines);
    }

    [Fact]
    public void SaveDetailsOfABackedUpSaveSayWhichCardItCameFrom()
    {
        var details = SavePane.Of(Backups(BackupRow(Kh2, "KINGDOM HEARTS II System Data", Slot1, count: 5))).Details;

        Assert.Equal((SaveDetailsKind.One, "KINGDOM HEARTS II System Data"), (details.Kind, details.Title));
        Assert.Equal(
            ["Kingdom Hearts II · SLUS-21005", "From memory card 1 of the PS2", "5 backups on this PC, the newest saved " + CardTexts.When(Saved)],
            details.Lines);
        Assert.Equal((true, true), (details.ShowsBackups, details.ShowsRestore));

        var unknown = SavePane.Of(Backups(BackupRow(Kh2, "KINGDOM HEARTS II", CardSource.Unknown))).Details;
        Assert.Equal("From a card Loadout doesn't know", unknown.Lines[1]);
        Assert.False(unknown.ShowsRestore);
    }

    [Fact]
    public void WhilePs2SetupRunsSomethingEveryButtonIsOffWithWhyAndTheSelectionStays()
    {
        // A card job runs (M22), or the page reads or saves: every button is off with why, the selection's count stays.
        var read = Ready();
        var rows = new[] { Rows(read)[1], Rows(read)[2] };
        var card = SavePane.Of(Card(read, rows) with { Busy = CardTexts.WaitForPage }).Toolbar;
        Assert.All(card.Left, button => Assert.Equal((false, CardTexts.WaitForPage), (button.IsEnabled, button.Reason)));
        Assert.Equal((false, CardTexts.WaitForPage), (card.Right!.IsEnabled, card.Right.Reason));
        Assert.Equal("2 selected · 596 KB", card.Middle);

        // With nothing selected, as before: off without a reason, but Add from a file….
        var none = SavePane.Of(Card(read) with { Busy = CardTexts.WaitForPage }).Toolbar;
        Assert.All(none.Left, button => Assert.Equal((false, (string?)null), (button.IsEnabled, button.Reason)));
        Assert.Equal((false, CardTexts.WaitForPage), (none.Right!.IsEnabled, none.Right.Reason));

        // Backups on this PC and a whole-card backup alike.
        var backups = SavePane.Of(Backups(BackupRow(Kh2, "KINGDOM HEARTS II", Slot1)) with { Busy = CardTexts.WaitForPage }).Toolbar;
        Assert.All(backups.Left, button => Assert.Equal((false, CardTexts.WaitForPage), (button.IsEnabled, button.Reason)));
        var whole = SavePane.Of(Card(read, [Rows(read)[1]]) with { Kind = CardItemKind.WholeCard, Busy = CardTexts.WaitForPage }).Toolbar;
        Assert.Equal((false, CardTexts.WaitForPage), State(whole, CardCommand.CopyTo));

        // Once it is done, as before.
        Assert.All(SavePane.Of(Card(read, rows)).Toolbar.Left.Where(button => button.Command != CardCommand.Restore), button => Assert.True(button.IsEnabled));
    }

    private static (bool IsEnabled, string? Reason) Restore(SaveToolbarView toolbar) => State(toolbar, CardCommand.Restore);

    private static (bool IsEnabled, string? Reason) State(SaveToolbarView toolbar, CardCommand command)
    {
        var button = toolbar.Left.Single(button => button.Command == command);
        return (button.IsEnabled, button.Reason);
    }

    // FreeMcBoot's folder (locked), KINGDOM HEARTS II (184 KB), FINAL FANTASY X (412 KB) and OPL's settings (3 KB), on
    // memory card 1 with FreeMcBoot.
    private static CardRead Ready() => new(
        CardState.Ready,
        3_412,
        8_000,
        [
            Row(Fmcb, "Free McBoot", string.Empty, 1_520),
            Row(Kh2, "KINGDOM HEARTS II", "System Data", 184),
            Row(Ffx, "FINAL FANTASY X", string.Empty, 412),
            Row("OPL", "Open PS2 Loader", string.Empty, 3),
        ],
        new CardFacts(
            CardKind.Ps2Slot,
            0,
            new[] { Fmcb, Kh2, Ffx, "OPL" }.ToDictionary(folder => folder, _ => (IReadOnlyList<string>)["icon.sys"], StringComparer.Ordinal),
            [],
            [],
            [],
            ["FreeMcBoot"],
            false),
        null,
        null);

    private static SaveRow Row(string folder, string line1, string line2, int kb) => new(
        folder,
        IconSys.Parse(IconFixtures.StillSys())! with { Line1 = line1, Line2 = line2 },
        kb,
        Saved,
        [new SaveRowFile("icon.sys", 964, Saved), new SaveRowFile("list.ico", 36, Saved)],
        null);

    private static IReadOnlyList<SaveListRow> Rows(CardRead read) => SaveList.OfCard(read, CardKind.Ps2Slot, Titles);

    private static SavePaneInput Card(CardRead read, IReadOnlyList<SaveListRow>? selected = null, IReadOnlyList<SaveBackupRecord>? backups = null) => new()
    {
        Kind = CardItemKind.MemoryCard,
        Card = new FakeCard(Slot1, CardKind.Ps2Slot),
        Read = read,
        Selected = selected ?? [],
        Backups = backups,
        TitleOf = Titles,
    };

    private static SavePaneInput Backups(params SaveListRow[] selected) => new() { Kind = CardItemKind.Backups, Selected = selected, TitleOf = Titles };

    private static SaveListRow BackupRow(string folder, string title, CardSource source, int count = 1) =>
        SaveList.OfBackups([new BackedUpSave(folder, title, source, Backup(folder, "newest", Saved) with { Title = title, Source = source }, count)])[0];

    // A backup of the save from memory card 1, saved then; bytes of 1,000 are the two files' of the rows above.
    private static SaveBackupRecord Backup(string folder, string hash, DateTime saved, long bytes = 900) => new(
        @"C:\PS2 Saves\" + folder + " " + hash + ".psu",
        folder,
        folder,
        SaveNames.DiscIdOf(folder),
        hash,
        saved,
        new DateTimeOffset(saved),
        Slot1,
        bytes,
        184,
        190_000,
        IsFirst: false,
        Usable: true);

    /// <summary>A card that is only named: the pane never reads or changes it.</summary>
    private sealed class FakeCard(CardSource source, CardKind kind) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct) => throw new NotSupportedException();

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
