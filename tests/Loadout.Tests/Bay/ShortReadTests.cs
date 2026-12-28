using System.Security.Cryptography;
using System.Text;
using Loadout.Apps;
using Loadout.Core;
using Loadout.Library;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Bay;

/// <summary>
/// The files that aren't saves, on a device with a read fault. Loadout Bay gives such a file
/// short with no error (fileXio hides the driver's failure), so one that reads less far than its folder lists it is read once
/// more, and short again it is the PS2's error, never the file: no app, menu, settings file or backup is written from a part
/// of it, and nothing goes by what such a part lacks. A saves' file is CardReadFaultTests'.
/// </summary>
public sealed class ShortReadTests : IDisposable
{
    private const string Nhddl = SetupScenes.Apps + "/NHDDL";

    private const string BayElf = SetupScenes.Apps + "/Loadout-Bay/loadout-bay.elf";

    private const string CardMenu = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string StickMenu = "mass0:/PS2BBL/CONFIG.INI";

    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    private const string StickSettings = "mass0:/conf_opl.cfg";

    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskError = "The PS2's hard disk driver reported an error.";

    private const string CardError = "The PS2's memory card driver reported an error with memory card 1.";

    private const string StickError = "The PS2's USB stick gave an error. Check that it's pushed in well, then try again.";

    // A menu with something after its first 100 bytes.
    private const string Menu =
        "CNF_version = 1\nname_OSDSYS_ITEM_1 = Open PS2 Loader\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n" +
        "name_OSDSYS_ITEM_2 = Browser\npath1_OSDSYS_ITEM_2 = mc?:/BOOT/BOOT.ELF\nOSDSYS_video_mode = AUTO\n";

    private static readonly DateTimeOffset Morning = new(new DateTime(2026, 11, 27, 10, 42, 5, DateTimeKind.Local));

    private static readonly byte[] Old = Latin1("app_mode=1\r\nhdd_mode=0\r\nusb_mode=2\r\n");

    private static readonly byte[] New = Latin1("app_mode=2\r\nhdd_mode=0\r\nusb_mode=2\r\n");

    private static readonly DiscId Rtcw = DiscId.TryParse("SLUS-20297", out var id) ? id : default;

    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    private const string RtcwSettings = "SLUS_202.97.cfg";

    private static readonly byte[] RtcwText = "Title=Return to Castle Ravensworth\r\n$DMA=3\r\n$VMC_0=SLUS_202.97_0\r\n"u8.ToArray();

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-short-read-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private SetupCopyStore Store() => new(Path.Combine(_root, "data", "loadout.sqlite"));

