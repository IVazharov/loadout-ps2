using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class SetupRestoreTests : IDisposable
{
    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskNetwork = "hdd0:+OPL/conf_network.cfg";

    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    // 27 Nov 2026 10:42:05 and 26 Nov 2026 18:03:30 by this PC's clock.
    private static readonly DateTimeOffset Morning = new(new DateTime(2026, 11, 27, 10, 42, 5, DateTimeKind.Local));

    private static readonly DateTimeOffset Evening = new(new DateTime(2026, 11, 26, 18, 3, 30, DateTimeKind.Local));

    private static readonly byte[] Current = Latin1("app_mode=2\r\nhdd_mode=0\r\n");

    private static readonly byte[] Before = Latin1("app_mode=1\r\nhdd_mode=0\r\n");

    private static readonly byte[] Older = Latin1("app_mode=0\r\n");

    private static readonly byte[] Oldest = Latin1("app_mode=0\r\nhdd_mode=1\r\n");

    // 25 Nov 2026 09:15:00 by this PC's clock.
    private static readonly DateTimeOffset Before25 = new(new DateTime(2026, 11, 25, 9, 15, 0, DateTimeKind.Local));

    private static readonly byte[] Network = Latin1("eth_mode=1\r\nsmb_ip=192.168.0.2\r\n");

    private static readonly byte[] OlderNetwork = Latin1("eth_mode=1\r\nsmb_ip=192.168.0.9\r\n");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-setup-restore-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private string Copies => Path.Combine(_root, "Settings");

    private SetupCopyStore Store() => new(Path.Combine(_root, "data", "loadout.sqlite"));

    private SetupCopyStore Store2() => new(Path.Combine(_root, "data2", "loadout.sqlite"));

    private Task<SetupSnapshot> ReadAsync(FakeLoadoutBay bay) => SetupScenes.ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "hashes.sqlite")));

    private static bool OplReads(byte[] content) => OplConfigText.Parse(content) is not null;

    private static async Task<IReadOnlyList<RestoreVersion>> VersionsAsync(
        FakeLoadoutBay bay, SetupSnapshot snapshot, IReadOnlyList<string> paths, SetupCopyStore store, Func<byte[], bool>? readable = null) =>
        (await ListAsync(bay, snapshot, paths, store, readable)).Versions;

    // The versions and the count of saves left out, from one read of the copies.
    private static async Task<RestoreList> ListAsync(
        FakeLoadoutBay bay, SetupSnapshot snapshot, IReadOnlyList<string> paths, SetupCopyStore store, Func<byte[], bool>? readable = null)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await SetupRestore.VersionsAsync(client, snapshot, paths, store, readable ?? OplReads, CancellationToken.None);
    }

    // One save's copies on this PC, as a save keeps them: in one folder named by its time.
    private SetupCopy[] KeepSave(SetupCopyStore store, DateTimeOffset when, params (string Path, byte[] Content)[] files)
    {
        var folder = SetupCopies.SaveFolder(Copies, when);
        return [.. files.Select(file => SetupCopies.Keep(store, folder, file.Path, file.Content, when, consoleKey: null))];
    }

    [Fact]
    public async Task TheVersionsReadWaitsForLoadoutBayAndACancelReadsNothing()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Evening, (CardSettings, Older));
        var turn = new BayTurn();
        var artwork = await turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var asked = bay.Commands.Count;
        using var stop = new CancellationTokenSource();

        var reading = SetupRestore.VersionsInTurnAsync(turn, null, Host, snapshot, [CardSettings], store, OplReads, stop.Token, bay.Port);
        Assert.False(reading.IsCompleted);
        stop.Cancel();

        // Null: stopped before it connected.
        Assert.Null(await reading.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(asked, bay.Commands.Count);

        // Asked again, it waits its turn, then lists as before, and gives the turn back.
        var again = SetupRestore.VersionsInTurnAsync(turn, null, Host, snapshot, [CardSettings], store, OplReads, CancellationToken.None, bay.Port);
        Assert.False(again.IsCompleted);
        artwork.Dispose();
        var list = await again;
        Assert.NotNull(list);
        Assert.Null(turn.Holder);
        var direct = await ListAsync(bay, snapshot, [CardSettings], store);
        Assert.Equal(direct.LeftOut, list.LeftOut);
        Assert.Equal(direct.Versions.Select(version => version.Label), list.Versions.Select(version => version.Label));
        Assert.Equal(2, list.Versions.Count);
    }

    [Fact]
    public async Task TheBackupOnThePs2IsFirstAndTheCopiesFollowNewestFirst()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Before25, (CardSettings, Oldest));
        KeepSave(store, Evening, (CardSettings, Older));
        KeepSave(store, Morning, (CardSettings, Before));

        var versions = await VersionsAsync(bay, snapshot, [CardSettings], store);

        // The last save's copy holds what the backup holds: listed once, as the backup, dated by that save; newest first.
        Assert.Equal(
            ["Before your last change, 27 Nov 2026, 10:42 · on the PS2 and on this PC", "As it was on 26 Nov 2026 at 18:03 · on this PC", "As it was on 25 Nov 2026 at 09:15 · on this PC"],
            versions.Select(version => version.Label));
        Assert.All(versions, version => Assert.NotNull(version.When));
        Assert.Equal([true, false, false], versions.Select(version => version.OnPs2));
        Assert.All(versions, version => Assert.True(version.Enabled));
        Assert.Equal([Before, Older, Oldest], versions.Select(version => Assert.Single(version.Files).Value));
        Assert.All(versions, version => Assert.Equal(CardSettings, Assert.Single(version.Files).Key));
        Assert.Equal("Version", SetupRestore.PickerLabel);

        // Each version shows its copy on this PC: the backup the copy that holds the same, the others their own.
        Assert.All(versions, version => Assert.StartsWith(Copies, version.CopyFile!, StringComparison.Ordinal));
        Assert.Equal([Before, Older, Oldest], versions.Select(version => File.ReadAllBytes(version.CopyFile!)));
    }

    [Fact]
    public async Task ASaveThatWroteBothOplFilesRestoresBoth()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile(DiskSettings, Current).WithFile(DiskSettings + ".bak", Before)
            .WithFile(DiskNetwork, Network).WithFile(DiskNetwork + ".bak", OlderNetwork);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Morning, (DiskSettings, Before), (DiskNetwork, OlderNetwork));

        var versions = await VersionsAsync(bay, snapshot, [DiskSettings, DiskNetwork], store);

        var version = Assert.Single(versions);
        Assert.Equal([DiskSettings, DiskNetwork], version.Files.Keys);
        Assert.Equal([Before, OlderNetwork], version.Files.Values);
    }

    [Fact]
    public async Task AFileWithoutAVersionStaysAsItIs()
    {
        // The newest save changed conf_opl.cfg alone; an older one changed conf_network.cfg, whose backup is that save's.
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile(DiskSettings, Current).WithFile(DiskSettings + ".bak", Before)
            .WithFile(DiskNetwork, Network).WithFile(DiskNetwork + ".bak", OlderNetwork);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Evening, (DiskNetwork, OlderNetwork));
        KeepSave(store, Morning, (DiskSettings, Before));

        var versions = await VersionsAsync(bay, snapshot, [DiskSettings, DiskNetwork], store);

        Assert.Equal(["Before your last change, 27 Nov 2026, 10:42 · on the PS2 and on this PC", "As it was on 26 Nov 2026 at 18:03 · on this PC"], versions.Select(version => version.Label));
        Assert.Equal([DiskSettings], versions[0].Files.Keys);
        Assert.Equal([DiskNetwork], versions[1].Files.Keys);

        // With no save on record, the backup of every file that has one, with no date to show.
        var none = await VersionsAsync(bay, snapshot, [DiskSettings, DiskNetwork], new SetupCopyStore(Path.Combine(_root, "other.sqlite")));
        Assert.Equal([DiskSettings, DiskNetwork], Assert.Single(none).Files.Keys);
        Assert.Equal("Before your last change · on the PS2", none[0].Label);
        Assert.Null(none[0].When);
        Assert.Null(none[0].CopyFile);
    }

    [Fact]
    public async Task TheBackupOfTheLastSaveThatWroteSomethingIsTheDefault()
    {
        // An older save left conf_network.cfg's backup. Then a save of conf_opl.cfg, and one of the network alone that
        // found no room: it kept its copy and wrote nothing, so the last save is the one of conf_opl.cfg.
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile(DiskSettings, Before).WithFile(DiskNetwork, Network).WithFile(DiskNetwork + ".bak", OlderNetwork);
        bay.Guard = (path, confirmed) => path.Contains("conf_", StringComparison.Ordinal) && !confirmed ? (BayWire.StatusCancelled, "OPL keeps its settings in this file.") : (0, string.Empty);
        var store = Store();
        var log = new OperationLog();
        var saved = await SetupSaver.SaveAsync(
            Host, await ReadAsync(bay), new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = Current }, false, false), store, Copies, () => Evening, log, CancellationToken.None, bay.Port);
        bay.PathWriteStatus = path => path == DiskNetwork ? BayWire.StatusNoSpace : 0;
        var full = await SetupSaver.SaveAsync(
            Host, await ReadAsync(bay), new SaveRequest(new Dictionary<string, byte[]?> { [DiskNetwork] = Latin1("eth_mode=0\r\n") }, false, false), store, Copies, () => Morning, log, CancellationToken.None, bay.Port);
        Assert.Equal((SaveOutcome.Saved, SaveOutcome.NoRoom), (saved.Outcome, full.Outcome));

        var versions = await VersionsAsync(bay, await ReadAsync(bay), [DiskSettings, DiskNetwork], store);

        Assert.Equal(
            ["As it was on 27 Nov 2026 at 10:42 · on this PC · the same as the file now", "Before your last change, 26 Nov 2026, 18:03 · on the PS2 and on this PC"],
            versions.Select(version => version.Label));
        Assert.Equal([false, true], versions.Select(version => version.Enabled));
        Assert.Equal([true, false], versions.Select(version => version.SameAsNow));
        Assert.Equal(1, SetupRestore.DefaultChoice(versions));
        Assert.Equal(Before, Assert.Single(versions[1].Files, file => file.Key == DiskSettings).Value);
        Assert.Equal([DiskSettings], versions[1].Files.Keys);
    }

    [Fact]
    public async Task ASaveThatWroteNothingIsntTheLastEvenWhenItsFileChangedSince()
    {
        // A save of conf_opl.cfg, then one of the network alone that found no room; since, OPL rewrote conf_network.cfg
        // on the TV. Its backup is still an older save's, so the last save is the one of conf_opl.cfg.
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile(DiskSettings, Before).WithFile(DiskNetwork, Network).WithFile(DiskNetwork + ".bak", OlderNetwork);
        bay.Guard = (path, confirmed) => path.Contains("conf_", StringComparison.Ordinal) && !confirmed ? (BayWire.StatusCancelled, "OPL keeps its settings in this file.") : (0, string.Empty);
        var store = Store();
        var log = new OperationLog();
        await SetupSaver.SaveAsync(
            Host, await ReadAsync(bay), new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = Current }, false, false), store, Copies, () => Evening, log, CancellationToken.None, bay.Port);
        bay.PathWriteStatus = path => path == DiskNetwork ? BayWire.StatusNoSpace : 0;
        var full = await SetupSaver.SaveAsync(
            Host, await ReadAsync(bay), new SaveRequest(new Dictionary<string, byte[]?> { [DiskNetwork] = Latin1("eth_mode=0\r\n") }, false, false), store, Copies, () => Morning, log, CancellationToken.None, bay.Port);
        Assert.Equal(SaveOutcome.NoRoom, full.Outcome);
        bay.PathWriteStatus = null;
        bay.PathFiles[DiskNetwork] = Latin1("eth_mode=1\r\nsmb_ip=192.168.0.7\r\n");

        var versions = await VersionsAsync(bay, await ReadAsync(bay), [DiskSettings, DiskNetwork], store);

        // Newest first: the copy on this PC the save that wrote nothing kept (the network file changed since), then the
        // backup, which the picker opens on.
        Assert.Equal(["As it was on 27 Nov 2026 at 10:42 · on this PC", "Before your last change, 26 Nov 2026, 18:03 · on the PS2 and on this PC"], versions.Select(version => version.Label));
        Assert.Equal(1, SetupRestore.DefaultChoice(versions));
        Assert.Equal([DiskSettings], versions[1].Files.Keys);
        Assert.Equal(Before, versions[1].Files[DiskSettings]);
    }

    [Fact]
    public async Task ASaveStoppedOnItsSecondFileGoesBackOnlyWhereItWrote()
    {
        // One save of both files wrote conf_opl.cfg and found no room for conf_network.cfg, whose backup is an older
        // save's: going back to before that save is conf_opl.cfg's backup alone.
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile(DiskSettings, Before).WithFile(DiskNetwork, Network).WithFile(DiskNetwork + ".bak", OlderNetwork);
        bay.Guard = (path, confirmed) => path.Contains("conf_", StringComparison.Ordinal) && !confirmed ? (BayWire.StatusCancelled, "OPL keeps its settings in this file.") : (0, string.Empty);
        bay.PathWriteStatus = path => path == DiskNetwork ? BayWire.StatusNoSpace : 0;
        var store = Store();
        var request = new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = Current, [DiskNetwork] = Latin1("eth_mode=0\r\n") }, false, false);
        var result = await SetupSaver.SaveAsync(Host, await ReadAsync(bay), request, store, Copies, () => Morning, new OperationLog(), CancellationToken.None, bay.Port);
        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);

        var versions = await VersionsAsync(bay, await ReadAsync(bay), [DiskSettings, DiskNetwork], store);

        Assert.Equal("Before your last change, 27 Nov 2026, 10:42 · on the PS2", versions[0].Label);
        Assert.Equal([DiskSettings], versions[0].Files.Keys);
    }

    [Fact]
    public async Task AVersionThatWouldLeaveNoWayToStartTheBayIsDisabled()
    {
        // Free HDBoot's menu as the Apps page left it, with Loadout Bay's item; its backup is the menu from before.
        var withBay = MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem);
        var withoutBay = MenuText("Open PS2 Loader|" + OplItem);
        using var bay = new FakeLoadoutBay().WithFile(FreeHdBootCnf + ".bak", Latin1(withoutBay));
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, withBay, hasBak: true)) with { Apps = [BayInApps()] };
        Assert.True(BayWays.Sure(snapshot));
        var store = Store();
        KeepSave(store, Morning, (FreeHdBootCnf, Latin1(MenuText("Loadout Bay|" + BayItem, "Open PS2 Loader|" + OplItem))));

        var versions = await VersionsAsync(bay, snapshot, [FreeHdBootCnf], store, content => MenuFile.Parse(MenuFamily.FreeHdBoot, content).Strict);

        Assert.Equal(
            ["Before your last change · on the PS2 · Loadout Bay could no longer be started", "As it was on 27 Nov 2026 at 10:42 · on this PC"],
            versions.Select(version => version.Label));
        Assert.Equal([false, true], versions.Select(version => version.Enabled));
    }

    [Fact]
    public async Task AVersionLoadoutCantReadSafelyIsDisabled()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", [0x00, 0x01, 0x02]);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Morning, (CardSettings, Before));

        var versions = await VersionsAsync(bay, snapshot, [CardSettings], store);

        Assert.Equal(["Before your last change · on the PS2 · can't be read safely", "As it was on 27 Nov 2026 at 10:42 · on this PC"], versions.Select(version => version.Label));
        Assert.Equal([false, true], versions.Select(version => version.Enabled));
    }

    [Fact]
    public async Task ACopyEditedOnThisPcIsNotListed()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        var edited = KeepSave(store, Morning, (CardSettings, Before))[0];
        KeepSave(store, Evening, (CardSettings, Older));
        File.WriteAllBytes(edited.File, Latin1("app_mode=1\r\nhdd_mode=1\r\n"));

        var list = await ListAsync(bay, snapshot, [CardSettings], store);

        Assert.Equal(["As it was on 26 Nov 2026 at 18:03 · on this PC"], list.Versions.Select(version => version.Label));

        // The question counts the copy left out, so one seen in the folder isn't looked for in vain.
        Assert.Equal(1, list.LeftOut);
        File.Delete(KeepSave(store, Before25, (CardSettings, Oldest))[0].File);
        Assert.Equal(2, (await ListAsync(bay, snapshot, [CardSettings], store)).LeftOut);
        Assert.EndsWith(
            "2 copies on this PC were changed, deleted or can't be opened since, so they aren't listed. Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until it's done.",
            SetupRestore.Question([CardSettings], snapshot, menu: false, leftOut: 2).Body,
            StringComparison.Ordinal);
        Assert.Contains("1 copy on this PC was changed, deleted or can't be opened since, so it isn't listed.", SetupRestore.Question([CardSettings], snapshot, menu: false, leftOut: 1).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoVersionsInTheSameMinuteAreToldApartByTheSideOfTheChange()
    {
        // Two saves at 20:23: the first kept Older and wrote Before, the second kept Before (the backup) and wrote Current.
        var first = new DateTimeOffset(new DateTime(2026, 11, 28, 20, 23, 10, DateTimeKind.Local));
        var second = new DateTimeOffset(new DateTime(2026, 11, 28, 20, 23, 50, DateTimeKind.Local));
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Morning, (CardSettings, Oldest));
        KeepSave(store, first, (CardSettings, Older));
        KeepSave(store, second, (CardSettings, Before));

        var versions = await VersionsAsync(bay, snapshot, [CardSettings], store);

        Assert.Equal(
            ["Just after the change of 28 Nov 2026 at 20:23 · on the PS2 and on this PC", "Just before the change of 28 Nov 2026 at 20:23 · on this PC", "As it was on 27 Nov 2026 at 10:42 · on this PC"],
            versions.Select(version => version.Label));

        // A restore's result says the same side of the change as the label: the default, the backup on the PS2, just after.
        var restored = new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [CardSettings], Replaced = [CardSettings] };
        Assert.Equal(
            "conf_opl.cfg on memory card 1 is back to how it was just after the change of 28 Nov 2026 at 20:23 (the copy on the PS2). OPL uses it the next time it starts. The one it replaced is kept, on the PS2 and on this PC.",
            OplTexts.Restored(restored, versions[SetupRestore.DefaultChoice(versions)]).Detail);
        Assert.Equal(
            "conf_opl.cfg on memory card 1 is back to how it was just before the change of 28 Nov 2026 at 20:23 (the copy on this PC).",
            OplTexts.Back(versions[1]));
        Assert.Equal("conf_opl.cfg on memory card 1 is back to how it was on 27 Nov 2026 at 10:42 (the copy on this PC).", OplTexts.Back(versions[2]));

        // In different minutes, the labels and the results are as before.
        using var apart = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        var other = Store2();
        KeepSave(other, first.AddMinutes(-1), (CardSettings, Older));
        KeepSave(other, second, (CardSettings, Before));
        var apartVersions = await VersionsAsync(apart, await ReadAsync(apart), [CardSettings], other);
        Assert.Equal(
            ["Before your last change, 28 Nov 2026, 20:23 · on the PS2 and on this PC", "As it was on 28 Nov 2026 at 20:22 · on this PC"],
            apartVersions.Select(version => version.Label));
        Assert.Equal(
            ["conf_opl.cfg on memory card 1 is back to how it was before the change of 28 Nov 2026 at 20:23 (the copy on the PS2).", "conf_opl.cfg on memory card 1 is back to how it was on 28 Nov 2026 at 20:22 (the copy on this PC)."],
            apartVersions.Select(OplTexts.Back));
    }

    [Fact]
    public async Task AMenusRestoreSaysTheSameSideOfTheChangeAsItsLabel()
    {
        // Free HDBoot's menu saved twice at 20:23: the first kept the oldest menu, the second the one it wrote (the backup).
        var first = new DateTimeOffset(new DateTime(2026, 11, 28, 20, 23, 10, DateTimeKind.Local));
        var second = new DateTimeOffset(new DateTime(2026, 11, 28, 20, 23, 50, DateTimeKind.Local));
        var now = MenuText("Loadout Bay|" + BayItem, "Open PS2 Loader|" + OplItem);
        var before = MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem);
        var oldest = MenuText("Loadout Bay|" + BayItem);
        using var bay = new FakeLoadoutBay().WithFile(FreeHdBootCnf + ".bak", Latin1(before));
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, now, hasBak: true)) with { Apps = [BayInApps()] };
        var store = Store();
        KeepSave(store, first, (FreeHdBootCnf, Latin1(oldest)));
        KeepSave(store, second, (FreeHdBootCnf, Latin1(before)));
        var menu = Assert.Single(StartupMenus.Of(snapshot).Menus);

        var versions = await VersionsAsync(bay, snapshot, [FreeHdBootCnf], store, content => MenuFile.Parse(MenuFamily.FreeHdBoot, content).Strict);

        Assert.Equal(
            ["Just after the change of 28 Nov 2026 at 20:23 · on the PS2 and on this PC", "Just before the change of 28 Nov 2026 at 20:23 · on this PC"],
            versions.Select(version => version.Label));
        Assert.Equal(
            ("Free HDBoot's previous menu is restored", "FREEHDB.CNF on the hard disk is back to how it was just after the change of 28 Nov 2026 at 20:23 (the copy on the PS2). You'll see it the next time the PS2 starts."),
            MenuTexts.Restored(menu, versions[SetupRestore.DefaultChoice(versions)]));
        Assert.Equal(
            ("Free HDBoot's previous menu is restored", "FREEHDB.CNF on the hard disk is back to how it was just before the change of 28 Nov 2026 at 20:23 (the copy on this PC). You'll see it the next time the PS2 starts."),
            MenuTexts.Restored(menu, versions[1]));
    }

    [Fact]
    public async Task WithUnsavedChangesTheQuestionSaysTheyAreDroppedToo()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        const string Dropped = "Your unsaved changes on this page are dropped too.";

        var body = SetupRestore.Question([CardSettings], snapshot, menu: false, unsaved: true).Body;
        Assert.Contains("Settings changed since then, here or on the TV, go back too. " + Dropped + " The current file is kept", body, StringComparison.Ordinal);
        Assert.DoesNotContain(Dropped, SetupRestore.Question([CardSettings], snapshot, menu: false).Body, StringComparison.Ordinal);

        // Onto no file yet, too.
        using var empty = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true);
        var none = await ReadAsync(empty);
        Assert.Contains(Dropped, SetupRestore.Question([CardSettings], none, menu: false, unsaved: true).Body, StringComparison.Ordinal);

        // The risk line apart, which the dialog shows only for a version that turns a mode off: still a warning, the body without it.
        var apart = SetupRestore.Question([CardSettings], snapshot, menu: false, turnsOff: true, riskApart: true);
        Assert.True(apart.Warn && apart.CancelIsDefault);
        Assert.DoesNotContain(OplTexts.OffRisk, apart.Body, StringComparison.Ordinal);
        Assert.Contains(OplTexts.OffRisk, SetupRestore.Question([CardSettings], snapshot, menu: false, turnsOff: true).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveOneOfWhoseCopiesChangedIsLeftOutWholeAndCounted()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Current).WithFile(DiskNetwork, Network);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        var both = KeepSave(store, Morning, (DiskSettings, Before), (DiskNetwork, OlderNetwork));
        KeepSave(store, Evening, (DiskSettings, Older), (DiskNetwork, OlderNetwork));

        // The 10:42 save's network copy edited on this PC: its settings copy alone would put back half of that save.
        File.AppendAllText(both[1].File, "smb_share=PS2\r\n");
        var list = await ListAsync(bay, snapshot, [DiskSettings, DiskNetwork], store);

        Assert.Equal(["As it was on 26 Nov 2026 at 18:03 · on this PC"], list.Versions.Select(version => version.Label));
        Assert.Equal(2, list.Versions[0].Files.Count);
        Assert.Equal(1, list.LeftOut);

        // Deleted counts alike; one save is one copy left out, whatever the number of its files.
        File.Delete(both[0].File);
        var deleted = await ListAsync(bay, snapshot, [DiskSettings, DiskNetwork], store);
        Assert.Equal(1, deleted.LeftOut);
        Assert.Single(deleted.Versions);
    }

    [Fact]
    public void ACopyThatCantBeOpenedIsNotOfferedUntilItCanBeAgain()
    {
        var store = Store();
        var copy = KeepSave(store, Morning, (CardSettings, Before))[0];

        // Another program holds the file open with no sharing: it can't be read, so it isn't offered.
        using (new FileStream(copy.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(SetupCopies.Restorable(store, CardSettings, null));
        }

        Assert.Single(SetupCopies.Restorable(store, CardSettings, null));
    }

    [Fact]
    public async Task ACopyThatCantBeReadIsLeftOutAndCountedByTheSameRead()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        var held = KeepSave(store, Morning, (CardSettings, Before))[0];
        KeepSave(store, Evening, (CardSettings, Older));

        // The list and its count come from one read of the copies (F33): a copy another program holds open as the list is
        // made is left out of it and counted in the same answer, so the question's note never misses one the list dropped.
        RestoreList list;
        using (new FileStream(held.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            list = await ListAsync(bay, snapshot, [CardSettings], store);
        }

        Assert.Equal(["As it was on 26 Nov 2026 at 18:03 · on this PC"], list.Versions.Select(version => version.Label));
        Assert.Equal(1, list.LeftOut);
        Assert.Contains(
            "1 copy on this PC was changed, deleted or can't be opened since, so it isn't listed.",
            SetupRestore.Question([CardSettings], snapshot, menu: false, leftOut: list.LeftOut).Body,
            StringComparison.Ordinal);

        // Once it can be read again, it is listed and no longer counted.
        var again = await ListAsync(bay, snapshot, [CardSettings], store);
        Assert.Equal(["As it was on 27 Nov 2026 at 10:42 · on this PC", "As it was on 26 Nov 2026 at 18:03 · on this PC"], again.Versions.Select(version => version.Label));
        Assert.Equal(0, again.LeftOut);
    }

    [Fact]
    public void TheLinkShowsAVersionsCopyWhereverItIsElseTheFolderOfCopies()
    {
        var store = Store();
        var copy = KeepSave(store, Morning, (CardSettings, Before))[0];
        var version = new RestoreVersion("As it was on 27 Nov 2026 at 10:42 · on this PC", OnPs2: false, new Dictionary<string, byte[]?> { [CardSettings] = Before }, Enabled: true)
        {
            CopyFile = copy.File,
        };

        Assert.Equal(("Show this copy in its folder", Path.GetFullPath(copy.File), true), SetupRestore.FolderLink(version, Copies));

        // A copy made before the files backups folder was changed is shown where its record says it is.
        Assert.Equal(("Show this copy in its folder", Path.GetFullPath(copy.File), true), SetupRestore.FolderLink(version, Path.Combine(_root, "new folder", "Settings")));

        // The backup on the PS2 without its copy, and a copy gone: the folder itself.
        var folder = (Text: "Open the folder of copies", Path: Path.GetFullPath(Copies), Select: false);
        Assert.Equal(folder, SetupRestore.FolderLink(version with { OnPs2 = true, CopyFile = null }, Copies));
        File.Delete(copy.File);
        Assert.Equal(folder, SetupRestore.FolderLink(version, Copies));

        // No folder of copies: no link.
        Assert.Null(SetupRestore.FolderLink(version, Path.Combine(_root, "none")));
    }

    [Fact]
    public void RestoreIsOfferedWhileABackupOrACopyIsThere()
    {
        var store = Store();
        var withBackup = Snapshot(FileOf(DiskSettings, "app_mode=1\r\n", hasBak: true), FileOf(DiskNetwork, "eth_mode=1\r\n"));
        var without = Snapshot(FileOf(DiskSettings, "app_mode=1\r\n"), FileOf(DiskNetwork, "eth_mode=1\r\n"));

        Assert.True(SetupRestore.Offered(withBackup, [DiskSettings, DiskNetwork], store));
        Assert.False(SetupRestore.Offered(without, [DiskSettings, DiskNetwork], store));

        var copy = KeepSave(store, Morning, (DiskNetwork, Network))[0];
        Assert.True(SetupRestore.Offered(without, [DiskSettings, DiskNetwork], store));
        Assert.False(SetupRestore.Offered(without, [DiskSettings], store));

        // A copy edited on this PC isn't one to go back to.
        File.WriteAllBytes(copy.File, OlderNetwork);
        Assert.False(SetupRestore.Offered(without, [DiskSettings, DiskNetwork], store));
    }

    // ---- Several PS2s ----

    private static readonly string Another = new('b', 64);

    private static readonly SeveralPs2s Several = new(key => key == Another ? "Bedroom" : "another PS2");

    // A save's copies kept from the PS2 with this key, or before Loadout kept one.
    private SetupCopy KeepFrom(SetupCopyStore store, string? key, DateTimeOffset when, string path, byte[] content) =>
        SetupCopies.Keep(store, SetupCopies.SaveFolder(Copies, when), path, content, when, key);

    private static async Task<IReadOnlyList<RestoreVersion>> SeveralAsync(FakeLoadoutBay bay, SetupSnapshot snapshot, SetupCopyStore store)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return (await SetupRestore.VersionsAsync(client, snapshot, [CardSettings], store, OplReads, CancellationToken.None, Several)).Versions;
    }

    // PS2 B's settings were offered on PS2 A as "As it was on 26 Nov 2026 at 18:03", and as the first choice where A had no backup.
    [Fact]
    public async Task AnotherPs2sCopyIsNeverOfferedAsThisOnesOwn()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepFrom(store, Another, Evening, CardSettings, Older);
        Assert.NotNull(snapshot.Info.ConsoleKey);

        Assert.False(SetupRestore.Offered(snapshot, [CardSettings], store));
        Assert.Empty(await VersionsAsync(bay, snapshot, [CardSettings], store));
        Assert.Empty(await SeveralAsync(bay, snapshot, store));

        // Its own beside it: that one alone, and a copy of the other's that is gone from the folder isn't counted as left out.
        KeepFrom(store, snapshot.Info.ConsoleKey, Morning, CardSettings, Before);
        File.Delete(KeepFrom(store, Another, Before25, CardSettings, Oldest).File);
        Assert.True(SetupRestore.Offered(snapshot, [CardSettings], store));
        var list = await ListAsync(bay, snapshot, [CardSettings], store);
        Assert.Equal(("As it was on 27 Nov 2026 at 10:42 · on this PC", false, 0), (Assert.Single(list.Versions).Label, list.Versions[0].InDoubt, list.LeftOut));
    }

    // Two PS2s set up alike: the backup on this one is dated by its own save, never by the other's later one of the same bytes.
    [Fact]
    public async Task TheBackupOnThePs2IsDatedByASaveOfThisPs2()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepFrom(store, snapshot.Info.ConsoleKey, Before25, CardSettings, Before);
        KeepFrom(store, Another, Evening, CardSettings, Before);
        KeepFrom(store, null, Morning, CardSettings, Before);

        Assert.Equal(["Before your last change, 25 Nov 2026, 09:15 · on the PS2 and on this PC"], (await SeveralAsync(bay, snapshot, store)).Select(version => version.Label));
    }

    // A copy from before Loadout kept the key may be either's: it stays listed, says so, and nobody restores it by pressing Restore alone.
    [Fact]
    public async Task ACopyThatMayBeAnotherPs2sSaysSoAndIsNeverTheFirstChoice()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepFrom(store, null, Morning, CardSettings, Older);

        var alone = await SeveralAsync(bay, snapshot, store);
        Assert.Equal(("As it was on 27 Nov 2026 at 10:42 · on this PC · not known which PS2 it's from", true, true), (alone[0].Label, alone[0].InDoubt, alone[0].Enabled));
        Assert.Equal(-1, SetupRestore.DefaultChoice(alone));
        Assert.True(SetupRestore.Offered(snapshot, [CardSettings], store));

        KeepFrom(store, snapshot.Info.ConsoleKey, Evening, CardSettings, Before);
        var both = await SeveralAsync(bay, snapshot, store);
        Assert.Equal([true, false], both.Select(version => version.InDoubt));
        Assert.Equal(1, SetupRestore.DefaultChoice(both));

        // With one PS2 there is nothing to tell apart.
        var one = await VersionsAsync(bay, snapshot, [CardSettings], store);
        Assert.Equal(["As it was on 27 Nov 2026 at 10:42 · on this PC", "As it was on 26 Nov 2026 at 18:03 · on this PC"], one.Select(version => version.Label));
        Assert.Equal((0, false), (SetupRestore.DefaultChoice(one), one[0].InDoubt));
    }

    // Of two with the same bytes this PS2's own is listed, whichever is the newer.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task ThisPs2sOwnCopyIsListedInPlaceOfOneInDoubtWithTheSameBytes(int days)
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepFrom(store, snapshot.Info.ConsoleKey, Evening, CardSettings, Older);
        KeepFrom(store, null, Evening.AddDays(days), CardSettings, Older);

        var version = Assert.Single(await SeveralAsync(bay, snapshot, store));
        Assert.Equal(("As it was on 26 Nov 2026 at 18:03 · on this PC", false), (version.Label, version.InDoubt));
    }

    // Two of one minute keep the words, and so does one that can't be restored, behind its own reason.
    [Fact]
    public async Task TheDoubtStaysInTheOtherWordsOfARow()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepFrom(store, null, Morning, CardSettings, Older);
        KeepFrom(store, snapshot.Info.ConsoleKey, Morning.AddSeconds(20), CardSettings, Oldest);
        KeepFrom(store, null, Evening, CardSettings, Current);

        Assert.Equal(
            [
                "Just after the change of 27 Nov 2026 at 10:42 · on this PC",
                "Just before the change of 27 Nov 2026 at 10:42 · on this PC · not known which PS2 it's from",
                "As it was on 26 Nov 2026 at 18:03 · on this PC · not known which PS2 it's from · the same as the file now",
            ],
            (await SeveralAsync(bay, snapshot, store)).Select(version => version.Label));
    }

    // A PS2 whose Loadout Bay gives no ID can't be told to be the one a copy names.
    [Fact]
    public async Task OnAPs2WithoutAnIdACopySaysWhoseItIs()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var snapshot = await ReadAsync(bay);
        snapshot = snapshot with { Info = snapshot.Info with { ConsoleKey = null } };
        var store = Store();
        KeepFrom(store, Another, Evening, CardSettings, Older);

        var versions = await SeveralAsync(bay, snapshot, store);
        Assert.Equal(["As it was on 26 Nov 2026 at 18:03 · on this PC · from Bedroom"], versions.Select(version => version.Label));
        Assert.Equal(-1, SetupRestore.DefaultChoice(versions));
    }

    [Fact]
    public async Task RestoringKeepsTheReplacedFileAsBackupAndCopy()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        bay.Guard = (path, confirmed) => path.Contains("conf_", StringComparison.Ordinal) && !confirmed ? (BayWire.StatusCancelled, "OPL keeps its settings in this file.") : (0, string.Empty);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        var log = new OperationLog();
        var version = (await VersionsAsync(bay, snapshot, [CardSettings], store))[0];

        var result = await SetupSaver.SaveAsync(Host, snapshot, new SaveRequest(version.Files, false, Restore: true), store, Copies, () => Morning, log, CancellationToken.None, bay.Port);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(Before, bay.PathFiles[CardSettings]);
        Assert.Equal(Current, bay.PathFiles[CardSettings + ".bak"]);
        Assert.Equal(Current, File.ReadAllBytes(Assert.Single(store.For(CardSettings)).File));
        Assert.Equal(["Restored conf_opl.cfg on memory card 1."], log.Recent);

        // So the same way switches back: the backup and its copy on this PC hold the same, listed once.
        var again = await VersionsAsync(bay, await ReadAsync(bay), [CardSettings], store);
        Assert.Equal(["Before your last change, 27 Nov 2026, 10:42 · on the PS2 and on this PC"], again.Select(each => each.Label));
        Assert.Equal(Current, Assert.Single(again).Files[CardSettings]);
    }

    [Fact]
    public async Task EachVersionIsListedOnceAndNotTheOneOnThePs2Now()
    {
        // The backup is the newest copy; an older copy holds what the PS2 has now; two older saves kept the same file.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current).WithFile(CardSettings + ".bak", Before);
        var snapshot = await ReadAsync(bay);
        var store = Store();
        KeepSave(store, Before25.AddHours(-2), (CardSettings, Older));
        KeepSave(store, Before25, (CardSettings, Older));
        KeepSave(store, Evening, (CardSettings, Current));
        KeepSave(store, Morning, (CardSettings, Before));

        var versions = await VersionsAsync(bay, snapshot, [CardSettings], store);

        // The first of each kept, in the picker's order: on the PS2 before this PC, newer before older; the one that holds
        // what the PS2 has now listed, but disabled, with its reason.
        Assert.Equal(
            ["Before your last change, 27 Nov 2026, 10:42 · on the PS2 and on this PC", "As it was on 26 Nov 2026 at 18:03 · on this PC · the same as the file now", "As it was on 25 Nov 2026 at 09:15 · on this PC"],
            versions.Select(version => version.Label));
        Assert.Equal([Before, Current, Older], versions.Select(version => version.Files[CardSettings]));
        Assert.Equal([true, false, true], versions.Select(version => version.Enabled));

        // A version of two files counts as one only with both the same; one holding what the PS2 has now, both, is disabled.
        using var disk = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Current).WithFile(DiskNetwork, Network);
        var two = await ReadAsync(disk);
        var copies = new SetupCopyStore(Path.Combine(_root, "two.sqlite"));
        KeepSave(copies, Before25, (DiskSettings, Current), (DiskNetwork, OlderNetwork));
        KeepSave(copies, Evening, (DiskSettings, Current), (DiskNetwork, Network));
        KeepSave(copies, Morning, (DiskSettings, Current));
        Assert.Equal(
            ["As it was on 27 Nov 2026 at 10:42 · on this PC · the same as the file now", "As it was on 26 Nov 2026 at 18:03 · on this PC · the same as the files now", "As it was on 25 Nov 2026 at 09:15 · on this PC"],
            (await VersionsAsync(disk, two, [DiskSettings, DiskNetwork], copies)).Select(version => version.Label));

        // Only one the same as now: listed, disabled, so the picker says why nothing can be restored.
        var same = new SetupCopyStore(Path.Combine(_root, "same.sqlite"));
        KeepSave(same, Morning, (CardSettings, Current));
        using var plain = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Current);
        var only = Assert.Single(await VersionsAsync(plain, await ReadAsync(plain), [CardSettings], same));
        Assert.Equal(("As it was on 27 Nov 2026 at 10:42 · on this PC · the same as the file now", false, true), (only.Label, only.Enabled, only.SameAsNow));
    }

    [Fact]
    public async Task ABackupThatCantBeReadIsToldInPlainWords()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Current).WithFile(DiskSettings + ".bak", Before);
        var snapshot = await ReadAsync(bay);
        bay.PathReadStatus = path => path.EndsWith(".bak", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => VersionsAsync(bay, snapshot, [DiskSettings], Store()));

        Assert.Equal(BayWire.StatusIo, failure.Status);
        Assert.DoesNotContain(".bak", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hdd0:", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("conf_opl.cfg", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheQuestionsNameTheFilesThatGoBack()
    {
        // Every file there now, as the read found it.
        var there = Snapshot(
            FileOf(DiskSettings, "app_mode=2\r\n"),
            FileOf(DiskNetwork, "eth_mode=1\r\n"),
            FileOf(CardSettings, "app_mode=2\r\n"),
            FileOf(FreeHdBootCnf, "OSDSYS_menu=1\r\n"),
            FileOf("mass0:/FREEMCB.CNF", "OSDSYS_menu=1\r\n"),
            FileOf("mc0:/SYS-CONF/FREEMCB.CNF", "OSDSYS_menu=1\r\n"));
        var both = SetupRestore.Question([DiskSettings, DiskNetwork], there, menu: false);
        Assert.Equal(
            ("Restore previous settings",
                "conf_opl.cfg and conf_network.cfg on the hard disk go back to the version you choose. Settings changed since then, here or on the TV, go back too. The current files are kept on the PS2 and on this PC, so you can switch back the same way.",
                "_Restore", "Cancel", false, false),
            (both.Title, both.Body, both.Confirm, both.Cancel, both.Warn, both.CancelIsDefault));
        Assert.Empty(both.Items);

        Assert.Equal(
            "conf_network.cfg on the hard disk goes back to the version you choose. Settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way.",
            SetupRestore.Question([DiskNetwork], there, menu: false).Body);

        // A file that goes back to a memory card: the design's card sentence.
        Assert.Equal(
            "conf_opl.cfg on memory card 1 goes back to the version you choose. Settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way. Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until it's done.",
            SetupRestore.Question([CardSettings], there, menu: false).Body);

        // A menu: a warning with Cancel the default, as the menu's Save, which says its risk in one line.
        var menu = SetupRestore.Question([FreeHdBootCnf], there, menu: true);
        Assert.Equal(
            ("Restore previous menu",
                "FREEHDB.CNF on the hard disk goes back to the version you choose. The PS2 reads it when it starts, so choose a version you know works. Items and settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way.",
                "_Restore", "Cancel", true, true),
            (menu.Title, menu.Body, menu.Confirm, menu.Cancel, menu.Warn, menu.CancelIsDefault));

        // Save writes both: the one name, with both places, and the card sentence.
        Assert.Equal(
            "FREEMCB.CNF on the USB stick and on memory card 1 go back to the version you choose. The PS2 reads them when it starts, so choose a version you know works. Items and settings changed since then, here or on the TV, go back too. The current files are kept on the PS2 and on this PC, so you can switch back the same way. Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until it's done.",
            SetupRestore.Question(["mass0:/FREEMCB.CNF", "mc0:/SYS-CONF/FREEMCB.CNF"], there, menu: true).Body);
        // An OPL version that turns a start mode Off: Save's warning style, Cancel the default, with its risk line.
        var off = SetupRestore.Question([CardSettings], there, menu: false, turnsOff: true);
        Assert.Equal(("Restore previous settings", true, true), (off.Title, off.Warn, off.CancelIsDefault));
        Assert.Equal(
            "conf_opl.cfg on memory card 1 goes back to the version you choose. A start mode turned off hides its games or apps in OPL until you turn it on again. Settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way. Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until it's done.",
            off.Body);
    }

    [Fact]
    public void TheQuestionSaysACurrentFileIsKeptOnlyWhenOneIsThere()
    {
        // No settings file on memory card 1 yet ("None yet"), and copies on this PC of the one the tab would make: it says
        // where Loadout makes it, with OPL's icon in a new OPL folder.
        var none = Snapshot();
        Assert.Equal(
            "Loadout makes conf_opl.cfg from the version you choose, in an OPL folder on memory card 1 with OPL's icon. Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until it's done.",
            SetupRestore.Question([CardSettings], none, menu: false).Body);
        Assert.Equal(
            "Loadout makes conf_opl.cfg from the version you choose, in the OPL folder on memory card 1. Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until it's done.",
            SetupRestore.Question([CardSettings], none with { Card1 = true, Card1HasOplFolder = true }, menu: false).Body);
        Assert.Equal(
            "Loadout makes conf_opl.cfg and conf_network.cfg from the version you choose, on the hard disk, in OPL's partition.",
            SetupRestore.Question([DiskSettings, DiskNetwork], none, menu: false).Body);

        // Of two files, the one there now is kept, the other is made.
        var one = Snapshot(FileOf(DiskSettings, "app_mode=2\r\n"));
        Assert.Equal(
            "conf_opl.cfg and conf_network.cfg on the hard disk go back to the version you choose. Settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way.",
            SetupRestore.Question([DiskSettings, DiskNetwork], one, menu: false).Body);

        // A menu's file gone since a save cut short, treated alike.
        Assert.Equal(
            "FREEHDB.CNF on the hard disk goes back to the version you choose. The PS2 reads it when it starts, so choose a version you know works. Items and settings changed since then, here or on the TV, go back too.",
            SetupRestore.Question([FreeHdBootCnf], none, menu: true).Body);
    }
}
