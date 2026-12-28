using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Which of the Memory cards tab's jobs need Loadout Bay (M21): those on the PS2's memory cards and on OPL's
/// cards on its hard disk do, as they go through Loadout Bay, which a game's install keeps busy; those on this PC's cards (a
/// drive's, PCSX2's, a whole-card backup) and on Backups on this PC don't, so they run while a game installs. A press is
/// refused only when its job needs Loadout Bay; Copy to… needs it at its press only for its source, its targets that need it
/// being listed off while Loadout Bay is busy.
/// </summary>
public sealed class CardBayTests : IDisposable
{
    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");

    private static readonly CardSource OplKh2 =
        new(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    private static readonly CardSource DriveKh2 = new(
        CardSourceKind.OplOnDrive, "volume:1234ABCD|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)");

    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private static readonly CardSource Mcd002 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd002", "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002");

    private static readonly CardSource Whole = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1, 27 Nov 2026", "Memory card 1", "memory card 1");

    private static readonly CardTarget MemoryCard = Target(Card1, CardKind.Ps2Slot);

    private static readonly CardTarget OplOnHdd = Target(OplKh2, CardKind.OplOnHdd);

    private static readonly CardTarget OnDrive = Target(DriveKh2, CardKind.OplOnDrive);

    private static readonly CardTarget Pcsx2File = Target(Mcd001, CardKind.Pcsx2File);

    private static readonly CardTarget Pcsx2Folder = Target(Mcd002, CardKind.Pcsx2Folder);

    private static readonly CardTarget WholeBackup = Target(Whole, CardKind.WholeBackup);

    private static readonly CardTarget[] Ps2s = [MemoryCard, OplOnHdd];

    private static readonly CardTarget[] ThisPcs = [OnDrive, Pcsx2File, Pcsx2Folder, WholeBackup];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-card-bay-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void OnlyThePs2sCardsNeedLoadoutBay()
    {
        Assert.All(Ps2s, card => Assert.True(CardBay.Needs(card), card.Card.Source.Name));
        Assert.All(ThisPcs, card => Assert.False(CardBay.Needs(card), card.Card.Source.Name));
        Assert.False(CardBay.Needs((CardTarget?)null));
    }

    [Theory]
    [InlineData(CardCommand.BackUp)]
    [InlineData(CardCommand.BackUpWholeCard)]
    [InlineData(CardCommand.CopyTo)]
    [InlineData(CardCommand.Restore)]
    [InlineData(CardCommand.Delete)]
    [InlineData(CardCommand.AddFromFile)]
    [InlineData(CardCommand.Format)]
    [InlineData(CardCommand.DeleteCard)]
    [InlineData(CardCommand.WayOut)]
    public void AJobOnACardNeedsLoadoutBayAtItsPressWhenItsCardDoes(CardCommand command)
    {
        Assert.All(Ps2s, card => Assert.True(CardBay.AtPress(command, card), card.Card.Source.Name));
        Assert.All(ThisPcs, card => Assert.False(CardBay.AtPress(command, card), card.Card.Source.Name));

        // Backups on this PC: no card of its own; Copy to…'s and Restore…'s cards are judged by their choice.
        Assert.False(CardBay.AtPress(command, null));
    }

    // Put it back… is on a backup on this PC, but the card goes to the PS2.
    [Fact]
    public void PutItBackOfABackupNeedsLoadoutBay() => Assert.True(CardBay.AtPress(CardCommand.PutCardBack, null));

    [Theory]
    [InlineData(CardCommand.DeleteBackups)]
    [InlineData(CardCommand.DeleteThisBackup)]
    [InlineData(CardCommand.Eject)]
    [InlineData(CardCommand.OpenFolder)]
    [InlineData(CardCommand.ShowInFolder)]
    [InlineData(CardCommand.ShowTheBackups)]
    public void WhatChangesOnlyThisPcNeverNeedsLoadoutBay(CardCommand command)
    {
        Assert.All(Ps2s.Concat(ThisPcs), card => Assert.False(CardBay.AtPress(command, card), card.Card.Source.Name));
    }

    [Fact]
    public void CopyToBeginsWithLoadoutBayForItsSourceOrACardOfThePs2ThatCanTakeTheSaves()
    {
        // Its plan reads the saves already on each card that can take them, the PS2's through Loadout Bay.
        Assert.True(CardBay.CopyNeeds(MemoryCard, [OnDrive]));
        Assert.True(CardBay.CopyNeeds(null, [MemoryCard, OnDrive]));
        Assert.True(CardBay.CopyNeeds(Pcsx2File, [OplOnHdd]));
        Assert.False(CardBay.CopyNeeds(null, [OnDrive, Pcsx2Folder]));
        Assert.False(CardBay.CopyNeeds(Pcsx2File, [MemoryCard with { CantTake = "Loadout only reads memory card 1." }, OnDrive]));

        // H4: while a game installs, the PS2's cards are listed off, so a copy from Backups on this PC to a drive's card begins;
        // one from a card of the PS2 still needs Loadout Bay.
        Assert.False(CardBay.CopyNeeds(null, CardBay.WhileBusy([MemoryCard, OplOnHdd, OnDrive], "Loadout Bay is installing a game")));
        Assert.True(CardBay.CopyNeeds(OplOnHdd, CardBay.WhileBusy([MemoryCard, OnDrive], "Loadout Bay is installing a game")));
    }

    [Fact]
    public void AChoiceNeedsLoadoutBayWhenACardItReadsOrChangesDoes()
    {
        var saves = Array.Empty<SaveRow>();

        // Copy to… by its source and its target alike, from Backups on this PC by its target alone.
        Assert.True(CardBay.Needs(new CopyChoice(new CopyFrom(MemoryCard, null), OnDrive, saves, false)));
        Assert.True(CardBay.Needs(new CopyChoice(new CopyFrom(OnDrive, null), OplOnHdd, saves, true)));
        Assert.True(CardBay.Needs(new CopyChoice(new CopyFrom(null, Backups()), MemoryCard, saves, false)));
        Assert.False(CardBay.Needs(new CopyChoice(new CopyFrom(null, Backups()), OnDrive, saves, false)));
        Assert.False(CardBay.Needs(new CopyChoice(new CopyFrom(WholeBackup, null), Pcsx2Folder, saves, false)));
        Assert.False(CardBay.Needs(new CopyChoice(new CopyFrom(Pcsx2File, null), OnDrive, saves, true)));

        foreach (var (card, needs) in Ps2s.Select(card => (card, true)).Concat(ThisPcs.Select(card => (card, false))))
        {
            Assert.Equal(needs, CardBay.Needs(new BackUpChoice(card, saves)));
            Assert.Equal(needs, CardBay.Needs(new BackUpWholeChoice(card)));
            Assert.Equal(needs, CardBay.Needs(new AddChoice(card, [])));
            Assert.Equal(needs, CardBay.Needs(new DeleteChoice(card, saves, saves)));
            Assert.Equal(needs, CardBay.Needs(new FormatChoice(card, new FormatVerdict(null, []))));
            Assert.Equal(needs, CardBay.Needs(new RestoreChoice(card, Record(card.Card.Source))));
            Assert.Equal(needs, CardBay.Needs(new PutBackChoice(card, [Record(card.Card.Source)])));
        }

        Assert.True(CardBay.Needs(new DeleteCardChoice(OplOnHdd, 8 << 20, null, new CardUse(true, [], []), Empty: false)));

        // Backups on this PC's own deletes and the ways out change only this PC.
        Assert.False(CardBay.Needs(new DeleteBackupsChoice([])));
        Assert.False(CardBay.Needs(new DeleteWholeCardChoice(new WholeCardRecord(@"C:\Saves\Whole cards\Memory card 1.ps2", "Memory card 1", DateTimeOffset.UnixEpoch, 1, WholeCardReason.Asked, Card1, null))));
        var job = new CardJobRecord(0, CardJobKind.WriteOplHdd, OplKh2, "SLUS_210.05_0", string.Empty, string.Empty, false, null, null, null, [], [], DateTimeOffset.UnixEpoch);
        Assert.False(CardBay.Needs(new AbandonChoice(OplOnHdd, job)));
        Assert.False(CardBay.Needs(new LeaveRecordChoice(job)));
    }

    [Fact]
    public void WhileLoadoutBayIsBusyThePs2sCardsAreListedOffWithWhyAndTheOthersAsTheyWere()
    {
        var unreadable = MemoryCard with { Option = "Memory card 1 · only read", CantTake = "Loadout only reads memory card 1." };
        IReadOnlyList<CardTarget> targets = [unreadable, OplOnHdd, OnDrive, Pcsx2Folder];

        var busy = CardBay.WhileBusy(targets, "Loadout Bay is busy");

        Assert.Same(unreadable, busy[0]);
        Assert.Equal(
            ("Kingdom Hearts II · Loadout Bay is busy", "Loadout Bay is busy, so OPL's card for Kingdom Hearts II has to wait. Try again when it's done."),
            (busy[1].Option, busy[1].CantTake));
        Assert.Same(OplOnHdd.Card, busy[1].Card);
        Assert.Same(OnDrive, busy[2]);
        Assert.Same(Pcsx2Folder, busy[3]);
    }

    private static CardTarget Target(CardSource source, CardKind kind) =>
        new(new NamedCard(source, kind), new CardRead(CardState.Ready, 8000, 8000, [], null, null, null), source.Name, null, []);

    private static SaveBackupRecord Record(CardSource source) =>
        new(@"C:\Saves\KINGDOM HEARTS II.psu", "BASLUS-21005KH2S00", "KINGDOM HEARTS II", null, "hash", DateTime.UnixEpoch, DateTimeOffset.UnixEpoch, source, 184_000, 184, 188_416, false, true);

    // Backups on this PC, as Copy to… copies from them; the rule never reads them.
    private SaveBackups Backups()
    {
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "loadout.sqlite")));
        return new SaveBackups(store, new CardJobs(store, _root), () => Path.Combine(_root, "PS2 Saves"), _ => null, TimeProvider.System);
    }

    /// <summary>A card that is only named: the rule never reads or changes it.</summary>
    private sealed class NamedCard(CardSource source, CardKind kind) : ICard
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
