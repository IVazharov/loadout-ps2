using System.Text;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Cards;

/// <summary>
/// The Memory cards tab's texts (CardTexts) as the design gives them: the design's states, the design's questions, dialogs
/// and news, and the tab's sections, each with the design's example figures.
/// </summary>
public sealed class CardTextsTests
{
    private const string Kh2 = "KINGDOM HEARTS II";

    private const string Ffx = "FINAL FANTASY X";

    private const string Sh2 = "SILENT HILL 2";

    private const string Card1 = "memory card 1";

    private const string Card2 = "memory card 2";

    private const string OplKh2 = "OPL's card for Kingdom Hearts II";

    private const string DriveKh2 = "OPL's card for Kingdom Hearts II on USBSTICK (X:)";

    private const string Mcd001 = "PCSX2's Mcd001";

    private const string Drive = "USBSTICK (X:)";

    private const string Folder = @"Documents\PS2 Saves";

    private const string StayCard1 = "Leave memory card 1 in the PS2, and the PS2 on, until it's done.";

    private const string StayCard2 = "Leave memory card 2 in the PS2, and the PS2 on, until it's done.";

    private const string StayCard = "Leave the card in the PS2, and the PS2 on, until it's done.";

    private const string StayOn = "Leave the PS2 on until it's done.";

    private const string StayBoth = "Leave both memory cards in the PS2, and the PS2 on, until it's done.";

    private const string Pcsx2Closed = "Leave PCSX2 closed until it's done.";

    // A save's as UTC, a backup's made time as an offset.
    private static readonly DateTime Nov27 = Local(2026, 11, 27, 14, 5).UtcDateTime;

    private static readonly DateTime Nov20 = Local(2026, 11, 20, 21, 30).UtcDateTime;

    private static readonly DateTime Oct12 = Local(2026, 10, 12, 19, 2).UtcDateTime;

    private static readonly DateTime Mar2 = Local(2025, 3, 2, 10, 12).UtcDateTime;

    private static readonly DateTimeOffset Made = Local(2026, 11, 27, 14, 5);

    private static readonly CardSource Slot1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", Card1);

    // PCSX2's slot words, as Pcsx2Cards gives them.
    private static readonly string[] SlotTexts = ["Slot 1", "Multitap 1, slot 2", "Folder card · slot 2", "Folder card · not in a slot", "Not in a slot"];

