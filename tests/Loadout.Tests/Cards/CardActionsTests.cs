using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The card actions' plans (CardActions): what Copy to…, Add from a file…, Delete…, Restore… and Format… ask, with their
/// pickers, items and notes, what each answer chooses, the toolbar's reasons, and the ways out of a change that didn't
/// finish. Cards are in-memory fakes that count the saves they are asked to read.
/// </summary>
public sealed class CardActionsTests : IDisposable
{
    private const string Kh2Folder = "BASLUS-21005KH2S00";

    private const string FfxFolder = "BASLUS-20312FFX00";

    private const string Sh2Folder = "BASLUS-20228SH2";

    private const string Kh2 = "KINGDOM HEARTS II";

    private const string Ffx = "FINAL FANTASY X";

    private const string Sh2 = "SILENT HILL 2";

    private const string StayCard1 = "Leave memory card 1 in the PS2, and the PS2 on, until it's done.";

    private const string StayCard2 = "Leave memory card 2 in the PS2, and the PS2 on, until it's done.";

    private const string StayOn = "Leave the PS2 on until it's done.";

    private const string Box = "D_elete it from memory card 1 once copied (a backup stays on this PC)";

    // Loadout Bay's words when the PS2 is gone.
    private const string Unreachable =
        "Loadout Bay could not be reached at 192.168.77.2, port 45060: it did not answer within 5 seconds. Check that Loadout Bay is running on the PS2 and that the address in Settings matches its screen.";

    private static readonly DiscId Kh2Disc = Disc("SLUS-21005");

    private static readonly DiscId FfxDisc = Disc("SLUS-20312");

    // The design's times, by this PC's clock, as a save keeps them (UTC).
    private static readonly DateTime Nov27 = Local(2026, 11, 27, 14, 5).UtcDateTime;

    private static readonly DateTime Nov20 = Local(2026, 11, 20, 21, 30).UtcDateTime;

    private static readonly DateTime Oct12 = Local(2026, 10, 12, 19, 2).UtcDateTime;

    private static readonly DateTime Mar2 = Local(2025, 3, 2, 10, 12).UtcDateTime;

    private static readonly DateTime Dec1 = Local(2026, 12, 1, 9, 0).UtcDateTime;

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");

    private static readonly CardSource Card2 = new(CardSourceKind.Ps2Slot, "c0ffee|2", "Memory card 2", "Memory card 2", "memory card 2");

