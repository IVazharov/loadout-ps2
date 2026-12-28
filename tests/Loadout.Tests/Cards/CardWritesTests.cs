using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Where on this PC each card job writes: a job that writes there and isn't named lets the drive be erased or ejected under it, and one that
/// is named and doesn't write there is refused for nothing.
/// </summary>
public sealed class CardWritesTests : IDisposable
{
    private const string Saves = @"Z:\PS2 Saves";
    private const string Kh2 = "BASLUS-21005KH2S00";
    private const string Ffx = "BASLUS-20312FFX";

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");
    private static readonly CardSource OplCard = new(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");
    private static readonly CardSource OnDrive = new(CardSourceKind.OplOnDrive, "volume:1234ABCD|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)");
    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"Y:\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-card-writes-").FullName;
    private readonly CardTarget _ps2;
    private readonly CardTarget _hdd;
    private readonly CardTarget _drive;
    private readonly CardTarget _pcsx2;
    private readonly CardTarget _whole;

    public CardWritesTests()
    {
        var store = new SaveBackupStore(Path.Combine(_root, "loadout.sqlite"));
        var jobs = new CardJobs(store, _root);
        var backups = new SaveBackups(store, jobs, () => Path.Combine(_root, "Saves"), _ => null, TimeProvider.System);
        var stick = new DriveTarget(@"X:\", "USBSTICK", "exFAT", 1 << 30, 1 << 30, 0x1234ABCD, DriveKind.Usb);

        // Each holds KH2's save and not FFX's.
        _drive = Target(new DriveCard(stick, "SLUS_210.05_0", OnDrive, jobs, backups));
        _pcsx2 = Target(new ImageFileCard(Mcd001.Key, Mcd001, CardKind.Pcsx2File, () => false, readOnly: false));
        _whole = Target(new ImageFileCard(@"W:\Whole cards\Memory card 1.ps2", Card1, CardKind.WholeBackup, () => false, readOnly: true));
        _ps2 = Target(new Named(Card1, CardKind.Ps2Slot));
        _hdd = Target(new Named(OplCard, CardKind.OplOnHdd));
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void AJobThatDeletesOrBacksUpWritesTheSavesFolderAndTheCardItChanges()
    {
        const string Card = @"X:\VMC\SLUS_210.05_0.bin";
        Assert.Equal([Saves], Of(new BackUpChoice(_drive, [Row(Kh2)])));
        Assert.Equal([Saves], Of(new BackUpWholeChoice(_drive)));
        Assert.Equal([Saves, Card], Of(new DeleteChoice(_drive, [Row(Kh2)], [])));
        Assert.Equal([Saves, Mcd001.Key], Of(new DeleteChoice(_pcsx2, [], [Row(Kh2)])));
        Assert.Equal([Saves], Of(new DeleteChoice(_ps2, [Row(Kh2)], [])));
        Assert.Equal([Saves], Of(new FormatChoice(_ps2, new FormatVerdict(null, []))));
        Assert.Equal([Saves], Of(new DeleteBackupsChoice([])));
        Assert.Equal([Saves], Of(new DeleteWholeCardChoice(new WholeCardRecord(@"Z:\PS2 Saves\Whole cards\a.ps2", "a", DateTimeOffset.UnixEpoch, 1, WholeCardReason.Asked, Card1, null))));
        Assert.Equal([Saves], Of(new DeleteCardChoice(_hdd, 8 << 20, null, new CardUse(true, [], []), Empty: false)));
        Assert.Empty(Of(new DeleteCardChoice(_hdd, 8 << 20, null, new CardUse(true, [], []), Empty: true)));
    }

    // The tab's own reads have each card file of this PC open for a moment, PCSX2's as a drive's: a job on one waits for them.
    [Fact]
    public void AJobWaitsForTheTabsReadsWhereItsCardIsAFileOfThisPc()
    {
        Assert.Equal(OnDrive.Key, CardWrites.CardHere(_drive.Card));
        Assert.Equal(Mcd001.Key, CardWrites.CardHere(_pcsx2.Card));
        Assert.Equal(@"Y:\memcards\Folder.ps2", CardWrites.CardHere(new Named(Mcd001 with { Key = @"Y:\memcards\Folder.ps2" }, CardKind.Pcsx2Folder)));
        Assert.Null(CardWrites.CardHere(_ps2.Card));
        Assert.Null(CardWrites.CardHere(_hdd.Card));
        Assert.Null(CardWrites.CardHere(null));
    }

    [Fact]
    public void AWriteBacksUpOnlyWhatItReplacesOrMoves()
    {
        const string Card = @"X:\VMC\SLUS_210.05_0.bin";
        Assert.Equal([Card], Of(new CopyChoice(new CopyFrom(_ps2, null), _drive, [Row(Ffx)], false)));
        Assert.Equal([Saves, Card], Of(new CopyChoice(new CopyFrom(_ps2, null), _drive, [Row(Ffx), Row(Kh2)], false)));

        // By the names as the card tells them apart: without their case.
        Assert.Equal([Saves, Card], Of(new CopyChoice(new CopyFrom(_ps2, null), _drive, [Row(Kh2.ToLowerInvariant())], false)));

        // A copy only reads its source; a move deletes there, after a backup.
        Assert.Empty(Of(new CopyChoice(new CopyFrom(_drive, null), _ps2, [Row(Ffx)], false)));
        Assert.Equal([Saves, Card], Of(new CopyChoice(new CopyFrom(_drive, null), _ps2, [Row(Ffx)], true)));
        Assert.Equal([Saves, Card, Mcd001.Key], Of(new CopyChoice(new CopyFrom(_pcsx2, null), _drive, [], true) { AlreadyThere = [Row(Kh2)] }));

        Assert.Equal([Card], Of(new AddChoice(_drive, [CardFixtureBuilder.Save(Ffx, "FFX", ("a", 1))])));
        Assert.Equal([Saves, Card], Of(new AddChoice(_drive, [CardFixtureBuilder.Save(Kh2, "KH2", ("a", 1))])));
        Assert.Equal([Mcd001.Key], Of(new RestoreChoice(_pcsx2, Record(Ffx))));
        Assert.Equal([Saves, Mcd001.Key], Of(new RestoreChoice(_pcsx2, Record(Kh2))));
        Assert.Equal([Card], Of(new PutBackChoice(_drive, [Record(Ffx)])));
        Assert.Equal([Saves, Card], Of(new PutBackChoice(_drive, [Record(Ffx), Record(Kh2)])));
    }

    [Fact]
    public void WhatOnlyReadsOrNotesWritesNoDrive()
    {
        var job = new CardJobRecord(0, CardJobKind.WriteOplHdd, OplCard, "SLUS_210.05_0", "", "", false, null, null, null, [], [], DateTimeOffset.UnixEpoch);
        Assert.Equal([@"V:\Here\kh2.psu"], Of(new ExportChoice(_drive, [Row(Kh2)], new ExportPlace(@"V:\Here\kh2.psu", false))));
        Assert.Equal([@"V:\Here"], Of(new ExportChoice(_whole, [Row(Kh2)], new ExportPlace(@"V:\Here", true))));
        Assert.Empty(Of(new KeepBackupChoice(Record(Kh2), "KH2", true)));
        Assert.Empty(Of(new LeaveRecordChoice(job)));
        Assert.Equal([Saves], Of(new AbandonChoice(_drive, job)));
        Assert.Empty(Of(new AbandonChoice(_drive, job) { Backup = AbandonBackup.Gone }));
        Assert.Empty(Of(new AbandonChoice(_drive, job) { Backup = AbandonBackup.Unreadable }));

        // From a whole-card backup only the target is written.
        Assert.Equal([Mcd001.Key], Of(new CopyChoice(new CopyFrom(_whole, null), _pcsx2, [Row(Ffx)], false)));
    }

    private static IReadOnlyList<string> Of(CardChoice choice) => CardWrites.Of(choice, Saves);

    private static SaveRow Row(string folder) => new(folder, null, 100, null, [], null);

    private static SaveBackupRecord Record(string folder) =>
        new(@"Z:\PS2 Saves\a.psu", folder, folder, null, "hash", DateTime.UnixEpoch, DateTimeOffset.UnixEpoch, OnDrive, 1, 1, 1, false, true);

    private static CardTarget Target(ICard card) => new(card, new CardRead(CardState.Ready, 8000, 7000, [Row(Kh2)], null, null, null), card.Source.Name, null, []);

    /// <summary>A card in the PS2, only named.</summary>
    private sealed class Named(CardSource source, CardKind kind) : ICard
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