    [Fact]
    public void BackUpSaysWhatItCopiesAndWhatHadntChanged()
    {
        var busy = CardTexts.BackUpBusy(2, Card1, Folder, done: 1);
        Assert.Equal(
            (CardNewsKind.Busy, "Backing up 2 saves", @"From memory card 1 to Documents\PS2 Saves.", "Backing up 1 of 2"),
            (busy.Kind, busy.Headline, busy.Detail, busy.RailLine));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves backed up", @"In Documents\PS2 Saves. Backups on this PC lists them."), CardTexts.BackedUp(2, Folder));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "Already backed up", "KINGDOM HEARTS II hasn't changed since its backup of 27 Nov 2026, 14:05."),
            CardTexts.AlreadyBackedUp(Kh2, Nov27));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "Already backed up", "They haven't changed since their last backups."), CardTexts.AlreadyBackedUpSeveral());

        // A save with a folder inside is told in the automatic backup's words.
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "1 save couldn't be backed up", "FINAL FANTASY X on memory card 1: it holds a folder Loadout doesn't copy. The others are."),
            CardTexts.SavesNotBackedUp([(Ffx, Card1, CardTexts.HoldsFolder)], othersDone: true));

        // One save backed up, two that couldn't be, and none done besides.
        Assert.Equal(@"In Documents\PS2 Saves. Backups on this PC lists it.", CardTexts.BackedUp(1, Folder).Detail);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "2 saves couldn't be backed up",
                "FINAL FANTASY X on memory card 1: it holds a folder Loadout doesn't copy. SILENT HILL 2 on memory card 2: The device is not ready."),
            CardTexts.SavesNotBackedUp([(Ffx, Card1, CardTexts.HoldsFolder), (Sh2, Card2, "The device is not ready.")], othersDone: false));

        // The saves folder by its place under Documents, else in full.
        Assert.Equal(@"Documents\PS2 Saves", CardTexts.FolderShown(@"C:\Users\you\Documents\PS2 Saves", @"C:\Users\you\Documents"));
        Assert.Equal(@"D:\Saves", CardTexts.FolderShown(@"D:\Saves", @"C:\Users\you\Documents"));
        Assert.Equal(@"C:\Users\you\Documents More\Saves", CardTexts.FolderShown(@"C:\Users\you\Documents More\Saves", @"C:\Users\you\Documents"));
    }

    [Fact]
    public void BackUpTheWholeCardSaysWhereItWent()
    {
        var busy = CardTexts.WholeCardBusy(Card1, 4, 12, Folder);
        Assert.Equal(
            (CardNewsKind.Busy, "Backing up memory card 1 · 4 of 12", @"To Documents\PS2 Saves\Whole cards.", "Backing up 4 of 12"),
            (busy.Kind, busy.Headline, busy.Detail, busy.RailLine));

        // Of a card without saves, never "0 of 0".
        Assert.Equal(("Backing up memory card 1", "Backing up a card"), CardTexts.WholeCardBusy(Card1, 0, 0, Folder) is var empty ? (empty.Headline, empty.RailLine) : default);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "Memory card 1 is backed up",
                "Its backup is under WHOLE-CARD BACKUPS: Memory card 1, 27 Nov 2026, 14:05."),
            CardTexts.WholeCardBackedUp(Card1, "Memory card 1", Made));

        // The backup by the list's name for it, with its time, whatever its file.
        Assert.Equal(
            "Its backup is under WHOLE-CARD BACKUPS: Kingdom Hearts II, 27 Nov 2026, 14:05.",
            CardTexts.WholeCardBackedUp(OplKh2, "Kingdom Hearts II", Made).Detail);
        Assert.Equal("Copies the whole card to this PC as one .ps2 file, which PCSX2 can also use as a memory card.", CardTexts.BackUpWholeCardTip);
    }

    [Fact]
    public void CopyToAsksInTheSpecsWords()
    {
        Assert.Equal("Copy 2 saves to another card", CardTexts.CopyTitle([Kh2, Ffx]));
        Assert.Equal("Copy KINGDOM HEARTS II to another card", CardTexts.CopyTitle([Kh2]));
        Assert.Equal("They stay on memory card 1 as well.", CardTexts.CopyBody(2, Card1, CardKind.Ps2Slot, deleteAfter: false));
        Assert.Equal(
            "Loadout copies them, checks the copies, then deletes them from memory card 1. A backup of each stays on this PC. " + StayCard1,
            CardTexts.CopyBody(2, Card1, CardKind.Ps2Slot, deleteAfter: true));
        Assert.Equal(
            "Loadout copies them, checks the copies, then deletes them from PCSX2's Mcd001. A backup of each stays on this PC.",
            CardTexts.CopyBody(2, Mcd001, CardKind.Pcsx2File, deleteAfter: true));
        Assert.Equal("Loadout copies the newest backup of each.", CardTexts.CopyFromBackupsBody(2));

        // Kind Question with Copy the default as it opens.
        var question = CardTexts.CopyQuestion([Kh2, Ffx], CardTexts.CopyBody(2, Card1, CardKind.Ps2Slot, deleteAfter: false));
        Assert.Equal(("Copy 2 saves to another card", "They stay on memory card 1 as well.", CardQuestionKind.Question, false, false, "_Copy", "Cancel"), Parts(question));
        Assert.Equal(("_Copy", "_Move", "To"), (CardTexts.CopyConfirm, CardTexts.MoveConfirm, CardTexts.ToPicker));

        // Of a save known to be incomplete: no game may load the copy either, before the card to leave in the PS2.
        Assert.Equal(
            "It stays on memory card 1 as well. It may be incomplete, so a game may not load the copy either.",
            CardTexts.CopyBody(1, Card1, CardKind.Ps2Slot, deleteAfter: false, incomplete: [Kh2]));
        Assert.Equal(
            "They stay on memory card 1 as well. KINGDOM HEARTS II may be incomplete, so a game may not load its copy either.",
            CardTexts.CopyBody(2, Card1, CardKind.Ps2Slot, deleteAfter: false, incomplete: [Kh2]));
        Assert.Equal(
            "Loadout copies them, checks the copies, then deletes them from memory card 1. A backup of each stays on this PC. KINGDOM HEARTS II and FINAL FANTASY X may be incomplete, so a game may not load their copies either. " + StayCard1,
            CardTexts.CopyBody(3, Card1, CardKind.Ps2Slot, deleteAfter: true, incomplete: [Kh2, Ffx]));

        // The box and its reasons; the reasons for a folder another tab owns are CardRules.Lock's, pinned in CardRulesTests.
        // Its access key E, as the dialog's Copy takes C, Move M and the delete-only move's button D (I8). Ticked, the
        // call 8's words.
        Assert.Equal("D_elete them from memory card 1 once copied (a backup stays on this PC)", CardTexts.DeleteAfterBox(2, Card1));
        Assert.Equal("D_elete it from PCSX2's Mcd001 once copied (a backup stays on this PC)", CardTexts.DeleteAfterBox(1, Mcd001));
        Assert.Equal(("Move 2 saves to another card", "Move KINGDOM HEARTS II to another card"), (CardTexts.MoveTitle([Kh2, Ffx]), CardTexts.MoveTitle([Kh2])));
        Assert.Equal("_Delete from memory card 1", CardTexts.DeleteFromConfirm(Card1));
        Assert.Equal(
            "Memory card 2 has it already, the same, so Loadout only deletes it from memory card 1. A backup stays on this PC. " + StayCard1,
            CardTexts.MoveAllThereBody(1, Card1, CardKind.Ps2Slot, Card2));
        Assert.Equal(
            "OPL's card for Kingdom Hearts II has them already, the same, so Loadout only deletes them from PCSX2's Mcd001. A backup of each stays on this PC.",
            CardTexts.MoveAllThereBody(2, Mcd001, CardKind.Pcsx2File, OplKh2).Split(" Leave ")[0]);
        Assert.Equal("Loadout copies the backup you choose.", CardTexts.CopyChosenBackupBody);
        Assert.Equal("Loadout only reads memory card 1: it holds a FreeMcBoot multi-install, for several PS2 models.", CardTexts.MultiInstallOn(Card1));
        Assert.Equal("Save your game and close PCSX2 first: it keeps its memory cards open while it runs.", CardTexts.Pcsx2Running);

        // One save, and a move from OPL's card on the PS2.
        Assert.Equal("It stays on memory card 1 as well.", CardTexts.CopyBody(1, Card1, CardKind.Ps2Slot, deleteAfter: false));
        Assert.Equal(
            "Loadout copies it, checks the copy, then deletes it from memory card 1. A backup stays on this PC. " + StayCard1,
            CardTexts.CopyBody(1, Card1, CardKind.Ps2Slot, deleteAfter: true));
        Assert.Equal(
            "Loadout copies them, checks the copies, then deletes them from OPL's card for Kingdom Hearts II. A backup of each stays on this PC. " + StayOn,
            CardTexts.CopyBody(2, OplKh2, CardKind.OplOnHdd, deleteAfter: true));
        Assert.Equal("Loadout copies its newest backup.", CardTexts.CopyFromBackupsBody(1));

        // A move says once what each of its two cards needs: both memory cards in one line,
        // a memory card's line covering the PS2 on, PCSX2's closed.
        Assert.Equal(
            "Loadout copies it, checks the copy, then deletes it from memory card 1. A backup stays on this PC. " + StayBoth,
            CardTexts.CopyBody(1, Card1, CardKind.Ps2Slot, deleteAfter: true, Card2, CardKind.Ps2Slot));
        Assert.EndsWith(". " + StayCard1, CardTexts.CopyBody(1, Card1, CardKind.Ps2Slot, deleteAfter: true, OplKh2, CardKind.OplOnHdd), StringComparison.Ordinal);
        Assert.EndsWith(". " + StayCard2, CardTexts.CopyBody(1, OplKh2, CardKind.OplOnHdd, deleteAfter: true, Card2, CardKind.Ps2Slot), StringComparison.Ordinal);
        Assert.EndsWith(". " + StayOn + " " + Pcsx2Closed, CardTexts.CopyBody(1, OplKh2, CardKind.OplOnHdd, deleteAfter: true, Mcd001, CardKind.Pcsx2File), StringComparison.Ordinal);
        Assert.Equal("It stays on memory card 1 as well.", CardTexts.CopyBody(1, Card1, CardKind.Ps2Slot, deleteAfter: false, Card2, CardKind.Ps2Slot));
    }

    [Fact]
    public void CopyToListsTheCardsAndWhatEachSaveDoes()
    {
        Assert.Equal("Memory card 2 · 6 MB free", CardTexts.TargetOption("Memory card 2", null, 6100));
        Assert.Equal("Kingdom Hearts II · OPL's card on the PS2 · 7.7 MB free", CardTexts.TargetOption("Kingdom Hearts II", CardTexts.OplOnPs2, 7910));
        Assert.Equal("Kingdom Hearts II · OPL's card on USBSTICK (X:) · 7.8 MB free", CardTexts.TargetOption("Kingdom Hearts II", CardTexts.OplOnDrive(Drive), 8000));
        Assert.Equal("Mcd001 · PCSX2's card in slot 1 · 7.2 MB free", CardTexts.TargetOption("Mcd001", CardTexts.Pcsx2Place("Slot 1"), 7422));
        Assert.Equal("Memory card 1 · only read, as it starts several PS2 models", CardTexts.TargetOptionOff("Memory card 1", CardTexts.OnlyReadFor(CardTexts.MultiInstall)));
        Assert.Equal("only read, for its file's name", CardTexts.OnlyReadFor(CardTexts.OplNameOnlyRead));
        Assert.Equal("only read, as its files don't add up", CardTexts.OnlyReadFor(CardTexts.FilesDontAddUp));
        Assert.Equal("only read, as a change to it didn't finish", CardTexts.OnlyReadFor(CardTexts.DriveNotPutRight));
        Assert.Equal("only read, as Loadout can't tell this PS2 from another", CardTexts.OnlyReadFor(null));
        Assert.Equal("Mcd001 · PCSX2 is running", CardTexts.TargetOptionOff("Mcd001", CardTexts.Pcsx2RunningWhy));

        // PCSX2's other places, from Pcsx2Card.SlotText.
        Assert.Equal("PCSX2's card in multitap 1, slot 2", CardTexts.Pcsx2Place("Multitap 1, slot 2"));
        Assert.Equal("PCSX2's card, not in a slot", CardTexts.Pcsx2Place("Not in a slot"));
        Assert.Equal("PCSX2's folder card in slot 2", CardTexts.Pcsx2Place("Folder card · slot 2"));
        Assert.Equal("PCSX2's folder card, not in a slot", CardTexts.Pcsx2Place("Folder card · not in a slot"));

        // Items: new, a replace, the same, left out.
        Assert.Equal("KINGDOM HEARTS II · 184 KB", CardTexts.SaveItem(Kh2, 184));

        // What a question takes away has its day, not its size; one without a time its name alone.
        Assert.Equal(("KINGDOM HEARTS II · 27 Nov 2026", "KINGDOM HEARTS II"), (CardTexts.SaveItemDated(Kh2, Nov27), CardTexts.SaveItemDated(Kh2, null)));
        Assert.Equal("FINAL FANTASY X · 412 KB · replaces the one there, saved 12 Oct 2026, 19:02", CardTexts.SaveItem(Ffx, 412) + CardTexts.ReplacesThere(Oct12, newer: false));

        // A replace says the one there's time, and when that one is newer, so first.
        Assert.Equal("FINAL FANTASY X · 412 KB · replaces a newer one, saved 12 Oct 2026, 19:02", CardTexts.SaveItem(Ffx, 412) + CardTexts.ReplacesThere(Oct12, newer: true));
        Assert.Equal("SILENT HILL 2 · already there, the same", Sh2 + CardTexts.AlreadyThere);
        Assert.Equal("BASLUS-21005KH2S00 · left out: it holds a folder Loadout doesn't copy", CardTexts.LeftOutItem("BASLUS-21005KH2S00", CardTexts.HoldsFolder));

        // CardRules' "left out" reasons start with the same mark.
        var target = CardFacts.OfImage(CardKind.OplOnHdd, new Dictionary<string, IReadOnlyList<string>>(), [], new Dictionary<string, byte[]>(), multiInstall: false);
        Assert.Equal(
            "OPENTUNA" + CardTexts.LeftOutMark + "Loadout never puts files that start the PS2 on a card",
            "OPENTUNA" + CardRules.LeftOut(target, OplKh2, "OPENTUNA", ["icon.sys"], targetIsRealCard: false));
    }

    [Fact]
    public void CopyToNotesItsSentencesInTheSpecsOrder()
    {
        // A newer save there first, with both times, then what is replaced, then the card to leave in the PS2; the room only
        // when they don't fit: a warning.
        (string, DateTime, DateTime)[] newer = [(Ffx, Oct12, Mar2)];
        var (note, warns) = CardTexts.CopyNote(2, 596, Card2, CardKind.Ps2Slot, 6100, replaces: true, savedLater: newer, cantTake: null, allThere: false, otherGame: null);
        Assert.Equal(
            "Memory card 2 has a newer FINAL FANTASY X, saved 12 Oct 2026, 19:02 (this one: 2 Mar 2025, 10:12)."
                + " The saves they replace are backed up to this PC first, and Restore… brings them back. " + StayCard2,
            note);
        Assert.True(warns);

        // OPL's card on the PS2 with nothing replaced: its line alone, no warning.
        (note, warns) = CardTexts.CopyNote(2, 596, OplKh2, CardKind.OplOnHdd, 7910, replaces: false, savedLater: [], cantTake: null, allThere: false, otherGame: null);
        Assert.Equal((StayOn, false), (note, warns));

        // A move says its cards' lines in its body instead.
        Assert.Equal(
            (string.Empty, false),
            CardTexts.CopyNote(2, 596, OplKh2, CardKind.OplOnHdd, 7910, replaces: false, savedLater: [], cantTake: null, allThere: false, otherGame: null, stay: false));

        // Doesn't fit: a warning, Copy off.
        Assert.Equal(
            ("They need 596 KB, and memory card 2 has 380 KB free. Delete saves you don't need there, or choose another card.", true),
            CardTexts.CopyNote(2, 596, Card2, CardKind.Ps2Slot, 380, replaces: false, savedLater: [], cantTake: null, allThere: false, otherGame: null));

        // A card that can't take them, or nothing to do: that alone, Copy off.
        Assert.Equal(
            (CardTexts.MultiInstallOn(Card1), false),
            CardTexts.CopyNote(2, 596, Card1, CardKind.Ps2Slot, 3412, replaces: false, savedLater: [], cantTake: CardTexts.MultiInstallOn(Card1), allThere: false, otherGame: null));
        Assert.Equal(
            ("Loadout only reads this card: its files don't add up, so changing it could lose saves.", false),
            CardTexts.CopyNote(2, 596, Mcd001, CardKind.Pcsx2File, 7422, replaces: false, savedLater: [], cantTake: CardTexts.FilesDontAddUp, allThere: false, otherGame: null));
        Assert.Equal(
            (CardTexts.Pcsx2Running, false),
            CardTexts.CopyNote(2, 596, Mcd001, CardKind.Pcsx2File, 7422, replaces: false, savedLater: [], cantTake: CardTexts.Pcsx2Running, allThere: false, otherGame: null));
        Assert.Equal(
            ("Memory card 2 has these saves already.", false),
            CardTexts.CopyNote(2, 0, Card2, CardKind.Ps2Slot, 6100, replaces: false, savedLater: [], cantTake: null, allThere: true, otherGame: null));

        // On another game's OPL card, that the saves' game won't see them there goes last, and warns.
        Assert.Equal(
            (StayCard1 + " Only Bionicle uses this card, so Micro Machines v4 won't see the save there.", true),
            CardTexts.CopyNote(1, 96, Card1, CardKind.Ps2Slot, 3412, replaces: false, savedLater: [], cantTake: null, allThere: false, otherGame: CardTexts.OtherGamesCard(["Bionicle"], ["Micro Machines v4"], 1, null)));
        Assert.Equal(
            "Only Bionicle uses this card, so Micro Machines v4 won't see the save there. Give memory cards… on Installed Games gives Micro Machines v4 a card of its own.",
            CardTexts.OtherGamesCard(["Bionicle"], ["Micro Machines v4"], 1, "Micro Machines v4"));
        Assert.Equal("Only A uses this card, so their games won't see the saves there.", CardTexts.OtherGamesCard(["A"], ["B", "C"], 2, null));
        Assert.Throws<ArgumentException>(() => CardTexts.OtherGamesCard([], ["B"], 1, null));
        Assert.Equal("Only A and B use this card, so C won't see the saves there.", CardTexts.OtherGamesCard(["A", "B"], ["C"], 2, null));
        Assert.Equal("Only A and 2 other games use this card, so C won't see the save there.", CardTexts.OtherGamesCard(["A", "B", "D"], ["C"], 1, null));

        // One save.
        Assert.Equal(
            "Memory card 2 has a newer FINAL FANTASY X, saved 12 Oct 2026, 19:02 (this one: 2 Mar 2025, 10:12)."
                + " The save it replaces is backed up to this PC first, and Restore… brings it back. " + StayCard2,
            CardTexts.CopyNote(1, 412, Card2, CardKind.Ps2Slot, 6100, replaces: true, savedLater: newer, cantTake: null, allThere: false, otherGame: null).Note);
        Assert.Equal(
            "The save it replaces is backed up to this PC first, and Restore… brings it back. " + StayCard2,
            CardTexts.CopyNote(1, 412, Card2, CardKind.Ps2Slot, 6100, replaces: true, savedLater: [], cantTake: null, allThere: false, otherGame: null).Note);
        Assert.Equal(
            "It needs 1.2 MB, and memory card 2 has 380 KB free. Delete saves you don't need there, or choose another card.",
            CardTexts.CopyNote(1, 1203, Card2, CardKind.Ps2Slot, 380, replaces: false, savedLater: [], cantTake: null, allThere: false, otherGame: null).Note);
        Assert.Equal(
            "Memory card 2 has this save already.",
            CardTexts.CopyNote(1, 0, Card2, CardKind.Ps2Slot, 6100, replaces: false, savedLater: [], cantTake: null, allThere: true, otherGame: null).Note);

        // Those of the saves replaced known to be incomplete are told as Delete… tells them, as their backups never go back.
        (int, IReadOnlyList<string>, string)[] apart =
        [
            (1, [Kh2], "The saves they replace are backed up to this PC first. Of those, KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can."),
            (2, [Kh2], "The saves they replace are backed up to this PC first. Of those, KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can. Restore… brings the other back."),
            (3, [Kh2], "The saves they replace are backed up to this PC first. Of those, KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can. Restore… brings the others back."),
            (2, [Kh2, Ffx], "The saves they replace are backed up to this PC first. Of those, KINGDOM HEARTS II and FINAL FANTASY X may be incomplete, so Restore… and Copy to… won't use their backups, but Export… can."),
        ];
        foreach (var (replaced, titles, said) in apart)
        {
            Assert.Equal(
                (said + " " + StayCard2, true),
                CardTexts.CopyNote(3, 412, Card2, CardKind.Ps2Slot, 6100, replaces: true, savedLater: [], cantTake: null, allThere: false, otherGame: null, apart: titles, replaced: replaced));
            Assert.Equal(StayCard2 + " " + said, CardTexts.AddQuestion([Kh2, Ffx, Sh2], Card2, CardKind.Ps2Slot, replaces: true, [], titles, replaced).Body);
        }

        // Copy's button for a replace of a newer one says so.
        Assert.Equal(("_Replace the newer one", "_Replace the newer ones"), (CardTexts.ReplaceNewerConfirm(1), CardTexts.ReplaceNewerConfirm(2)));
    }

    [Fact]
    public void CopyToTellsHowItGoes()
    {
        var busy = CardTexts.CopyBusy(Card2, CardKind.Ps2Slot, Ffx, 2, 5, moving: false);
        Assert.Equal((CardNewsKind.Busy, "Copying to memory card 2 · 2 of 5", Ffx + ". " + StayCard2, "Copying 2 of 5"), (busy.Kind, busy.Headline, busy.Detail, busy.RailLine));
        busy = CardTexts.CopyBusy(Card2, CardKind.Ps2Slot, Ffx, 2, 5, moving: true);
        Assert.Equal(("Moving to memory card 2 · 2 of 5", Ffx + ". " + StayCard2, "Moving 2 of 5"), (busy.Headline, busy.Detail, busy.RailLine));
        Assert.Equal("FINAL FANTASY X.", CardTexts.CopyBusy(OplKh2, CardKind.OplOnHdd, Ffx, 2, 5, moving: false).Detail);

        // A move between the two memory cards names both.
        Assert.Equal(Ffx + ". " + StayBoth, CardTexts.CopyBusy(Card2, CardKind.Ps2Slot, Ffx, 2, 5, moving: true, bothCards: true).Detail);

        // Of a save known to be incomplete, the copy is one too; of several, which.
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save copied to memory card 2", "It may be incomplete, as on memory card 1."), CardTexts.Copied(1, Card2, Card1, moved: false, same: 0, [Kh2]));
        Assert.Equal(
            "They're on memory card 1 as well. KINGDOM HEARTS II may be incomplete, as on memory card 1.",
            CardTexts.Copied(2, Card2, Card1, moved: false, same: 0, [Kh2]).Detail);
        Assert.Equal(
            "It was deleted from memory card 1 once its copy was checked. A backup of it is on this PC. It may be incomplete, as it was on memory card 1.",
            CardTexts.Copied(1, Card2, Card1, moved: true, same: 0, [Kh2]).Detail);
        Assert.EndsWith(
            " KINGDOM HEARTS II and FINAL FANTASY X may be incomplete, as they were on memory card 1. 1 was there already, the same.",
            CardTexts.Copied(3, Card2, Card1, moved: true, same: 1, [Kh2, Ffx]).Detail,
            StringComparison.Ordinal);

        // A card image at its one write.
        var writing = CardTexts.WritingImage(OplKh2, CardKind.OplOnHdd, drive: null);
        Assert.Equal((CardNewsKind.Busy, "Writing OPL's card for Kingdom Hearts II", "On the PS2's hard disk. " + StayOn), (writing.Kind, writing.Headline, writing.Detail));
        Assert.Equal("On USBSTICK (X:).", CardTexts.WritingImage(OplKh2, CardKind.OplOnDrive, Drive).Detail);
        Assert.Equal(Pcsx2Closed, CardTexts.WritingImage(Mcd001, CardKind.Pcsx2File, drive: null).Detail);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves copied to memory card 2", "They're on memory card 1 as well."), CardTexts.Copied(2, Card2, Card1, moved: false, same: 0));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "2 saves moved to memory card 2",
                "They were deleted from memory card 1 once their copies were checked. A backup of each is on this PC."),
            CardTexts.Copied(2, Card2, Card1, moved: true, same: 0));
        Assert.Equal("They're on memory card 1 as well. 1 was there already, the same.", CardTexts.Copied(2, Card2, Card1, moved: false, same: 1).Detail);
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "Copying stopped", "2 of 5 saves were copied: KINGDOM HEARTS II and FINAL FANTASY X."),
            CardTexts.Stopped(CardWork.Copy, [Kh2, Ffx], 5));

        // One save, from Backups on this PC, two skipped, a move stopped, none copied.
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save copied to memory card 2", "It's on memory card 1 as well."), CardTexts.Copied(1, Card2, Card1, moved: false, same: 0));
        Assert.Equal(
            "It was deleted from memory card 1 once its copy was checked. A backup of it is on this PC.",
            CardTexts.Copied(1, Card2, Card1, moved: true, same: 0).Detail);
        Assert.Equal("2 were there already, the same.", CardTexts.Copied(1, Card2, source: null, moved: false, same: 2).Detail);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Moving stopped", "1 of 5 saves was moved: KINGDOM HEARTS II."), CardTexts.Stopped(CardWork.Move, [Kh2], 5));
        Assert.Equal("Nothing was copied.", CardTexts.Stopped(CardWork.Copy, [], 5).Detail);

        // A format that stopped says so in its own words.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Formatting stopped", "The device is not ready. Nothing on the card changed."),
            CardTexts.JobFailed(CardWork.Format, "The device is not ready.", [], 1));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Formatting stopped", "Nothing on the card changed."), CardTexts.Stopped(CardWork.Format, [], 1));
        Assert.Equal("Copies the selected saves to another card: a memory card in the PS2, an OPL game card or a PCSX2 card. To move them, tick its box that deletes them once copied.", CardTexts.CopyToTip);
    }

    [Fact]
    public void AddFromAFileAsksChecksRoomAndSaysWhatItCantRead()
    {
        Assert.Equal("Add saves to memory card 1", CardTexts.AddDialogTitle(Card1));
        Assert.Equal("PS2 saves (*.psu, *.max, *.cbs, *.sps, *.xps, *.psv)|*.psu;*.max;*.cbs;*.sps;*.xps;*.psv|All files (*.*)|*.*", CardTexts.AddFilter);

        var item = CardTexts.AddItem(Sh2, 1203, "Silent Hill 2.max");
        Assert.Equal("SILENT HILL 2 · 1.2 MB · from Silent Hill 2.max", item);
        Assert.Equal("SILENT HILL 2 · 1.2 MB · from Silent Hill 2.max · replaces the one there, saved 12 Oct 2026, 19:02", item + CardTexts.ReplacesThere(Oct12, newer: false));
        Assert.Equal("SILENT HILL 2 · 1.2 MB · from Silent Hill 2.max · already there, the same", item + CardTexts.AlreadyThere);
        Assert.Equal("X.max · left out: it isn't a PS2 save Loadout can read", CardTexts.LeftOutItem("X.max", CardTexts.NotASave));

        var question = CardTexts.AddQuestion([Sh2, Kh2], Card1, CardKind.Ps2Slot, replaces: false, [item]);
        Assert.Equal(
            ("Add 2 saves to memory card 1?", StayCard1, CardQuestionKind.Question, false, false, "_Add", "Cancel"),
            Parts(question));
        Assert.Equal([item], question.Items);
        Assert.Equal(
            (
                "Add 2 saves to OPL's card for Kingdom Hearts II?",
                StayOn + " The saves they replace are backed up to this PC first.",
                CardQuestionKind.Warn,
                false,
                true,
                "_Add and replace",
                "Cancel"),
            Parts(CardTexts.AddQuestion([Sh2, Kh2], OplKh2, CardKind.OplOnHdd, replaces: true, [])));

        // They don't fit: a message, OK only.
        Assert.Equal(
            (
                "There isn't room on memory card 1",
                "These saves need 1.4 MB, and memory card 1 has 380 KB free. Delete saves you don't need, or add them to another card.",
                CardQuestionKind.Warn,
                false,
                false,
                "",
                "OK"),
            Parts(CardTexts.AddNoRoom(2, 1387, Card1, 380)));

        // None can be read: the reader's own words, then what Loadout reads.
        var unread = SaveFileReader.Read("Silent Hill 2.max", [1, 2, 3]).Problem!;
        Assert.Equal(
            (
                "Loadout can't read these files",
                "Silent Hill 2.max isn't a PS2 save Loadout can read, or it's damaged. Loadout reads .psu, .max, .cbs, .sps, .xps and .psv saves.",
                CardQuestionKind.Error,
                false,
                false,
                "",
                "OK"),
            Parts(CardTexts.AddCantRead([unread])));

        var busy = CardTexts.AddBusy(Card1, CardKind.Ps2Slot, Sh2, 1, 2);
        Assert.Equal(("Adding to memory card 1 · 1 of 2", "Adding 1 of 2"), (busy.Headline, busy.RailLine));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves added to memory card 1", "You'll see them in the PS2's memory card browser."), CardTexts.Added(2, Card1, CardKind.Ps2Slot));
        Assert.Equal("The game sees them when OPL starts it.", CardTexts.Added(2, OplKh2, CardKind.OplOnHdd).Detail);
        Assert.Equal(
            "Puts PS2 saves from this PC on this card: .psu, .max, .cbs, .sps, .xps or .psv files, as save sites share them. Dropping the files on the list does the same.",
            CardTexts.AddTip);

        // One save, the busy line's detail, a drive card.
        Assert.Equal(
            ("Add SILENT HILL 2 to PCSX2's Mcd001?", string.Empty),
            (CardTexts.AddQuestion([Sh2], Mcd001, CardKind.Pcsx2File, replaces: false, []).Title, CardTexts.AddQuestion([Sh2], Mcd001, CardKind.Pcsx2File, replaces: false, []).Body));
        Assert.Equal(
            StayCard1 + " The save it replaces is backed up to this PC first.",
            CardTexts.AddQuestion([Sh2], Card1, CardKind.Ps2Slot, replaces: true, []).Body);
        Assert.Equal("This save needs 1.2 MB, and memory card 1 has 380 KB free. Delete saves you don't need, or add it to another card.", CardTexts.AddNoRoom(1, 1203, Card1, 380).Body);
        Assert.Equal(Sh2 + ". " + StayCard1, busy.Detail);
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save added to " + DriveKh2, "The game sees it when OPL starts it."), CardTexts.Added(1, DriveKh2, CardKind.OplOnDrive));
    }

    [Fact]
    public void DeleteNeverSaysRestoreBringsBackASaveKeptApart()
    {
        // A save known to be incomplete is backed up marked so, and never offered back.
        string Body(IReadOnlyList<string> titles, IReadOnlyList<string> apart) => CardTexts.DeleteQuestion(titles, Card1, CardKind.Ps2Slot, [], apart).Body;
        Assert.Equal(
            "Loadout backs it up to this PC first, then deletes it from the card. It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can. " + StayCard1,
            Body([Kh2], [Kh2]));
        Assert.Equal(
            "Loadout backs them up to this PC first, then deletes them from the card. KINGDOM HEARTS II and FINAL FANTASY X may be incomplete, so Restore… and Copy to… won't use their backups, but Export… can. " + StayCard1,
            Body([Kh2, Ffx], [Kh2, Ffx]));

        // With others that can go back, each kind is told.
        Assert.Equal(
            "Loadout backs them up to this PC first, then deletes them from the card. KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can. Backups on this PC and Restore… bring the others back. " + StayCard1,
            Body([Kh2, Ffx, Sh2], [Kh2]));
        Assert.Equal(
            "Loadout backs them up to this PC first, then deletes them from the card. KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can. Backups on this PC and Restore… bring the other back. " + StayCard1,
            Body([Kh2, Ffx], [Kh2]));
        Assert.Equal(CardTexts.DeleteQuestion([Kh2], Card1, CardKind.Ps2Slot, []).Body, Body([Kh2], []));
    }

    [Fact]
    public void DeleteAsksTwiceWhenASaveCantBeKept()
    {
        var question = CardTexts.DeleteQuestion([Kh2, Ffx], Card1, CardKind.Ps2Slot, [CardTexts.SaveItem(Kh2, 184), CardTexts.SaveItem(Ffx, 412)]);
        Assert.Equal(
            (
                "Delete 2 saves from memory card 1?",
                "Loadout backs them up to this PC first, then deletes them from the card. Backups on this PC and Restore… bring them back. " + StayCard1,
                CardQuestionKind.Warn,
                false,
                true,
                "_Delete",
                "Cancel"),
            Parts(question));
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · 412 KB"], question.Items);
        Assert.Equal("Delete KINGDOM HEARTS II from memory card 1?", CardTexts.DeleteQuestion([Kh2], Card1, CardKind.Ps2Slot, []).Title);

        // A save that can't be read, and one with a folder inside.
        Assert.Equal(
            (
                "Delete KINGDOM HEARTS II for good?",
                "Loadout can't read it, so it can't keep a backup on this PC first. Deleting it frees 184 KB.",
                CardQuestionKind.Warn,
                true,
                true,
                "_Delete for good",
                "Cancel"),
            Parts(CardTexts.DeleteForGoodQuestion([Kh2], 184, holdsFolder: false, [])));
        Assert.Equal(
            "It holds a folder Loadout can't back up on its own, so no backup of it stays on this PC. Back up the whole card first to keep one. Deleting it frees 184 KB.",
            CardTexts.DeleteForGoodQuestion([Kh2], 184, holdsFolder: true, []).Body);

        var busy = CardTexts.DeleteBusy(Card1, CardKind.Ps2Slot, 1, 2, 2);
        Assert.Equal(("Deleting from memory card 1 · 1 of 2", "Deleting 1 of 2"), (busy.Headline, busy.RailLine));
        Assert.StartsWith("Each is backed up to this PC first.", busy.Detail, StringComparison.Ordinal);
        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves deleted from memory card 1", "3.7 MB free now. Backups on this PC has them."), CardTexts.Deleted(2, Card1, 3812, backedUp: 2));

        // One save, OPL's card on the PS2, several for good, the busy line's card, deletes not all backed up.
        Assert.Equal(
            "Loadout backs it up to this PC first, then deletes it from the card. Backups on this PC and Restore… bring it back. " + StayOn,
            CardTexts.DeleteQuestion([Kh2], OplKh2, CardKind.OplOnHdd, []).Body);
        Assert.Equal(
            ("Delete 2 saves for good?", "Loadout can't keep a backup of them on this PC first. Deleting them frees 596 KB."),
            (CardTexts.DeleteForGoodQuestion([Kh2, Ffx], 596, holdsFolder: false, []).Title, CardTexts.DeleteForGoodQuestion([Kh2, Ffx], 596, holdsFolder: false, []).Body));
        Assert.Equal("Each is backed up to this PC first. " + StayCard1, busy.Detail);
        Assert.Equal("Each is backed up to this PC first.", CardTexts.DeleteBusy(OplKh2, CardKind.OplOnHdd, 1, 2, 2).Detail);
        Assert.Equal("3.7 MB free now. Backups on this PC has it.", CardTexts.Deleted(1, Card1, 3812, backedUp: 1).Detail);
        Assert.Equal("3.7 MB free now. Backups on this PC has 1 of them.", CardTexts.Deleted(2, Card1, 3812, backedUp: 1).Detail);
        Assert.Equal("3.7 MB free now.", CardTexts.Deleted(1, Card1, 3812, backedUp: 0).Detail);
        Assert.Equal("Backups on this PC has them.", CardTexts.Deleted(2, OplKh2, freeKb: null, backedUp: 2).Detail);
    }

    [Fact]
    public void TheForGoodQuestionAfterAWholeCardBackupClaimsOnlyTheSavesFoundInIt()
    {
        // No backup claimed of a save Loadout can't find in the
        // whole-card backup; with several, only those it found are named as kept.
        var made = new DateTimeOffset(2026, 12, 12, 6, 30, 0, TimeSpan.Zero);
        var at = CardTexts.WholeCardItemAt("Memory card 1", made);
        var one = CardTexts.DeleteForGoodQuestion([Kh2], 184, holdsFolder: true, [], wholeCardKeeps: true);
        var again = CardTexts.ForGoodNotInWholeBackup(one, [], [Kh2], "Memory card 1", made);
        Assert.Equal(
            (one.Title, "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + at + ", but can't find it in that backup as it is on the card, so no backup of it stays on this PC. Deleting it frees 184 KB.", true, true, (string?)null),
            (again.Title, again.Body, again.Destructive, again.CancelIsDefault, again.Alternate));

        var two = CardTexts.DeleteForGoodQuestion([Kh2, Ffx], 596, holdsFolder: false, [], wholeCardKeeps: true);
        Assert.Equal(
            "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + at + ", but can't find them in that backup as they are on the card, so no backup of them stays on this PC. Deleting them frees 596 KB.",
            CardTexts.ForGoodNotInWholeBackup(two, [], [Kh2, Ffx], "Memory card 1", made).Body);
        Assert.Equal(
            "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + at + ", with KINGDOM HEARTS II, but can't find FINAL FANTASY X in that backup as it is on the card, so no backup of it stays on this PC. Deleting them frees 596 KB.",
            CardTexts.ForGoodNotInWholeBackup(two, [Kh2], [Ffx], "Memory card 1", made).Body);
    }

    [Fact]
    public void SavesKeptApartAsTheyMayBeIncompleteAreSaidOnce()
    {
        // The automatic backup never says all saves are backed up
        // when one is only kept apart, marked; Back up names them; SAVE DETAILS says it of the newest backup.
        var at = new DateTimeOffset(2026, 11, 28, 14, 5, 0, TimeSpan.Zero);
        Assert.Equal(new CardNews(CardNewsKind.Info, "2 saves may be incomplete, so Restore… won't use their backups", "Nothing new or changed."), CardTexts.AutoBackedUp(0, at, null, keptApart: 2, others: false));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "Nothing new or changed."), CardTexts.AutoBackedUp(0, at, null));
        Assert.EndsWith(" The others are. 1 save may be incomplete, so Restore… won't use its backup.", CardTexts.AutoBackupNotAll([(Kh2, Card1, "It can't be read.")], [], 1, othersDone: true, keptApart: 1).Detail, StringComparison.Ordinal);
        Assert.Equal("KINGDOM HEARTS II and FINAL FANTASY X may be incomplete, so Restore… and Copy to… won't use their backups, but Export… can.", CardTexts.KeptApart([Kh2, Ffx], alone: false));
        Assert.Equal("It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can.", CardTexts.KeptApart([Kh2], alone: true));
        var saved = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);
        Assert.Equal("1 backup on this PC, saved " + CardTexts.When(saved) + "; it may be incomplete, so Restore… won't use it", CardTexts.DetailsBackups(1, saved, newestIncomplete: true));

        // M4: a PCSX2 card written or formatted while PCSX2 runs, which has it in no slot.
        Assert.Equal("Leave this card out of PCSX2's slots until it's done.", CardTexts.WritingImage("PCSX2's Mcd001", CardKind.Pcsx2Folder, null, pcsx2Running: true).Detail);
        Assert.Equal("Leave PCSX2 closed until it's done.", CardTexts.Formatting("PCSX2's Mcd001", CardKind.Pcsx2Folder).Detail);
    }

    [Fact]
    public void RestoreOffersTheBackupsNewestFirst()
    {
        Assert.Equal(
            (
                "Restore an earlier KINGDOM HEARTS II?",
                "The save on memory card 1 is replaced with the backup you choose. The one there now is backed up to this PC first. " + StayCard,
                CardQuestionKind.Warn,
                false,
                true,
                "_Restore",
                "Cancel"),
            Parts(CardTexts.RestoreQuestion(Kh2, Card1, CardKind.Ps2Slot, onCard: true)));
        Assert.Equal(
            ("Restore KINGDOM HEARTS II?", "It goes back to memory card 1, where Loadout backed it up from. " + StayCard, CardQuestionKind.Question, false, true, "_Restore", "Cancel"),
            Parts(CardTexts.RestoreQuestion(Kh2, Card1, CardKind.Ps2Slot, onCard: false)));
        Assert.Equal("Backup", CardTexts.BackupPicker);
        Assert.Equal("Saved 27 Nov 2026, 14:05 · 184 KB · the same as on the card", CardTexts.RestoreOption(Nov27, 184, asOnCard: true, first: false));
        Assert.Equal("Saved 20 Nov 2026, 21:30 · 180 KB", CardTexts.RestoreOption(Nov20, 180, asOnCard: false, first: false));
        Assert.Equal("Saved 2 Mar 2025, 10:12 · 170 KB · the oldest", CardTexts.RestoreOption(Mar2, 170, asOnCard: false, first: true));
        Assert.Equal(
            "Saved 2 Mar 2025, 10:12 · backed up " + CardTexts.When(Nov27) + " · 170 KB · the oldest",
            CardTexts.RestoreOption(Mar2, 170, asOnCard: false, first: true, backedUp: new DateTimeOffset(Nov27)));
        Assert.Equal("Backed up from memory card 1.", CardTexts.BackedUpFrom(Card1));
        Assert.Equal("This backup is the same as the save on the card.", CardTexts.SameAsOnCard);
        Assert.Equal("It needs 413 KB, and 284 KB is free once the save it replaces is gone.", CardTexts.BackupNoRoom(413, 284, replaces: true));
        Assert.Equal("It needs 413 KB, and 284 KB is free.", CardTexts.BackupNoRoom(413, 284, replaces: false));
        Assert.Equal("Memory card 1 isn't here: connect to the PS2, or use Copy to… for another card.", CardTexts.CardNotHere(Card1, CardKind.Ps2Slot));
        Assert.Equal("Loadout doesn't know which card this came from: use Copy to…", CardTexts.RestoreSourceUnknown);
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is restored as saved 20 Nov 2026, 21:30", "On memory card 1. The one it replaced is in Backups on this PC."),
            CardTexts.Restored(Kh2, Nov20, Card1, replaced: true));

        // The put-right's restore says it as Restore… does (12c).
        Assert.Equal(CardTexts.Restored(Kh2, Nov20, Card1, replaced: false), CardTexts.HalfDeletedRestored(Kh2, Nov20, 0));
        Assert.Equal("On memory card 1.", CardTexts.HalfDeletedRestored(Kh2, Nov20, 0).Detail);

        Assert.Equal("Puts an earlier backup of the save back on the card it came from.", CardTexts.RestoreTip);
        Assert.Equal("Select one save to choose which backup goes back.", CardTexts.RestoreOneSave);
        Assert.Equal("No backup of this save differs from the one on the card.", CardTexts.RestoreNoneDiffers);

        // Other cards, both flags, and the busy line.
        Assert.EndsWith("backed up to this PC first. " + StayOn, CardTexts.RestoreQuestion(Kh2, OplKh2, CardKind.OplOnHdd, onCard: true).Body, StringComparison.Ordinal);
        Assert.Equal(
            "The save on PCSX2's Mcd001 is replaced with the backup you choose. The one there now is backed up to this PC first.",
            CardTexts.RestoreQuestion(Kh2, Mcd001, CardKind.Pcsx2File, onCard: true).Body);
        Assert.Equal("Saved 2 Mar 2025, 10:12 · 170 KB · the same as on the card · the oldest", CardTexts.RestoreOption(Mar2, 170, asOnCard: true, first: true));
        Assert.Equal("OPL's card for Kingdom Hearts II on USBSTICK (X:) isn't here: plug its drive in, or use Copy to… for another card.", CardTexts.CardNotHere(DriveKh2, CardKind.OplOnDrive));
        Assert.Equal("PCSX2's Mcd001 isn't here: use Copy to… for another card.", CardTexts.CardNotHere(Mcd001, CardKind.Pcsx2File));

        // Another PS2's memory card 1, while this one's is in.
        Assert.Equal(
            "Memory card 1 of Bedroom isn't here: connect to the PS2, or use Copy to… for another card.",
            CardTexts.CardNotHere(Slot1.On(new SeveralPs2s(_ => "Bedroom")).SentenceName, CardKind.Ps2Slot));
        var busy = CardTexts.RestoreBusy(Kh2, Card1, CardKind.Ps2Slot);
        Assert.Equal((CardNewsKind.Busy, "Restoring KINGDOM HEARTS II", "On memory card 1. " + StayCard1), (busy.Kind, busy.Headline, busy.Detail));
    }

    [Fact]
    public void FormatAsksForEachKindOfCard()
    {
        // The refusals are CardRules.Format's, pinned in full in CardRulesTests; one of each kind here.
        Assert.Equal(
            "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete….",
            CardRules.Format(Image("SYS-CONF/FREEMCB.CNF"), null, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        Assert.Equal(
            "Loadout never formats a card the PS2 starts a program from, and the PS2's DVD player update is on this one. To clear its saves, select them and choose Delete….",
            CardRules.Format(Image("BAEXEC-DVDPLAYER/osdmain.elf"), null, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        Assert.Equal(
            "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2.",
            CardRules.Format(Image(), null, unformatted: false, unlistable: true, pcsx2Running: false).Refusal);
        Assert.Equal(CardTexts.Pcsx2Running, CardRules.Format(Image(), null, unformatted: false, unlistable: false, pcsx2Running: true).Refusal);

        var items = new[] { CardTexts.SaveItem(Kh2, 184), CardTexts.AndMore(3), "Your System Configuration · 5 KB · the PS2 makes it again when it plays a game" };
        var question = CardTexts.FormatQuestion(Card2, 9, 2140, items);
        Assert.Equal(
            (
                "Format memory card 2?",
                "Formatting erases everything on memory card 2: 9 saves, 2.1 MB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. "
                    + StayCard,
                CardQuestionKind.Warn,
                true,
                true,
                "_Back up and format",
                "Cancel"),
            Parts(question));
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "and 3 more", "Your System Configuration · 5 KB · the PS2 makes it again when it plays a game"], question.Items);
        Assert.Equal(
            ("Memory card 2 has no saves. Formatting makes it a fresh, empty PS2 memory card. " + StayCard, "_Format"),
            (CardTexts.FormatQuestion(Card2, 0, 0, []).Body, CardTexts.FormatQuestion(Card2, 0, 0, []).Confirm));
        Assert.Equal(
            (
                "Format memory card 2?",
                "Memory card 2 isn't formatted, so there's nothing on it to read or back up. Formatting makes it an empty PS2 memory card. " + StayCard,
                CardQuestionKind.Warn,
                true,
                true,
                "_Format",
                "Cancel"),
            Parts(CardTexts.FormatUnformattedQuestion(Card2)));
        Assert.Equal(
            (
                "Format OPL's card for Kingdom Hearts II?",
                "Formatting erases everything on it: 3 saves, 412 KB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. The card keeps its name and its 8 MB, so OPL goes on using it. "
                    + StayOn,
                CardQuestionKind.Warn,
                true,
                true,
                "_Back up and format",
                "Cancel"),
            Parts(CardTexts.FormatImageQuestion(OplKh2, CardKind.OplOnHdd, 3, 412, [], 8)));
        Assert.Equal(
            "Formatting erases everything on it: 3 saves, 412 KB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. The card keeps its name and its 64 MB, so OPL goes on using it.",
            CardTexts.FormatImageQuestion(DriveKh2, CardKind.OplOnDrive, 3, 412, [], 64).Body);

        // A card whose size isn't known, and PCSX2's.
        Assert.Contains(" The card keeps its name and size, so OPL goes on using it.", CardTexts.FormatImageQuestion(DriveKh2, CardKind.OplOnDrive, 3, 412, []).Body, StringComparison.Ordinal);
        Assert.Equal("Format PCSX2's Mcd001?", CardTexts.FormatImageQuestion(Mcd001, CardKind.Pcsx2File, 3, 412, []).Title);
        Assert.EndsWith(
            "Loadout backs up the whole card to this PC first, and you can copy saves back from it. The card keeps its name and size, so PCSX2 goes on using it.",
            CardTexts.FormatImageQuestion(Mcd001, CardKind.Pcsx2File, 3, 412, []).Body,
            StringComparison.Ordinal);

        // Some saves can't be read during the backup.
        var unread = new[] { Ffx + " · " + CardTexts.HoldsFolder, Sh2 };
        var anyway = CardTexts.FormatAnywayQuestion(Card2, 7, 9, unread);
        Assert.Equal(
            (
                "Some saves on memory card 2 can't be read",
                "Loadout backed up 7 of 9 saves to this PC. These 2 can't be read, so formatting loses them. If the card is damaged, formatting may be the only way to use it again.",
                CardQuestionKind.Warn,
                true,
                true,
                "_Format anyway",
                "Cancel"),
            Parts(anyway));
        Assert.Equal(unread, anyway.Items);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 wasn't formatted", "The 7 saves Loadout could read are in its backup under WHOLE-CARD BACKUPS."), CardTexts.FormatCancelled(Card2, 7));

        // News: its backup, then the format with no Cancel.
        Assert.Equal("Backing up memory card 2 · 3 of 9", CardTexts.WholeCardBusy(Card2, 3, 9, Folder).Headline);
        var formatting = CardTexts.Formatting(Card2, CardKind.Ps2Slot);
        Assert.Equal((CardNewsKind.Busy, "Formatting memory card 2", StayCard, "Formatting a card"), (formatting.Kind, formatting.Headline, formatting.Detail, formatting.RailLine));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "Memory card 2 is formatted", "It's empty now. Its backup is under WHOLE-CARD BACKUPS."),
            CardTexts.Formatted(Card2, @"C:\PS2 Saves\Whole cards\Memory card 2 · 2026-11-27 14.05.ps2"));
        Assert.Equal("Erases the card and makes it an empty PS2 memory card, after backing up the whole card to this PC.", CardTexts.FormatTip);

        // An image with no saves, PCSX2's place, one unread, the counts of one, a card with no backup, OPL's card formatting.
        Assert.Equal(
            ("OPL's card for Kingdom Hearts II has no saves. Formatting makes it a fresh, empty PS2 memory card. The card keeps its name and its 8 MB, so OPL goes on using it. " + StayOn, "_Format"),
            (CardTexts.FormatImageQuestion(OplKh2, CardKind.OplOnHdd, 0, 0, [], 8).Body, CardTexts.FormatImageQuestion(OplKh2, CardKind.OplOnHdd, 0, 0, []).Confirm));
        Assert.StartsWith("Formatting erases everything on it: 1 save, 184 KB. ", CardTexts.FormatImageQuestion(Mcd001, CardKind.Pcsx2File, 1, 184, []).Body, StringComparison.Ordinal);
        Assert.Equal(
            "Loadout backed up 8 of 9 saves to this PC. This one can't be read, so formatting loses it. If the card is damaged, formatting may be the only way to use it again.",
            CardTexts.FormatAnywayQuestion(Card2, 8, 9, [Ffx]).Body);
        Assert.Equal("The save Loadout could read is in its backup under WHOLE-CARD BACKUPS.", CardTexts.FormatCancelled(Card2, 1).Detail);
        Assert.Equal("Loadout could read none of its saves; its backup under WHOLE-CARD BACKUPS holds the rest of the card.", CardTexts.FormatCancelled(Card2, 0).Detail);
        Assert.Equal("It's empty now.", CardTexts.Formatted(Card2, backupFile: null).Detail);

        // A file that wasn't a card is kept as it was, as a .bin, which Loadout can't open as a card.
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "OPL's card for Kingdom Hearts II is formatted", "It's empty now. Its contents are kept as a file under WHOLE-CARD BACKUPS."),
            CardTexts.Formatted(OplKh2, @"C:\PS2 Saves\Whole cards\OPL SLUS_210.05_0 · 2026-11-27 14.05.bin"));
        Assert.Equal(StayOn, CardTexts.Formatting(OplKh2, CardKind.OplOnHdd).Detail);
        Assert.Equal(Pcsx2Closed, CardTexts.Formatting(Mcd001, CardKind.Pcsx2File).Detail);
    }

    [Fact]
    public void BackupsOnThisPcSayWhenTheyAreTheOnlyCopies()
    {
        var question = CardTexts.DeleteBackupsQuestion([Kh2, Ffx], 7, gone: []);
        Assert.Equal(
            ("Delete the backups of 2 saves?", "Their 7 backups on this PC are deleted for good. The saves on their cards stay as they are.", CardQuestionKind.Warn, true, true, "_Delete for good", "Cancel"),
            Parts(question));
        Assert.Equal(
            "Their 7 backups on this PC are deleted for good. KINGDOM HEARTS II isn't on its card any more: these are its only copies.",
            CardTexts.DeleteBackupsQuestion([Kh2, Ffx], 7, gone: [Kh2]).Body);
        Assert.Equal(
            "Their 7 backups on this PC are deleted for good. 2 of them aren't on their cards any more: these are their only copies.",
            CardTexts.DeleteBackupsQuestion([Kh2, Ffx], 7, gone: [Kh2, Ffx]).Body);

        Assert.Equal(
            (
                "Delete this backup of memory card 1?",
                "\"Memory card 1 · 2026-11-27 14.05.ps2\" is deleted from this PC for good. The card stays as it is.",
                CardQuestionKind.Warn,
                true,
                true,
                "_Delete for good",
                "Cancel"),
            Parts(CardTexts.DeleteWholeCardQuestion("Memory card 1 · 2026-11-27 14.05.ps2", Card1, WholeCardReason.Asked)));
        Assert.Equal(
            "\"Memory card 2 · 2026-11-27 14.05.ps2\" is deleted from this PC for good. It is the only copy of what memory card 2 held before it was formatted.",
            CardTexts.DeleteWholeCardQuestion("Memory card 2 · 2026-11-27 14.05.ps2", Card2, WholeCardReason.BeforeFormat).Body);
        Assert.Equal(
            "\"OPL SLUS_210.05_0 · 2026-11-27 14.05.ps2\" is deleted from this PC for good. It is the copy of OPL's card for Kingdom Hearts II from before a change that didn't finish.",
            CardTexts.DeleteWholeCardQuestion("OPL SLUS_210.05_0 · 2026-11-27 14.05.ps2", OplKh2, WholeCardReason.CutChange).Body);
        Assert.Equal("From memory card 1 · 5 backups", CardTexts.BackupsListLine(Slot1, 5));

        // One save, one backup, and the cards Give memory cards… or an install replaced.
        Assert.Equal(
            ("Delete the backups of KINGDOM HEARTS II?", "Its 5 backups on this PC are deleted for good. The save on its card stays as it is."),
            (CardTexts.DeleteBackupsQuestion([Kh2], 5, gone: []).Title, CardTexts.DeleteBackupsQuestion([Kh2], 5, gone: []).Body));
        Assert.Equal(
            "Its backup on this PC is deleted for good. KINGDOM HEARTS II isn't on its card any more: this is its only copy.",
            CardTexts.DeleteBackupsQuestion([Kh2], 1, gone: [Kh2]).Body);
        Assert.EndsWith(
            " It is the only copy of what OPL's card for Kingdom Hearts II held before Give memory cards… replaced it.",
            CardTexts.DeleteWholeCardQuestion("OPL SLUS_210.05_0 · 2026-11-27 14.05.ps2", OplKh2, WholeCardReason.BeforeGiveMemoryCards).Body,
            StringComparison.Ordinal);
        Assert.EndsWith(
            " It is the only copy of what OPL's card for Kingdom Hearts II held before an install replaced it.",
            CardTexts.DeleteWholeCardQuestion("OPL SLUS_210.05_0 · 2026-11-27 14.05.ps2", OplKh2, WholeCardReason.BeforeInstall).Body,
            StringComparison.Ordinal);
        Assert.Equal("From a card Loadout doesn't know · 1 backup", CardTexts.BackupsListLine(CardSource.Unknown, 1));
    }

    /// <summary>12c's put-right texts, as they are (C13-9): which button is Confirm and which Cancel, Cancel the default.</summary>
    [Fact]
    public void AWriteCutShortIsToldAtTheNextConnect()
    {
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "OPL's card for Kingdom Hearts II is back as it was",
                "The PS2 went off or the connection was lost while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again."),
            CardTexts.OplBackAsItWas(OplKh2, Made, thereKept: false));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II isn't whole",
                "Loadout couldn't put its backup back. The device is not ready. The backup is under WHOLE-CARD BACKUPS; Connect again to try once more."),
            CardTexts.OplNotWhole(OplKh2, "The device is not ready."));

        // The failure's message as a sentence of its own, never capitalised after a colon.
        Assert.Equal(
            "Loadout couldn't put its backup back. It didn't read back as Loadout wrote it. The backup is under WHOLE-CARD BACKUPS; plug the drive in again to try once more.",
            CardTexts.DriveNotWhole(DriveKh2, CardTexts.OplNotAsWritten).Detail);
        Assert.Equal(
            "Loadout couldn't check it after a change that didn't finish. Loadout Bay did not answer. Its backup from before the change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS; Connect again to try once more.",
            CardTexts.OplNotChecked(OplKh2, Made, "Loadout Bay did not answer.").Detail);
        Assert.Equal(
            "A change to it didn't finish, and Loadout couldn't check it. The connection was lost. Connect again to try once more.",
            CardTexts.CardNotChecked(0, "The connection was lost.").Detail);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was",
                "The drive was taken out while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again."),
            CardTexts.DriveBackAsItWas(DriveKh2, Made));

        const string HalfWrittenBody =
            "The card was taken out, the PS2 went off or the connection was lost while Loadout was copying KINGDOM HEARTS II to memory card 2, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser.";

        // Each question of a put-right that writes the card says to leave it in.
        Assert.Equal(
            ("A save on memory card 2 may not be whole", HalfWrittenBody + " " + StayCard, CardQuestionKind.Warn, true, true, "_Delete it", "_Keep it"),
            Parts(CardTexts.HalfWritten(Kh2, 1, replacedSaved: null)));
        Assert.Equal(
            (HalfWrittenBody + " The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02. " + StayCard, "_Delete it and restore the one before", "_Keep it"),
            (CardTexts.HalfWritten(Kh2, 1, Oct12).Body, CardTexts.HalfWritten(Kh2, 1, Oct12).Confirm, CardTexts.HalfWritten(Kh2, 1, Oct12).Cancel));
        // I3: Windows' common failures in Loadout's words; any other keeps its own message.
        Assert.Equal("Windows doesn't let Loadout change PCSX2's Mcd001: it may be read-only or open in another program", CardTexts.WindowsFailure(new UnauthorizedAccessException("Access to the path is denied."), "PCSX2's Mcd001"));
        // Refused in a folder, the saves backups folder too, its permissions are the likelier cause.
        Assert.Equal("Windows doesn't let Loadout change the saves backups folder: its permissions may not allow it", CardTexts.WindowsFailure(new UnauthorizedAccessException("Access to the path is denied."), CardTexts.SavesBackupsFolder));
        Assert.Equal("Windows doesn't let Loadout change My saves: its permissions may not allow it", CardTexts.WindowsFailure(new UnauthorizedAccessException("Access to the path is denied."), "My saves", folder: true));
        Assert.Equal("USBSTICK (X:) is full", CardTexts.WindowsFailure(new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)), "OPL's card for Bully SE", "USBSTICK (X:)"));
        Assert.Equal("USBSTICK (X:) is full", CardTexts.WindowsFailure(new IOException("The disk is full.", unchecked((int)0x80070027)), "OPL's card for Bully SE", "USBSTICK (X:)"));
        Assert.Equal(
            "The disk that holds the saves backups folder is full",
            CardTexts.WindowsFailure(new SaveBackupException("There is not enough space on the disk.", new IOException("There is not enough space on the disk.", unchecked((int)0x80070070))), CardTexts.SavesBackupsFolder));
        Assert.Equal("Another program has PCSX2's Mcd001 open", CardTexts.WindowsFailure(new IOException("in use", unchecked((int)0x80070020)), "PCSX2's Mcd001"));
        Assert.Equal("PCSX2's Mcd001 isn't there any more", CardTexts.WindowsFailure(new DirectoryNotFoundException("Could not find a part of the path."), "PCSX2's Mcd001"));

        // M5: a read Windows doesn't allow has words of its own (a read-only file reads).
        Assert.Equal(
            "Loadout couldn't read PCSX2's Mcd001: Windows doesn't let Loadout open PCSX2's Mcd001.",
            CardTexts.CardNotRead("PCSX2's Mcd001", new UnauthorizedAccessException("Access to the path is denied.")));
        Assert.Equal(
            "another program has PCSX2's Mcd001 open, so the one there can't be backed up first",
            CardTexts.ThereNotBackedUpFor(new SaveRead("BASLUS-21005KH2S00", null, "Another program has PCSX2's Mcd001 open") { CardFailed = true }));
        Assert.Equal(CardTexts.ThereNotBackedUp, CardTexts.ThereNotBackedUpFor(new SaveRead("BASLUS-21005KH2S00", null, "It isn't a save.")));
        Assert.Null(CardTexts.WindowsFailure(new IOException("Not one of Windows' own errors", unchecked((int)0x800A0020)), "PCSX2's Mcd001"));
        Assert.Null(CardTexts.WindowsFailure(new Loadout.Bay.LoadoutBayException("Loadout Bay closed the connection."), "memory card 1"));

        // J3: a save Restore… was writing is spoken of as a restore.
        Assert.Equal(
            "KINGDOM HEARTS II is backed up on this PC, so deleting this copy loses nothing. Restore it again afterwards. The card was taken out, the PS2 went off or the connection was lost while Loadout was restoring it to memory card 2, so the copy there may be incomplete. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02. " + StayCard,
            CardTexts.HalfWritten(Kh2, 1, Oct12, backedUp: true, restoring: true).Body);
        Assert.StartsWith(
            "The card was taken out, the PS2 went off or the connection was lost while Loadout was restoring KINGDOM HEARTS II to memory card 2, so the save there may be incomplete.",
            CardTexts.HalfWritten(Kh2, 1, replacedSaved: null, restoring: true).Body,
            StringComparison.Ordinal);
        Assert.Contains("Copy it again afterwards.", CardTexts.HalfWritten(Kh2, 1, Oct12, backedUp: true).Body, StringComparison.Ordinal);
        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 2", ""), CardTexts.HalfWrittenDeleted(Kh2, 1, restored: false));
        Assert.Equal("The incomplete KINGDOM HEARTS II is deleted from memory card 2 and the one before is restored", CardTexts.HalfWrittenDeleted(Kh2, 1, restored: true).Headline);
        Assert.Equal(
            (
                "A save on memory card 1 was only partly deleted",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole. " + StayCard,
                CardQuestionKind.Warn,
                true,
                true,
                "_Finish deleting it",
                "_Restore it"),
            Parts(CardTexts.HalfDeleted(Kh2, 0)));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "Memory card 2 may not be formatted whole",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was formatting it. Its backup is under WHOLE-CARD BACKUPS: format the card again, then Copy to… puts saves back."),
            CardTexts.FormatCutShort(1, backedUp: true));
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "Memory card 2 may not be formatted whole", "The card was taken out, the PS2 went off or the connection was lost while Loadout was formatting it. Format the card again."),
            CardTexts.FormatCutShort(1, backedUp: false));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "KINGDOM HEARTS II isn't on memory card 1",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back."),
            CardTexts.ReplaceCut(Kh2, 0, Oct12));
    }

    // The card taken out is one cause of a save's cut change among three (the console test of 0.12.0-dev.236, where the next
    // Connect's question named the two others); when the job saw it, the record keeps that, and it is the only one told.
    [Fact]
    public void ACutChangeWhoseCardWasTakenOutSaysOnlyThat()
    {
        Assert.Equal(
            "The card was taken out while Loadout was copying KINGDOM HEARTS II to memory card 2, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser. " + StayCard,
            CardTexts.HalfWritten(Kh2, 1, replacedSaved: null, ended: CardJobEnd.TakenOut).Body);
        Assert.Equal(
            "KINGDOM HEARTS II is still on memory card 1, so deleting this copy loses nothing. Copy it again afterwards. The card was taken out while Loadout was copying it to memory card 2, so the copy there may be incomplete. " + StayCard,
            CardTexts.HalfWritten(Kh2, 1, replacedSaved: null, stillOnSlot: 0, ended: CardJobEnd.TakenOut).Body);
        Assert.Equal(
            "The card was taken out while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole. " + StayCard,
            CardTexts.HalfDeleted(Kh2, 0, ended: CardJobEnd.TakenOut).Body);
        Assert.Equal(
            "The card was taken out while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back.",
            CardTexts.ReplaceCut(Kh2, 0, Oct12, CardJobEnd.TakenOut).Detail);
        Assert.Equal(
            "The card was taken out while Loadout was copying it to memory card 1, and the save there was changed after that, so Loadout left it as it is.",
            CardTexts.ChangedAfterCut(Kh2, 0, deleting: false, restoring: false, null, CardJobEnd.TakenOut).Detail);
        Assert.Equal("The card was taken out while Loadout was formatting it. Format the card again.", CardTexts.FormatCutShort(1, backedUp: false, CardJobEnd.TakenOut).Detail);
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is on memory card 1 after all", "The card was taken out just after Loadout wrote it. The save is whole."),
            CardTexts.ThereAfterAll(Kh2, 0, CardJobEnd.TakenOut));
    }

    // A change the job itself saw fail, the card in its slot and the connection up: none of the three causes is true then, so
    // the next Connect says that Loadout couldn't finish it.
    [Fact]
    public void ACutChangeThatFailedWithTheCardThereSaysOnlyThatLoadoutCouldntFinishIt()
    {
        const CardJobEnd Failed = CardJobEnd.Failed;
        Assert.Equal(
            "Loadout couldn't finish copying KINGDOM HEARTS II to memory card 2, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser. " + StayCard,
            CardTexts.HalfWritten(Kh2, 1, replacedSaved: null, ended: Failed).Body);
        Assert.Equal(
            "KINGDOM HEARTS II is backed up on this PC, so deleting this copy loses nothing. Restore it again afterwards. Loadout couldn't finish restoring it to memory card 2, so the copy there may be incomplete. " + StayCard,
            CardTexts.HalfWritten(Kh2, 1, replacedSaved: null, backedUp: true, restoring: true, ended: Failed).Body);
        Assert.Equal("Loadout couldn't finish deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole. " + StayCard, CardTexts.HalfDeleted(Kh2, 0, ended: Failed).Body);
        Assert.Equal("Loadout couldn't finish replacing it, so it is no longer on the card.", CardTexts.ReplaceCut(Kh2, 0, null, Failed).Detail);
        Assert.Equal(
            "Loadout couldn't finish copying it to memory card 1, and the save there was changed after that, so Loadout left it as it is.",
            CardTexts.ChangedAfterCut(Kh2, 0, deleting: false, restoring: false, null, Failed).Detail);
        Assert.Equal("Loadout couldn't finish formatting it. Format the card again.", CardTexts.FormatCutShort(1, backedUp: false, Failed).Detail);
        Assert.Equal(("KINGDOM HEARTS II is on memory card 2 after all", "The card gave an error, but the save on it is whole."), (CardTexts.ThereAfterAll(Kh2, 1, Failed).Headline, CardTexts.ThereAfterAll(Kh2, 1, Failed).Detail));
    }

    [Fact]
    public void APutRightThatCantPutBackAnAnswerAndTheWaysOutSayWhatTheyDo()
    {
        // C17-3: OPL's card whose backup can't put it back: no longer matching or gone, only read until it is used as it is;
        // held by another program, to try again.
        const string Cut = "The PS2 went off or the connection was lost while Loadout was changing it, and ";
        const string OnlyRead = ", so Loadout changed nothing on it. Loadout only reads the card until you choose Use the card as it is… on its right-click menu.";
        const string MayNot = "OPL's card for Kingdom Hearts II may not be whole";
        Assert.Equal(
            new CardNews(CardNewsKind.Error, MayNot, Cut + "its backup on this PC no longer matches the card from before the change" + OnlyRead),
            CardTexts.OplBackupNoLongerMatches(OplKh2));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, MayNot, Cut + "its backup from before the change is no longer on this PC" + OnlyRead),
            CardTexts.OplBackupGone(OplKh2));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, MayNot, "Loadout can't read its backup on this PC now: The process cannot access the file. Close any program that may be using it, then connect again."),
            CardTexts.OplBackupBusy(OplKh2, "The process cannot access the file."));

        // C17-8: an answer that writes a memory card says to leave the card in; how it failed.
        var busy = CardTexts.PuttingRight(1);
        Assert.Equal((CardNewsKind.Busy, "Checking memory card 2", StayCard, "Checking a card"), (busy.Kind, busy.Headline, busy.Detail, busy.RailLine));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Loadout left memory card 2 as it was", "It changed since Loadout asked about it. Connect again, and Loadout checks it."), CardTexts.PutRightChanged(1));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Loadout couldn't finish checking memory card 2", "The connection was lost. Connect again, and Loadout checks it."),
            CardTexts.PutRightFailed(1, "The connection was lost."));

        // C17-4: the ways out at the card, as links and menu items.
        Assert.Equal(
            ("_Use the card as it is…", "A change to this card didn't finish, and Loadout can't undo it: it only reads the card until you choose to use it as it is."),
            (CardTexts.UseAsItIsLink, CardTexts.UseAsItIsTip));
        Assert.Equal(
            ("_Leave it as it is…", "A change to a save on this card didn't finish, and Loadout can't tell what it left: it checks it at each Connect until you leave it as it is."),
            (CardTexts.LeaveAsItIsLink, CardTexts.LeaveAsItIsTip));
    }

    [Fact]
    public void GiveMemoryCardsAndAnInstallBackUpTheCardsTheyReplace()
    {
        Assert.Equal("The saves on the cards it replaces are backed up to this PC first (PS2 Setup's Memory cards lists them).", CardTexts.GiveCardsReplaceLine);

        // An install's question before it replaces cards with empty ones: what is kept first.
        Assert.Equal(
            "The saves on the cards it replaces are backed up to this PC first (PS2 Setup's Memory cards lists them). Then the game gets an empty card.",
            CardTexts.ReplaceWithEmptyBody(1));
        Assert.EndsWith(" Then each game gets an empty card.", CardTexts.ReplaceWithEmptyBody(3), StringComparison.Ordinal);
        Assert.Equal(new CardNews(CardNewsKind.Busy, "Backing up OPL's card for Kingdom Hearts II", "Before Give memory cards… replaces it."), CardTexts.ReplacedCardBusy(OplKh2, install: false));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Nothing was replaced",
                "Loadout couldn't back up OPL's card for Kingdom Hearts II to this PC first: Access to the path is denied. Check the saves backups folder in Settings."),
            CardTexts.BackupFailed(BackupFirst.Replace, OplKh2, "Access to the path is denied."));

        // The install's own, and its whole-card backup's label (C13-3).
        Assert.Equal("Before the install replaces it.", CardTexts.ReplacedCardBusy(OplKh2, install: true).Detail);
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05 before an install replaced it · 3 saves", CardTexts.WholeCardLine(Made, 3, WholeCardReason.BeforeInstall));
    }

    [Fact]
    public void AutomaticBackupsAskOnceAndSayWhatTheyCopied()
    {
        Assert.Equal(
            (
                "Back up this PS2's saves at each Connect?",
                "Loadout copies new and changed saves from this PS2 to this PC each time it connects. It only reads the PS2. The first time can take a few minutes. Settings can change this later.",
                CardQuestionKind.Question,
                false,
                false,
                "_Back up at each Connect",
                "_Don't back up"),
            Parts(CardTexts.AutoBackupQuestion()));
        var busy = CardTexts.AutoBackupBusy(Card1, 3, 12);
        Assert.Equal(
            (CardNewsKind.Busy, "Backing up the PS2's saves · 3 of 12", "New and changed saves, from memory card 1. Loadout only reads the cards.", "Backing up 3 of 12"),
            (busy.Kind, busy.Headline, busy.Detail, busy.RailLine));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "3 new or changed, today at 14:05. Backups on this PC has them."),
            CardTexts.AutoBackedUp(3, Made, since: null));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "Nothing new or changed since 20 Nov 2026."),
            CardTexts.AutoBackedUp(0, Made, since: Local(2026, 11, 20, 21, 30)));
        // A run that gave way names what took Loadout Bay, as news that only says it waits, no success mark.
        Assert.Equal(
            new CardNews(CardNewsKind.Info, "Backing up the PS2's saves waits", "Loadout Bay is installing games; the saves are backed up when it's done."),
            CardTexts.AutoBackupGaveWay(BayUse.Install));
        Assert.Equal("Installed Games is using Loadout Bay; the saves are backed up when it's done.", CardTexts.AutoBackupGaveWay(BayUse.InstalledGames).Detail);
        Assert.Equal("PS2 Setup is using Loadout Bay; the saves are backed up when it's done.", CardTexts.AutoBackupGaveWay(BayUse.CardJob).Detail);
        Assert.Equal("Loadout is changing OPL's partition; the saves are backed up when it's done.", CardTexts.AutoBackupGaveWay(BayUse.OplMove).Detail);
        Assert.Equal("Loadout is removing OPL's old partition; the saves are backed up when it's done.", CardTexts.AutoBackupGaveWay(BayUse.OplRemoval).Detail);
        Assert.Equal("Another page is using Loadout Bay; the saves are backed up when it's done.", CardTexts.AutoBackupGaveWay(null).Detail);
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "1 save couldn't be backed up", "FINAL FANTASY X on memory card 1: The device is not ready. The others are."),
            CardTexts.SavesNotBackedUp([(Ffx, Card1, "The device is not ready.")], othersDone: true));

        // Settings' rows.
        Assert.Equal(("Saves", "Automatic backups"), (CardTexts.SavesBackupsRow, CardTexts.AutoBackupsRow));
        Assert.Equal("Loadout keeps the newest 5 backups of each save, its first, and those you keep for good. Whole cards stay until you delete them.", CardTexts.SavesBackupsTip);
        Assert.Equal(("Change the saves backups folder", "Choose where Loadout keeps saves"), (CardTexts.ChangeSavesFolderName, CardTexts.SavesFolderDialogTitle));
        Assert.Equal(
            (
                "Move the saves backups?",
                @"34 saves (12.4 MB) are backed up in %USERPROFILE%\Documents\PS2 Saves. Loadout moves them to the new folder, so Backups on this PC and Restore… keep working.",
                CardQuestionKind.Question,
                false,
                false,
                "_Move them",
                "Cancel"),
            Parts(CardTexts.MoveBackupsQuestion(34, 13_002_342, @"%USERPROFILE%\Documents\PS2 Saves")));
        Assert.Equal("Back up the PS2's saves at each Connect", CardTexts.AutoBackupBox);
        Assert.Equal(
            "Loadout backs up a save when it's new or has changed since its last backup, from the PS2's memory cards and OPL's game cards on its hard disk, and keeps the newest 5 backups of each, its first, and those you keep for good. It only reads the cards, and it waits while you install games or change the PS2.",
            CardTexts.AutoBackupInfo);
        Assert.Equal("For the PS2 at 192.168.77.2.", CardTexts.AutoBackupFor("192.168.77.2"));
        Assert.Equal("Loadout asks the first time it connects to a PS2.", CardTexts.AutoBackupFor(null));

        // One, and nothing ever.
        Assert.Equal("1 new or changed, today at 14:05. Backups on this PC has it.", CardTexts.AutoBackedUp(1, Made, since: null).Detail);
        Assert.Equal("Nothing new or changed.", CardTexts.AutoBackedUp(0, Made, since: null).Detail);
        Assert.StartsWith("1 save (84 KB) is backed up in ", CardTexts.MoveBackupsQuestion(1, 86_000, Folder).Body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAppsWordsForTheAutomaticBackupAndTheSavesFolderMoveAreTheirOwn()
    {
        // Not in the design.
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "Backing up the PS2's saves stopped", "The saves not backed up yet are copied at the next Connect."),
            CardTexts.AutoBackupStopped());
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "The PS2's saves weren't all backed up", "Another PS2 answers at 192.168.77.2 now. The next Connect backs up the rest."),
            CardTexts.AutoBackupCut(Ps2Texts.AnswersAt("192.168.77.2")));
        Assert.Equal(
            "Loadout couldn't reach Loadout Bay. The next Connect backs up the rest.",
            CardTexts.AutoBackupCut("Loadout couldn't reach Loadout Bay.").Detail);
        Assert.Equal(
            "The automatic backup of the PS2's saves didn't run: The connection was lost. The next Connect tries again.",
            CardTexts.AutoBackupDidntRun("The connection was lost."));
        Assert.Equal(
            ("Loadout backs up this PS2's saves at each Connect.", "Loadout doesn't back up this PS2's saves at Connect; Settings can change that."),
            (CardTexts.AutoBackupOn, CardTexts.AutoBackupOff));
        Assert.Equal("Moving the saves backups to the new folder… 40%", CardTexts.MovingBackups(40));
        Assert.Equal("Stops backing up the PS2's saves; those not backed up yet are copied at the next Connect.", CardTexts.AutoBackupCancelTip);
        Assert.Equal(
            (
                "Not all saves backups were moved",
                @"The disk is full. Loadout still keeps them in C:\Users\you\Documents\PS2 Saves; choose the new folder again to move the rest.",
                CardQuestionKind.Error,
                false,
                true,
                string.Empty,
                "OK"),
            Parts(CardTexts.MoveBackupsFailed("The disk is full.", @"C:\Users\you\Documents\PS2 Saves")));
        Assert.Equal(
            (
                "The saves backups can't move there",
                @"""C:\Saves\Inside"" is in the saves folder itself. Choose another folder.",
                CardQuestionKind.Error,
                false,
                true,
                string.Empty,
                "OK"),
            Parts(CardTexts.MoveBackupsRefused(@"""C:\Saves\Inside"" is in the saves folder itself.")));

        // With only whole cards backed up, the move question doesn't count saves.
        Assert.Equal(
            @"Whole-card backups (8.0 MB) are kept in C:\Saves. Loadout moves them to the new folder, so Backups on this PC and Restore… keep working.",
            CardTexts.MoveBackupsQuestion(0, 8_388_608, @"C:\Saves").Body);
    }

    [Fact]
    public void ClosingLoadoutDuringAWriteAsksOrSaysToWait()
    {
        Assert.Equal(
            (
                "Stop writing memory card 2?",
                "Loadout is copying saves to it. If it stops now, the save being copied is removed again; the ones before it stay.",
                CardQuestionKind.Warn,
                false,
                true,
                "_Stop and close",
                "Keep copying"),
            Parts(CardTexts.StopWritingQuestion(Card2)));
        Assert.Equal("Loadout is formatting memory card 2. Wait until it's done: stopping now could leave the card unusable.", CardTexts.WaitFormatting(Card2));
        Assert.Equal("Loadout is writing OPL's card for Kingdom Hearts II. Wait until it's done: it takes a few seconds.", CardTexts.WaitWriting(OplKh2));
        Assert.Equal("Stops after removing the save being copied; the saves before it are done.", CardTexts.CancelTip);
        Assert.Equal("Go to PS2 Setup", CardTexts.RailTip);

        // The busy lines of the steps no Cancel stops carry the message closing Loadout shows then; the others none.
        Assert.Equal(CardTexts.WaitFormatting(Card2), CardTexts.Formatting(Card2, CardKind.Ps2Slot).NoStop);
        Assert.Equal(CardTexts.WaitFormatting(OplKh2), CardTexts.Formatting(OplKh2, CardKind.OplOnHdd).NoStop);
        Assert.Equal(CardTexts.WaitWriting(OplKh2), CardTexts.WritingImage(OplKh2, CardKind.OplOnHdd, null).NoStop);
        Assert.Equal(CardTexts.WaitWriting(DriveKh2), CardTexts.WritingImage(DriveKh2, CardKind.OplOnDrive, Drive).NoStop);
        Assert.Null(CardTexts.CopyBusy(Card2, CardKind.Ps2Slot, Ffx, 2, 5, moving: false).NoStop);
        Assert.Null(CardTexts.DeleteBusy(Card1, CardKind.Ps2Slot, 1, 2, 2).NoStop);
        Assert.Null(CardTexts.WholeCardBusy(Card1, 4, 12, Folder).NoStop);

        // That message, OK only.
        Assert.Equal(
            ("Loadout can't close yet", CardTexts.WaitFormatting(Card2), CardQuestionKind.Warn, false, false, string.Empty, "OK"),
            Parts(CardTexts.WaitBeforeClosing(CardTexts.WaitFormatting(Card2))));
    }

    [Fact]
    public void CancelAndClosingSayWhatStoppingEachJobDoes()
    {
        // F10: Cancel's tooltip for each kind of job, the design's for a copy.
        Assert.Equal(CardTexts.CancelTip, CardTexts.CancelTipFor(CardCancelKind.Copy));
        Assert.Equal("Stops reading the card; nothing changes.", CardTexts.CancelTipFor(CardCancelKind.Reading));
        Assert.Equal("Stops after removing the save being added; the saves before it are done.", CardTexts.CancelTipFor(CardCancelKind.Add));
        Assert.Equal("Stops after the save being deleted; the saves before it stay deleted, and Backups on this PC has them.", CardTexts.CancelTipFor(CardCancelKind.Delete));
        Assert.Equal("Stops and removes the save being written again; any restored before it stay, and Backups on this PC has any save that was replaced.", CardTexts.CancelTipFor(CardCancelKind.Restore));
        Assert.Equal("Stops after the save being backed up; the saves before it are on this PC.", CardTexts.CancelTipFor(CardCancelKind.BackUp));
        Assert.Equal("Stops backing up the card; nothing is kept on this PC.", CardTexts.CancelTipFor(CardCancelKind.BackUpWholeCard));
        Assert.Equal("Stops the backup before the card is formatted; nothing on the card changes.", CardTexts.CancelTipFor(CardCancelKind.Format));

        // Put them back replaces nothing, so neither speaks of a save that was replaced.
        Assert.Equal("Stops after removing the save being restored; the saves before it stay, and Backups on this PC has them all.", CardTexts.CancelTipFor(CardCancelKind.PutBack));
        Assert.Equal(
            ("Stop writing memory card 2?", "Loadout is restoring saves to it. If it stops now, the save being written is removed again; the ones before it stay. Backups on this PC has them all.", "_Stop and close", "Keep restoring"),
            Short(CardTexts.StopQuestion(Card2, CardCancelKind.PutBack)!));

        // The link's click reads the card first, for about seven seconds on a console: the line says what comes.
        Assert.Equal(new CardNews(CardNewsKind.Busy, "Reading memory card 1", "Loadout asks about the saves once it has read the card."), CardTexts.ReadingToPutBack("memory card 1", 2));
        Assert.Equal("Loadout asks about the save once it has read the card.", CardTexts.ReadingToPutBack("memory card 1", 1).Detail);

        // F4: closing's question fits the job that writes; a job that
        // only reads a card is stopped without one.
        Assert.Equal(Parts(CardTexts.StopWritingQuestion(Card2)), Parts(CardTexts.StopQuestion(Card2, CardCancelKind.Copy)!));
        Assert.Equal(
            ("Stop writing memory card 2?", "Loadout is adding saves to it. If it stops now, the save being added is removed again; the ones before it stay.", "_Stop and close", "Keep adding"),
            Short(CardTexts.StopQuestion(Card2, CardCancelKind.Add)!));
        Assert.Equal(
            ("Stop writing memory card 2?", "Loadout is deleting saves from it. If it stops now, the saves it deleted stay deleted, and Backups on this PC has each of them.", "_Stop and close", "Keep deleting"),
            Short(CardTexts.StopQuestion(Card2, CardCancelKind.Delete)!));
        Assert.Equal(
            ("Stop writing memory card 2?", "Loadout is restoring saves to it. If it stops now, the save being written is removed again; any restored before it stay, and Backups on this PC has any save that was replaced.", "_Stop and close", "Keep restoring"),
            Short(CardTexts.StopQuestion(Card2, CardCancelKind.Restore)!));
        Assert.Equal(
            ("Stop formatting memory card 2?", "Loadout is backing it up before formatting it. If it stops now, nothing on the card changes.", "_Stop and close", "Keep formatting"),
            Short(CardTexts.StopQuestion(Card2, CardCancelKind.Format)!));
        Assert.All([CardCancelKind.Reading, CardCancelKind.BackUp, CardCancelKind.BackUpWholeCard], kind => Assert.Null(CardTexts.StopQuestion(Card2, kind)));
        Assert.All(
            Enum.GetValues<CardCancelKind>().Select(kind => CardTexts.StopQuestion(Card2, kind)).OfType<CardQuestion>(),
            question => Assert.Equal((CardQuestionKind.Warn, false, true), (question.Kind, question.Destructive, question.CancelIsDefault)));

        // The room on PCSX2's folder card is its game's, for its saves going back together.
        Assert.Equal("it needs 184 KB, and 100 KB is free", CardTexts.PutBackNoRoom(184, 100, perGame: false));
        Assert.Equal("its game's saves need 900 KB, and 500 KB is free for them", CardTexts.PutBackNoRoom(900, 500, perGame: true));

        // F7: closing while a put-right's answer changes a memory card.
        Assert.Equal(
            "Loadout is checking a memory card after a change that didn't finish. Closing stops it, and the next Connect checks the card again.",
            CardTexts.ClosingWhilePuttingRight);

        // J2: closing while a Connect's put-right writes OPL's card's backup back, and while a job's own put-back does: the
        // same words, the Connect's adding what OPL does until then.
        const string PuttingBack = "Loadout is putting OPL's card for Kingdom Hearts II back as it was, after a change that didn't finish.";
        Assert.Equal(
            PuttingBack + " Closing stops it, and the next Connect puts it back again. OPL may not load this card until then.",
            CardTexts.ClosingWhilePuttingBack("OPL's card for Kingdom Hearts II"));
        Assert.Equal(
            PuttingBack + " Wait until it's done: stopping now could leave the card unusable.",
            CardTexts.WaitPuttingBack("OPL's card for Kingdom Hearts II"));

        static (string, string, string, string) Short(CardQuestion question) => (question.Title, question.Body, question.Confirm, question.Cancel);
    }

    [Fact]
    public void TheTabsJobsSayWhyTheOthersWait()
    {
        // The tab's actions while PS2 Setup runs something, the Apps page while a card job runs,
        // and an OPL card the background read hasn't read yet in Copy to…'s picker.
        Assert.Equal("Wait until what PS2 Setup is doing now is done.", CardTexts.WaitForPage);
        Assert.Equal(("Loadout Bay is busy", "PS2 Setup is copying saves. Try again when it's done."), CardTexts.CardJobBusy);
        Assert.Equal("Kingdom Hearts II · reading", CardTexts.TargetOptionOff("Kingdom Hearts II", CardTexts.ReadingWhy));
        Assert.Equal("Loadout is still reading OPL's card for Kingdom Hearts II. Try again once it's read.", CardTexts.StillReading(OplKh2));
    }

    [Fact]
    public void AJobsStatusesSayWhatHappened()
    {
        // M13.
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "Memory card 1 changed since Loadout read it", "Loadout read it again and changed nothing. Check the saves and try again."),
            CardTexts.CardChanged(Card1));

        // M14, with the saves done and with none.
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 2 isn't in the PS2",
                "2 of 5 saves were copied before it was taken out: KINGDOM HEARTS II and FINAL FANTASY X. Put it back and choose Connect again; Loadout then checks the save it was copying."),
            CardTexts.TakenOut(1, CardWork.Copy, [Kh2, Ffx], 5, cut: Sh2));
        Assert.Equal("Nothing changed on it. Put it back and choose Connect again.", CardTexts.TakenOut(1, CardWork.Copy, [], 5, cut: null).Detail);

        // M15.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "There isn't room on memory card 2", "SILENT HILL 2 needs 1.2 MB, and 380 KB is free. It wasn't copied; the 2 saves before it were."),
            CardTexts.NoRoom(Card2, CardWork.Copy, Sh2, 1203, 380, before: 2));

        // M16.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Loadout keeps this as it is", "Loadout Bay keeps FreeMcBoot's files as they are. Nothing changed."),
            CardTexts.GuardRefused("Loadout Bay keeps FreeMcBoot's files as they are."));

        // M17: a copy, a move, a delete, OPL's card; what is safe first, then what happened, then what to do.
        const string Lost = "The connection was lost while Loadout was writing FINAL FANTASY X to memory card 2. Choose Connect again: Loadout checks what the card has.";
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Some saves may not be copied", "The saves are still on memory card 1. " + Lost),
            CardTexts.ConnectionLost(CardWork.Copy, Ffx, Card2, Card1, 2, 2));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Some saves may not be copied", "The saves are still on memory card 1 or on this PC. " + Lost),
            CardTexts.ConnectionLost(CardWork.Move, Ffx, Card2, Card1, 2, 2));
        Assert.StartsWith(
            "Backups on this PC has every save it was deleting. The connection was lost while Loadout was deleting FINAL FANTASY X from memory card 2.",
            CardTexts.ConnectionLost(CardWork.Delete, Ffx, Card2, source: null, 2, 2).Detail,
            StringComparison.Ordinal);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be copied",
                "The saves are still on memory card 1. The connection was lost while Loadout was writing OPL's card for Kingdom Hearts II. Choose Connect again: Loadout checks that card and puts it back as it was if needed."),
            CardTexts.ConnectionLostOpl(CardWork.Copy, OplKh2, Card1, 2, 2));

        // M18, before each change.
        const string CouldntBackUp = "Loadout couldn't back up KINGDOM HEARTS II to this PC first: The disk is full. Check the saves backups folder in Settings.";
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was deleted", CouldntBackUp), CardTexts.BackupFailed(BackupFirst.Delete, Kh2, "The disk is full."));
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was moved", CouldntBackUp), CardTexts.BackupFailed(BackupFirst.Move, Kh2, "The disk is full."));
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was replaced", CouldntBackUp), CardTexts.BackupFailed(BackupFirst.Replace, Kh2, "The disk is full."));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 2 wasn't formatted",
                "Loadout couldn't back up memory card 2 to this PC first: The disk is full. Check the saves backups folder in Settings."),
            CardTexts.BackupFailed(BackupFirst.Format, Card2, "The disk is full."));

        // M19.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "USBSTICK (X:) was taken out", "2 of 5 saves were copied before that. Plug it in again to see its cards."),
            CardTexts.DriveTakenOut(Drive, CardWork.Copy, 2, 5));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "USBSTICK (X:) was taken out",
                "Loadout was writing OPL's card for Kingdom Hearts II. Plug the drive in again, and Loadout puts the card back as it was."),
            CardTexts.DriveTakenOutWriting(Drive, OplKh2));

        // The variants the design doesn't spell out.
        Assert.Equal(
            "2 of 5 saves were deleted before it was taken out: KINGDOM HEARTS II and FINAL FANTASY X. Put it back and choose Connect again.",
            CardTexts.TakenOut(1, CardWork.Delete, [Kh2, Ffx], 5, cut: null).Detail);
        Assert.Equal(
            "It was taken out while Loadout was adding SILENT HILL 2. Put it back and choose Connect again; Loadout then checks that save.",
            CardTexts.TakenOut(1, CardWork.Add, [], 2, cut: Sh2).Detail);
        Assert.Equal("1 of 5 saves was moved before it was taken out: KINGDOM HEARTS II. Put it back and choose Connect again; Loadout then checks the save it was moving.", CardTexts.TakenOut(1, CardWork.Move, [Kh2], 5, cut: Ffx).Detail);
        Assert.Equal("SILENT HILL 2 needs 1.2 MB, and 380 KB is free. It wasn't added.", CardTexts.NoRoom(Card2, CardWork.Add, Sh2, 1203, 380, before: 0).Detail);
        Assert.Equal("SILENT HILL 2 needs 1.2 MB, and 380 KB is free. It wasn't moved; the save before it was.", CardTexts.NoRoom(Card2, CardWork.Move, Sh2, 1203, 380, before: 1).Detail);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be deleted",
                "Backups on this PC has every save it was deleting. The connection was lost while Loadout was deleting FINAL FANTASY X from memory card 2. Choose Connect again: Loadout checks what the card has."),
            CardTexts.ConnectionLost(CardWork.Delete, Ffx, Card2, source: null, 2, 2));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Some saves may not be added", "Their files are still on this PC. " + Lost),
            CardTexts.ConnectionLost(CardWork.Add, Ffx, Card2, source: null, 2, 2));
        Assert.Equal("The saves are still on this PC. " + Lost, CardTexts.ConnectionLost(CardWork.Copy, Ffx, Card2, source: null, 2, 2).Detail);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be deleted",
                "Backups on this PC has every save it was deleting. The connection was lost while Loadout was writing OPL's card for Kingdom Hearts II. Choose Connect again: Loadout checks that card and puts it back as it was if needed."),
            CardTexts.ConnectionLostOpl(CardWork.Delete, OplKh2, source: null, 2, 2));
        Assert.StartsWith("Their files are still on this PC. ", CardTexts.ConnectionLostOpl(CardWork.Add, OplKh2, source: null, 2, 2).Detail, StringComparison.Ordinal);

        // A format cut the same way.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 2 may not be formatted", "The connection was lost while Loadout was formatting memory card 2. Choose Connect again: Loadout checks what the card has."),
            CardTexts.FormatConnectionLost(Card2, CardKind.Ps2Slot));
        Assert.EndsWith(
            "Choose Connect again: Loadout checks that card and puts it back as it was if needed.",
            CardTexts.FormatConnectionLost(OplKh2, CardKind.OplOnHdd).Detail,
            StringComparison.Ordinal);

        // The PS2 not answering ends with the next step.
        Assert.Equal(
            "Loadout couldn't read memory card 1: the PS2 didn't answer. Check that the PS2 is on and shows Loadout Bay, then choose Connect again.",
            CardTexts.CardNotRead(Card1, new LoadoutBayException("Loadout Bay did not answer within 30 seconds.") { TimedOut = true }));
        Assert.Equal(
            "Loadout couldn't read memory card 1: The connection to Loadout Bay was lost.",
            CardTexts.CardNotRead(Card1, new LoadoutBayException("The connection to Loadout Bay was lost.")));
        Assert.Equal(
            CardTexts.CardNotRead(Card1, new LoadoutBayException("x") { TimedOut = true }),
            CardTexts.CardNotRead(Card1, new CardReadLostException(new LoadoutBayException("x") { TimedOut = true })));
        Assert.Equal("Nothing was copied before that. Plug it in again to see its cards.", CardTexts.DriveTakenOut(Drive, CardWork.Copy, 0, 5).Detail);
        Assert.Equal("1 of 5 saves was added before that. Plug it in again to see its cards.", CardTexts.DriveTakenOut(Drive, CardWork.Add, 1, 5).Detail);
    }

    [Fact]
    public void TheTabsStatesHaveTheirEmptyStatesAndListDetails()
    {
        // M1 and M2: "The PS2" not connected; the status alone says what to do.
        Assert.Equal(
            (
                "Connect to see the PS2's memory cards",
                "Your saves and memory cards. OPL's game cards on a USB stick or SD card, and PCSX2's cards, show here without the PS2.",
                "Connect|Find the PS2"),
            Parts(CardTexts.NotConnectedCard()));
        Assert.Equal(
            ("The PS2", "Not connected", "Couldn't be reached", "Needs a newer Loadout Bay"),
            (CardTexts.ThePs2, CardTexts.NotConnected, CardTexts.CouldntBeReached, CardTexts.NeedsNewerBay));

        // M3, M4.
        Assert.Equal(
            ("Update Loadout Bay to see the PS2's memory cards", "Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its cards.", "Update Loadout Bay"),
            Parts(CardTexts.TooOldCard("0.12.0")));
        Assert.Equal("Reading…", CardTexts.Reading);
        Assert.Equal(new CardNews(CardNewsKind.Busy, "Reading memory card 1", "12 of 18 saves"), CardTexts.ReadingCard(Card1, 12, 18));
        Assert.Equal(string.Empty, CardTexts.ReadingCard(Card1, 0, 0).Detail);

        // M5 (with OPL's MX4SIO setting on), M6, M7, M8.
        Assert.Equal("No card", CardTexts.NoCard);
        Assert.Equal(("No memory card in slot 2", "Put one in and choose Connect again.", string.Empty), Parts(CardTexts.NoCardIn(1, mx4sio: false)));
        Assert.Equal("Put one in and choose Connect again. An SD card adapter (MX4SIO) there isn't a memory card.", CardTexts.NoCardIn(1, mx4sio: true).Detail);
        Assert.Equal("A PlayStation card", CardTexts.PlayStationCard);
        Assert.Equal(("A PlayStation memory card is in slot 2", "Loadout reads PS2 memory cards only.", string.Empty), Parts(CardTexts.PlayStationCardIn(1)));
        Assert.Equal("Not formatted", CardTexts.NotFormatted);
        Assert.Equal(("Memory card 2 isn't formatted", "Format it to keep PS2 saves on it.", "Format…"), Parts(CardTexts.NotFormattedCard(1)));
        Assert.Equal("Can't be read", CardTexts.CantBeRead);
        Assert.Equal(
            ("Loadout can't read memory card 2", "The card didn't answer. Take it out, put it back and choose Connect again.", string.Empty),
            Parts(CardTexts.CantReadCard(1, "The card didn't answer.")));

        // A card swapped as it was read says so once.
        Assert.Equal(
            "Memory card 1 was swapped while Loadout read it. Take it out, put it back and choose Connect again.",
            CardTexts.CantReadCard(0, CardTexts.SwappedWhileRead(0)).Detail);

        // M9.
        Assert.Equal("Can't be read", CardTexts.OplItem(freeKb: null));
        Assert.Equal(
            ("Loadout can't read this card", "SLUS_210.05_0.bin isn't a memory card Loadout knows, so it changes nothing in it.", "Back up the whole card"),
            Parts(CardTexts.CantReadImage("SLUS_210.05_0.bin")));

        // M10, M11, M12: free room ("Full" at 0, AppWarn below 100 KB), before the gate, PCSX2 running.
        Assert.Equal(("3.3 MB free", "Full"), (CardTexts.MemoryCardFree(3412), CardTexts.MemoryCardFree(0)));
        Assert.Equal((true, false), (CardTexts.FreeWarns(99), CardTexts.FreeWarns(100)));
        Assert.Equal("3.3 MB free · only read", CardTexts.OnlyRead(CardTexts.MemoryCardFree(3412)));
        Assert.Equal("PCSX2'S CARDS · PCSX2 IS RUNNING", CardTexts.Pcsx2GroupRunning);

        // M20, M23, M24.
        Assert.Equal(("Backups on this PC", "Can't be read"), (CardTexts.BackupsOnThisPc, CardTexts.CantBeRead));
        Assert.Equal(
            ("Loadout can't open the saves backups folder", @"Access to the path 'D:\Saves' is denied. Choose another in Settings.", "Settings"),
            Parts(CardTexts.NoSavesFolderCard(@"Access to the path 'D:\Saves' is denied.")));
        Assert.Equal("Loadout can't keep backups on this PC: choose a saves folder in Settings.", CardTexts.NoSavesFolder);
        Assert.Equal(("None yet", "34 saves"), (CardTexts.BackupsItem(0), CardTexts.BackupsItem(34)));
        Assert.Equal("No save backups yet. Back up copies saves here.", CardTexts.NoBackups);
        Assert.Equal(("None yet", "1 whole card", "16 saves", "16 saves · 2 whole cards"), (CardTexts.BackupsItem(0), CardTexts.BackupsItem(0, 1), CardTexts.BackupsItem(16), CardTexts.BackupsItem(16, 2)));
        Assert.Equal(@"No save backups yet · 1 whole card, 8.2 MB in Documents\PS2 Saves", CardTexts.BackupsLine(0, 0, 8_600_000, @"Documents\PS2 Saves", wholeCards: 1));
        Assert.Equal(@"16 saves · 40 backups · 2 whole cards · 54.2 MB in Documents\PS2 Saves", CardTexts.BackupsLine(16, 40, 56_830_000, @"Documents\PS2 Saves", wholeCards: 2));
        Assert.Equal("WHOLE-CARD BACKUPS · 3", CardTexts.WholeCardsGroup(3));
        Assert.Equal("7.7 MB free · only read", CardTexts.OnlyRead(CardTexts.OplItem(7910)));
        Assert.Equal("Loadout only reads this card: its files don't add up, so changing it could lose saves.", CardTexts.FilesDontAddUp);

        // The other items and the groups.
        Assert.Equal("8 MB", CardTexts.OplItemUnread(8));

        // A PCSX2 card's place in the list, short, its heading keeping the whole place:
        // "Folder" for a folder card, nothing for a card not in a slot; and the slot alone, after a state.
        Assert.Equal(["Slot 1", "Multitap 1, slot 2", "Folder · slot 2", "Folder", string.Empty], SlotTexts.Select(CardTexts.Pcsx2ListPlace));
        Assert.Equal(["slot 1", "multitap 1, slot 2", "slot 2", string.Empty, string.Empty], SlotTexts.Select(CardTexts.Pcsx2ListSlot));
        Assert.Equal(("Not formatted · slot 2", "Not formatted", "Folder · 7.2 MB free"), (CardTexts.ListDetail("Not formatted", "slot 2"), CardTexts.ListDetail("Not formatted", string.Empty), CardTexts.ListDetail("Folder", "7.2 MB free")));
        Assert.Equal("A change didn't finish", CardTexts.ChangeDidntFinish);
        Assert.Equal(("Memory card 1, 27 Nov 2026", "Whole card · 12 saves"), (CardTexts.WholeCardItem("Memory card 1", Made), CardTexts.WholeCardItemDetail(12)));
        Assert.Equal(("ON THE PS2", "PCSX2'S CARDS", "ON THIS PC"), (CardTexts.OnThePs2, CardTexts.Pcsx2Group, CardTexts.OnThisPc));
        Assert.Equal(("OPL'S GAME CARDS · 14", "The memory card OPL gives each game, on the PS2's hard disk."), (CardTexts.OplCardsGroup(14), CardTexts.OplCardsGroupTip));
        Assert.Equal(
            ("OPL'S GAME CARDS ON X: (USBSTICK)", "The memory cards OPL and NHDDL give the games on this drive, plugged into this PC."),
            (CardTexts.OplDriveGroup("X:", "USBSTICK"), CardTexts.OplDriveGroupTip));

        // A PCSX2 card that doesn't read.
        Assert.Equal("Can't be read · slot 1", CardTexts.ListDetail(CardTexts.CantBeRead, CardTexts.Pcsx2ListSlot("Slot 1")));
    }

    [Fact]
    public void AShownLineKeepsEachUnitWithItsNumber()
    {
        // The heading's line never wraps a lone "KB" (or "MB") onto a line of its own.
        Assert.Equal("12\u00A0saves \u00B7 7.8\u00A0MB free of 7.8\u00A0MB", CardTexts.Unbroken(CardTexts.HeadingLine(null, 12, 7974, 8000)));
        Assert.Equal("1 whole card, 8.2\u00A0MB in Documents\\PS2 Saves", CardTexts.Unbroken("1 whole card, 8.2 MB in Documents\\PS2 Saves"));

        // Only a unit after a number: a word that starts so, or one after a word, stays.
        Assert.Equal("KB free · the KB · 3 KBX", CardTexts.Unbroken("KB free · the KB · 3 KBX"));
    }

    // A count of saves or games, a date, and WHOLE-CARD keep together on a line; other words stay as they are.
    [Fact]
    public void AShownLineKeepsCountsDatesAndWholeCardTogether()
    {
        Assert.Equal("Black (3\u00A0games) \u00B7 3\u00A0saves \u00B7 1\u00A0save", CardTexts.Unbroken("Black (3 games) \u00B7 3 saves \u00B7 1 save"));
        Assert.Equal("3\u00A0games, 11\u00A0saves", CardTexts.Unbroken("3 games, 11 saves"));
        Assert.Equal("FIFA 13 Profiles \u00B7 27\u00A0Nov\u00A02026", CardTexts.Unbroken("FIFA 13 Profiles \u00B7 27 Nov 2026"));
        Assert.Equal("under WHOLE\u2011CARD BACKUPS, 7\u00A0Dec\u00A02026, 23:57", CardTexts.Unbroken("under WHOLE-CARD BACKUPS, 7 Dec 2026, 23:57"));
        Assert.Equal("3 savesX, 3 Novel 2026, 12 Nov 20261, games 3", CardTexts.Unbroken("3 savesX, 3 Novel 2026, 12 Nov 20261, games 3"));
    }

    // O6: a question's last line is never one short word alone ("done."): it keeps the word before it.
    [Fact]
    public void AQuestionsLastWordKeepsTheOneBeforeIt()
    {
        Assert.Equal("Leave the PS2 on until it's\u00A0done.", UserFacingText.NoLoneLastWord("Leave the PS2 on until it's done."));
        Assert.Equal("Its backup stays under WHOLE-CARD BACKUPS.", UserFacingText.NoLoneLastWord("Its backup stays under WHOLE-CARD BACKUPS."));
        Assert.Equal("Done.", UserFacingText.NoLoneLastWord("Done."));
        Assert.Equal("It holds 2 games, so use another stick.", UserFacingText.NoLoneLastWord("It holds 2 games, so use another stick."));
        Assert.Equal("It holds 2 games, so use another\u00A0stick.", UserFacingText.NoLoneLastWord("It holds 2 games, so use another stick.", longest: 6));
        Assert.Equal(string.Empty, UserFacingText.NoLoneLastWord(string.Empty));
    }

    [Fact]
    public void TheCardsHeadingSaysWhatTheCardIs()
    {
        Assert.Equal(("MEMORY CARD 1", "MEMORY CARD 1, 27 NOV 2026"), (CardTexts.Heading("Memory card 1"), CardTexts.Heading(CardTexts.WholeCardItem("Memory card 1", Made))));
        Assert.Equal("12 saves · 3.3 MB free of 7.8 MB", CardTexts.HeadingLine(null, 12, 3412, 8000));
        Assert.Equal("12 saves · 3.3 MB free", CardTexts.HeadingLine(null, 12, 3412, totalKb: null));
        Assert.Equal("FreeMcBoot starts the PS2 from this card · 12 saves · 3.3 MB free of 7.8 MB", CardTexts.HeadingLine(CardTexts.LauncherLead("FreeMcBoot"), 12, 3412, 8000));
        Assert.Equal(
            "FreeMcBoot starts the PS2 from this card, set up for several PS2 models · 12 saves · 3.3 MB free",
            CardTexts.HeadingLine(CardTexts.MultiInstallLead(onlyRead: false), 12, 3412, totalKb: null));
        Assert.Equal(
            "A FreeMcBoot multi-install, for several PS2 models, so Loadout only reads this card · 12 saves · 3.3 MB free",
            CardTexts.HeadingLine(CardTexts.MultiInstallLead(onlyRead: true), 12, 3412, totalKb: null));
        Assert.Equal(
            "A FreeMcBoot multi-install: its files are shared between the copies for each PS2 model, so Loadout never changes FreeMcBoot's folders on this card. Saves can be added and deleted as on any card.",
            CardTexts.MultiInstallTip);
        Assert.Equal("OPL's card on the PS2's hard disk · 3 saves · 7.7 MB free of 7.8 MB", CardTexts.HeadingLine(CardTexts.OplLead(drive: null), 3, 7910, 8000));
        Assert.Equal("OPL's card on USBSTICK (X:) · 3 saves", CardTexts.HeadingLine(CardTexts.OplLead(Drive), 3, freeKb: null, totalKb: null));

        // OPL's card is named by its game; its file in the heading's tooltip, over the games that share it.
        Assert.Equal("SLUS_210.05_0.bin", CardTexts.OplCardTip("SLUS_210.05_0", sharedTip: null));
        Assert.Equal("SLUS_210.05_0.bin\nKingdom Hearts II and Kingdom Hearts II: Final Mix+ use it.", CardTexts.OplCardTip("SLUS_210.05_0", "Kingdom Hearts II and Kingdom Hearts II: Final Mix+ use it."));

        // The full path of a card on this PC, a line under what its tooltip says, and one that is gone.
        Assert.Equal("SLUS_210.05_0.bin\nX:\\VMC\\SLUS_210.05_0.bin", CardTexts.TipWithPath("SLUS_210.05_0.bin", @"X:\VMC\SLUS_210.05_0.bin"));
        Assert.Equal(@"C:\PCSX2\memcards\Mcd001.ps2", CardTexts.TipWithPath(null, @"C:\PCSX2\memcards\Mcd001.ps2"));
        Assert.Equal("SLUS_210.05_0.bin", CardTexts.TipWithPath("SLUS_210.05_0.bin", null));
        Assert.Null(CardTexts.TipWithPath(null, null));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Mcd001.ps2 isn't there any more", string.Empty), CardTexts.NotThereAnyMore(@"C:\PCSX2\memcards\Mcd001.ps2"));
        Assert.Equal("Mcd002 isn't there any more", CardTexts.NotThereAnyMore(@"C:\PCSX2\memcards\Mcd002\").Headline);

        // A card with no saves leaves the count to its empty list.
        Assert.Equal("3.3 MB free of 7.8 MB", CardTexts.HeadingLine(null, 0, 3412, 8000));
        Assert.Equal("PCSX2's card in slot 1 · 3 saves · 7.2 MB free of 7.8 MB", CardTexts.HeadingLine(CardTexts.Pcsx2Place("Slot 1"), 3, 7422, 8000));
        Assert.Equal("PCSX2 is running, so Loadout only reads the cards in its slots. Save your game and close PCSX2 to change this one.", CardTexts.Pcsx2RunningLine);
        Assert.Equal(@"34 saves · 61 backups · 12.4 MB in Documents\PS2 Saves", CardTexts.BackupsLine(34, 61, 13_002_342, Folder));

        // A whole-card backup, and why Loadout made it.
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05 · 12 saves", CardTexts.WholeCardLine(Made, 12, WholeCardReason.Asked));
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05 before formatting · 12 saves", CardTexts.WholeCardLine(Made, 12, WholeCardReason.BeforeFormat));
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05 before a change that didn't finish · 12 saves", CardTexts.WholeCardLine(Made, 12, WholeCardReason.CutChange));
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05 before Give memory cards… replaced it · 12 saves", CardTexts.WholeCardLine(Made, 12, WholeCardReason.BeforeGiveMemoryCards));
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05 before an install replaced it · 1 save", CardTexts.WholeCardLine(Made, 1, WholeCardReason.BeforeInstall));
        Assert.Equal("Opens it in File Explorer.", CardTexts.OpenFolderTip);
    }

    [Fact]
    public void TheToolbarAndTheSaveListSayWhatTheyDo()
    {
        Assert.Equal(
            ("_Back up", "Co_py to…", "_Restore…", "_Delete…", "_Add from a file…", "Delete _backups…"),
            (CardTexts.BackUpButton, CardTexts.CopyToButton, CardTexts.RestoreButton, CardTexts.DeleteButton, CardTexts.AddButton, CardTexts.DeleteBackupsButton));
        Assert.Equal(("2 selected · 596 KB", "2 selected"), (CardTexts.Selected(2, 596), CardTexts.Selected(2, kb: null)));
        Assert.Equal("Copies the selected saves to this PC now. A save that hasn't changed since its last backup isn't copied again.", CardTexts.BackUpTip);
        Assert.Equal("Free McBoot must stay on this card as it is. Leave it out of the selection.", CardTexts.LockedSelected("Free McBoot"));

        // The save list.
        Assert.Equal("Locked: the PS2 may not start without it.", CardTexts.LockedTip);
        Assert.Equal(
            ("LOCKED", "The PS2 starts with these or keeps its own data in them, so Loadout never changes, moves or deletes them. They're copied to this PC with the card."),
            (CardTexts.LockedGroup, CardTexts.LockedGroupTip));
        Assert.Equal("The PS2's browser shows it as Corrupted Data; a program may still use it", CardTexts.CorruptedData);
        Assert.Equal("Can't be read: its files don't add up", CardTexts.CantBeReadBecause("its files don't add up."));
        Assert.Equal("No saves on memory card 2. Copy some here from another card, or choose Add from a file…", CardTexts.NoSaves(Card2));
        Assert.Equal(("184 KB", "27 Nov 2026", "27 Nov 2026, 14:05"), (CardTexts.Kb(184), CardTexts.Day(Nov27), CardTexts.When(Nov27)));

        // The row's tooltip: the folder, and on a card image its files with their sizes.
        Assert.Equal("BASLUS-21005KH2S00", CardTexts.RowTip("BASLUS-21005KH2S00", files: null));
        Assert.Equal(
            "BASLUS-21005KH2S00\nicon.sys · 1 KB\nBASLUS-21005KH2S00 · 2 KB",
            CardTexts.RowTip("BASLUS-21005KH2S00", [new SaveRowFile("icon.sys", 964, null), new SaveRowFile("BASLUS-21005KH2S00", 1025, null)]));
    }

    [Fact]
    public void SaveDetailsDescribeTheSelection()
    {
        Assert.Equal("SAVE DETAILS", CardTexts.DetailsHeading);
        Assert.Equal("Kingdom Hearts II · SLUS-21005", CardTexts.DetailsGame("Kingdom Hearts II", "SLUS-21005"));
        Assert.Equal("184 KB · saved 27 Nov 2026, 14:05 · folder BASLUS-21005KH2S00", CardTexts.DetailsSize(184, Nov27, "BASLUS-21005KH2S00"));
        Assert.Equal("5 backups on this PC, the newest saved 27 Nov 2026, 14:05", CardTexts.DetailsBackups(5, Nov27));
        Assert.Equal("No backup from this card yet: Back up makes one.", CardTexts.DetailsBackups(0, newestSaved: null));
        Assert.Equal("No backup from this card yet.", CardTexts.DetailsBackups(0, newestSaved: null, canBackUp: false));
        Assert.Equal(("Show _the backups", "Restore…", "Show in Files"), (CardTexts.ShowTheBackupsButton, CardTexts.RestoreLink, CardTexts.ShowInFiles));
        Assert.Equal(("3 saves · 596 KB", "Back up, Copy to… and Delete… work on all of them."), (CardTexts.DetailsSeveral(3, 596), CardTexts.DetailsSeveralWork));
        Assert.Equal("Select a save to see it here.", CardTexts.DetailsNone);
        Assert.Equal("From memory card 1 of the PS2", CardTexts.DetailsFrom(Slot1));
        Assert.Equal("From OPL's card for Kingdom Hearts II", CardTexts.DetailsFrom(BayMemoryCards.SourceOf("c0ffee", "SLUS_210.05_0", "Kingdom Hearts II")));
        Assert.Equal("From PCSX2's Mcd001", CardTexts.DetailsFrom(new CardSource(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", Mcd001)));
        Assert.Equal("From a card Loadout doesn't know", CardTexts.DetailsFrom(CardSource.Unknown));

        // A folder name with bytes from 0x80 reads as the PS2 shows it; one backup; no saved time.
        var odd = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("BESLES-50288Ñ"));
        Assert.Equal("5 KB · folder BESLES-50288Ñ", CardTexts.DetailsSize(5, saved: null, odd));
        Assert.Equal("1 backup on this PC, saved 27 Nov 2026, 14:05", CardTexts.DetailsBackups(1, Nov27));
    }

    /// <summary>C13-4 and C13-13: a change that didn't finish that Loadout can't put right can be left, at the user's word.</summary>
    [Fact]
    public void AChangeLoadoutCantPutRightCanBeLeftAsItIs()
    {
        var use = CardTexts.UseAsItIsQuestion(DriveKh2);
        Assert.Equal(
            (
                "Use OPL's card for Kingdom Hearts II on USBSTICK (X:) as it is?",
                "A change to this card didn't finish, and Loadout can't put it back as it was. Until you choose this, Loadout only reads it.",
                CardQuestionKind.Warn,
                false,
                true,
                "_Use the card as it is",
                "_Cancel"),
            Parts(use));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) is used as it is now",
                "Loadout leaves it as it is and no longer checks the change that didn't finish. Its backup from before that change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS."),
            CardTexts.DriveAbandoned(DriveKh2, Made, backupKept: true));

        // K1: a drive card whose file is gone says what becomes of its backup as it is.
        const string Gone = "A change to it didn't finish, and Loadout can't find the card's file on the drive to check or undo that change. ";
        Assert.Equal(
            Gone + "Its backup from before the change goes under WHOLE-CARD BACKUPS, and Loadout stops checking the card each time the drive is plugged in.",
            CardTexts.UseAsItIsMissingQuestion(DriveKh2, AbandonBackup.Kept).Body);
        Assert.Equal(
            Gone + "Its backup from before the change is no longer on this PC, and Loadout stops checking the card each time the drive is plugged in.",
            CardTexts.UseAsItIsMissingQuestion(DriveKh2, AbandonBackup.Gone).Body);
        Assert.Equal(
            Gone + "Its backup from before the change can't be read now: close any program that may be using it first, or Loadout can't keep it.",
            CardTexts.UseAsItIsMissingQuestion(DriveKh2, AbandonBackup.Unreadable).Body);
        Assert.Equal("Use OPL's card for Kingdom Hearts II on USBSTICK (X:) as it is?", CardTexts.UseAsItIsMissingQuestion(DriveKh2, AbandonBackup.Gone).Title);

        var leave = CardTexts.LeaveAsItIsQuestion(Kh2, Card1);
        Assert.Equal(
            (
                "Leave KINGDOM HEARTS II on memory card 1 as it is?",
                "A change to it didn't finish, and Loadout can't tell what it left. Leaving it changes nothing on the card, and Loadout stops checking it at each Connect.",
                CardQuestionKind.Warn,
                false,
                true,
                "_Leave it as it is",
                "_Cancel"),
            Parts(leave));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II on memory card 1 is left as it is", "Loadout no longer checks the change that didn't finish."),
            CardTexts.LeftAsItIs(Kh2, Card1));
    }

    /// <summary>
    /// A backup from a card Loadout can't tell again (a PS2 that gives no console key) says so, whatever
    /// names its source keeps.
    /// </summary>
    [Fact]
    public void ABackupFromACardLoadoutCantTellAgainSaysSo()
    {
        var noKeyOplCard = BayMemoryCards.SourceOf(null, "SLUS_210.05_0", "Kingdom Hearts II");
        var noKeySlot = new CardSource(CardSourceKind.Unknown, string.Empty, "Memory card 1", "Memory card 1", Card1);
        Assert.Equal(CardSourceKind.Unknown, noKeyOplCard.Kind);
        Assert.Equal("From a card Loadout doesn't know", CardTexts.DetailsFrom(noKeyOplCard));
        Assert.Equal("From a card Loadout doesn't know", CardTexts.DetailsFrom(noKeySlot));
        Assert.Equal("From a card Loadout doesn't know · 1 backup", CardTexts.BackupsListLine(noKeyOplCard, 1));
        Assert.Equal("From a card Loadout doesn't know · 5 backups", CardTexts.BackupsListLine(noKeySlot, 5));
    }

    /// <summary>Delete backups… says "only copy" by the gone save's own backups, not all the selected saves' (F2).</summary>
    [Fact]
    public void DeleteBackupsSaysOnlyCopyByTheGoneSavesOwnBackups()
    {
        // Two saves of one backup each, one of them gone from its card.
        Assert.Equal(
            "Their 2 backups on this PC are deleted for good. KINGDOM HEARTS II isn't on its card any more: this is its only copy.",
            CardTexts.DeleteBackupsQuestion([Kh2, Ffx], 2, gone: [Kh2], goneBackups: 1).Body);

        // The gone save with several backups of its own; one save alone goes by its own count without being told.
        Assert.EndsWith(
            "KINGDOM HEARTS II isn't on its card any more: these are its only copies.",
            CardTexts.DeleteBackupsQuestion([Kh2, Ffx], 7, gone: [Kh2], goneBackups: 5).Body,
            StringComparison.Ordinal);
        Assert.EndsWith("this is its only copy.", CardTexts.DeleteBackupsQuestion([Kh2], 1, gone: [Kh2]).Body, StringComparison.Ordinal);
    }

    /// <summary>A size under 0.1 MB is told in KB, as the tab's other sizes are, never "0.0 MB" (F3).</summary>
    [Fact]
    public void ASmallSizeIsToldInKb()
    {
        Assert.Equal(
            @"1 save (84 KB) is backed up in %USERPROFILE%\Documents\PS2 Saves. Loadout moves them to the new folder, so Backups on this PC and Restore… keep working.",
            CardTexts.MoveBackupsQuestion(1, 86_000, @"%USERPROFILE%\Documents\PS2 Saves").Body);
        Assert.Equal(@"2 saves · 2 backups · 103 KB in Documents\PS2 Saves", CardTexts.BackupsLine(2, 2, 104_857, Folder));
        Assert.Equal(@"2 saves · 2 backups · 0.1 MB in Documents\PS2 Saves", CardTexts.BackupsLine(2, 2, 104_858, Folder));
        Assert.Equal(@"34 saves · 61 backups · 12.4 MB in Documents\PS2 Saves", CardTexts.BackupsLine(34, 61, 13_002_342, Folder));
    }

    /// <summary>
    /// Restore…'s busy line has a rail line, as the other write jobs' have (F4); each in the design's short forms, never a card's
    /// or a save's name, so the rail never cuts it.
    /// </summary>
    [Fact]
    public void RestoreHasARailLine()
    {
        Assert.Equal("Restoring a save", CardTexts.RestoreBusy(Kh2, Card1, CardKind.Ps2Slot).RailLine);
        Assert.Equal("Writing a card", CardTexts.WritingImage(OplKh2, CardKind.OplOnHdd, drive: null).RailLine);
        Assert.Equal("Putting a card back", CardTexts.PuttingBack(OplKh2).RailLine);
        Assert.Equal("Formatting a card", CardTexts.Formatting(OplKh2, CardKind.OplOnHdd).RailLine);
        Assert.All(
            [CardTexts.CopyBusy(Card2, CardKind.Ps2Slot, Kh2, 12, 345, moving: true).RailLine, CardTexts.WholeCardBusy(OplKh2, 12, 345, Folder).RailLine],
            line => Assert.True(line!.Length <= 28, line));
    }

    /// <summary>A title or a reader's problem ending in "?" or "!" is ended already: never "?." (F5).</summary>
    [Fact]
    public void ATitleEndingInAQuestionOrExclamationMarkIsntEndedAgain()
    {
        const string Quiz = "WHO WANTS TO BE A MILLIONAIRE?";
        Assert.Equal(Quiz + " " + StayCard2, CardTexts.CopyBusy(Card2, CardKind.Ps2Slot, Quiz, 1, 2, moving: false).Detail);
        Assert.Equal("BUZZ! " + StayCard1, CardTexts.AddBusy(Card1, CardKind.Ps2Slot, "BUZZ!", 1, 2).Detail);
        Assert.Equal("BUZZ!", CardTexts.CopyBusy(OplKh2, CardKind.OplOnHdd, "BUZZ!", 1, 2, moving: false).Detail);
        Assert.Equal(
            "Is Buzz.max a save? Loadout reads .psu, .max, .cbs, .sps, .xps and .psv saves.",
            CardTexts.AddCantRead(["Is Buzz.max a save?"]).Body);
    }

    /// <summary>A "left out" item is marked once, whether its reason comes bare or as CardRules.LeftOut gives it (F6).</summary>
    [Fact]
    public void ALeftOutItemIsMarkedOnce()
    {
        var target = CardFacts.OfImage(CardKind.OplOnHdd, new Dictionary<string, IReadOnlyList<string>>(), [], new Dictionary<string, byte[]>(), multiInstall: false);
        Assert.Equal(
            "OPENTUNA · left out: Loadout never puts files that start the PS2 on a card",
            CardTexts.LeftOutItem("OPENTUNA", CardRules.LeftOut(target, OplKh2, "OPENTUNA", ["icon.sys"], targetIsRealCard: false)!));
        Assert.Equal("X.max · left out: it isn't a PS2 save Loadout can read", CardTexts.LeftOutItem("X.max", CardTexts.NotASave));
        Assert.Equal("X.max · left out: it isn't a PS2 save Loadout can read", CardTexts.LeftOutItem("X.max", CardTexts.LeftOutMark + CardTexts.NotASave));
    }

    /// <summary>C13-1: a text that embeds a message drops the message's own full stop before it adds its own.</summary>
    [Theory]
    [InlineData("The disk is full")]
    [InlineData("The disk is full.")]
    [InlineData("The disk is full. ")]
    public void AMessageInsideASentenceEndsOnce(string message)
    {
        string[] texts =
        [
            CardTexts.BackupFailed(BackupFirst.Delete, Kh2, message).Detail,
            CardTexts.GuardRefused(message).Detail,
            CardTexts.CantReadCard(0, message).Detail,
            CardTexts.NoSavesFolderCard(message).Detail,
            CardTexts.SavesNotBackedUp([(Kh2, Card1, message)], othersDone: true).Detail,
            CardTexts.CantBeReadBecause(message),
        ];
        Assert.All(texts, text => Assert.Contains("The disk is full", text, StringComparison.Ordinal));
        Assert.All(texts, text => Assert.DoesNotContain("..", text, StringComparison.Ordinal));
        Assert.All(texts, text => Assert.DoesNotContain(". .", text, StringComparison.Ordinal));
    }

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) =>
        new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private static (string Title, string Body, CardQuestionKind Kind, bool Destructive, bool CancelIsDefault, string Confirm, string Cancel) Parts(CardQuestion question) =>
        (question.Title, question.Body, question.Kind, question.Destructive, question.CancelIsDefault, question.Confirm, question.Cancel);

    private static (string Headline, string Detail, string Buttons) Parts(SetupCard card) => (card.Headline, card.Detail, string.Join('|', card.Buttons));

    // A card image with these top folders ("FOLDER" or "FOLDER/file"), its launchers' settings files empty.
    private static CardFacts Image(params string[] folders)
    {
        var top = folders.ToDictionary(
            folder => folder.Split('/')[0],
            folder => (IReadOnlyList<string>)(folder.Contains('/', StringComparison.Ordinal) ? [folder[(folder.IndexOf('/', StringComparison.Ordinal) + 1)..]] : []),
            StringComparer.Ordinal);
        var files = CardFacts.LauncherFilesOn(top, []).ToDictionary(path => path, _ => Array.Empty<byte>());
        return CardFacts.OfImage(CardKind.OplOnHdd, top, [], files, multiInstall: false);
    }

    // H-I1: of saves deleted for good, no text says that this PC has them.
    [Theory]
    [InlineData(3, "Each is backed up to this PC first. ", "Backups on this PC has every save it was deleting. ")]
    [InlineData(2, "2 of the 3 are backed up to this PC first. ", "Backups on this PC has 2 of the 3 saves it was deleting. ")]
    [InlineData(1, "1 of the 3 is backed up to this PC first. ", "Backups on this PC has 1 of the 3 saves it was deleting. ")]
    [InlineData(0, "", "")]
    public void ADeletesTextsCountOnlyTheSavesBackedUp(int backedUp, string busy, string lost)
    {
        Assert.Equal(busy + StayCard1, CardTexts.DeleteBusy(Card1, CardKind.Ps2Slot, 1, 3, backedUp).Detail);
        Assert.Equal(busy.TrimEnd(), CardTexts.DeleteBusy(OplKh2, CardKind.OplOnHdd, 1, 3, backedUp).Detail);
        Assert.StartsWith(lost + "The connection was lost while Loadout was deleting ", CardTexts.ConnectionLost(CardWork.Delete, Ffx, Card2, source: null, backedUp, 3).Detail, StringComparison.Ordinal);
        Assert.StartsWith(lost + "The connection was lost while Loadout was writing ", CardTexts.ConnectionLostOpl(CardWork.Delete, OplKh2, source: null, backedUp, 3).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeleteForGoodsCancelAndClosingPromiseNoBackup()
    {
        Assert.Equal("Stops after the save being deleted; the saves before it stay deleted.", CardTexts.CancelTipFor(CardCancelKind.DeleteForGood));
        Assert.Equal("Loadout is deleting saves from it. If it stops now, the saves it deleted stay deleted.", CardTexts.StopQuestion(Card2, CardCancelKind.DeleteForGood)!.Body);
        Assert.Equal("Deletes the selected saves from this card, after backing up those it can to this PC.", CardTexts.DeleteTip);
    }

    // What Give memory cards… says: each game in few words, the card's file in the item's tooltip.
    [Fact]
    public void GiveMemoryCardsSaysWhatEachGameGets()
    {
        Assert.Equal(
            "A new memory card on the PS2's hard disk, in slot 1 for that game. A game that has one keeps it, with its saves. 8 MB is right for every game; some take no other size.",
            CardTexts.GiveCardsBody(one: true, "the PS2's hard disk", inSlot1: true));
        Assert.StartsWith("New memory cards on USBSTICK (X:), for those games. A game that has one", CardTexts.GiveCardsBody(one: false, "USBSTICK (X:)", inSlot1: false), StringComparison.Ordinal);
        Assert.Equal(
            [
                "KH2: a new 8 MB card", "KH2: keeps its card, with its saves", "KH2: keeps the card set in OPL", "KH2: a new 8 MB card; the one set in OPL is gone",
                "KH2: shares Burnout 3's card, as OPL does for these games",
            ],
            Enum.GetValues<GivenCard>().Select(card => CardTexts.GiveCardsItem("KH2", card, "8 MB", "OPL", "Burnout 3")));
        Assert.Equal("KH2: keeps the card set for it", CardTexts.GiveCardsItem("KH2", GivenCard.KeptAsSet, "8 MB", null));
    }
}