    private static readonly CardSource OplKh2 =
        new(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    private static readonly CardSource OplFfx =
        new(CardSourceKind.OplOnHdd, "c0ffee|SLUS_203.12_0", "Final Fantasy X", "OPL SLUS_203.12_0", "OPL's card for Final Fantasy X");

    private static readonly CardSource DriveKh2 = new(
        CardSourceKind.OplOnDrive, "volume:1234ABCD|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)");

    private static readonly CardSource DriveFfx = new(
        CardSourceKind.OplOnDrive, "volume:1234ABCD|SLUS_203.12_0", "Final Fantasy X", "OPL SLUS_203.12_0", "OPL's card for Final Fantasy X on USBSTICK (X:)");

    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private static readonly CardSource Mcd002 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd002.ps2", "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002");

    // OPL's card on the hard disk of a PS2 that gives no console key.
    private static readonly CardSource OplNoKey = new(CardSourceKind.Unknown, string.Empty, "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-card-actions-").FullName;

    private readonly StillClock _clock = new(Local(2026, 11, 28, 9, 30));

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task CopyListsTheCardsInTheSpecsOrderWithoutTheSource()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, mcd) = Card(Mcd001, CardKind.Pcsx2File, 7422, [], where: "Slot 1");
        var (_, driveKh2) = Card(DriveKh2, CardKind.OplOnDrive, 8000, [], where: "USBSTICK (X:)", games: [Kh2Disc]);
        var (_, oplFfx) = Card(OplFfx, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]);
        var (_, driveFfx) = Card(DriveFfx, CardKind.OplOnDrive, 6000, [], where: "USBSTICK (X:)", games: [FfxDisc]);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var (_, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], games: [Kh2Disc]);

        var plan = await CopyAsync(source, [Row(kh2, hashed: false)], [mcd, driveFfx, oplFfx, driveKh2, card2, oplKh2, source]);

        var picker = plan.Question.Picker!;
        Assert.Equal("To", picker.Label);
        // The save's own game's cards first.
        Assert.Equal(
            [
                "Kingdom Hearts II · OPL's card on the PS2 · 7.7 MB free",
                "Kingdom Hearts II · OPL's card on USBSTICK (X:) · 7.8 MB free",
                "Memory card 2 · 6 MB free",
                "Final Fantasy X · OPL's card on the PS2 · 6.8 MB free",
                "Final Fantasy X · OPL's card on USBSTICK (X:) · 5.9 MB free",
                "Mcd001 · PCSX2's card in slot 1 · 7.2 MB free",
            ],
            picker.Options);
        Assert.Equal([oplKh2, driveKh2, card2, oplFfx, driveFfx, mcd], plan.Targets);
        Assert.All(picker.Enabled, enabled => Assert.True(enabled));
        Assert.Equal("USBSTICK (X:)", driveKh2.Drive);
        Assert.Null(oplKh2.Drive);
    }

    [Fact]
    public async Task CopyPicksTheCardLastCopiedToElseTheGamesOwnOplCardElseMemoryCard1()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (_, source) = Card(Mcd002, CardKind.Pcsx2File, 3000, [kh2, ffx], where: "Slot 2");
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 6000, []);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var (_, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], games: [Kh2Disc]);
        var (_, driveKh2) = Card(DriveKh2, CardKind.OplOnDrive, 8000, [], where: "USBSTICK (X:)", games: [Kh2Disc]);
        var (_, oplFfx) = Card(OplFfx, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]);
        CardTarget[] targets = [card2, driveKh2, card1, oplFfx, oplKh2];
        CardGame[] named = [new(Kh2Disc, "Kingdom Hearts II", "SLUS_210.05_0"), new(FfxDisc, "Final Fantasy X", "SLUS_203.12_0")];
        var kh2Only = new[] { Row(kh2, hashed: true) };

        // The game's own cards come first, then memory card 1, however the cards are given.
        var plan = await CopyAsync(source, kh2Only, targets, installed: named);
        Assert.Equal(
            ["Kingdom Hearts II · OPL's card on the PS2 · 7.7 MB free", "Kingdom Hearts II · OPL's card on USBSTICK (X:) · 7.8 MB free", "Memory card 1 · 5.9 MB free"],
            plan.Question.Picker!.Options.Take(3));

        // The game's own OPL card on the PS2, not the one on a drive.
        Assert.Same(oplKh2, plan.Targets[plan.Question.Picker.Selected]);

        // The card last copied to in this session comes first, where the save's game can use it.
        plan = await CopyAsync(source, [Row(ffx, hashed: true)], targets, lastCopiedTo: OplFfx with { Name = "renamed" }, installed: named);
        Assert.Same(oplFfx, plan.Targets[plan.Question.Picker!.Selected]);

        // Saves of two games, or a game without its own card: memory card 1.
        plan = await CopyAsync(source, [Row(kh2, hashed: true), Row(ffx, hashed: true)], targets, installed: named);
        Assert.Same(card1, plan.Targets[plan.Question.Picker!.Selected]);
        plan = await CopyAsync(source, kh2Only, [card2, card1, oplFfx], installed: [new(Kh2Disc, "Kingdom Hearts II", null)]);
        Assert.Same(card1, plan.Targets[plan.Question.Picker!.Selected]);

        // Memory card 1 only read, the card last copied to with it: the first card that can take them.
        var (_, readOnly1) = Card(Card1, CardKind.Ps2Slot, 6000, [], readOnly: CardTexts.MultiInstall);
        plan = await CopyAsync(source, kh2Only, [card2, readOnly1], lastCopiedTo: Card1);
        Assert.Same(card2, plan.Targets[plan.Question.Picker!.Selected]);
        Assert.Equal([false, true], plan.Question.Picker.Enabled);
    }

    // A copy to one game's OPL card, then another game's save: that card, where the save is of no use, was
    // offered again. The card last copied to is offered only where every selected save's game can use it: a memory card, a card of
    // PCSX2's, or the OPL card of those games; else the first card in the picker's order that is one, and where there is none, no card.
    [Theory]
    [InlineData("KH2", "Final Fantasy X's OPL card", "Kingdom Hearts II's OPL card")]
    [InlineData("KH2", "Final Fantasy X's OPL card on a drive", "Kingdom Hearts II's OPL card")]
    [InlineData("KH2", "Kingdom Hearts II's OPL card on a drive", "Kingdom Hearts II's OPL card on a drive")]
    [InlineData("KH2", "memory card 2", "memory card 2")]
    [InlineData("KH2", "PCSX2's Mcd001", "PCSX2's Mcd001")]
    [InlineData("KH2", null, "Kingdom Hearts II's OPL card")]
    [InlineData("KH2 and FFX", "Final Fantasy X's OPL card", "memory card 1")]
    [InlineData("KH2 and FFX", "memory card 2", "memory card 2")]
    [InlineData("a homebrew's", "Final Fantasy X's OPL card", "memory card 1")]
    [InlineData("KH2, no memory card", "Final Fantasy X's OPL card", "PCSX2's Mcd001")]
    [InlineData("KH2, other games' cards alone", "Final Fantasy X's OPL card on a drive", null)]
    public async Task CopyOffersTheLastCardAgainOnlyWhereTheSavesGamesCanUseIt(string saves, string? last, string? offered)
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var homebrew = Save("HOMEBREW", "Homebrew", 12);
        var (_, source) = Card(Mcd002, CardKind.Pcsx2File, 3000, [kh2, ffx, homebrew], where: "Slot 2");
        var cards = new Dictionary<string, (CardSource Source, CardTarget Target)>
        {
            ["PCSX2's Mcd001"] = (Mcd001, Card(Mcd001, CardKind.Pcsx2File, 7422, [], where: "Slot 1").Target),
            ["Final Fantasy X's OPL card on a drive"] = (DriveFfx, Card(DriveFfx, CardKind.OplOnDrive, 6000, [], where: "USBSTICK (X:)", games: [FfxDisc]).Target),
            ["Final Fantasy X's OPL card"] = (OplFfx, Card(OplFfx, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]).Target),
            ["Kingdom Hearts II's OPL card on a drive"] = (DriveKh2, Card(DriveKh2, CardKind.OplOnDrive, 8000, [], where: "USBSTICK (X:)", games: [Kh2Disc]).Target),
            ["Kingdom Hearts II's OPL card"] = (OplKh2, Card(OplKh2, CardKind.OplOnHdd, 7910, [], games: [Kh2Disc]).Target),
            ["memory card 2"] = (Card2, Card(Card2, CardKind.Ps2Slot, 6100, []).Target),
            ["memory card 1"] = (Card1, Card(Card1, CardKind.Ps2Slot, 6000, []).Target),
        };
        IReadOnlyList<SaveRow> selected = saves switch
        {
            "KH2 and FFX" => [Row(kh2, hashed: true), Row(ffx, hashed: true)],
            "a homebrew's" => [Row(homebrew, hashed: true)],
            _ => [Row(kh2, hashed: true)],
        };
        var there = cards.Where(card => saves switch
        {
            "KH2, no memory card" => card.Key is "PCSX2's Mcd001" or "Final Fantasy X's OPL card" or "Final Fantasy X's OPL card on a drive",
            "KH2, other games' cards alone" => card.Key is "Final Fantasy X's OPL card" or "Final Fantasy X's OPL card on a drive",
            _ => true,
        }).Select(card => card.Value.Target).ToList();
        CardGame[] installed = [new(Kh2Disc, "Kingdom Hearts II", "SLUS_210.05_0"), new(FfxDisc, "Final Fantasy X", "SLUS_203.12_0")];

        var plan = await CopyAsync(source, selected, there, lastCopiedTo: last is null ? null : cards[last].Source, installed: installed);

        // As "the last one that isn't usable for this save is off" would do, but listed still, with its warning.
        Assert.Equal(offered is null ? -1 : plan.Targets.ToList().IndexOf(cards[offered].Target), plan.Question.Picker!.Selected);
        Assert.Equal(there.Count, plan.Targets.Count);
    }

    // Copy to… with only other games' cards: a save copied to one, and deleted here after, would seem lost. Nothing is chosen, with the box ticked too,
    // until the person chooses; the cards are all there, with what choosing one means.
    [Fact]
    public async Task CopyNeverStartsOnAnotherGamesCard()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, oplFfx) = Card(OplFfx, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]);
        var (_, full) = Card(Card2, CardKind.Ps2Slot, 6100, [], readOnly: CardTexts.MultiInstall);

        var plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: true)], [full, oplFfx], null, [], _ => null, null, CancellationToken.None);
        var question = plan.Question;
        Assert.Equal((-1, "Choose a card", 2), (question.Picker!.Selected, question.Picker.Placeholder, question.Picker.Options.Count));
        Assert.Equal(("None of these cards is the game's own, so none is chosen.", false, CardQuestionKind.Question), (question.Note, question.NoteWarns, question.Kind));
        foreach (var box in new[] { false, true })
        {
            var none = question.Show!(-1, box);
            Assert.Equal((false, question.Note), (none.CanConfirm, none.Note));
            Assert.Null(plan.Choice(-1, box));

            // What becomes of the save here follows the tick alone, as with a card chosen.
            Assert.Equal(box ? ("Move KINGDOM HEARTS II to another card", "_Move") : (null, "_Copy"), (none.Title, none.Confirm));
            Assert.Equal(
                box
                    ? "Loadout copies it, checks the copy, then deletes it from memory card 1. A backup stays on this PC. Leave memory card 1 in the PS2, and the PS2 on, until it's done."
                    : "It stays on memory card 1 as well.",
                none.Body);
            Assert.Equal(box ? (CardQuestionKind.Warn, true) : (CardQuestionKind.Question, false), (none.Kind, none.CancelIsDefault));
        }

        // Saves of two games: each has a card here, none is for both. Two saves of one game are one game's.
        var ffx = Save(FfxFolder, Ffx, 60);
        var (_, both) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, ffx]);
        var (_, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7000, [], games: [Kh2Disc]);
        var two = await CardActions.PlanCopyAsync(new CopyFrom(both, null), [Row(kh2, hashed: true), Row(ffx, hashed: true)], [oplKh2, oplFfx], null, [], _ => null, null, CancellationToken.None);
        Assert.Equal((-1, "No card here is for all of these games, so none is chosen."), (two.Question.Picker!.Selected, two.Question.Note));
        var again = Save(Kh2Folder + "B", Kh2, 184);
        two = await CardActions.PlanCopyAsync(new CopyFrom(both, null), [Row(kh2, hashed: true), Row(again, hashed: true)], [oplFfx], null, [], _ => null, null, CancellationToken.None);
        Assert.Equal((-1, "None of these cards is the game's own, so none is chosen."), (two.Question.Picker!.Selected, two.Question.Note));

        // Chosen, it is warned of, and the save's game is named by the save's title where Loadout has no other name for it.
        var at = plan.Targets.ToList().IndexOf(oplFfx);
        var chosen = question.Show!(at, false);
        Assert.Equal((true, true, CardQuestionKind.Warn), (chosen.CanConfirm, chosen.CancelIsDefault, chosen.Kind));
        Assert.EndsWith("Only Final Fantasy X uses this card, so the save's game won't see it there.", chosen.Note, StringComparison.Ordinal);
        Assert.NotNull(plan.Choice(at, false));

        // Where no card can take it at all, the first is shown, whose note says why.
        plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: true)], [full], null, [], _ => null, null, CancellationToken.None);
        Assert.Equal(0, plan.Question.Picker!.Selected);
        Assert.Equal((plan.Targets[0].CantTake, false), (plan.Question.Note, plan.Question.NoteWarns));

        // The card OPL made for the save's game is its own, though no installed game's settings name it.
        var (_, own) = Card(OplKh2, CardKind.OplOnHdd, 7910, []);
        plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: true)], [oplFfx, own], null, [], _ => null, null, CancellationToken.None);
        Assert.Same(own, plan.Targets[plan.Question.Picker!.Selected]);
    }

    [Fact]
    public async Task CopyListsACardThatCantTakeThemWithWhyAndNeverReadsIt()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Mcd002, CardKind.Pcsx2File, 3000, [kh2], where: "Slot 2");
        var (multi, card1) = Card(Card1, CardKind.Ps2Slot, 6000, [kh2 with { Modified = Oct12 }], readOnly: CardTexts.MultiInstall);
        var unformatted = new FakeCard(Card2, CardKind.Ps2Slot, []);
        var card2 = CardActions.Target(unformatted, new CardRead(CardState.NotFormatted, null, null, [], null, null, null), []);
        var (noKey, oplNoKey) = Card(OplNoKey, CardKind.OplOnHdd, 7910, [kh2 with { Modified = Oct12 }], games: [Kh2Disc]);
        var (running, mcd) = Card(Mcd001, CardKind.Pcsx2File, 7422, [kh2 with { Modified = Oct12 }], where: "Slot 1", readOnly: CardTexts.Pcsx2Running);

        var plan = await CopyAsync(source, [Row(kh2, hashed: true)], [mcd, oplNoKey, card2, card1]);

        Assert.Equal(["Kingdom Hearts II · only read, as Loadout can't tell this PS2 from another", "Memory card 1 · only read, as it starts several PS2 models", "Memory card 2 · not formatted", "Mcd001 · PCSX2 is running"], plan.Question.Picker!.Options);
        Assert.Equal([false, false, false, false], plan.Question.Picker.Enabled);
        string[] notes =
        [
            "Loadout only reads OPL's card for Kingdom Hearts II: it can't tell this PS2 from another, so it couldn't undo a change cut short.",
            "Loadout only reads memory card 1: it holds a FreeMcBoot multi-install, for several PS2 models.",
            "Memory card 2 isn't formatted. Format it to keep PS2 saves on it.",
            "Save your game and close PCSX2 first: it keeps its memory cards open while it runs.",
        ];
        Assert.Equal(notes, plan.Targets.Select(target => target.CantTake));
        for (var option = 0; option < notes.Length; option++)
        {
            var view = plan.Question.Show!(option, false);
            Assert.Equal(notes[option], view.Note);
            Assert.False(view.CanConfirm);
            Assert.Null(plan.Choice(option, false));
        }

        Assert.Empty(multi.Reads.Concat(noKey.Reads).Concat(running.Reads));
    }

    [Fact]
    public async Task WhileLoadoutBayIsBusyCopyToOffersTheCardsOnThisPcAndListsThePs2sWithWhy()
    {
        // During an install, Copy to… from a card of this PC runs: the PS2's cards are listed with why they
        // can't take the saves now, and the cards of this PC take them, the first of them chosen.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Mcd002, CardKind.Pcsx2File, 3000, [kh2], where: "Slot 2");
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 6000, []);
        var (oplCard, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7910, [kh2 with { Modified = Oct12 }], games: [Kh2Disc]);
        var (_, driveKh2) = Card(DriveKh2, CardKind.OplOnDrive, 8000, [], where: "USBSTICK (X:)", games: [Kh2Disc]);
        var targets = CardBay.WhileBusy([card1, oplKh2, driveKh2], "Loadout Bay is installing a game");

        var plan = await CopyAsync(source, [Row(kh2, hashed: true)], targets);

        // The save's own game's cards first.
        Assert.Equal(
            ["Kingdom Hearts II · Loadout Bay is busy", "Kingdom Hearts II · OPL's card on USBSTICK (X:) · 7.8 MB free", "Memory card 1 · Loadout Bay is busy"],
            plan.Question.Picker!.Options);
        Assert.Equal([false, true, false], plan.Question.Picker.Enabled);
        Assert.Same(targets[2], plan.Targets[plan.Question.Picker.Selected]);
        string?[] why =
        [
            "Loadout Bay is installing a game, so OPL's card for Kingdom Hearts II has to wait. Try again when it's done.",
            null,
            "Loadout Bay is installing a game, so memory card 1 has to wait. Try again when it's done.",
        ];
        Assert.Equal(why, plan.Targets.Select(target => target.CantTake));
        Assert.Equal("Loadout Bay is installing a game, so memory card 1 has to wait. Try again when it's done.", plan.Question.Show!(2, false).Note);
        Assert.Empty(oplCard.Reads);
        Assert.IsType<CopyChoice>(plan.Choice(1, false));
    }

    [Fact]
    public void AFolderCardPcsx2HoldsWhileItRunsTakesNoSavesForM12sReason()
    {
        // Not "can't be read", but M12's reason, in the list's own words for a card PCSX2 holds:
        // one name for the state, in the list and the picker.
        var held = new FakeCard(Mcd002, CardKind.Pcsx2Folder, []);
        var read = new CardRead(CardState.CantRead, null, null, [], null, CardTexts.Pcsx2Running, CardTexts.Pcsx2UsingCard) { InUse = true };

        var target = CardActions.Target(held, read, [], "Folder card · slot 2");

        Assert.Equal(("Mcd002 · PCSX2 is using it", CardTexts.Pcsx2Running), (target.Option, target.CantTake));

        // A card file read as PCSX2 was saving to it is the same state.
        var saving = new CardRead(CardState.CantRead, null, null, [], null, CardTexts.Pcsx2Running, CardTexts.Pcsx2WritingIt) { ForNow = true };
        Assert.Equal(("Mcd002 · PCSX2 is using it", CardTexts.Pcsx2Running), (CardActions.Target(held, saving, [], "Slot 2").Option, CardActions.Target(held, saving, [], "Slot 2").CantTake));
    }

    [Fact]
    public async Task CopyGivesEachSaveItsItemForTheCardPicked()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184, seed: 1);
        var ffx = Save(FfxFolder, Ffx, 412, seed: 1);
        var sh2 = Save(Sh2Folder, Sh2, 1203, seed: 1);
        var homebrew = new SaveRow("HOMEBREW", null, 184, Nov27, [new SaveRowFile("BOOT.ELF", 180000, Nov27)], CardTexts.HoldsFolder) { HoldsFolder = true };
        var (card1, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, ffx, sh2], extraRows: [homebrew]);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [Save(FfxFolder, Ffx, 412, seed: 2, saved: Oct12), sh2]);
        var (_, drive) = Card(DriveKh2, CardKind.OplOnDrive, 8000, [Save(FfxFolder, Ffx, 412, seed: 2, saved: Dec1)], where: "USBSTICK (X:)");
        var selected = new[] { Row(kh2, hashed: false), Row(ffx, hashed: false), Row(sh2, hashed: false), homebrew };

        var plan = await CopyAsync(source, selected, [opl, drive]);

        Assert.Equal("Copy 4 saves to another card", plan.Question.Title);
        Assert.Equal("They stay on memory card 1 as well.", plan.Question.Body);

        // Of several games, so no game's own card is chosen for them.
        Assert.Equal(-1, plan.Question.Picker!.Selected);
        var onPs2 = plan.Question.Show!(0, false);
        Assert.Equal(
            [
                "KINGDOM HEARTS II · 184 KB",
                "FINAL FANTASY X · 412 KB · replaces the one there, saved 12 Oct 2026, 19:02",
                "SILENT HILL 2 · already there, the same",
                "HOMEBREW · left out: it holds a folder Loadout doesn't copy",
            ],
            onPs2.Items);

        // They fit, so the room isn't said: what is replaced, then the PS2 to leave on.
        Assert.Equal(
            "The saves they replace are backed up to this PC first, and Restore… brings them back. " + StayOn,
            onPs2.Note);
        Assert.True(onPs2.NoteWarns);
        Assert.Equal((CardQuestionKind.Warn, true, "_Copy"), (onPs2.Kind, onPs2.CancelIsDefault, onPs2.Confirm));
        var choice = Assert.IsType<CopyChoice>(plan.Choice(0, false));
        Assert.Equal((source, opl, false), (choice.From.Card, choice.To, choice.DeleteAfter));
        Assert.Equal([Sh2Folder], choice.AlreadyThere.Select(row => row.Folder));
        Assert.Equal([Kh2Folder, FfxFolder], choice.Saves.Select(row => row.Folder));

        var onDrive = plan.Question.Show!(1, false);
        Assert.Equal(
            [
                "KINGDOM HEARTS II · 184 KB",
                "FINAL FANTASY X · 412 KB · replaces a newer one, saved 1 Dec 2026, 09:00",
                "SILENT HILL 2 · 1.2 MB",
                "HOMEBREW · left out: it holds a folder Loadout doesn't copy",
            ],
            onDrive.Items);
        // A newer save there goes first, with both times, and Copy says it replaces it.
        Assert.Equal(
            "OPL's card for Kingdom Hearts II on USBSTICK (X:) has a newer FINAL FANTASY X, saved 1 Dec 2026, 09:00 (this one: 27 Nov 2026, 14:05)."
                + " The saves they replace are backed up to this PC first, and Restore… brings them back.",
            onDrive.Note);
        Assert.Equal("_Replace the newer one", onDrive.Confirm);
        Assert.Equal("_Move", plan.Question.Show(1, true).Confirm);

        // Only the saves whose folder is on a card that can take them are read, to tell which are the same.
        Assert.Equal([FfxFolder, Sh2Folder], card1.Reads);
    }

    [Fact]
    public async Task CopyReadsATargetsSaveOnlyWhenItsFolderIsChosenAndItsHashIsntKnown()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var sh2 = Save(Sh2Folder, Sh2, 1203);
        var (card1, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, ffx, sh2]);
        var (card2, memoryCard2) = Card(Card2, CardKind.Ps2Slot, 6100, [ffx, Save("BASLUS-99999ZZZ", "OTHER", 10)]);
        var (opl, oplTarget) = Card(OplKh2, CardKind.OplOnHdd, 7910, [sh2 with { Modified = Oct12 }]);
        var (running, mcd) = Card(Mcd001, CardKind.Pcsx2File, 7422, [kh2], where: "Slot 1", readOnly: CardTexts.Pcsx2Running);

        var plan = await CopyAsync(source, [Row(kh2, hashed: false), Row(ffx, hashed: false), Row(sh2, hashed: false)], [memoryCard2, oplTarget, mcd]);

        Assert.Equal([FfxFolder, Sh2Folder], card1.Reads);
        Assert.Equal([FfxFolder], card2.Reads);
        Assert.Empty(opl.Reads);
        Assert.Empty(running.Reads);
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · already there, the same", "SILENT HILL 2 · 1.2 MB"], plan.Question.Show!(0, false).Items);
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · 412 KB", "SILENT HILL 2 · already there, the same"], plan.Question.Show(1, false).Items);
    }

    [Fact]
    public async Task CancelWhileCopyReadsGivesNoPlan()
    {
        var ffx = Save(FfxFolder, Ffx, 412);
        var (card1, source) = Card(Card1, CardKind.Ps2Slot, 3000, [ffx]);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, [ffx with { Modified = Oct12 }]);
        using var cancel = new CancellationTokenSource();
        card1.OnRead = _ => cancel.Cancel();
        var news = new List<CardNews>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CardActions.PlanCopyAsync(
            new CopyFrom(source, null), [Row(ffx, hashed: false)], [card2], null, [], Titles, new InlineProgress<CardNews>(news.Add), cancel.Token));

        Assert.Equal((CardNewsKind.Busy, "Reading memory card 1"), (news[0].Kind, news[0].Headline));
    }

    [Fact]
    public async Task CopyCountsTheRoomOfTheNewSavesLessTheOnesTheyReplace()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184, seed: 1);
        var ffx = Save(FfxFolder, Ffx, 412, seed: 1);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, ffx]);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 380, [Save(FfxFolder, Ffx, 300, seed: 2, saved: Oct12)]);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 590, []);

        var plan = await CopyAsync(source, [Row(kh2, hashed: false), Row(ffx, hashed: false)], [opl, card2]);

        // 184 + 412 - 300: fits in 380 though 596 wouldn't.
        var fits = plan.Question.Show!(1, false);
        Assert.Equal("The saves they replace are backed up to this PC first, and Restore… brings them back. " + StayOn, fits.Note);
        Assert.True(fits.CanConfirm);
        Assert.NotNull(plan.Choice(1, false));

        // A memory card in the PS2 needs a cluster more beside each save.
        var full = plan.Question.Show(0, false);
        Assert.Equal("They need 598 KB, and memory card 2 has 590 KB free. Delete saves you don't need there, or choose another card.", full.Note);
        Assert.True(full.NoteWarns);
        Assert.False(full.CanConfirm);
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public async Task CopyWarnsWithCancelTheDefaultWhenTheBoxIsTicked()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);

        var plan = await CopyAsync(source, [Row(kh2, hashed: false)], [card2]);

        Assert.Equal(new CardCheck(Box, true, null), plan.Question.Check);
        Assert.Equal((CardQuestionKind.Question, false, "_Copy", "Cancel"), (plan.Question.Kind, plan.Question.CancelIsDefault, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Equal("Copy KINGDOM HEARTS II to another card", plan.Question.Title);
        // The room only when it doesn't fit, so here the card to leave in the PS2 alone.
        Assert.Equal(StayCard2, plan.Question.Note);
        Assert.False(plan.Question.NoteWarns);

        // Ticked, the body says once what both cards need, and the note no longer repeats it.
        var ticked = plan.Question.Show!(0, true);
        Assert.Equal((CardQuestionKind.Warn, true, "_Move", "Move KINGDOM HEARTS II to another card"), (ticked.Kind, ticked.CancelIsDefault, ticked.Confirm, ticked.Title));
        Assert.Equal(
            "Loadout copies it, checks the copy, then deletes it from memory card 1. A backup stays on this PC. Leave both memory cards in the PS2, and the PS2 on, until it's done.",
            ticked.Body);
        Assert.Equal(string.Empty, ticked.Note);
        Assert.True(Assert.IsType<CopyChoice>(plan.Choice(0, true)).DeleteAfter);
        Assert.False(Assert.IsType<CopyChoice>(plan.Choice(0, false)).DeleteAfter);
    }

    [Fact]
    public async Task CopysBoxIsOffWithItsReasonOrNotShown()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var opl = Save("OPL", "OPL", 10);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var (_, oplCard) = Card(OplKh2, CardKind.OplOnHdd, 7910, []);

        // A source Loadout only reads: the box is off with why, and stays unticked whatever is asked.
        var (_, multi) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2], readOnly: CardTexts.MultiInstall);
        var plan = await CopyAsync(multi, [Row(kh2, hashed: false)], [card2]);
        Assert.Equal(new CardCheck(Box, false, "Loadout only reads memory card 1: it holds a FreeMcBoot multi-install, for several PS2 models."), plan.Question.Check);
        Assert.False(Assert.IsType<CopyChoice>(plan.Choice(0, true)).DeleteAfter);
        Assert.Equal((CardQuestionKind.Question, "_Copy"), (plan.Question.Show!(0, true).Kind, plan.Question.Show(0, true).Confirm));

        var (_, running) = Card(Mcd002, CardKind.Pcsx2File, 3000, [kh2], where: "Slot 2", readOnly: CardTexts.Pcsx2Running);
        plan = await CopyAsync(running, [Row(kh2, hashed: true)], [card2]);
        Assert.Equal(
            new CardCheck("D_elete it from PCSX2's Mcd002 once copied (a backup stays on this PC)", false, "Save your game and close PCSX2 first: it keeps its memory cards open while it runs."),
            plan.Question.Check);

        // A folder another tab owns.
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, opl]);
        plan = await CopyAsync(card1, [Row(kh2, hashed: false), Row(opl, hashed: false)], [oplCard]);
        Assert.Equal(
            new CardCheck("D_elete them from memory card 1 once copied (a backup stays on this PC)", false, "OPL keeps its settings in this folder. The OPL's settings tab changes them."),
            plan.Question.Check);

        // From a whole-card backup, which may go back to the card it came from: no box.
        var whole = new FakeCard(Card1, CardKind.WholeBackup, [kh2]);
        var wholeRows = new[] { Row(kh2, hashed: true) };
        var wholeTarget = CardActions.Target(whole, new CardRead(CardState.Ready, 7000, 8000, wholeRows, Facts(CardKind.WholeBackup, wholeRows), CardTexts.WholeBackup, null), []);
        var (_, emptyCard1) = Card(Card1, CardKind.Ps2Slot, 6000, []);
        plan = await CopyAsync(wholeTarget, wholeRows, [emptyCard1, card2]);
        Assert.Null(plan.Question.Check);
        Assert.Equal("It stays in this backup as well.", plan.Question.Body);
        Assert.Equal(["Memory card 1 · 5.9 MB free", "Memory card 2 · 6 MB free"], plan.Question.Picker!.Options);

        // From Backups on this PC: no box, the newest backup of each.
        var backups = Backups();
        backups.BackUp(kh2, Card1, Kh2);
        plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups), [Row(kh2, hashed: true)], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.Null(plan.Question.Check);
        Assert.Equal("Loadout copies its newest backup.", plan.Question.Body);
        Assert.Equal(["KINGDOM HEARTS II · 184 KB"], plan.Question.Items);
        var choice = Assert.IsType<CopyChoice>(plan.Choice(0, true));
        Assert.Null(choice.From.Card);
        Assert.Same(backups, choice.From.Backups);
        Assert.False(choice.DeleteAfter);
    }

    [Fact]
    public async Task ASaveOfBackupsOnThisPcIsCopiedAsItsNewestBackupUnderItsTitle()
    {
        // Backups on this PC lists a save by its newest backup: Copy to… and Restore… take it as a row of that backup.
        var backups = Backups();
        backups.BackUp(Save("BESLES-50000GAME", "MY GAME", 20, seed: 1, saved: Nov20), Card1, "MY GAME");
        var newer = Save("BESLES-50000GAME", "MY GAME", 21, seed: 2, saved: Nov27);
        backups.BackUp(newer, Card1, "MY GAME");
        var saved = Assert.Single(backups.AllSaves());
        var row = CardActions.BackupRow(saved);
        Assert.Equal(("BESLES-50000GAME", newer.ContentHash, CardRoom.SaveKb(newer), (DateTime?)Nov27), (row.Folder, row.ContentHash, row.Kb, row.Modified));

        // Named as Backups on this PC names it, never by its folder.
        Assert.Equal("MY GAME", SaveNames.Title(row.Sys, row.Folder, _ => null));
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6000, []);
        var plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups), [row], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.Equal("Copy MY GAME to another card", plan.Question.Title);
        Assert.Equal(["MY GAME · 21 KB"], plan.Question.Items);
        Assert.Same(row, Assert.Single(Assert.IsType<CopyChoice>(plan.Choice(0, false)).Saves));

        // A card the background read hasn't read yet is listed, with why, and never picked.
        var unread = CardActions.Unread(new FakeCard(OplKh2, CardKind.OplOnHdd, []), null);
        Assert.Equal(("Kingdom Hearts II · reading", "Loadout is still reading OPL's card for Kingdom Hearts II. Try again once it's read."), (unread.Option, unread.CantTake));
        plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups), [row], [unread, card2], null, [], Titles, null, CancellationToken.None);
        Assert.Equal(["Memory card 2 · 5.9 MB free", "Kingdom Hearts II · reading"], plan.Question.Picker!.Options);
        Assert.Equal([true, false], plan.Question.Picker.Enabled);
        Assert.Null(plan.Choice(1, false));
    }

    [Fact]
    public async Task APlansReadThatFailsSaysWhichCardItWasReading()
    {
        // F2: Add's read of the save there, on a card swapped since the page's read, names that card, so its job tells M13.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card1, target1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        card1.OnRead = _ => throw new CardChangedException("Loadout Bay says another card was put in.");
        var failed = await Assert.ThrowsAsync<CardReadFailedException>(() => AddAsync(target1, ("KH2.psu", Read(Save(Kh2Folder, Kh2, 184, seed: 1)))));
        Assert.Same(target1, failed.Card);
        Assert.IsType<CardChangedException>(failed.InnerException);

        // Copy to…'s read of its source names that card; a target's read that fails lists that target off instead (H8); a
        // cancel stays a cancel.
        var (sourceCard, source) = Card(Mcd001, CardKind.Pcsx2File, 7000, [Save(Kh2Folder, Kh2, 184, seed: 2)]);
        (card1, target1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        sourceCard.OnRead = _ => throw new IOException("The file is in use by another program.");
        failed = await Assert.ThrowsAsync<CardReadFailedException>(() => CopyAsync(source, [Row(Save(Kh2Folder, Kh2, 184, seed: 2), hashed: false)], [target1]));
        Assert.Same(source, failed.Card);
        sourceCard.OnRead = null;
        card1.OnRead = _ => throw new CardTakenOutException([], string.Empty);
        var plan = await CopyAsync(source, [Row(Save(Kh2Folder, Kh2, 184, seed: 2), hashed: true)], [target1]);
        Assert.Equal(["Memory card 1 · no card"], plan.Question.Picker!.Options);
        Assert.Equal([false], plan.Question.Picker.Enabled);
        Assert.Equal("Memory card 1 isn't in the PS2. Put one in and choose Connect again.", plan.Question.Show!(0, false).Note);
        card1.OnRead = _ => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => CopyAsync(source, [Row(Save(Kh2Folder, Kh2, 184, seed: 2), hashed: true)], [target1]));
    }

    [Fact]
    public async Task ACopyGoesOnToTheOtherCardsWhenATargetCantBeReadThatOneListedOffWithWhy()
    {
        // H8: PCSX2's card in slot 1 is the source. The PS2's memory card 1, still listed from a Connect to PCSX2's Loadout
        // Bay, holds the same save without a hash, and Loadout Bay is gone now: the plan's read of that target fails. It was
        // the whole copy's Error ("Copying stopped", "Nothing was copied"); now that target is listed off with why, and the
        // copy to the drive's card goes on, from PCSX2's card itself.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var slot1 = new CardSource(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd-p3h-1.ps2", "Mcd-p3h-1", "PCSX2 Mcd-p3h-1", "PCSX2's Mcd-p3h-1");
        var (pcsx2, source) = Card(slot1, CardKind.Pcsx2File, 7000, [kh2], where: "Slot 1");
        var (ps2, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (drive, driveKh2) = Card(DriveKh2, CardKind.OplOnDrive, 8000, [], where: "USBSTICK (X:)", games: [Kh2Disc]);
        ps2.OnRead = _ => throw new LoadoutBayException(Unreachable) { Unreachable = true };
        var busy = new List<CardNews>();

        var plan = await CardActions.PlanCopyAsync(
            new CopyFrom(source, null), [Row(kh2, hashed: true)], [card1, driveKh2], null, [], Titles, new InlineProgress<CardNews>(busy.Add), CancellationToken.None);

        // The read that failed was the target's, named as the PS2's memory card 1; PCSX2's card wasn't read at all.
        Assert.Equal(["Reading memory card 1"], busy.Select(news => news.Headline).Distinct());
        Assert.Empty(pcsx2.Reads);
        Assert.Equal([Kh2Folder], ps2.Reads);
        var picker = plan.Question.Picker!;
        // The save's own game's card first.
        Assert.Equal(["Kingdom Hearts II · OPL's card on USBSTICK (X:) · 7.8 MB free", "Memory card 1 · can't be read right now"], picker.Options);
        Assert.Equal([true, false], picker.Enabled);
        Assert.Equal(0, picker.Selected);
        var off = plan.Question.Show!(1, false);
        Assert.Equal("Loadout couldn't read memory card 1: " + Unreachable, off.Note);
        Assert.False(off.CanConfirm);
        Assert.Empty(off.Items);
        Assert.Null(plan.Choice(1, false));

        // The drive's card is the one written, from PCSX2's card: never the PS2's memory card 1.
        var choice = Assert.IsType<CopyChoice>(plan.Choice(0, false));
        Assert.Same(driveKh2, choice.To);
        Assert.Same(drive, choice.To.Card);
        Assert.Same(source, choice.From.Card);
        Assert.Same(pcsx2, choice.From.Card!.Card);
        Assert.Equal([Kh2Folder], choice.Saves.Select(row => row.Folder));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardInSlot1IsNeverTakenForAnotherCardInSlot1(bool fromPcsx2)
    {
        // H8's safety side: PCSX2's card in slot 1 and the PS2's memory card 1 share a slot number but are two cards. From
        // either, the other is offered as a card of its own, and choosing it gives that card, never the source.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (pcsx2, slot1) = Card(Mcd001, CardKind.Pcsx2File, 7000, fromPcsx2 ? [kh2] : [], where: "Slot 1");
        var (ps2, card1) = Card(Card1, CardKind.Ps2Slot, 3000, fromPcsx2 ? [] : [kh2]);
        var (source, target) = fromPcsx2 ? (slot1, card1) : (card1, slot1);

        var plan = await CopyAsync(source, [Row(kh2, hashed: fromPcsx2)], [card1, slot1]);

        Assert.Equal([fromPcsx2 ? "Memory card 1 · 2.9 MB free" : "Mcd001 · PCSX2's card in slot 1 · 6.8 MB free"], plan.Question.Picker!.Options);
        var choice = Assert.IsType<CopyChoice>(plan.Choice(0, false));
        Assert.Same(target, choice.To);
        Assert.Same(fromPcsx2 ? ps2 : pcsx2, choice.To.Card);
        Assert.Same(source, choice.From.Card);
    }

    [Fact]
    public async Task ACopyTargetFoundSwappedOrTakenOutIsReadAgainOnceTheJobEnds()
    {
        // A target the plan's read found swapped or taken out is listed off, and the plan names it, so
        // the tab reads it again as the job ends, whatever its news (as M13 and M14 did), and the list never keeps the old
        // card's saves. One Loadout Bay couldn't be reached for isn't: reading it again finds nothing new. A drive's card
        // whose drive was taken out says so (M19's words).
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Mcd001, CardKind.Pcsx2File, 7000, [kh2], where: "Slot 1");
        var (swapped, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (gone, card2) = Card(Card2, CardKind.Ps2Slot, 3000, [kh2]);
        var (away, opl) = Card(OplKh2, CardKind.OplOnHdd, 7000, [], games: [Kh2Disc], extraRows: [Row(kh2, hashed: false)]);
        var (pulled, drive) = Card(DriveKh2, CardKind.OplOnDrive, 8000, [], where: "USBSTICK (X:)", games: [Kh2Disc], extraRows: [Row(kh2, hashed: false)]);
        swapped.OnRead = _ => throw new CardChangedException("Loadout Bay says another card was put in.");
        gone.OnRead = _ => throw new CardTakenOutException([], string.Empty);
        away.OnRead = _ => throw new LoadoutBayException(Unreachable) { Unreachable = true };
        pulled.OnRead = _ => throw new CardTakenOutException([], DriveKh2.SentenceName, null, CardTexts.DriveGoneLog) { BeforeChange = true };

        var plan = await CopyAsync(source, [Row(kh2, hashed: true)], [card1, card2, opl, drive]);

        // The save's own game's cards first.
        Assert.Equal([pulled, swapped, gone], plan.ReadAgain.Select(target => target.Card));
        Assert.All(plan.Question.Picker!.Enabled, enabled => Assert.False(enabled));
        Assert.Equal("Kingdom Hearts II · USBSTICK (X:) was taken out", plan.Question.Picker.Options[1]);
        Assert.Equal("USBSTICK (X:) was taken out. Plug it in again to see its cards.", plan.Question.Show!(1, false).Note);
        Assert.Equal(DriveKh2, plan.Targets[1].Card.Source);

        // A plan that read every card it asked for names none.
        swapped.OnRead = gone.OnRead = away.OnRead = pulled.OnRead = null;
        Assert.Empty((await CopyAsync(source, [Row(kh2, hashed: true)], [card1, card2, opl, drive])).ReadAgain);
    }

    [Fact]
    public async Task ASaveGoingToAnotherGamesOplCardIsToldAndItsOwnGamesCardsComeFirst()
    {
        // Allowed, never silent; the "Give memory cards…" hint only there, never on a memory card.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var (_, oplFfx) = Card(OplFfx, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]);
        CardGame[] noCard = [new(Kh2Disc, "Kingdom Hearts II", null), new(FfxDisc, "Final Fantasy X", "SLUS_203.12_0")];

        var plan = await CopyAsync(source, [Row(kh2, hashed: false)], [oplFfx, card2], installed: noCard);

        Assert.Equal([card2, oplFfx], plan.Targets);
        Assert.Equal(StayCard2, plan.Question.Note);
        var other = plan.Question.Show!(1, false);
        Assert.EndsWith(
            "Only Final Fantasy X uses this card, so Kingdom Hearts II won't see the save there. Give memory cards… on Installed Games gives Kingdom Hearts II a card of its own.",
            other.Note,
            StringComparison.Ordinal);
        Assert.Equal((true, CardQuestionKind.Warn, true, true), (other.NoteWarns, other.Kind, other.CancelIsDefault, other.CanConfirm));
        Assert.DoesNotContain("Give memory cards", plan.Question.Show(0, false).Note, StringComparison.Ordinal);

        // With a card of its own, that card comes first, and another game's card says so without the hint.
        var (_, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], games: [Kh2Disc]);
        CardGame[] named = [new(Kh2Disc, "Kingdom Hearts II", "SLUS_210.05_0"), new(FfxDisc, "Final Fantasy X", "SLUS_203.12_0")];
        plan = await CopyAsync(source, [Row(kh2, hashed: false)], [oplFfx, card2, oplKh2], installed: named);
        Assert.Equal([oplKh2, card2, oplFfx], plan.Targets);
        Assert.EndsWith("Only Final Fantasy X uses this card, so Kingdom Hearts II won't see the save there.", plan.Question.Show!(2, false).Note, StringComparison.Ordinal);
        Assert.DoesNotContain("Kingdom Hearts II won't see", plan.Question.Show(0, false).Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherGamesOplCardIsNamedAsTheListsNameItsGamesAndTheSavesGameByItsTitle()
    {
        // I2 and J1: without Loadout's title list, the card's game is named as the card list names the card (the installed
        // game's name), and the save's game by its installed name too; a game with no name at all is told by its save's title.
        var kh2 = Save(Kh2Folder, "LOADOUT TEST 61", 184);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, oplFfx) = Card(OplFfx with { Name = "GRAND THEFT AUTO III" }, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]);
        CardGame[] installed = [new(Kh2Disc, "Micro Machines v4", null), new(FfxDisc, "GRAND THEFT AUTO III", "SLUS_203.12_0")];

        var plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: false)], [oplFfx], null, installed, _ => null, null, CancellationToken.None);
        Assert.EndsWith(
            "Only GRAND THEFT AUTO III uses this card, so Micro Machines v4 won't see the save there. Give memory cards… on Installed Games gives Micro Machines v4 a card of its own.",
            plan.Question.Show!(0, false).Note,
            StringComparison.Ordinal);

        // With Loadout's titles, the save's game by its title, the card's by the installed game's name.
        plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: false)], [oplFfx], null, installed, Titles, null, CancellationToken.None);
        Assert.EndsWith("Only GRAND THEFT AUTO III uses this card, so Kingdom Hearts II won't see the save there. Give memory cards… on Installed Games gives Kingdom Hearts II a card of its own.", plan.Question.Show!(0, false).Note, StringComparison.Ordinal);

        // Neither installed nor in the title list: the list names the card by its own name, so the game by its disc ID.
        (_, oplFfx) = Card(OplFfx with { Name = "SLUS_203.12_0" }, CardKind.OplOnHdd, 7000, [], games: [FfxDisc]);
        plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: false)], [oplFfx], null, [], _ => null, null, CancellationToken.None);
        Assert.EndsWith("Only the game SLUS-20312 uses this card, so the save's game won't see it there.", plan.Question.Show!(0, false).Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherGamesOplCardOnADriveIsNamedAsTheListNamesIt()
    {
        // The drive's own games name its cards in the list ("Final Fantasy X"), which the PS2's installed games,
        // all Copy to… has, don't hold; with no title list either, the warning names the card's game as the list does.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, driveFfx) = Card(DriveFfx, CardKind.OplOnDrive, 6000, [], where: "USBSTICK (X:)", games: [FfxDisc]);

        var plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: false)], [driveFfx], null, [], _ => null, null, CancellationToken.None);

        Assert.EndsWith("Only Final Fantasy X uses this card, so the save's game won't see it there.", plan.Question.Show!(0, false).Note, StringComparison.Ordinal);

        // A card of the second slot ("Final Fantasy X (slot 2)" in the list) names the game alone.
        (_, driveFfx) = Card(DriveFfx with { Name = "Final Fantasy X (slot 2)", FileStem = "OPL SLUS_203.12_1" }, CardKind.OplOnDrive, 6000, [], where: "USBSTICK (X:)", games: [FfxDisc]);
        plan = await CardActions.PlanCopyAsync(new CopyFrom(source, null), [Row(kh2, hashed: false)], [driveFfx], null, [], _ => null, null, CancellationToken.None);
        Assert.Contains("Only Final Fantasy X uses this card", plan.Question.Show!(0, false).Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BackupsThatWouldReadAlikeInAPickerSayWhenTheyWereBackedUp()
    {
        // I4: two backups saved at the same time with the same size each add when they were backed up; the others don't.
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 3, saved: Nov20), Card1, Kh2);
        _clock.Now = _clock.Now.AddHours(1);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20), Card1, Kh2);
        _clock.Now = _clock.Now.AddHours(1);
        backups.BackUp(Save(Kh2Folder, Kh2, 190, seed: 5, saved: Nov27), Card1, Kh2);
        var list = backups.Of(Kh2Folder, Card1);
        string[] expected =
        [
            "Saved 27 Nov 2026, 14:05 · 190 KB",
            "Saved 20 Nov 2026, 21:30 · backed up " + CardTexts.When(list[1].Made) + " · 184 KB",
            "Saved 20 Nov 2026, 21:30 · backed up " + CardTexts.When(list[2].Made) + " · 184 KB · the oldest",
        ];

        Assert.Equal(expected, CardActions.PlanRestore(backups, null, Kh2Folder, Card1, Titles).Question.Picker!.Options);
        var saved = Assert.Single(backups.AllSaves());
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var copy = await CardActions.PlanCopyAsync(new CopyFrom(null, backups) { BackedUp = [saved] }, [CardActions.BackupRow(saved)], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.Equal(expected, copy.Question.FirstPicker!.Options);
        Assert.Equal(
            [expected[0], expected[1], expected[2].Replace(" · the oldest", " · the oldest, always kept", StringComparison.Ordinal)],
            CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2).Question.Picker!.Options);
    }

    [Fact]
    public async Task MovingSaysSoAndSavesAlreadyThereAreDeletedAtTheSource()
    {
        // Ticked, "Move … to another card" and "_Move"; with every save on the card picked already, the
        // same, "_Delete from …", which deletes them at the source, backed up first, instead of a dead end.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Mcd001, CardKind.Pcsx2File, 3000, [kh2], where: "Slot 1");
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var (_, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7910, [kh2], games: [Kh2Disc]);

        var plan = await CopyAsync(source, [Row(kh2, hashed: true)], [card2, oplKh2]);

        Assert.Equal(new CardCheck("D_elete it from PCSX2's Mcd001 once copied (a backup stays on this PC)", true, null), plan.Question.Check);
        var there = plan.Targets.ToList().IndexOf(oplKh2);
        Assert.False(plan.Question.Show!(there, false).CanConfirm);
        var deletes = plan.Question.Show(there, true);
        Assert.Equal(
            (true, "_Delete from PCSX2's Mcd001", "Move KINGDOM HEARTS II to another card", string.Empty),
            (deletes.CanConfirm, deletes.Confirm, deletes.Title, deletes.Note));
        Assert.StartsWith("OPL's card for Kingdom Hearts II has it already, the same, so Loadout only deletes it from PCSX2's Mcd001.", deletes.Body, StringComparison.Ordinal);
        var choice = Assert.IsType<CopyChoice>(plan.Choice(there, true));
        Assert.Equal((0, 1, true), (choice.Saves.Count, choice.AlreadyThere.Count, choice.DeleteAfter));
        Assert.Null(plan.Choice(there, false));

        var moves = plan.Question.Show(plan.Targets.ToList().IndexOf(card2), true);
        Assert.Equal(("_Move", "Move KINGDOM HEARTS II to another card"), (moves.Confirm, moves.Title));
    }

    [Fact]
    public async Task CopyTosBoxNeverSharesAnAccessKeyWithItsButtons()
    {
        // With every save on the card picked already, ticking the box makes Confirm "_Delete from …"; a box with
        // D too took Alt+D to that button, and Enter then deleted the save from its card. For every card picked, ticked or not.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, source) = Card(Mcd001, CardKind.Pcsx2File, 3000, [kh2], where: "Slot 1");
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var (_, oplKh2) = Card(OplKh2, CardKind.OplOnHdd, 7910, [kh2], games: [Kh2Disc]);

        var plan = await CopyAsync(source, [Row(kh2, hashed: true)], [card2, oplKh2]);

        Assert.Equal("_Delete from PCSX2's Mcd001", plan.Question.Show!(plan.Targets.ToList().IndexOf(oplKh2), true).Confirm);
        Assert.Empty(QuestionKeys.Twice(plan.Question));

        // From Backups on this PC, with its Backup picker.
        var backups = Backups();
        backups.BackUp(kh2, Card1, Kh2);
        var saved = Assert.Single(backups.AllSaves());
        plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups) { BackedUp = [saved] }, [CardActions.BackupRow(saved)], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.NotNull(plan.Question.FirstPicker);
        Assert.Empty(QuestionKeys.Twice(plan.Question));

        // A card picked that holds a newer one ("_Replace the newer one"), ticked and not.
        var (_, newer) = Card(Card2, CardKind.Ps2Slot, 6100, [Save(Kh2Folder, Kh2, 184, seed: 7, saved: Dec1)]);
        plan = await CopyAsync(source, [Row(kh2, hashed: true)], [newer]);
        Assert.Contains(QuestionKeys.Shown(plan.Question), labels => labels[0] == CardTexts.ReplaceNewerConfirm(1));
        Assert.Empty(QuestionKeys.Twice(plan.Question));

        // And Keep a backup…'s views: one kept now ("_Stop keeping it") and one not ("_Keep it").
        _clock.Now = _clock.Now.AddHours(1);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 8, saved: Dec1), Card1, Kh2);
        _clock.Now = _clock.Now.AddHours(1);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 9, saved: Dec1.AddHours(1)), Card1, Kh2);
        Assert.True(backups.Keep(backups.Of(Kh2Folder, Card1)[1], keep: true));
        var keep = CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2).Question;
        var shown = QuestionKeys.Shown(keep).Select(labels => labels[0]).ToList();
        Assert.Contains(CardTexts.KeepConfirm, shown);
        Assert.Contains(CardTexts.StopKeepingConfirm, shown);
        Assert.Empty(QuestionKeys.Twice(keep));
    }

    [Fact]
    public async Task CopyFromBackupsOfOneSavePicksWhichBackupGoes()
    {
        // Restore…'s backup picker, newest first, the newest whole one the default.
        var backups = Backups();
        var older = Save(Kh2Folder, Kh2, 184, seed: 3, saved: Nov20);
        var newer = Save(Kh2Folder, Kh2, 190, seed: 4, saved: Nov27);
        backups.BackUp(older, Card1, Kh2);
        _clock.Now = _clock.Now.AddHours(1);
        backups.BackUp(newer, Card1, Kh2);
        var saved = Assert.Single(backups.AllSaves());
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, [older]);

        var plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups) { BackedUp = [saved] }, [CardActions.BackupRow(saved)], [card2], null, [], Titles, null, CancellationToken.None);

        var first = plan.Question.FirstPicker!;
        Assert.Equal(("Backup", 0), (first.Label, first.Selected));
        Assert.Equal(["Saved 27 Nov 2026, 14:05 · 190 KB", "Saved 20 Nov 2026, 21:30 · 184 KB · the oldest"], first.Options);
        Assert.Equal([true, true], first.Enabled);
        Assert.Equal("Loadout copies the backup you choose.", plan.Question.Body);
        Assert.Equal(["KINGDOM HEARTS II · 190 KB · replaces the one there, saved 20 Nov 2026, 21:30"], plan.Question.Items);

        // The older one is there already, the same: nothing to copy then.
        var olderView = plan.Question.ShowWith!(1, 0, false);
        Assert.Equal(["KINGDOM HEARTS II · already there, the same"], olderView.Items);
        Assert.False(olderView.CanConfirm);
        Assert.Null(plan.ChoiceWith(1, 0, false));

        // The default copies the newest; the one picked is what is copied.
        var choice = Assert.IsType<CopyChoice>(plan.Choice(0, false));
        Assert.Equal(newer.ContentHash, choice.Backup!.ContentHash);
        Assert.Equal(newer.ContentHash, Assert.IsType<CopyChoice>(plan.ChoiceWith(0, 0, false)).Backup!.ContentHash);

        // A backup of a save known to be incomplete is listed off; several saves: no picker, the newest of each.
        _clock.Now = _clock.Now.AddHours(1);
        var part = Save(Kh2Folder, Kh2, 100, seed: 9, saved: Dec1);
        backups.MarkIncomplete(part);
        backups.BackUp(part, Card1, Kh2);
        saved = Assert.Single(backups.AllSaves());
        plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups) { BackedUp = [saved] }, [CardActions.BackupRow(saved)], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.Equal([false, true, true], plan.Question.FirstPicker!.Enabled);
        Assert.Equal(1, plan.Question.FirstPicker.Selected);
        Assert.EndsWith(" · may be incomplete", plan.Question.FirstPicker.Options[0], StringComparison.Ordinal);
        Assert.Equal(newer.ContentHash, Assert.IsType<CopyChoice>(plan.Choice(0, false)).Backup!.ContentHash);
        Assert.Null(plan.ChoiceWith(0, 0, false));

        var ffx = Save(FfxFolder, Ffx, 412);
        backups.BackUp(ffx, Card1, Ffx);
        var all = backups.AllSaves();
        plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups) { BackedUp = all }, [.. all.Select(CardActions.BackupRow)], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.Null(plan.Question.FirstPicker);
        Assert.Equal("Loadout copies the newest backup of each.", plan.Question.Body);
    }

    [Fact]
    public async Task CopyLeavesOutASaveWhoseOneThereCantBeBackedUpFirst()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184, seed: 1);
        var ffx = Save(FfxFolder, Ffx, 412, seed: 1);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, ffx]);
        var holding = new SaveRow(FfxFolder, null, 412, Oct12, [new SaveRowFile("icon.sys", 964, Oct12)], CardTexts.HoldsFolder) { HoldsFolder = true };
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], extraRows: [holding]);
        var (card2, memoryCard2) = Card(Card2, CardKind.Ps2Slot, 6100, [Save(FfxFolder, Ffx, 412, seed: 2, saved: Oct12)]);
        card2.Problems[FfxFolder] = CardTexts.FileNameUnread;

        var plan = await CopyAsync(source, [Row(kh2, hashed: false), Row(ffx, hashed: false)], [opl, memoryCard2]);

        var onOpl = plan.Question.Show!(1, false);
        Assert.Equal(
            ["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · left out: the one there can't be backed up first"],
            onOpl.Items);
        Assert.Equal(CardQuestionKind.Question, onOpl.Kind);
        Assert.Equal([Kh2Folder], Assert.IsType<CopyChoice>(plan.Choice(1, false)).Saves.Select(row => row.Folder));

        Assert.Equal(
            ["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · left out: the one there can't be backed up first"],
            plan.Question.Show(0, false).Items);
        Assert.Equal([Kh2Folder], Assert.IsType<CopyChoice>(plan.Choice(0, false)).Saves.Select(row => row.Folder));
    }

    [Fact]
    public async Task AddChecksTheRoomFirst()
    {
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 380, []);

        var plan = await AddAsync(card1, ("Silent Hill 2.max", Read(Save(Sh2Folder, Sh2, 1203))), ("Kingdom Hearts II.psu", Read(Save(Kh2Folder, Kh2, 184))));

        Assert.Equal(
            ("There isn't room on memory card 1", "These saves need 1.4 MB, and memory card 1 has 380 KB free. Delete saves you don't need, or add them to another card.", CardQuestionKind.Warn, string.Empty, "OK"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public async Task AddListsTheFilesItCantReadAndSaysSoWhenNoneRead()
    {
        var sh2 = Save(Sh2Folder, Sh2, 1203);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, []);
        var notASave = ("X.max", new SaveFileRead(null, "X.max isn't a PS2 save Loadout can read, or it's damaged."));

        var plan = await AddAsync(opl, notASave, ("Silent Hill 2.max", Read(sh2)));

        Assert.Equal(
            ("Add SILENT HILL 2 to OPL's card for Kingdom Hearts II?", StayOn, CardQuestionKind.Question, false, "_Add"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.CancelIsDefault, plan.Question.Confirm));
        Assert.Equal(["X.max · left out: it isn't a PS2 save Loadout can read", "SILENT HILL 2 · 1.2 MB · from Silent Hill 2.max"], plan.Question.Items);
        Assert.Equal([sh2], Assert.IsType<AddChoice>(plan.Choice(0, false)).Saves);

        plan = await AddAsync(opl, notASave, ("Y.cbs", new SaveFileRead(null, "Y.cbs isn't a PS2 save Loadout can read, or it's damaged.")));
        Assert.Equal(
            (
                "Loadout can't read these files",
                "X.max isn't a PS2 save Loadout can read, or it's damaged. Y.cbs isn't a PS2 save Loadout can read, or it's damaged. Loadout reads .psu, .max, .cbs, .sps, .xps and .psv saves.",
                CardQuestionKind.Error,
                string.Empty,
                "OK"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public async Task AddWarnsWhenItReplacesASaveAndSkipsOneThatIsThereTheSame()
    {
        var sh2 = Save(Sh2Folder, Sh2, 1203, seed: 1);
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, card1) = Card(Card1, CardKind.Ps2Slot, 380, [Save(Sh2Folder, Sh2, 1203, seed: 2, saved: Oct12), kh2, Save(FfxFolder, Ffx, 412)]);

        var plan = await AddAsync(card1, ("Silent Hill 2.max", Read(sh2)), ("Kingdom Hearts II.psu", Read(kh2)));

        Assert.Equal([Sh2Folder, Kh2Folder], card.Reads);
        Assert.Equal(
            [
                "SILENT HILL 2 · 1.2 MB · from Silent Hill 2.max · replaces the one there, saved 12 Oct 2026, 19:02",
                "KINGDOM HEARTS II · 184 KB · from Kingdom Hearts II.psu · already there, the same",
            ],
            plan.Question.Items);
        Assert.Equal(
            (
                "Add SILENT HILL 2 to memory card 1?",
                StayCard1 + " The save it replaces is backed up to this PC first.",
                CardQuestionKind.Warn,
                true,
                "_Add and replace"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.CancelIsDefault, plan.Question.Confirm));
        Assert.Equal([sh2], Assert.IsType<AddChoice>(plan.Choice(0, false)).Saves);
    }

    [Fact]
    public async Task AddLeavesOutEmptySavesThoseThatStartThePs2AndASecondCopy()
    {
        var sh2 = Save(Sh2Folder, Sh2, 1203);
        var empty = new SaveContent("BASLUS-99999EMPTY", 0x8427, Nov27, Nov27, []);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [Save(Kh2Folder, Kh2, 184)]);

        var plan = await AddAsync(
            opl,
            ("empty.psu", Read(empty)),
            ("OPENTUNA.psu", Read(Save("OPENTUNA", "OpenTuna", 10))),
            ("Silent Hill 2.max", Read(sh2)),
            ("Another.psu", Read(sh2)));

        Assert.Equal(
            [
                "empty.psu · left out: the save in it holds no files",
                "OPENTUNA.psu · left out: Loadout never puts files that start the PS2 on a card",
                "SILENT HILL 2 · 1.2 MB · from Silent Hill 2.max",
                "Another.psu · left out: another one chosen has the same folder name",
            ],
            plan.Question.Items);
        Assert.Equal([sh2], Assert.IsType<AddChoice>(plan.Choice(0, false)).Saves);

        plan = await AddAsync(opl, ("empty.psu", Read(empty)));
        Assert.Equal(
            ("Loadout can't read these files", "empty.psu holds a save with no files in it. Loadout reads .psu, .max, .cbs, .sps, .xps and .psv saves.", CardQuestionKind.Error),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind));

        // Nothing left to add: a message with what each file does.
        plan = await AddAsync(opl, ("OPENTUNA.psu", Read(Save("OPENTUNA", "OpenTuna", 10))));
        Assert.Equal(
            ("Nothing to add to OPL's card for Kingdom Hearts II", "It doesn't go on OPL's card for Kingdom Hearts II.", string.Empty, "OK"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Null(plan.Choice(0, false));
        plan = await AddAsync(opl, ("Kingdom Hearts II.psu", Read(Save(Kh2Folder, Kh2, 184))));
        Assert.Equal("It's on OPL's card for Kingdom Hearts II already, the same.", plan.Question.Body);
        Assert.Equal(["KINGDOM HEARTS II · 184 KB · from Kingdom Hearts II.psu · already there, the same"], plan.Question.Items);
    }

    [Fact]
    public void DeleteAsksForTheReadableSavesFirstThenTheOnesForGood()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var broken = new SaveRow(FfxFolder, null, 412, Nov27, [new SaveRowFile("data.bin", 418816, Nov27)], "The save's files don't read whole.");
        var homebrew = new SaveRow("HOMEBREW", null, 184, Nov27, [new SaveRowFile("BOOT.ELF", 180000, Nov27)], CardTexts.HoldsFolder) { HoldsFolder = true };
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2], extraRows: [broken, homebrew]);

        var plan = CardActions.PlanDelete(card1, [Row(kh2, hashed: false), broken, homebrew], Titles);

        Assert.Equal(
            (
                "Delete KINGDOM HEARTS II from memory card 1?",
                "Loadout backs it up to this PC first, then deletes it from the card. Backups on this PC and Restore… bring it back. " + StayCard1,
                CardQuestionKind.Warn,
                false,
                true,
                "_Delete"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.Destructive, plan.Question.CancelIsDefault, plan.Question.Confirm));
        Assert.Equal(["KINGDOM HEARTS II · 27 Nov 2026"], plan.Question.Items);
        var forGood = plan.ForGood!;
        Assert.Equal(
            ("Delete 2 saves for good?", "Loadout can't keep a backup of them on this PC first. Deleting them frees 596 KB.", true, "_Delete for good"),
            (forGood.Title, forGood.Body, forGood.Destructive, forGood.Confirm));
        Assert.Equal(["Final Fantasy X · 27 Nov 2026", "HOMEBREW · 27 Nov 2026"], forGood.Items);
        var choice = Assert.IsType<DeleteChoice>(plan.Choice(0, false));
        Assert.Equal([Kh2Folder], choice.Readable.Select(row => row.Folder));
        Assert.Equal([FfxFolder, "HOMEBREW"], choice.ForGood.Select(row => row.Folder));
        Assert.Same(forGood, choice.ForGoodQuestion);

        // A save with a folder inside, alone: its own "for good" question first, asked once.
        plan = CardActions.PlanDelete(card1, [homebrew], Titles);
        Assert.Equal(
            (
                "Delete HOMEBREW for good?",
                "It holds a folder Loadout can't back up on its own, so no backup of it stays on this PC. Back up the whole card first to keep one. Deleting it frees 184 KB.",
                CardQuestionKind.Warn,
                true),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.Destructive));
        Assert.Null(plan.ForGood);
        choice = Assert.IsType<DeleteChoice>(plan.Choice(0, false));
        Assert.Equal((0, 1), (choice.Readable.Count, choice.ForGood.Count));
        Assert.Null(choice.ForGoodQuestion);

        plan = CardActions.PlanDelete(card1, [broken], Titles);
        Assert.Equal("Loadout can't read it, so it can't keep a backup on this PC first. Deleting it frees 412 KB.", plan.Question.Body);
    }

    [Fact]
    public void DeleteIsOffForASaveLoadoutCantDelete()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var unnamed = new SaveRow("BASLUS-21005<KH2>", null, 0, Nov27, [], CardTexts.NameUnread) { CanDelete = false };
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2], extraRows: [unnamed]);

        Assert.Equal(
            "Loadout can't delete Kingdom Hearts II: its name is one Loadout can't read.",
            CardActions.ToolbarReason(card1, [Row(kh2, hashed: false), unnamed], null, Titles));
        var plan = CardActions.PlanDelete(card1, [Row(kh2, hashed: false), unnamed], Titles);
        AssertRefused("Loadout can't delete Kingdom Hearts II: its name is one Loadout can't read.", plan.Refusal, plan.Question, plan.Choice(0, false));
        Assert.Equal("Delete 2 saves from memory card 1", plan.Question.Title);
        Assert.Null(plan.ForGood);
    }

    [Fact]
    public void RestoreOffersTheBackupsNewestFirstAndPicksTheNewestThatDiffers()
    {
        var backups = Backups();
        BackUpThree(backups, OplKh2);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [Save(Kh2Folder, Kh2, 184, seed: 5, saved: Nov27)]);

        var plan = CardActions.PlanRestore(backups, opl, Kh2Folder, OplKh2, Titles);

        Assert.Equal(
            (
                "Restore an earlier KINGDOM HEARTS II?",
                "The save on OPL's card for Kingdom Hearts II is replaced with the backup you choose. The one there now is backed up to this PC first. " + StayOn,
                CardQuestionKind.Warn,
                true,
                "_Restore"),
            (plan.Question.Title, plan.Question.Body, plan.Question.Kind, plan.Question.CancelIsDefault, plan.Question.Confirm));
        var picker = plan.Question.Picker!;
        Assert.Equal("Backup", picker.Label);
        Assert.Equal(
            ["Saved 27 Nov 2026, 14:05 · 184 KB · the same as on the card", "Saved 20 Nov 2026, 21:30 · 184 KB", "Saved 2 Mar 2025, 10:12 · 184 KB · the oldest"],
            picker.Options);
        Assert.Equal([false, true, true], picker.Enabled);
        Assert.Equal(1, picker.Selected);
        var differs = plan.Question.Show!(1, false);
        Assert.Equal("Backed up from OPL's card for Kingdom Hearts II.", differs.Note);
        // The body says the one there is replaced and backed up first; the note is plain, muted.
        Assert.True(!differs.NoteWarns && differs.CanConfirm);
        var same = plan.Question.Show(0, false);
        Assert.Equal("Backed up from OPL's card for Kingdom Hearts II. This backup is the same as the save on the card.", same.Note);
        Assert.False(same.CanConfirm);
        Assert.Equal(new RestoreChoice(opl, plan.Backups[1]), plan.Choice(1, false));
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public void RestoreNamesASaveWithoutATitleByItsGamesTitleElseItsBackupsNeverItsFolder()
    {
        // J3: an incomplete save kept on the card has no icon.sys, so the card's row has no title of its own.
        const string Folder = "BASLUS-21402LT64";
        var backups = Backups();
        var save = Save(Folder, "Loadout test 64", 184, seed: 1, saved: Nov20);
        backups.BackUp(save, Card1, null);
        var (_, card) = Card(Card1, CardKind.Ps2Slot, 3000, [save with { Files = [save.Files[1]] }]);

        Assert.Equal("Restore an earlier Loadout test 64?", CardActions.PlanRestore(backups, card, Folder, Card1, Titles).Question.Title);
        Assert.Equal(
            "Restore an earlier Micro Machines v4?",
            CardActions.PlanRestore(backups, card, Folder, Card1, disc => disc.Canonical == "SLUS-21402" ? "Micro Machines v4" : null).Question.Title);
        Assert.Equal("Restore Loadout test 64?", CardActions.PlanRestore(backups, null, Folder, Card1, Titles).Question.Title);
    }

    [Fact]
    public void RestoreTellsTheSaveOnARealCardByItsTimeAndSize()
    {
        var backups = Backups();
        BackUpThree(backups, Card1);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20)]);

        var plan = CardActions.PlanRestore(backups, card1, Kh2Folder, Card1, Titles);

        Assert.Equal(
            ["Saved 27 Nov 2026, 14:05 · 184 KB", "Saved 20 Nov 2026, 21:30 · 184 KB · the same as on the card", "Saved 2 Mar 2025, 10:12 · 184 KB · the oldest"],
            plan.Question.Picker!.Options);
        Assert.Equal([true, false, true], plan.Question.Picker.Enabled);
        Assert.Equal(0, plan.Question.Picker.Selected);
        Assert.EndsWith(" " + "Leave the card in the PS2, and the PS2 on, until it's done.", plan.Question.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestoreReadsASaveOfTheSameTimeAndSizeAsABackupBeforeJudgingIt()
    {
        // G6: a save replaced by one of the same saved time and size but other bytes: its backup goes back. A real card's
        // save has no hash, so Restore… reads it first.
        var backups = Backups();
        var before = Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20);
        backups.BackUp(before, Card1, Kh2);
        var replaced = Save(Kh2Folder, Kh2, 184, seed: 7, saved: Nov20);
        var (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [replaced]);
        var busy = new List<CardNews>();

        var plan = await CardActions.PlanRestoreAsync(backups, card1, Kh2Folder, Card1, Titles, new InlineProgress<CardNews>(busy.Add), CancellationToken.None);

        Assert.Equal([Kh2Folder], card.Reads);
        Assert.Equal("Reading memory card 1", busy[0].Headline);
        Assert.Null(plan.Refusal);
        Assert.Equal(["Saved 20 Nov 2026, 21:30 · 184 KB · the oldest"], plan.Question.Picker!.Options);
        Assert.Equal([true], plan.Question.Picker.Enabled);
        // The choice carries the hash read, which the runner compares before it reads the save again.
        var choice = Assert.IsType<RestoreChoice>(plan.Choice(0, false));
        Assert.Equal((card, plan.Backups[0], replaced.ContentHash), ((FakeCard)choice.Card.Card, choice.Backup, choice.Card.Read.Saves.Single(row => row.Folder == Kh2Folder).ContentHash));

        // The same bytes: no backup differs, so nothing is asked.
        (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [before]);
        plan = await CardActions.PlanRestoreAsync(backups, card1, Kh2Folder, Card1, Titles, null, CancellationToken.None);
        AssertRefused(CardTexts.RestoreNoneDiffers, plan.Refusal, plan.Question, plan.Choice(0, false));
        Assert.Equal("Restore an earlier KINGDOM HEARTS II", plan.Question.Title);

        // A save of another time or size isn't read: its backups differ from it whatever it holds.
        (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov27)]);
        plan = await CardActions.PlanRestoreAsync(backups, card1, Kh2Folder, Card1, Titles, null, CancellationToken.None);
        Assert.Empty(card.Reads);
        Assert.Equal([true], plan.Question.Picker!.Enabled);

        // One that doesn't read now can't be backed up first: every backup off, with why.
        (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [replaced]);
        card.Problems[Kh2Folder] = "Loadout Bay couldn't read it";
        plan = await CardActions.PlanRestoreAsync(backups, card1, Kh2Folder, Card1, Titles, null, CancellationToken.None);
        Assert.Equal([false], plan.Question.Picker!.Enabled);
        Assert.Equal(
            "Backed up from memory card 1. The one there can't be backed up first.",
            plan.Question.Show!(0, false).Note);
    }

    [Fact]
    public async Task RestoreReadsNoSaveWhenNoBackupCouldGoBackWhateverItHolds()
    {
        // H2: OPL's card on the PS2's hard disk with a change that didn't finish can't take saves, so its save isn't read (a
        // whole card's read there), and every backup is off at once.
        var backups = Backups();
        var before = Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20);
        backups.BackUp(before, OplKh2, Kh2);
        backups.BackUp(before, Card1, Kh2);
        var replaced = Save(Kh2Folder, Kh2, 184, seed: 7, saved: Nov20);
        var opl = new FakeCard(OplKh2, CardKind.OplOnHdd, [replaced]);
        SaveRow[] rows = [Row(replaced, hashed: false)];
        var held = CardActions.Target(opl, new CardRead(CardState.Ready, 3000, 8000, rows, Facts(CardKind.OplOnHdd, rows), CardTexts.DriveNotPutRight, null), []);

        var plan = await CardActions.PlanRestoreAsync(backups, held, Kh2Folder, OplKh2, Titles, null, CancellationToken.None);

        Assert.Empty(opl.Reads);
        Assert.Null(plan.Refusal);
        Assert.Equal([false], plan.Question.Picker!.Enabled);
        Assert.Null(plan.Choice(0, false));

        // No room for a backup of the save's own size: nothing is read, and the room's words say why whatever it holds.
        var (card, full) = Card(Card1, CardKind.Ps2Slot, 0, [replaced]);
        plan = await CardActions.PlanRestoreAsync(backups, full, Kh2Folder, Card1, Titles, null, CancellationToken.None);
        Assert.Empty(card.Reads);
        AssertRefused("KINGDOM HEARTS II needs 185 KB, and 184 KB is free. Delete saves you don't need there, then try again.", plan.Refusal, plan.Question, plan.Choice(0, false));
    }

    [Fact]
    public async Task AnUnreadGuessByTimeAndSizeIsNeverToldAsTheSaveOnTheCard()
    {
        // Memory card 1 is full and holds KINGDOM HEARTS II, replaced by other bytes of the same saved
        // time and size. Backup A has that time and size but doesn't fit, so the save isn't read: A is off for room, never
        // "· as on the card" with "This backup is the same as the save on the card.". The older, smaller B fits and may go.
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 100, seed: 3, saved: Mar2), Card1, Kh2);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20), Card1, Kh2);
        var replaced = Save(Kh2Folder, Kh2, 184, seed: 7, saved: Nov20);
        var (card, full) = Card(Card1, CardKind.Ps2Slot, 0, [replaced]);

        var plan = await CardActions.PlanRestoreAsync(backups, full, Kh2Folder, Card1, Titles, null, CancellationToken.None);

        Assert.Empty(card.Reads);
        Assert.Equal(["Saved 20 Nov 2026, 21:30 · 184 KB", "Saved 2 Mar 2025, 10:12 · 100 KB · the oldest"], plan.Question.Picker!.Options);
        Assert.Equal([false, true], plan.Question.Picker.Enabled);
        Assert.Equal("Backed up from memory card 1. It needs 185 KB, and 184 KB is free once the save it replaces is gone.", plan.Question.Show!(0, false).Note);

        // On a card that can't take saves, the guess isn't shown beside the reason either.
        var (_, onlyRead) = Card(Card1, CardKind.Ps2Slot, 3000, [replaced], readOnly: CardTexts.MultiInstall);
        plan = await CardActions.PlanRestoreAsync(backups, onlyRead, Kh2Folder, Card1, Titles, null, CancellationToken.None);
        Assert.Equal(["Saved 20 Nov 2026, 21:30 · 184 KB", "Saved 2 Mar 2025, 10:12 · 100 KB · the oldest"], plan.Question.Picker!.Options);
        Assert.DoesNotContain("the same as the save on the card", plan.Question.Show!(0, false).Note, StringComparison.Ordinal);

        // A save read and judged by its hash is still told as on the card.
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [Save(Kh2Folder, Kh2, 184, seed: 5, saved: Nov27)]);
        BackUpThree(backups, OplKh2);
        plan = CardActions.PlanRestore(backups, opl, Kh2Folder, OplKh2, Titles);
        Assert.EndsWith(" · the same as on the card", plan.Question.Picker!.Options[0], StringComparison.Ordinal);
        Assert.EndsWith(CardTexts.SameAsOnCard, plan.Question.Show!(0, false).Note, StringComparison.Ordinal);
    }

    // Gone is said only of OPL's card of the very PS2 that is read, its cards listed: another PS2's may be there still.
    [Fact]
    public void ACardIsGoneOnlyFromThePs2ItIsOf()
    {
        var card = BayMemoryCards.SourceOf("key", "SLUS_210.05_0", "Kingdom Hearts II");

        Assert.True(CardActions.IsGoneFrom(card, "key", oplListed: true));
        Assert.False(CardActions.IsGoneFrom(card, "key", oplListed: false));
        Assert.False(CardActions.IsGoneFrom(card, "other", oplListed: true));
        Assert.False(CardActions.IsGoneFrom(card, null, oplListed: true));
        Assert.False(CardActions.IsGoneFrom(CardSource.OfSlot("key", 0), "key", oplListed: true));
    }

    [Fact]
    public void RestoreIsOffWhenTheCardIsntHereItsSourceIsUnknownOrABackupChanged()
    {
        var backups = Backups();
        var files = BackUpThree(backups, OplKh2);

        // The card isn't here: every backup off, with the note.
        var plan = CardActions.PlanRestore(backups, null, Kh2Folder, OplKh2, Titles);
        Assert.Equal("Restore KINGDOM HEARTS II?", plan.Question.Title);
        Assert.Equal("It goes back to OPL's card for Kingdom Hearts II, where Loadout backed it up from. " + StayOn, plan.Question.Body);
        Assert.Equal([false, false, false], plan.Question.Picker!.Enabled);
        Assert.Equal(
            "Backed up from OPL's card for Kingdom Hearts II. OPL's card for Kingdom Hearts II isn't here: connect to the PS2, or use Copy to… for another card.",
            plan.Question.Show!(0, false).Note);
        Assert.Null(plan.Choice(0, false));

        // Connected to its PS2, whose hard disk has no such card any more, as after Delete this card….
        // Nothing goes back there, so it says that alone, with what to do: no body of a write, no backup to pick.
        plan = CardActions.PlanRestoreGone(backups, Kh2Folder, OplKh2, Titles);
        const string Gone = "OPL's card for Kingdom Hearts II isn't on the PS2 any more: use Copy to… for another card.";
        Assert.Equal(("Restore KINGDOM HEARTS II", Gone, string.Empty, "OK"), (plan.Question.Title, plan.Question.Body, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Equal((Gone, null), (plan.Refusal, plan.Question.Picker));
        Assert.Null(plan.Choice(0, false));

        // The card holds the save in a form Loadout can't back up first.
        var holding = new SaveRow(Kh2Folder, null, 184, Nov27, [new SaveRowFile("icon.sys", 964, Nov27)], CardTexts.HoldsFolder) { HoldsFolder = true };
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], extraRows: [holding]);
        plan = CardActions.PlanRestore(backups, opl, Kh2Folder, OplKh2, Titles);
        Assert.Equal([false, false, false], plan.Question.Picker!.Enabled);
        Assert.EndsWith("The one there can't be backed up first.", plan.Question.Show!(1, false).Note, StringComparison.Ordinal);

        // A backup whose file changed since isn't offered.
        SaveBackupsTests.Flip(files[1]);
        var (_, other) = Card(OplKh2, CardKind.OplOnHdd, 7910, [Save(Kh2Folder, Kh2, 184, seed: 9, saved: Dec1)]);
        plan = CardActions.PlanRestore(backups, other, Kh2Folder, OplKh2, Titles);
        Assert.Equal([true, false, true], plan.Question.Picker!.Enabled);
        Assert.Equal("Backed up from OPL's card for Kingdom Hearts II. This backup was changed or deleted since Loadout made it.", plan.Question.Show!(1, false).Note);

        // A card Loadout doesn't know.
        var unknown = Backups();
        unknown.BackUp(Save(Kh2Folder, Kh2, 184, seed: 3), CardSource.Unknown, Kh2);
        plan = CardActions.PlanRestore(unknown, null, Kh2Folder, CardSource.Unknown, Titles);
        Assert.Equal([false], plan.Question.Picker!.Enabled);
        Assert.Equal("Loadout doesn't know which card this came from: use Copy to…", plan.Question.Show!(0, false).Note);
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public void ABackupOfASaveKnownIncompleteIsNeverOfferedBackNorCopied()
    {
        // What a copy cut short left is listed off with why in Restore…, never the default.
        var backups = Backups();
        BackUpThree(backups, OplKh2);
        _clock.Now = _clock.Now.AddHours(1);
        var part = Save(Kh2Folder, Kh2, 120, seed: 8, saved: Dec1);
        backups.MarkIncomplete(part);
        backups.BackUp(part, OplKh2, Kh2);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [Save(Kh2Folder, Kh2, 184, seed: 5, saved: Nov27)]);

        var plan = CardActions.PlanRestore(backups, opl, Kh2Folder, OplKh2, Titles);

        var picker = plan.Question.Picker!;
        Assert.Equal("Saved 1 Dec 2026, 09:00 · 120 KB · may be incomplete", picker.Options[0]);
        Assert.Equal([false, false, true, true], picker.Enabled);
        Assert.Equal(2, picker.Selected);
        Assert.Equal(
            "Backed up from OPL's card for Kingdom Hearts II. This backup may be incomplete, as a copy to the card didn't finish, so it can't go back.",
            plan.Question.Show!(0, false).Note);
        Assert.Null(plan.Choice(0, false));

        // Backups on this PC copies a save by its newest whole backup; one with only incomplete ones is left out.
        var save = Assert.Single(backups.AllSaves());
        Assert.Null(CardActions.BackupRow(save).Problem);
        var only = Backups();
        only.MarkIncomplete(part);
        only.BackUp(part, OplKh2, Kh2);
        Assert.Equal("it may be incomplete, as a copy to a memory card didn't finish", CardActions.BackupRow(Assert.Single(only.AllSaves())).Problem);
    }

    [Fact]
    public void FormatAsksTheRightQuestionOrGivesTheRefusal()
    {
        // No question.
        var launcher = new SaveRow("SYS-CONF", null, 30, Nov27, [new SaveRowFile("FREEMCB.CNF", 2000, Nov27)], null);
        var (_, fmcb) = Card(Mcd001, CardKind.Pcsx2File, 7000, [], where: "Slot 1", extraRows: [launcher]);
        var refused = CardRules.Format(fmcb.Read.Facts!, null, unformatted: false, unlistable: false, pcsx2Running: false);
        var plan = CardActions.PlanFormat(fmcb, refused, Titles);
        Assert.Equal(
            "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete….",
            plan.Refusal);
        Assert.Null(plan.Question);
        Assert.Null(plan.Choice(0, false));

        // With no start-up menu in sight, a card with a program: the card with the menu may be out.
        var (_, programs) = Card(Card2, CardKind.Ps2Slot, 3000, [Save("BASLUS-20001SAVE", "Loadout test", 10)]);
        Assert.Equal(
            "Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep memory card 2.",
            CardActions.PlanFormat(programs, new FormatVerdict(null, []) { MenuMayBeOut = true }, Titles).Question!.Note);
        Assert.Empty(CardActions.PlanFormat(programs, new FormatVerdict(null, []), Titles).Question!.Note);

        // A memory card with saves: the first 8, then how many more, then what isn't a save.
        var saves = Enumerable.Range(1, 11).Select(n => Save("BASLUS-2000" + (n - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "SAVE", "Loadout test " + n, 10)).ToList();
        var system = new SaveRow("BADATA-SYSTEM", null, 5, Nov27, [new SaveRowFile("history", 3000, Nov27)], null);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 3000, saves, extraRows: [system]);
        var allowed = new FormatVerdict(null, ["Your System Configuration · 5 KB · the PS2 makes it again when it plays a game"]);
        plan = CardActions.PlanFormat(card2, allowed, Titles);
        Assert.Null(plan.Refusal);
        var question = plan.Question!;
        Assert.Equal(
            (
                "Format memory card 2?",
                "Formatting erases everything on memory card 2: 11 saves, 110 KB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. Leave the card in the PS2, and the PS2 on, until it's done.",
                CardQuestionKind.Warn,
                true,
                true,
                "_Back up and format"),
            (question.Title, question.Body, question.Kind, question.Destructive, question.CancelIsDefault, question.Confirm));
        Assert.Equal(
            [.. Enumerable.Range(1, 8).Select(n => "Loadout test " + n + " · 27 Nov 2026"), "and 3 more", "Your System Configuration · 5 KB · the PS2 makes it again when it plays a game"],
            question.Items);
        Assert.Equal(new FormatChoice(card2, allowed), plan.Choice(0, false));

        // No saves, and not formatted.
        var (_, emptyCard2) = Card(Card2, CardKind.Ps2Slot, 8000, []);
        question = CardActions.PlanFormat(emptyCard2, new FormatVerdict(null, []), Titles).Question!;
        Assert.Equal(
            ("Memory card 2 has no saves. Formatting makes it a fresh, empty PS2 memory card. Leave the card in the PS2, and the PS2 on, until it's done.", "_Format"),
            (question.Body, question.Confirm));
        var unformatted = CardActions.Target(new FakeCard(Card2, CardKind.Ps2Slot, []), new CardRead(CardState.NotFormatted, null, null, [], null, null, null), []);
        plan = CardActions.PlanFormat(unformatted, new FormatVerdict(null, []), Titles);
        Assert.Equal(
            ("Format memory card 2?", "Memory card 2 isn't formatted, so there's nothing on it to read or back up. Formatting makes it an empty PS2 memory card. Leave the card in the PS2, and the PS2 on, until it's done.", "_Format"),
            (plan.Question!.Title, plan.Question.Body, plan.Question.Confirm));
        Assert.NotNull(plan.Choice(0, false));

        // PCSX2's folder card that isn't formatted is on this PC.
        var mcd002 = new CardSource(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd002", "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002");
        var folderCard = CardActions.Target(new FakeCard(mcd002, CardKind.Pcsx2Folder, []), new CardRead(CardState.NotFormatted, null, null, [], null, null, null), [], "Folder card · slot 2");
        question = CardActions.PlanFormat(folderCard, new FormatVerdict(null, []), Titles).Question!;
        Assert.Equal(
            ("Format PCSX2's Mcd002?", "PCSX2's Mcd002 isn't formatted, so there's nothing on it to read or back up. Formatting makes it an empty PS2 memory card."),
            (question.Title, question.Body));

        // OPL's card on the PS2, on a drive, and PCSX2's.
        var three = new[] { Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 200), Save(Sh2Folder, Sh2, 28) };
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7000, three);
        question = CardActions.PlanFormat(opl, new FormatVerdict(null, []), Titles).Question!;
        Assert.Equal(
            (
                "Format OPL's card for Kingdom Hearts II?",
                "Formatting erases everything on it: 3 saves, 412 KB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. The card keeps its name and its 8 MB, so OPL goes on using it. " + StayOn,
                "_Back up and format"),
            (question.Title, question.Body, question.Confirm));
        Assert.Equal(["KINGDOM HEARTS II · 27 Nov 2026", "FINAL FANTASY X · 27 Nov 2026", "SILENT HILL 2 · 27 Nov 2026"], question.Items);
        var (_, drive) = Card(DriveKh2, CardKind.OplOnDrive, 7000, three, where: "USBSTICK (X:)");
        Assert.Equal(
            "Formatting erases everything on it: 3 saves, 412 KB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. The card keeps its name and its 8 MB, so OPL goes on using it.",
            CardActions.PlanFormat(drive, new FormatVerdict(null, []), Titles).Question!.Body);
        var (_, mcd) = Card(Mcd001, CardKind.Pcsx2File, 7000, three, where: "Slot 1");
        question = CardActions.PlanFormat(mcd, new FormatVerdict(null, []), Titles).Question!;
        Assert.Equal(
            ("Format PCSX2's Mcd001?", "Formatting erases everything on it: 3 saves, 412 KB. Loadout backs up the whole card to this PC first, and you can copy saves back from it. The card keeps its name and size, so PCSX2 goes on using it."),
            (question.Title, question.Body));

        // A card only read is refused with its reason.
        var (_, running) = Card(Mcd001, CardKind.Pcsx2File, 7000, three, where: "Slot 1", readOnly: CardTexts.Pcsx2Running);
        plan = CardActions.PlanFormat(running, CardRules.Format(running.Read.Facts!, null, unformatted: false, unlistable: false, pcsx2Running: true), Titles);
        Assert.Equal("Save your game and close PCSX2 first: it keeps its memory cards open while it runs.", plan.Refusal);
        var (_, checkFailed) = Card(OplKh2, CardKind.OplOnHdd, 7000, three, readOnly: CardTexts.FilesDontAddUp);
        Assert.Equal(CardTexts.FilesDontAddUp, CardActions.PlanFormat(checkFailed, new FormatVerdict(null, []), Titles).Refusal);
    }

    [Fact]
    public async Task TheToolbarSaysWhyItsButtonsAreOff()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var kh2Row = Row(kh2, hashed: true);
        string? Reason(CardTarget card, params SaveRow[] selected) => CardActions.ToolbarReason(card, selected, null, Titles);

        var (_, running) = Card(Mcd001, CardKind.Pcsx2File, 7000, [kh2], where: "Slot 1", readOnly: CardTexts.Pcsx2Running);
        Assert.Equal("Save your game and close PCSX2 first: it keeps its memory cards open while it runs.", Reason(running, kh2Row));
        var (_, multi) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2], readOnly: CardTexts.MultiInstall);
        Assert.Equal("Loadout only reads this card: it holds a FreeMcBoot multi-install, for several PS2 models.", Reason(multi, kh2Row));
        var (_, checkFailed) = Card(OplKh2, CardKind.OplOnHdd, 7000, [kh2], readOnly: CardTexts.FilesDontAddUp);
        Assert.Equal("Loadout only reads this card: its files don't add up, so changing it could lose saves.", Reason(checkFailed, kh2Row));
        var (_, noKey) = Card(OplNoKey, CardKind.OplOnHdd, 7000, [kh2]);
        Assert.Equal(
            "Loadout only reads this card: it can't tell this PS2 from another, so it couldn't undo a change cut short.",
            Reason(noKey, kh2Row));

        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7000, [kh2]);
        Assert.Null(Reason(opl, kh2Row));
        Assert.Equal(
            "Loadout can't keep backups on this PC: choose a saves folder in Settings.",
            CardActions.ToolbarReason(opl, [kh2Row], "Access to the path is denied.", Titles));

        // A locked row selected, by its name; a folder another tab owns, by why Delete… is off.
        var freeMcBoot = Save("BOEXEC-SYSTEM", "Free McBoot", 10);
        var opls = Save("OPL", "OPL", 10);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, freeMcBoot, opls]);
        Assert.Equal("Free McBoot must stay on this card as it is. Leave it out of the selection.", Reason(card1, Row(kh2, false), Row(freeMcBoot, false)));
        Assert.Equal("OPL keeps its settings in this folder. The OPL's settings tab changes them.", Reason(card1, Row(opls, false)));
        Assert.Null(Reason(card1, Row(kh2, false)));
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6000, []);
        var copy = await CopyAsync(card1, [Row(kh2, false), Row(freeMcBoot, false)], [card2]);
        AssertRefused("Free McBoot must stay on this card as it is. Leave it out of the selection.", copy.Refusal, copy.Question, copy.Choice(0, false));

        // Backups on this PC.
        var gone = new BackedUpSave(Kh2Folder, Kh2, CardSource.Unknown, Record(CardSource.Unknown), 1);
        var known = gone with { Source = Card1, Newest = Record(Card1) };
        Assert.Equal("Loadout doesn't know which card this came from: use Copy to…", CardActions.ToolbarReason([gone], null));
        Assert.Null(CardActions.ToolbarReason([known], null));
        Assert.Null(CardActions.ToolbarReason([gone, known], null));
        Assert.Equal("Loadout can't keep backups on this PC: choose a saves folder in Settings.", CardActions.ToolbarReason([known], "Access to the path is denied."));
    }

    [Fact]
    public void TheBackupsQuestionsSayWhenTheyAreTheOnlyCopies()
    {
        var kh2 = new BackedUpSave(Kh2Folder, Kh2, Card1, Record(Card1), 5);
        var ffx = new BackedUpSave(FfxFolder, Ffx, Card1, Record(Card1) with { Folder = FfxFolder, Title = Ffx }, 2);

        var question = CardActions.QuestionFor(new DeleteBackupsChoice([kh2, ffx]), save => save.Folder != Kh2Folder);
        Assert.Equal(
            (
                "Delete the backups of 2 saves?",
                "Their 7 backups on this PC are deleted for good. KINGDOM HEARTS II isn't on its card any more: these are its only copies.",
                CardQuestionKind.Warn,
                true,
                "_Delete for good"),
            (question.Title, question.Body, question.Kind, question.Destructive, question.Confirm));
        Assert.EndsWith(" The saves on their cards stay as they are.", CardActions.QuestionFor(new DeleteBackupsChoice([kh2, ffx]), _ => true).Body, StringComparison.Ordinal);

        // Two saves of one backup each, one gone: that one's backup is its only copy.
        question = CardActions.QuestionFor(new DeleteBackupsChoice([kh2 with { Count = 1 }, ffx with { Count = 1 }]), save => save.Folder != Kh2Folder);
        Assert.Equal(
            "Their 2 backups on this PC are deleted for good. KINGDOM HEARTS II isn't on its card any more: this is its only copy.",
            question.Body);

        var whole = new WholeCardRecord(@"C:\PS2 Saves\Whole cards\Memory card 1 · 2026-11-27 14.05.ps2", "Memory card 1", Local(2026, 11, 27, 14, 5), 12, WholeCardReason.Asked, Card1, null);
        question = CardActions.QuestionFor(new DeleteWholeCardChoice(whole));
        Assert.Equal(
            ("Delete this backup of memory card 1?", "\"Memory card 1 · 2026-11-27 14.05.ps2\" is deleted from this PC for good. The card stays as it is."),
            (question.Title, question.Body));
    }

    [Fact]
    public async Task ADriveCardWhoseChangeCantBeUndoneAndARecordThatWaitsHaveAWayOut()
    {
        var data = Path.Combine(_root, "jobs");
        var jobs = new CardJobs(new SaveBackupStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite"))), data);
        CardJobRecord Open(byte[]? image, string? backupFile, string? oldHash) =>
            jobs.Open(new CardJobRecord(0, CardJobKind.WriteDrive, DriveKh2, "SLUS_210.05_0", string.Empty, string.Empty, false, oldHash, null, backupFile, [], [], Local(2026, 11, 27, 14, 5)), image, null);
        var gone = Open([1, 2, 3], null, null);
        File.Delete(gone.BackupFile!);
        var changed = Open([4, 5, 6], null, null);
        await File.WriteAllBytesAsync(changed.BackupFile!, [9, 9, 9]);
        var usable = Open([7, 8, 9], null, null);

        // A record naming a backup that isn't the card's own, which DriveCard.AbandonAsync refuses, is never offered.
        var elsewhere = Path.Combine(_root, "elsewhere.bin");
        await File.WriteAllBytesAsync(elsewhere, [1]);
        var notItsOwn = Open(null, elsewhere, new string('0', 64));
        Assert.False(jobs.KeptForGood(usable));
        var (_, drive) = Card(DriveKh2, CardKind.OplOnDrive, 7000, [], where: "USBSTICK (X:)", readOnly: CardTexts.DriveNotPutRight);

        var ways = await CardActions.WaysOutAsync(drive, jobs, [gone, changed, usable, notItsOwn], CancellationToken.None);

        Assert.Equal<CardChoice>([new AbandonChoice(drive, gone), new AbandonChoice(drive, changed)], ways);
        var question = CardActions.QuestionFor((AbandonChoice)ways[0]);
        Assert.Equal(
            ("Use OPL's card for Kingdom Hearts II on USBSTICK (X:) as it is?", CardQuestionKind.Warn, true, "_Use the card as it is", "_Cancel"),
            (question.Title, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));

        // A memory card's records that wait: each save's, and a format's, can be left as it is;
        // another card's aren't offered.
        var write = Job(4, CardJobKind.WriteRealCard, Card1, null, null) with { Folder = Kh2Folder, Title = Kh2 };
        var format = Job(5, CardJobKind.FormatRealCard, Card1, null, null);
        var otherCard = write with { Id = 6, Source = Card2 };
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, []);
        ways = await CardActions.WaysOutAsync(card1, jobs, [write, format, otherCard], CancellationToken.None);
        Assert.Equal<CardChoice>([new LeaveRecordChoice(write), new LeaveRecordChoice(format)], ways);
        question = CardActions.QuestionFor((LeaveRecordChoice)ways[0]);
        Assert.Equal(("Leave KINGDOM HEARTS II on memory card 1 as it is?", "_Leave it as it is", true), (question.Title, question.Confirm, question.CancelIsDefault));
        question = CardActions.QuestionFor((LeaveRecordChoice)ways[1]);
        Assert.Equal(
            (
                "Leave memory card 1 as it is?",
                "Formatting it didn't finish, and Loadout can't tell what it left. Leaving it changes nothing on the card, and Loadout stops checking it at each Connect.",
                CardQuestionKind.Warn,
                "_Leave it as it is",
                true),
            (question.Title, question.Body, question.Kind, question.Confirm, question.CancelIsDefault));
    }

    [Fact]
    public async Task ADriveCardOnlyARecordNamesHasItsWayOutWhateverItsBackup()
    {
        // A drive card whose file, or its VMC folder, is gone with the drive there can't be checked
        // or put back, so each put-right keeps its record with an Error. Listed as only that record names it (MissingRead), each
        // of its writes with a backup of its own is offered "Use the card as it is…", its backup usable or not, in its own
        // words; the backup is then kept under WHOLE-CARD BACKUPS. The same card read whole has none for a usable backup.
        var data = Path.Combine(_root, "jobs");
        var jobs = new CardJobs(new SaveBackupStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite"))), data);
        var usable = jobs.Open(new CardJobRecord(0, CardJobKind.WriteDrive, DriveKh2, "SLUS_210.05_0", string.Empty, string.Empty, false, null, null, null, [], [], Local(2026, 11, 27, 14, 5)), [7, 8, 9], null);
        var card = new FakeCard(DriveKh2, CardKind.OplOnDrive, []);
        var missing = CardActions.Target(card, CardActions.MissingRead, [], "USBSTICK (X:)");

        var ways = await CardActions.WaysOutAsync(missing, jobs, [usable], CancellationToken.None);

        Assert.Equal<CardChoice>([new AbandonChoice(missing, usable)], ways);
        var question = CardActions.QuestionFor((AbandonChoice)ways[0]);
        Assert.Equal(
            (
                "Use OPL's card for Kingdom Hearts II on USBSTICK (X:) as it is?",
                "A change to it didn't finish, and Loadout can't find the card's file on the drive to check or undo that change. Its backup from before the change goes under WHOLE-CARD BACKUPS, and Loadout stops checking the card each time the drive is plugged in.",
                "_Use the card as it is"),
            (question.Title, question.Body, question.Confirm));
        Assert.True(CardActions.MissingRead.Missing);

        // The card there, only read for the record: a usable backup has no way out, as before.
        var (_, readable) = Card(DriveKh2, CardKind.OplOnDrive, 7000, [], where: "USBSTICK (X:)", readOnly: CardTexts.DriveNotPutRight);
        Assert.Empty(await CardActions.WaysOutAsync(readable, jobs, [usable], CancellationToken.None));

        // Its backup gone too: the question says so, never that it goes under WHOLE-CARD BACKUPS.
        File.Delete(usable.BackupFile!);
        ways = await CardActions.WaysOutAsync(missing, jobs, [usable], CancellationToken.None);
        Assert.Equal(AbandonBackup.Gone, Assert.IsType<AbandonChoice>(Assert.Single(ways)).Backup);
        Assert.Equal(
            "A change to it didn't finish, and Loadout can't find the card's file on the drive to check or undo that change. Its backup from before the change is no longer on this PC, and Loadout stops checking the card each time the drive is plugged in.",
            CardActions.QuestionFor((AbandonChoice)ways[0]).Body);
    }

    [Fact]
    public async Task OplsCardOnTheHardDiskWhoseChangeCantBeUndoneHasTheSameWayOut()
    {
        // 13d: the records CardPutRight keeps for good on OPL's card on the PS2's hard disk, by the drive card's rule; one
        // whose backup the next Connect can still put back has none.
        var data = Path.Combine(_root, "jobs");
        var jobs = new CardJobs(new SaveBackupStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite"))), data);
        CardJobRecord Open(CardJobKind kind, CardSource source, byte[] image) =>
            jobs.Open(new CardJobRecord(0, kind, source, "SLUS_210.05_0", string.Empty, string.Empty, false, null, null, null, [], [], Local(2026, 11, 27, 14, 5)), image, null);
        var gone = Open(CardJobKind.WriteOplHdd, OplKh2, [1, 2, 3]);
        var changed = Open(CardJobKind.WriteOplHdd, OplKh2, [4, 5, 6]);
        var usable = Open(CardJobKind.WriteOplHdd, OplKh2, [7, 8, 9]);

        // A drive's write, which OplHddCard.AbandonAsync refuses, and another game's card's, aren't offered.
        var driveWrite = Open(CardJobKind.WriteDrive, OplKh2, [1]);
        var ffx = Open(CardJobKind.WriteOplHdd, OplFfx, [2]);
        foreach (var job in new[] { gone, driveWrite, ffx })
        {
            File.Delete(job.BackupFile!);
        }

        await File.WriteAllBytesAsync(changed.BackupFile!, [9, 9, 9]);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], readOnly: CardTexts.DriveNotPutRight);

        var ways = await CardActions.WaysOutAsync(opl, jobs, [gone, changed, usable, driveWrite, ffx], CancellationToken.None);

        Assert.Equal<CardChoice>([new AbandonChoice(opl, gone), new AbandonChoice(opl, changed)], ways);
        var question = CardActions.QuestionFor((AbandonChoice)ways[0]);
        Assert.Equal(
            ("Use OPL's card for Kingdom Hearts II as it is?", CardQuestionKind.Warn, true, "_Use the card as it is", "_Cancel"),
            (question.Title, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));

        // A card not only read for such a record has none.
        var (_, readable) = Card(OplKh2, CardKind.OplOnHdd, 7910, []);
        Assert.Empty(await CardActions.WaysOutAsync(readable, jobs, [gone, changed], CancellationToken.None));
    }

    [Fact]
    public void RestoreRefusesAFolderTheRulesNeverPutOnTheCard()
    {
        const string Never = "Loadout never puts files that start the PS2 on a card.";
        var backups = Backups();

        // Your System Configuration, backed up with memory card 2 before a format: not on the card now, nor while it is.
        var system = Save("BADATA-SYSTEM", "Your System Configuration", 5);
        backups.BackUp(system, Card2, null);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 8000, []);
        var plan = CardActions.PlanRestore(backups, card2, "BADATA-SYSTEM", Card2, Titles);
        AssertRefused(Never, plan.Refusal, plan.Question, plan.Choice(0, false));
        Assert.Equal("Restore Your System Configuration", plan.Question.Title);
        var (_, withIt) = Card(Card2, CardKind.Ps2Slot, 8000, [system with { Modified = Dec1 }]);
        plan = CardActions.PlanRestore(backups, withIt, "BADATA-SYSTEM", Card2, Titles);
        AssertRefused(Never, plan.Refusal, plan.Question, plan.Choice(0, false));

        // OPL's settings, back onto a memory card in the PS2.
        backups.BackUp(Save("OPL", "OPL", 10), Card1, null);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, []);
        plan = CardActions.PlanRestore(backups, card1, "OPL", Card1, Titles);
        AssertRefused("OPL's settings on the PS2's memory cards are set on the OPL's settings tab.", plan.Refusal, plan.Question, plan.Choice(0, false));

        // A folder the PS2 starts from, onto PCSX2's, OPL's or a drive's card, which no Loadout Bay guards.
        foreach (var (source, kind, where) in new (CardSource, CardKind, string?)[] { (Mcd001, CardKind.Pcsx2File, "Slot 1"), (OplKh2, CardKind.OplOnHdd, null), (DriveKh2, CardKind.OplOnDrive, "USBSTICK (X:)") })
        {
            backups.BackUp(Save("BOEXEC-SYSTEM", "Free McBoot", 10), source, null);
            var (_, image) = Card(source, kind, 7000, [], where: where);
            plan = CardActions.PlanRestore(backups, image, "BOEXEC-SYSTEM", source, Titles);
            AssertRefused(Never, plan.Refusal, plan.Question, plan.Choice(0, false));
        }
    }

    [Fact]
    public void RestoreTakesTheSaveOnARealCardByItsTimeAndItsSizeTogether()
    {
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 3, saved: Mar2), Card1, Kh2);
        backups.BackUp(Save(Kh2Folder, Kh2, 200, seed: 4, saved: Nov20), Card1, Kh2);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 5, saved: Nov27), Card1, Kh2);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20)]);

        var plan = CardActions.PlanRestore(backups, card1, Kh2Folder, Card1, Titles);

        // The one saved at the save's time but of another size, and the one of its size saved at another time, both differ.
        Assert.Equal(
            ["Saved 27 Nov 2026, 14:05 · 184 KB", "Saved 20 Nov 2026, 21:30 · 200 KB", "Saved 2 Mar 2025, 10:12 · 184 KB · the oldest"],
            plan.Question.Picker!.Options);
        Assert.Equal([true, true, true], plan.Question.Picker.Enabled);
    }

    [Fact]
    public void RestoreChecksTheRoomTheBackupNeeds()
    {
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 200, seed: 3, saved: Nov20), Card1, Kh2);
        backups.BackUp(Save(Kh2Folder, Kh2, 412, seed: 4, saved: Nov27), Card1, Kh2);

        // 100 KB free and the 184 KB of the save there: 284 KB for the backup and Loadout Bay's cluster beside its write.
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 100, [Save(Kh2Folder, Kh2, 184, seed: 9, saved: Dec1)]);
        var plan = CardActions.PlanRestore(backups, card1, Kh2Folder, Card1, Titles);
        Assert.Null(plan.Refusal);
        Assert.Equal([false, true], plan.Question.Picker!.Enabled);
        Assert.Equal(1, plan.Question.Picker.Selected);
        Assert.Equal("Backed up from memory card 1. It needs 413 KB, and 284 KB is free once the save it replaces is gone.", plan.Question.Show!(0, false).Note);
        Assert.False(plan.Question.Show(0, false).CanConfirm);
        Assert.NotNull(plan.Choice(1, false));

        // Neither fits: M15's words, and no question.
        var (_, full) = Card(Card1, CardKind.Ps2Slot, 10, [Save(Kh2Folder, Kh2, 184, seed: 9, saved: Dec1)]);
        plan = CardActions.PlanRestore(backups, full, Kh2Folder, Card1, Titles);
        const string NoRoom = "KINGDOM HEARTS II needs 201 KB, and 194 KB is free. Delete saves you don't need there, then try again.";
        AssertRefused(NoRoom, plan.Refusal, plan.Question, plan.Choice(1, false));
        Assert.Equal("There isn't room on memory card 1", plan.Question.Title);
    }

    [Fact]
    public async Task PlansRefuseWhatTheToolbarKeepsOffAndNeverThrow()
    {
        // A multi-install card before the gate: Copy to… stays on there, and BOOT, locked on it, is selected with a save.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var boot = Save("BOOT", "BOOT", 10);
        var (_, multi) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2, boot], readOnly: CardTexts.MultiInstall, multiInstall: true);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6000, []);
        SaveRow[] selected = [Row(kh2, false), Row(boot, false)];
        Assert.Equal(CardTexts.MultiInstall, CardActions.ToolbarReason(multi, selected, null, Titles));

        var copy = await CopyAsync(multi, selected, [card2]);
        AssertRefused("BOOT must stay on this card as it is. Leave it out of the selection.", copy.Refusal, copy.Question, copy.Choice(0, false));
        Assert.Equal("Copy 2 saves to another card", copy.Question.Title);

        // Add to a card that can't take saves, and Delete… on it.
        const string OnlyRead = "Loadout only reads memory card 1: it holds a FreeMcBoot multi-install, for several PS2 models.";
        var add = await AddAsync(multi, ("Silent Hill 2.max", Read(Save(Sh2Folder, Sh2, 1203))));
        AssertRefused(OnlyRead, add.Refusal, add.Question, add.Choice(0, false));
        Assert.Equal("Add saves to memory card 1", add.Question.Title);
        var delete = CardActions.PlanDelete(multi, [Row(kh2, false)], Titles);
        AssertRefused(OnlyRead, delete.Refusal, delete.Question, delete.Choice(0, false));
        Assert.Equal("Delete KINGDOM HEARTS II from memory card 1", delete.Question.Title);
    }

    [Fact]
    public async Task AMemoryCardOfAPs2WithoutAConsoleKeyIsOnlyRead()
    {
        const string Why = "Loadout only reads memory card 1: it can't tell this PS2 from another, so it couldn't undo a change cut short.";
        var noKey = new CardSource(CardSourceKind.Unknown, string.Empty, "Memory card 1", "Memory card 1", "memory card 1");
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, card1) = Card(noKey, CardKind.Ps2Slot, 3000, [kh2]);
        Assert.Equal(("Memory card 1 · only read, as Loadout can't tell this PS2 from another", Why), (card1.Option, card1.CantTake));
        Assert.Equal(
            "Loadout only reads this card: it can't tell this PS2 from another, so it couldn't undo a change cut short.",
            CardActions.ToolbarReason(card1, [Row(kh2, false)], null, Titles));

        var (_, mcd) = Card(Mcd002, CardKind.Pcsx2File, 3000, [kh2], where: "Slot 2");
        var copy = await CopyAsync(mcd, [Row(kh2, true)], [card1]);
        Assert.Equal([false], copy.Question.Picker!.Enabled);
        Assert.Null(copy.Choice(0, false));
        var add = await AddAsync(card1, ("Silent Hill 2.max", Read(Save(Sh2Folder, Sh2, 1203))));
        Assert.Equal(Why, add.Refusal);
        Assert.Equal(Why, CardActions.PlanDelete(card1, [Row(kh2, false)], Titles).Refusal);
        Assert.Equal(Why, CardActions.PlanFormat(card1, new FormatVerdict(null, []), Titles).Refusal);

        // Format… on one that isn't formatted too: a format cut short there couldn't be put right.
        var unformatted = CardActions.Target(new FakeCard(noKey, CardKind.Ps2Slot, []), new CardRead(CardState.NotFormatted, null, null, [], null, null, null), []);
        var format = CardActions.PlanFormat(unformatted, new FormatVerdict(null, []), Titles);
        Assert.Equal((Why, null, null), (format.Refusal, format.Question, format.Choice(0, false)));

        // Restore… goes to no card of such a PS2: not one backed up from a card Loadout knew, nor one it doesn't know.
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 3), CardSource.Unknown, Kh2);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 4), Card1, Kh2);
        Assert.Null(CardActions.PlanRestore(backups, card1, Kh2Folder, CardSource.Unknown, Titles).Choice(0, false));
        var restore = CardActions.PlanRestore(backups, card1, Kh2Folder, Card1, Titles);
        Assert.Equal([false], restore.Question.Picker!.Enabled);
        Assert.Null(restore.Choice(0, false));
    }

    [Fact]
    public async Task ThePlansSayWhyTheOneThereCantBeBackedUpFirstWhenItsCardCantBeRead()
    {
        // The card read for the plan, failing as a card (SaveRead.CardFailed), says why, as the runner
        // does. The plans read only a save there with no hash, a card's in the PS2 or a listed OPL card's.
        const string Why = "Loadout couldn't read memory card 2, so the one there can't be backed up first";
        var kh2 = Save(Kh2Folder, Kh2, 184, seed: 1);
        var (_, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (failing, card2) = Card(Card2, CardKind.Ps2Slot, 6100, [Save(Kh2Folder, Kh2, 184, seed: 2, saved: Oct12)]);
        failing.Problems[Kh2Folder] = "Loadout couldn't read memory card 2.";
        failing.CardFails = true;

        // Copy to…
        var copy = await CopyAsync(source, [Row(kh2, hashed: false)], [card2]);
        Assert.Equal(["KINGDOM HEARTS II · left out: " + Why], copy.Question.Show!(0, false).Items);

        // Add from a file…
        var add = await AddAsync(card2, ("Kingdom Hearts II.psu", Read(kh2)));
        Assert.Equal(["Kingdom Hearts II.psu · left out: " + Why], add.Question.Items);

        // Restore…, where it reads the save there (one of a backup's saved time and size, G6): every backup off, with why.
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20), Card1, Kh2);
        var (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [Save(Kh2Folder, Kh2, 184, seed: 7, saved: Nov20)]);
        card.Problems[Kh2Folder] = "Another program has memory card 1 open.";
        card.CardFails = true;
        var restore = await CardActions.PlanRestoreAsync(backups, card1, Kh2Folder, Card1, Titles, null, CancellationToken.None);
        Assert.Equal([Kh2Folder], card.Reads);
        Assert.Equal([false], restore.Question.Picker!.Enabled);
        Assert.Equal("Backed up from memory card 1. Another program has memory card 1 open, so the one there can't be backed up first.", restore.Question.Show!(0, false).Note);

        // A save's own problem stays the plain words.
        failing.CardFails = false;
        copy = await CopyAsync(source, [Row(kh2, hashed: false)], [card2]);
        Assert.Equal(["KINGDOM HEARTS II · left out: the one there can't be backed up first"], copy.Question.Show!(0, false).Items);
    }

    [Fact]
    public async Task AddLeavesOutASaveWhoseOneThereCantBeBackedUpFirst()
    {
        var sh2 = Save(Sh2Folder, Sh2, 1203);
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var holding = new SaveRow(Sh2Folder, null, 1203, Oct12, [new SaveRowFile("icon.sys", 964, Oct12)], CardTexts.HoldsFolder) { HoldsFolder = true };
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [], extraRows: [holding]);

        var plan = await AddAsync(opl, ("Silent Hill 2.max", Read(sh2)), ("Kingdom Hearts II.psu", Read(kh2)));

        Assert.Equal(
            ["Silent Hill 2.max · left out: the one there can't be backed up first", "KINGDOM HEARTS II · 184 KB · from Kingdom Hearts II.psu"],
            plan.Question.Items);
        Assert.Equal([kh2], Assert.IsType<AddChoice>(plan.Choice(0, false)).Saves);

        // On a memory card in the PS2, the one there read with a problem.
        var (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [Save(Kh2Folder, Kh2, 184, seed: 2, saved: Oct12)]);
        card.Problems[Kh2Folder] = CardTexts.FileNameUnread;
        plan = await AddAsync(card1, ("Kingdom Hearts II.psu", Read(kh2)));
        Assert.Equal(["Kingdom Hearts II.psu · left out: the one there can't be backed up first"], plan.Question.Items);
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public async Task ACardsSaveThatReadsAsNothingIsLeftOutAsNotASave()
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, source) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        card.Nothing.Add(Kh2Folder);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, [kh2 with { Modified = Oct12 }]);

        var plan = await CopyAsync(source, [Row(kh2, false)], [opl]);

        Assert.Equal(["KINGDOM HEARTS II · left out: it isn't a PS2 save Loadout can read"], plan.Question.Items);
    }

    [Fact]
    public async Task CopyFromBackupsLeavesOutThePartsThatStartThePs2()
    {
        const string Never = " · left out: Loadout never puts files that start the PS2 on a card";
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var boot = Save("BOOT", "BOOT", 10);
        var system = Save("BADATA-SYSTEM", "Your System Configuration", 5);
        var exec = Save("BOEXEC-SYSTEM", "Free McBoot", 10);
        var apps = Save("APPS", "APPS", 10);
        var backups = Backups();
        foreach (var save in new[] { kh2, boot, system, exec, apps })
        {
            backups.BackUp(save, Card1, null);
        }

        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6000, []);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7000, []);
        SaveRow[] rows = [Row(kh2, true), Row(boot, true), Row(system, true), Row(exec, true), Row(apps, true)];
        var plan = await CardActions.PlanCopyAsync(new CopyFrom(null, backups), rows, [card2, opl], null, [], Titles, null, CancellationToken.None);

        string[] items = ["KINGDOM HEARTS II · 184 KB", "BOOT" + Never, "Your System Configuration" + Never, "Free McBoot" + Never, "APPS" + Never];
        Assert.Equal(items, plan.Question.Items);
        Assert.Equal(items, plan.Question.Show!(1, false).Items);
        Assert.Equal([Kh2Folder], Assert.IsType<CopyChoice>(plan.Choice(1, false)).Saves.Select(row => row.Folder));

        // From a whole-card backup, the same: the parts are left out, the saves copied.
        var whole = new FakeCard(Card1, CardKind.WholeBackup, [kh2, boot, exec]);
        SaveRow[] wholeRows = [Row(kh2, true), Row(boot, true), Row(exec, true)];
        var wholeTarget = CardActions.Target(whole, new CardRead(CardState.Ready, 7000, 8000, wholeRows, Facts(CardKind.WholeBackup, wholeRows), CardTexts.WholeBackup, null), []);
        plan = await CopyAsync(wholeTarget, wholeRows, [card2]);
        Assert.Null(plan.Refusal);
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "BOOT" + Never, "Free McBoot" + Never], plan.Question.Items);
        Assert.Equal([Kh2Folder], Assert.IsType<CopyChoice>(plan.Choice(0, false)).Saves.Select(row => row.Folder));
    }

    [Fact]
    public async Task ASaveKnownIncompleteIsNeverCopiedFromAWholeCardBackup()
    {
        // A whole-card backup made after a Keep holds what a cut copy left; Copy to… from it
        // leaves that save out, as Restore… refuses its backup, and copies the others.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var sh2 = Save(Sh2Folder, Sh2, 300);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, []);
        var whole = new FakeCard(Card1, CardKind.WholeBackup, [kh2, sh2]);
        SaveRow[] wholeRows = [Row(kh2, true), Row(sh2, true)];
        var wholeTarget = CardActions.Target(whole, new CardRead(CardState.Ready, 7000, 8000, wholeRows, Facts(CardKind.WholeBackup, wholeRows), CardTexts.WholeBackup, null), []);
        var from = new CopyFrom(wholeTarget, null) { IsIncomplete = hash => hash == kh2.ContentHash };

        var plan = await CardActions.PlanCopyAsync(from, wholeRows, [card2], null, [], Titles, null, CancellationToken.None);

        Assert.Equal("KINGDOM HEARTS II · left out: it may be incomplete, as a copy to a memory card didn't finish", plan.Question.Items[0]);
        Assert.Equal([Sh2Folder], Assert.IsType<CopyChoice>(plan.Choice(0, false)).Saves.Select(row => row.Folder));

        // It alone: nothing goes.
        plan = await CardActions.PlanCopyAsync(from, [wholeRows[0]], [card2], null, [], Titles, null, CancellationToken.None);
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public async Task RestoreAsksNothingWhenTheOnlyBackupThatDiffersMayBeIncomplete()
    {
        // A memory card's save read for Restore… is the whole backup, and the other is
        // marked: refused with its own reason, not a question whose every backup is off.
        var backups = Backups();
        var part = Save(Kh2Folder, Kh2, 184, seed: 9, saved: Mar2);
        backups.MarkIncomplete(part);
        backups.BackUp(part, Card1, Kh2);
        var whole = Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20);
        backups.BackUp(whole, Card1, Kh2);
        var (card, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [whole]);

        var plan = await CardActions.PlanRestoreAsync(backups, card1, Kh2Folder, Card1, Titles, null, CancellationToken.None);

        Assert.Equal([Kh2Folder], card.Reads);
        AssertRefused("The only other backup may be incomplete, so Loadout doesn't offer it.", plan.Refusal, plan.Question, plan.Choice(0, false));
    }

    [Fact]
    public async Task CopyToAPcsx2CardSaysToLeaveItOutOfItsSlotsWhilePcsx2Runs()
    {
        // While PCSX2 runs, a card that can take saves is in none of its slots, so the
        // question says what the busy line does, never to leave PCSX2 closed.
        const string Out = " Leave this card out of PCSX2's slots until it's done.";
        const string Closed = " Leave PCSX2 closed until it's done.";
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 3000, []);
        var (_, mcd) = Card(Mcd001, CardKind.Pcsx2File, 7422, [], where: "Not in a slot");
        var (_, held) = Card(Mcd002, CardKind.Pcsx2File, 7422, [], where: "Slot 2", readOnly: CardTexts.Pcsx2Running);
        Task<CopyPlan> Plan(CardTarget source, bool running) => CardActions.PlanCopyAsync(
            new CopyFrom(source, null) { Pcsx2Running = running }, [Row(kh2, hashed: true)], [card1, card2, mcd, held], null, [], Titles, null, CancellationToken.None);
        async Task<(string Copy, string Move)> Bodies(CardTarget source, CardTarget target, bool running)
        {
            var plan = await Plan(source, running);
            var at = plan.Targets.ToList().FindIndex(each => each.Card == target.Card);
            return (plan.Question.Show!(at, false).Body!, plan.Question.Show(at, true).Body!);
        }

        var runs = await Bodies(card1, mcd, running: true);
        Assert.Equal("It stays on memory card 1 as well." + Out, runs.Copy);
        Assert.EndsWith("until it's done." + Out, runs.Move, StringComparison.Ordinal);
        Assert.DoesNotContain(Closed, runs.Move, StringComparison.Ordinal);

        // Closed: as before, the move alone says it.
        var closed = await Bodies(card1, mcd, running: false);
        Assert.Equal("It stays on memory card 1 as well.", closed.Copy);
        Assert.EndsWith(Closed, closed.Move, StringComparison.Ordinal);

        // A move from PCSX2's card changes it too; its copy to a memory card leaves it as it is.
        runs = await Bodies(mcd, card2, running: true);
        Assert.Equal("It stays on PCSX2's Mcd001 as well.", runs.Copy);
        Assert.EndsWith(Out, runs.Move, StringComparison.Ordinal);

        // A card in one of PCSX2's slots can't take the save: its note says why, so nothing more is asked of it.
        Assert.Equal("It stays on memory card 1 as well.", (await Bodies(card1, held, running: true)).Copy);

        // From Backups on this PC and a whole-card backup too; the question opens with the body of its first card.
        var backups = Backups();
        backups.BackUp(kh2, Card1, Kh2);
        var plan = await CardActions.PlanCopyAsync(
            new CopyFrom(null, backups) { Pcsx2Running = true }, [Row(kh2, hashed: true)], [mcd], null, [], Titles, null, CancellationToken.None);
        Assert.Equal("Loadout copies its newest backup." + Out, plan.Question.Show!(0, false).Body);
        Assert.Equal(plan.Question.Show(0, false).Body, plan.Question.Body);
    }

    [Fact]
    public async Task AMoveOfASaveAlreadyOnPcsx2sCardSaysNothingOfItWhilePcsx2Runs()
    {
        // Only the source is written then: PCSX2's card has the save already.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, [kh2]);
        var (_, mcd) = Card(Mcd001, CardKind.Pcsx2File, 7422, [kh2], where: "Not in a slot");
        var plan = await CardActions.PlanCopyAsync(
            new CopyFrom(card1, null) { Pcsx2Running = true }, [Row(kh2, hashed: true)], [mcd], null, [], Titles, null, CancellationToken.None);

        Assert.Equal("_Delete from memory card 1", plan.Question.Show!(0, true).Confirm);
        Assert.DoesNotContain("PCSX2's slots", plan.Question.Show(0, true).Body!, StringComparison.Ordinal);
    }

    private static void AssertRefused(string reason, string? refusal, CardQuestion question, CardChoice? choice)
    {
        Assert.Equal(reason, refusal);
        Assert.Equal((reason, CardQuestionKind.Warn, string.Empty, "OK"), (question.Body, question.Kind, question.Confirm, question.Cancel));
        Assert.Null(question.Picker);
        Assert.Null(choice);
    }

    private static DiscId Disc(string text) => DiscId.TryParse(text, out var disc) ? disc : throw new ArgumentException(text, nameof(text));

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) =>
        new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private static string? Titles(DiscId disc) => disc.Canonical switch
    {
        "SLUS-21005" => "Kingdom Hearts II",
        "SLUS-20312" => "Final Fantasy X",
        "SLUS-20228" => "Silent Hill 2",
        _ => null,
    };

    [Fact]
    public void PutThemBackAsksOnceNamingHowManyAndTheCard()
    {
        // One question in Restore…'s style for every save a delete backed up, each going
        // back from the backup that delete made, the newest of its content.
        var backups = Backups();
        var (kh2, ffx) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412));
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 7, saved: Oct12), Card1, null);
        backups.BackUp(kh2, Card1, null);
        backups.BackUp(ffx, Card1, null);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, []);

        var plan = CardActions.PlanPutBack(backups, card1, Card1, [(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash)], Titles);

        Assert.Null(plan.Refusal);
        var question = plan.Question;
        Assert.Equal(
            ("Put 2 saves back?", "The saves you deleted go back to memory card 1, as they were. Leave the card in the PS2, and the PS2 on, until it's done."),
            (question.Title, question.Body));
        Assert.Equal((CardQuestionKind.Question, false, true, "_Put them back", "Cancel"), (question.Kind, question.Destructive, question.CancelIsDefault, question.Confirm, question.Cancel));
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · 412 KB"], question.Items);
        Assert.Null(question.Picker);
        var choice = Assert.IsType<PutBackChoice>(plan.Choice(0, false));
        Assert.Same(card1, choice.Card);
        Assert.Equal([kh2.ContentHash, ffx.ContentHash], choice.Backups.Select(backup => backup.ContentHash));
        Assert.Empty(choice.LeftOut);

        // OPL's card on the PS2's hard disk says to leave the PS2 on; one of the two going back, as no backup of the other is
        // from that card, is told as one of them.
        backups.BackUp(kh2, OplKh2, null);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, []);
        question = CardActions.PlanPutBack(backups, opl, OplKh2, [(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash)], Titles).Question;
        Assert.Equal(
            ("Put 1 of the 2 saves back?", "It goes back to OPL's card for Kingdom Hearts II, as it was. " + StayOn),
            (question.Title, question.Body));
    }

    // Of three deleted, one went for good and one is known to be incomplete. The
    // question counts them all and says of each why it stays away, so nobody expects it among those that come back.
    [Fact]
    public void PutThemBackSaysWhichOfTheDeletedSavesCantGoBack()
    {
        var backups = Backups();
        var (kh2, ffx) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412));
        backups.BackUp(kh2, Card1, null);
        backups.BackUp(ffx, Card1, null);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, []);
        IReadOnlyList<(string, string)> saves = [(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash)];

        var plan = CardActions.PlanPutBack(backups, card1, Card1, saves, Titles, [("DRAGON QUEST VIII", true)]);

        Assert.Equal("Put 2 of the 3 saves back?", plan.Question.Title);
        Assert.StartsWith("They go back to memory card 1, as they were. Leave the card", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · 412 KB", "DRAGON QUEST VIII · can't go back: it was deleted for good"], plan.Question.Items);

        // What comes back is all that could: the news counts those alone.
        Assert.Empty(Assert.IsType<PutBackChoice>(plan.Choice(0, false)).LeftOut);

        plan = CardActions.PlanPutBack(backups, card1, Card1, saves, Titles, [("DRAGON QUEST VIII", true), ("OKAMI", false)]);
        Assert.Equal(("Put 2 of the 4 saves back?", "OKAMI · left out: its backup may be incomplete"), (plan.Question.Title, plan.Question.Items[3]));
    }

    // A save restored to an older version, its first backup's, then deleted with others. The delete
    // found that version backed up already, and it isn't the newest: what goes back is what was deleted, by its content.
    [Fact]
    public void PutThemBackPutsBackTheVersionDeletedNotTheNewestBackup()
    {
        var backups = Backups();
        var (first, newer, ffx) = (Save(Kh2Folder, Kh2, 184, seed: 1, saved: Oct12), Save(Kh2Folder, Kh2, 184, seed: 2), Save(FfxFolder, Ffx, 412));
        backups.BackUp(first, Card1, null);
        backups.BackUp(newer, Card1, null);
        backups.BackUp(ffx, Card1, null);
        Assert.Equal(newer.ContentHash, backups.Versions(Kh2Folder, Card1)[0].ContentHash);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 3000, []);

        var plan = CardActions.PlanPutBack(backups, card1, Card1, [(Kh2Folder, first.ContentHash), (FfxFolder, ffx.ContentHash)], Titles);

        var choice = Assert.IsType<PutBackChoice>(plan.Choice(0, false));
        Assert.Equal([first.ContentHash, ffx.ContentHash], choice.Backups.Select(backup => backup.ContentHash));
    }

    [Fact]
    public void PutThemBackLeavesOutEachSaveThatCantGoBackWithWhy()
    {
        // KINGDOM HEARTS II is on the card again (never replaced); FINAL FANTASY X takes 413 KB of the 500 free, with the
        // cluster Loadout Bay keeps free, so SILENT HILL 2's 301 KB don't fit; OKAMI's backup no longer reads; the PS2's own
        // folder is never put on a card.
        var backups = Backups();
        var (kh2, ffx, sh2) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412), Save(Sh2Folder, Sh2, 300));
        var okami = Save("BASLUS-21115OKAMI", "OKAMI", 64);
        var system = Save("BAEXEC-SYSTEM", "PS2 system", 10);
        foreach (var save in (SaveContent[])[kh2, ffx, sh2, okami, system])
        {
            backups.BackUp(save, Card1, null);
        }

        File.WriteAllBytes(Assert.Single(backups.Of(okami.Folder, Card1)).File, [1, 2, 3]);
        var (_, card1) = Card(Card1, CardKind.Ps2Slot, 500, [Save(Kh2Folder, Kh2, 184, seed: 9)]);
        IReadOnlyList<(string, string)> saves =
            [(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash), (Sh2Folder, sh2.ContentHash), (okami.Folder, okami.ContentHash), (system.Folder, system.ContentHash)];

        var plan = CardActions.PlanPutBack(backups, card1, Card1, saves, Titles);

        Assert.Equal(("Put 1 of the 5 saves back?", (string?)null), (plan.Question.Title, plan.Refusal));
        Assert.StartsWith("It goes back to memory card 1, as it was. Leave the card", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(
            [
                "KINGDOM HEARTS II · left out: it's on memory card 1 again",
                "FINAL FANTASY X · 412 KB",
                "SILENT HILL 2 · left out: it needs 301 KB, and 87 KB is free",
                "OKAMI · left out: its backup on this PC was changed or deleted",
            ],
            plan.Question.Items.Take(4));
        Assert.StartsWith("PS2 system · left out: ", plan.Question.Items[4], StringComparison.Ordinal);
        var choice = Assert.IsType<PutBackChoice>(plan.Choice(0, false));
        Assert.Equal([FfxFolder], choice.Backups.Select(backup => backup.Folder));
        Assert.Equal(
            [
                "KINGDOM HEARTS II was left out: it's on memory card 1 again.",
                "SILENT HILL 2 was left out: it needs 301 KB, and 87 KB is free.",
                "OKAMI was left out: its backup on this PC was changed or deleted.",
            ],
            choice.LeftOut.Take(3));
        Assert.Equal(5 - 1, choice.LeftOut.Count);

        // None can go: a message, OK only, with why for each.
        (_, card1) = Card(Card1, CardKind.Ps2Slot, 100, [Save(Kh2Folder, Kh2, 184, seed: 9)]);
        plan = CardActions.PlanPutBack(backups, card1, Card1, saves.Take(2).ToList(), Titles);
        Assert.Equal(
            "KINGDOM HEARTS II can't go back: it's on memory card 1 again. FINAL FANTASY X can't go back: it needs 413 KB, and 100 KB is free.",
            plan.Refusal);
        Assert.Equal(("Put 2 saves back", plan.Refusal, string.Empty, "OK"), (plan.Question.Title, plan.Question.Body, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Null(plan.Choice(0, false));
    }

    [Fact]
    public void PutThemBackIsRefusedForACardNotHereOrThatCantTakeSaves()
    {
        var backups = Backups();
        var (kh2, ffx) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412));
        backups.BackUp(kh2, Card1, null);
        backups.BackUp(ffx, Card1, null);
        IReadOnlyList<(string, string)> saves = [(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash)];
        const string NotHere = "Memory card 1 isn't here: connect to the PS2, or use Copy to… for another card.";

        // Not here, or another card in its place.
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 3000, []);
        foreach (var plan in new[] { CardActions.PlanPutBack(backups, null, Card1, saves, Titles), CardActions.PlanPutBack(backups, card2, Card1, saves, Titles) })
        {
            Assert.Equal(NotHere, plan.Refusal);
            Assert.Equal(("Put 2 saves back", NotHere), (plan.Question.Title, plan.Question.Body));
            Assert.Null(plan.Choice(0, false));
        }

        // A card that can't take saves now, with its reason.
        var (_, multi) = Card(Card1, CardKind.Ps2Slot, 6000, [], readOnly: CardTexts.MultiInstall);
        var refused = CardActions.PlanPutBack(backups, multi, Card1, saves, Titles);
        Assert.Equal(multi.CantTake, refused.Refusal);
        Assert.NotNull(refused.Refusal);
        Assert.Null(refused.Choice(0, false));
    }

    // A save of kb KB on a card (an icon.sys titled so and a data file), its data's first byte the seed, saved then.
    private static SaveContent Save(string folder, string title, int kb, int seed = 0, DateTime? saved = null)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("data.bin", (kb - 3) * 1024));
        var data = (byte[])save.Files[1].Data.Clone();
        data[0] = (byte)seed;
        var at = saved ?? Nov27;
        return save with { Modified = at, Files = [save.Files[0] with { Modified = at }, save.Files[1] with { Data = data, Modified = at }] };
    }

    // A save's row as a card image lists it (hashed), or a memory card in the PS2 (only listed).
    private static SaveRow Row(SaveContent save, bool hashed) =>
        new(save.Folder, IconSys.Parse(save.Files[0].Data), CardRoom.SaveKb(save), save.Modified, [.. save.Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified))], null)
        {
            ContentHash = hashed ? save.ContentHash : null,
        };

    private static CardFacts Facts(CardKind kind, IReadOnlyList<SaveRow> rows, bool multiInstall = false) => new(
        kind,
        kind == CardKind.Ps2Slot ? 0 : null,
        rows.ToDictionary(row => row.Folder, row => (IReadOnlyList<string>)[.. row.Files.Select(file => file.Name)], StringComparer.Ordinal),
        [],
        [],
        [],
        [],
        MultiInstall: multiInstall);

    // A card holding these saves, read as the tab reads it, and its target.
    private static (FakeCard Card, CardTarget Target) Card(
        CardSource source,
        CardKind kind,
        int freeKb,
        IEnumerable<SaveContent> saves,
        string? where = null,
        IReadOnlyList<DiscId>? games = null,
        string? readOnly = null,
        IEnumerable<SaveRow>? extraRows = null,
        bool multiInstall = false)
    {
        var list = saves.ToList();
        var card = new FakeCard(source, kind, list);
        var rows = list.Select(save => Row(save, hashed: kind != CardKind.Ps2Slot)).Concat(extraRows ?? []).ToList();
        var read = new CardRead(CardState.Ready, freeKb, 8000, rows, Facts(kind, rows, multiInstall), readOnly, null);
        return (card, CardActions.Target(card, read, games ?? [], where));
    }

    private static Task<CopyPlan> CopyAsync(
        CardTarget source,
        IReadOnlyList<SaveRow> selected,
        IReadOnlyList<CardTarget> targets,
        CardSource? lastCopiedTo = null,
        IReadOnlyList<CardGame>? installed = null) =>
        CardActions.PlanCopyAsync(new CopyFrom(source, null), selected, targets, lastCopiedTo, installed ?? [], Titles, null, CancellationToken.None);

    private static Task<AddPlan> AddAsync(CardTarget to, params (string FileName, SaveFileRead Read)[] files) =>
        CardActions.PlanAddAsync(to, files, Titles, null, CancellationToken.None);

    private static SaveFileRead Read(SaveContent save) => new(save, null);

    private static SaveBackupRecord Record(CardSource source) =>
        new(@"C:\PS2 Saves\Kingdom Hearts II\x.psu", Kh2Folder, Kh2, Kh2Disc, "00", Nov27, Local(2026, 11, 28, 9, 30), source, 1000, 184, 2048, IsFirst: true, Usable: true);

    private static CardJobRecord Job(long id, CardJobKind kind, CardSource source, string? backupFile, string? oldHash) =>
        new(id, kind, source, string.Empty, string.Empty, string.Empty, false, oldHash, null, backupFile, [], [], Local(2026, 11, 27, 14, 5));

    // Backups of KINGDOM HEARTS II saved 2 Mar 2025 (its first), 20 Nov 2026 and 27 Nov 2026, made a minute apart; their files.
    private static List<string> BackUpThree(SaveBackups backups, CardSource source) =>
    [
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 3, saved: Mar2), source, Kh2).File,
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 4, saved: Nov20), source, Kh2).File,
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 5, saved: Nov27), source, Kh2).File,
    ];

    // Backups on this PC in this test's folder, opened anew.
    private SaveBackups Backups()
    {
        var data = Path.Combine(_root, "data" + Guid.NewGuid().ToString("N"));
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite")));
        return new SaveBackups(store, new CardJobs(store, data), () => Path.Combine(data, "PS2 Saves"), Titles, _clock);
    }

    /// <summary>A card in memory: it gives its saves for a copy, counting each one read, or the problem a test sets.</summary>
    private sealed class FakeCard(CardSource source, CardKind kind, IReadOnlyList<SaveContent> saves) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public List<string> Reads { get; } = [];

        public Dictionary<string, string> Problems { get; } = new(StringComparer.Ordinal);

        // True when a problem is the card's own (its file can't be read), not the save's.
        public bool CardFails { get; set; }

        // Folders whose read gives neither a save nor a problem.
        public HashSet<string> Nothing { get; } = new(StringComparer.Ordinal);

        public Action<string>? OnRead { get; set; }

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
        {
            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                Reads.Add(folder);
                OnRead?.Invoke(folder);
                ct.ThrowIfCancellationRequested();
                var save = saves.FirstOrDefault(each => each.Folder == folder);
                await eachSave(
                    Problems.TryGetValue(folder, out var problem) ? new SaveRead(folder, null, problem) { CardFailed = CardFails }
                    : Nothing.Contains(folder) ? new SaveRead(folder, null, null)
                    : new SaveRead(folder, save, save is null ? "It isn't on the card." : null));
            }
        }

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