    private Task<SetupSnapshot> ReadAsync(FakeLoadoutBay bay) => SetupScenes.ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "hashes.sqlite")));

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync(Host, bay.Port);

    private static Dictionary<string, byte[]> Files(FakeLoadoutBay bay) => bay.PathFiles.ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);

    // ---- The Apps page's Restore ----

    [Theory]
    [InlineData("nhddl.elf.bak", 1)]
    [InlineData("nhddl.elf.bak", int.MaxValue)]
    [InlineData("neutrino/neutrino.elf.bak", 1)]
    [InlineData("neutrino/neutrino.elf.bak", int.MaxValue)]
    public async Task AnAppsPreviousVersionThatReadsShortIsNotPutBack(string file, int times)
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", SetupScenes.Apps, Nhddl, Nhddl + "/neutrino"]);
        bay.PathFiles[Nhddl + "/nhddl.elf"] = AppFixtures.Elf(300_000, 1);
        bay.PathFiles[Nhddl + "/nhddl.elf.bak"] = AppFixtures.Elf(200_000, 2);
        bay.PathFiles[Nhddl + "/neutrino/neutrino.elf"] = AppFixtures.Elf(90_000, 3);
        bay.PathFiles[Nhddl + "/neutrino/neutrino.elf.bak"] = AppFixtures.Elf(80_000, 4);
        bay.PathFiles[Nhddl + "/neutrino/a.irx"] = AppFixtures.Elf(4_000, 5);
        bay.PathFiles[Nhddl + "/neutrino/a.irx.bak"] = AppFixtures.Elf(5_000, 6);
        bay.PathFiles[Nhddl + "/title.cfg"] = Encoding.ASCII.GetBytes("title=NHDDL\nboot=nhddl.elf\n");
        var before = Files(bay);
        using var client = await ConnectAsync(bay);
        var app = new PsApp("NHDDL", "NHDDL", "nhddl.elf", 20_000, new string('d', 64), KnownApps.Nhddl, null, true, false, []) { Path = Nhddl };
        bay.FailReads(Nhddl + "/" + file, 70_000, times);

        var restoring = AppInstaller.RestoreAsync(client, app, true, CancellationToken.None);

        if (times == 1)
        {
            await restoring;
            Assert.All(["/nhddl.elf", "/neutrino/neutrino.elf", "/neutrino/a.irx"], path => Assert.Equal(before[Nhddl + path + ".bak"], bay.PathFiles[Nhddl + path]));
            return;
        }

        // Nothing of the app is changed, also not the files before that one: a whole app stays, and its whole previous version.
        var failed = await Assert.ThrowsAsync<LoadoutBayException>(() => restoring);
        Assert.Equal((BayWire.StatusIo, DiskError), (failed.Status, failed.Message));
        Assert.Equal(before, Files(bay));
    }

    // ---- Adding Loadout Bay to a launcher's menu ----

    [Theory]
    [InlineData(FreeHdBootCnf, 1, DiskError)]
    [InlineData(FreeHdBootCnf, int.MaxValue, DiskError)]
    [InlineData(CardMenu, int.MaxValue, CardError)]
    public async Task AMenuThatReadsShortIsNotWrittenBackWithoutItsEnd(string path, int times, string error)
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithLauncher("fmcb", path, Latin1(Menu)).WithFile(BayElf, AppFixtures.Elf(4000, 1));
        var before = Files(bay);
        using var client = await ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        var store = Store();
        bay.FailReads(path, 100, times);

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, Path.Combine(_root, "Settings"), Host);

        Assert.Equal(times == 1, result.Added);
        if (times == 1)
        {
            Assert.StartsWith(Menu, Encoding.Latin1.GetString(bay.PathFiles[path]), StringComparison.Ordinal);
            Assert.Equal(Latin1(Menu), File.ReadAllBytes(Assert.Single(store.For(path)).File));
            return;
        }

        Assert.Equal(error, result.Reason);
        Assert.Equal(before, Files(bay));
        Assert.Empty(store.For(path));

        // Nor is it judged by the part: what the page says it would add, and whether the menu starts Loadout Bay already.
        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        Assert.Equal((BayEntryState.CantAdd, true), (plan.State, Assert.Single(plan.Spots).Blocks));
        bay.PathFiles[path] = Latin1(Menu + "name_OSDSYS_ITEM_3 = Loadout Bay\npath1_OSDSYS_ITEM_3 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\n");
        bay.FailReads(path, 100, times: 1);
        Assert.True(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
    }

    // The stick's FAT finds a file by its name in any case, so a launcher's menu may be listed in another case than its path names
    // it: it is held to the size of that listing all the same.
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task AStickFileListedInAnotherCaseIsNeverReadShortEither(int times)
    {
        const string Named = "mass0:/PS2BBL/config.ini";
        using var bay = new FakeLoadoutBay().WithFile(StickMenu, Latin1(Menu));
        using var client = await ConnectAsync(bay);
        bay.FailReads(Named, 100, times);

        var reading = WholeFile.ReadAsync(client, Named, CancellationToken.None);

        if (times == 1)
        {
            Assert.Equal(Latin1(Menu), await reading);
            return;
        }

        var failed = await Assert.ThrowsAsync<LoadoutBayException>(() => reading);
        Assert.Equal((BayWire.StatusIo, StickError), (failed.Status, failed.Message));
    }

    // ---- A game's OPL settings, on the hard disk ----

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, int.MaxValue)]
    [InlineData(40, int.MaxValue)]
    public async Task AGamesOplSettingsThatReadShortAreNeitherShownNorSaved(int at, int times)
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, RtcwSettings)] = RtcwText;
        bay.FailReads("Cfg/" + RtcwSettings, at, times);

        if (times == 1)
        {
            var saved = await BayGameChanges.SaveSettingsAsync(bay.Listed, Host, Rtcw, 0x01, 3, bay.Port);
            Assert.Equal((1, 3), (saved.CompatibilityModes, saved.Dma));
            Assert.StartsWith(Encoding.Latin1.GetString(RtcwText), Encoding.Latin1.GetString(bay.Files[(BayFolder.Cfg, RtcwSettings)]), StringComparison.Ordinal);
            return;
        }

        Assert.Equal(DiskError, (await Assert.ThrowsAsync<LoadoutBayException>(() => BayGameChanges.ReadSettingsAsync(bay.Listed, Host, Rtcw, bay.Port))).Message);
        Assert.Equal(DiskError, (await Assert.ThrowsAsync<LoadoutBayException>(() => BayGameChanges.SaveSettingsAsync(bay.Listed, Host, Rtcw, 0x01, 3, bay.Port))).Message);
        Assert.Equal(DiskError, (await Assert.ThrowsAsync<LoadoutBayException>(() => BayGameChanges.SaveSettingsAsync(bay.Listed, Host, Rtcw, 0, OplGameSettings.DefaultDma, bay.Port))).Message);
        Assert.Equal(RtcwText, bay.Files[(BayFolder.Cfg, RtcwSettings)]);
    }

    // The game's memory card: its settings read short name none, so Install would give it another one, and the library and the
    // Memory cards tab would say it has none.
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task AGamesMemoryCardIsNeverJudgedByAPartOfItsSettings(int times)
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, RtcwSettings)] = RtcwText;
        bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")] = new byte[64];
        using var client = await ConnectAsync(bay);
        void Fail() => bay.FailReads("Cfg/" + RtcwSettings, 40, times);
        var row = new InstalledGameRow("PP.SLUS-20297..RTCW", "Return to Castle Ravensworth", "SLUS-20297", 0, 0x40, 4, 0x14, 0x200000);
        var given = new MemoryCardPlan("SLUS-20297", "OTHER_0", MemoryCardState.None, null);

        Fail();
        var plan = () => BayMemoryCards.PlanAsync(client, [Rtcw]);
        if (times == 1)
        {
            Assert.Equal(MemoryCardState.SettingsNameACard, Assert.Single(await plan()).State);
            Fail();
            Assert.Equal("SLUS_202.97_0", (await BayMemoryCards.ReadStatusAsync(client, [row]))["SLUS-20297"].Cards.Card);
            Fail();
            await BayMemoryCards.GiveCardAsync(client, given, 8, replaceExisting: false, new HashSet<string>(), Morning);
            Assert.Equal(RtcwText, bay.Files[(BayFolder.Cfg, RtcwSettings)]);
            return;
        }

        Assert.Equal(DiskError, (await Assert.ThrowsAsync<LoadoutBayException>(plan)).Message);

        // What is only shown leaves that one game out: the others' cards are known all the same.
        const string OtherSettings = "SLUS_210.05.cfg";
        bay.Files[(BayFolder.Cfg, OtherSettings)] = "$VMC_0=SLUS_202.97_0\r\n"u8.ToArray();
        var other = new InstalledGameRow("PP.SLUS-21005..TEST", "Loadout test game", "SLUS-21005", 0, 0x40, 4, 0x14, 0x400000);
        var shown = await BayMemoryCards.ReadStatusAsync(client, [row, other]);
        Assert.Equal("SLUS_202.97_0", Assert.Single(shown).Value.Cards.Card);
        Assert.Equal("SLUS-21005", Assert.Single(shown).Key);
        Assert.Equal(DiskError, (await Assert.ThrowsAsync<LoadoutBayException>(() => BayMemoryCards.GiveCardAsync(client, given, 8, replaceExisting: false, new HashSet<string>(), Morning))).Message);
        Assert.Equal(RtcwText, bay.Files[(BayFolder.Cfg, RtcwSettings)]);
    }

    // ---- PS2 Setup ----

    private static FakeLoadoutBay SettingsAt(string path) => new FakeLoadoutBay().WithHardDisk().WithFile(path, Old);

    // Its read: a settings file that stays short is one the PS2 can't read, with the device's words, never shown as its part.
    [Theory]
    [InlineData(CardSettings, 1, null)]
    [InlineData(CardSettings, int.MaxValue, CardError)]
    [InlineData(DiskSettings, int.MaxValue, DiskError)]
    [InlineData(StickSettings, int.MaxValue, StickError)]
    public async Task ASettingsFileThatReadsShortIsOneThePs2CantRead(string path, int times, string? error)
    {
        using var bay = SettingsAt(path);
        bay.FailReads(path, 14, times);

        var file = (await ReadAsync(bay)).File(path);

        Assert.Equal(error, file.Error);
        Assert.Equal(error is null ? Old : null, file.Content);
    }

    // Its save: the file goes to this PC whole before it is replaced, and is compared whole with what the page read.
    [Theory]
    [InlineData(CardSettings, 1, null)]
    [InlineData(CardSettings, int.MaxValue, CardError)]
    [InlineData(DiskSettings, int.MaxValue, DiskError)]
    public async Task ASettingsFileThatReadsShortIsNotSavedOver(string path, int times, string? error)
    {
        using var bay = SettingsAt(path);
        var read = await ReadAsync(bay);
        var before = Files(bay);
        var store = Store();
        bay.FailReads(path, 14, times);

        var result = await SaveAsync(bay, read, path, store);

        Assert.Equal((error is null ? SaveOutcome.Saved : SaveOutcome.Failed, error ?? string.Empty), (result.Outcome, result.Detail));
        if (error is null)
        {
            Assert.Equal(Old, File.ReadAllBytes(Assert.Single(store.For(path)).File));
            Assert.Equal(New, bay.PathFiles[path]);
            Assert.Equal(Old, bay.PathFiles[path + ".bak"]);
            return;
        }

        Assert.Equal(before, Files(bay));
        Assert.Empty(store.For(path));
    }

    // The file saved, read back short once, is as it was sent.
    [Fact]
    public async Task ASavedFileIsReadBackAgainWhenItReadsShort()
    {
        using var bay = SettingsAt(CardSettings);
        var read = await ReadAsync(bay);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathCommit && path == CardSettings)
            {
                bay.FailReads(CardSettings, 14, times: 1);
            }
        };

        var result = await SaveAsync(bay, read, CardSettings, Store());

        Assert.Equal((SaveOutcome.Saved, string.Empty), (result.Outcome, result.Detail));
    }

    // Restore's list: the PS2's own backup whole, or none of it.
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task ABackupOnThePs2ThatReadsShortIsNotOfferedToRestore(int times)
    {
        using var bay = SettingsAt(DiskSettings).WithFile(DiskSettings + ".bak", New);
        var snapshot = await ReadAsync(bay);
        using var client = await ConnectAsync(bay);
        bay.FailReads(DiskSettings + ".bak", 14, times);

        var list = () => SetupRestore.VersionsAsync(client, snapshot, [DiskSettings], Store(), content => OplConfigText.Parse(content) is not null, CancellationToken.None);

        if (times == 1)
        {
            Assert.Equal(New, Assert.Single((await list()).Versions).Files[DiskSettings]);
            return;
        }

        Assert.Equal(
            "Loadout Bay couldn't read the conf_opl.cfg kept on the PS2 from before your last save. " + DiskError,
            (await Assert.ThrowsAsync<LoadoutBayException>(list)).Message);
    }

    // A save whose note is still there (the link went after the write): the file whole on the PS2 and read short once isn't one
    // cut short; and a backup that reads short is never what is put back.
    [Fact]
    public async Task AFileSavedWholeThatReadsShortOnceIsntTakenForOneCutShort()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(CardSettings, New).WithFile(CardSettings + ".bak", Old);
        var store = Store();
        Noted(store);
        bay.FailReads(CardSettings, 12, times: 1);
        using var client = await ConnectAsync(bay);

        Assert.Empty(await CutShort.CheckAsync(client, Host, store, CancellationToken.None));
        Assert.Empty(store.Pending(Host));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task AFileCutShortIsNeverPutRightFromAPartOfItsBackup(int times)
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(CardSettings, New[..12]).WithFile(CardSettings + ".bak", Old);
        var store = Store();
        Noted(store);
        bay.FailReads(CardSettings + ".bak", 12, times);
        using var client = await ConnectAsync(bay);

        var found = await CutShort.CheckAsync(client, Host, store, CancellationToken.None);

        Assert.Equal(times == 1 ? [Old] : [], found.Select(find => find.Restore[CardSettings]!));
    }

    private static void Noted(SetupCopyStore store) =>
        store.Note(new PendingWrite(Host, CardSettings, New.LongLength, Convert.ToHexStringLower(SHA256.HashData(New)), Morning));

    private Task<SaveResult> SaveAsync(FakeLoadoutBay bay, SetupSnapshot read, string path, SetupCopyStore store) => SetupSaver.SaveAsync(
        Host,
        read,
        new SaveRequest(new Dictionary<string, byte[]?> { [path] = New }, NewCardFolder: false, Restore: false),
        store,
        Path.Combine(_root, "Settings"),
        () => Morning,
        new OperationLog(),
        CancellationToken.None,
        bay.Port);
}
