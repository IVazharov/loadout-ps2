using Loadout.Apps;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>
/// The ways to start Loadout Bay asked of the PS2 right before a change (<see cref="BayFilesNow"/>), with an OPL that can't be looked at: it stops
/// a change only where a launcher names it, or may.
/// </summary>
public sealed class BayFilesNowTests : IDisposable
{
    private const string Old = SetupScenes.Apps + "/OLD/OPNPS2LD.ELF";
    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";
    private const string BayItem = "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    private const string OldItem = "OPL|hdd0:+OPL:pfs:/APPS/OLD/OPNPS2LD.ELF";
    private const string Other = "Browser|mc?:/BOOT/BOOT.ELF";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-tests-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Loadout Bay in OPL's Apps tab, which is on, beside a second OPL there; and what Free HDBoot's menu starts.
    private static FakeLoadoutBay Scene(params string[] items)
    {
        var bay = OwnersFreeHdBoot()
            .WithFile(SetupScenes.Apps + "/OLD/title.cfg", Latin1("title=Old OPL\nboot=OPNPS2LD.ELF\n"))
            .WithFile(Old, AppFixtures.Elf(6000, 73))
            .WithFile("hdd0:+OPL/conf_opl.cfg", Latin1("app_mode=1\r\n"));
        bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText(items));
        return bay;
    }

    private static void CantBeLookedAt(FakeLoadoutBay bay, string path) => bay.PathTreeStatus = each => each == path ? BayWire.StatusIo : 0;

    private Task<SetupSnapshot> ReadAsync(FakeLoadoutBay bay) => SetupScenes.ReadAsync(bay, new LoaderFileStore(TestDatabase.At(Path.Combine(_root, "hashes.sqlite"))));

    private static async Task<SetupSnapshot> AskAsync(FakeLoadoutBay bay, SetupSnapshot read, params string[] paths)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await BayFilesNow.AskAsync(client, read, paths, CancellationToken.None);
    }

    private async Task<SaveResult> SaveMenuAsync(FakeLoadoutBay bay, SetupSnapshot read, params string[] items) => await SetupSaver.SaveAsync(
        Host, read, new SaveRequest(new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Latin1(MenuText(items)) }, NewCardFolder: false, Restore: false),
        new SetupCopyStore(TestDatabase.At(Path.Combine(_root, "copies.sqlite"))), Path.Combine(_root, "PS2 Files", "Settings"), () => DateTimeOffset.Now, new OperationLog(), CancellationToken.None, bay.Port);

    // Nothing starts it: a save, and a delete of what is beside it, go on.
    [Fact]
    public async Task AnUnusedOplThatCantBeLookedAtStopsNothing()
    {
        using var bay = Scene(BayItem, Other);
        var read = await ReadAsync(bay);
        Assert.Contains(read.Apps, app => app.Path == SetupScenes.Apps + "/OLD");
        CantBeLookedAt(bay, Old);

        await AskAsync(bay, read, SetupScenes.Apps + "/HDLGameInstaller");
        var saved = await SaveMenuAsync(bay, read, BayItem);

        Assert.Equal((SaveOutcome.Saved, ""), (saved.Outcome, saved.Detail));

        // The last way is judged as ever.
        Assert.Equal((SaveOutcome.Refused, SetupSaver.NoWayLeft), await SaveMenuAsync(bay, await ReadAsync(bay), Other) is var refused ? (refused.Outcome, refused.Detail) : default);
        Assert.True(BayWays.Removing(await AskAsync(bay, await ReadAsync(bay), SetupScenes.Apps + "/Loadout-Bay"), [SetupScenes.Apps + "/Loadout-Bay"]).Refused);
    }

    // A menu that is saved to start it alone would have no way anybody is sure of.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWayThroughItIsNeverSure(bool damaged)
    {
        using var bay = Scene(BayItem, Other);
        var read = await ReadAsync(bay);
        if (damaged)
        {
            CantBeLookedAt(bay, Old);
        }

        var saved = await SaveMenuAsync(bay, read, OldItem);

        Assert.Equal(damaged ? (SaveOutcome.Refused, SetupSaver.NoWayLeft) : (SaveOutcome.Saved, ""), (saved.Outcome, saved.Detail));
    }

    // One a launcher names stops the change, as before: by its menu, in another case, by a button, or as CONSOLE_INFO tells it; and one that a
    // launcher's file may name that can't be read.
    [Theory]
    [InlineData("item")]
    [InlineData("case")]
    [InlineData("button")]
    [InlineData("launch")]
    [InlineData("launch_by")]
    [InlineData("unread")]
    [InlineData("unparsed")]
    public async Task OneALauncherNamesStopsTheChange(string how)
    {
        using var bay = how switch
        {
            "item" => Scene(BayItem, OldItem),
            "case" => Scene(BayItem, "OPL|hdd0:+OPL:pfs:/apps/Old/opnps2ld.elf"),
            _ => Scene(BayItem),
        };
        switch (how)
        {
            case "button":
                bay.WithLauncher("ps2bbl", "hdd0:__sysconf/PS2BBL/CONFIG.INI", Latin1("LK_TRIANGLE_E1 = $RUNKELF:hdd0:+OPL:pfs:/APPS/OLD/OPNPS2LD.ELF\r\n"));
                break;
            case "launch":
                bay.ConsoleInfo += "launch=" + Old + "\n";
                break;
            case "launch_by":
                bay.ConsoleInfo += "launch_by=" + Card1Fmcb + "|" + Old + "\n";
                break;
            case "unread":
                bay.WithLauncher("fmcb", Card1Fmcb, Latin1(MenuText(OldItem)));
                bay.PathReadStatus = path => path == Card1Fmcb ? BayWire.StatusIo : 0;
                break;
            case "unparsed":
                bay.ConsoleInfo = bay.ConsoleInfo.Replace("config_unparsed=0", "config_unparsed=1", StringComparison.Ordinal);
                break;
        }

        var read = await ReadAsync(bay);
        CantBeLookedAt(bay, Old);

        var error = await Assert.ThrowsAsync<WayNotSeenException>(() => AskAsync(bay, read, SetupScenes.Apps + "/HDLGameInstaller"));

        Assert.StartsWith("Loadout couldn't check OPNPS2LD.ELF, which starts Loadout Bay: ", error.Message, StringComparison.Ordinal);
    }

    // Loadout Bay's own files stop it whatever names them.
    [Theory]
    [InlineData("loadout-bay.elf")]
    [InlineData("title.cfg")]
    public async Task LoadoutBaysOwnFilesStopItStill(string file)
    {
        using var bay = Scene(Other);
        var read = await ReadAsync(bay);
        CantBeLookedAt(bay, SetupScenes.Apps + "/Loadout-Bay/" + file);
        await Assert.ThrowsAsync<WayNotSeenException>(() => AskAsync(bay, read, SetupScenes.Apps + "/HDLGameInstaller"));
    }

    // The files are found in any case, also once one couldn't be read again.
    [Fact]
    public async Task ThePs2sFilesAreFoundInAnyCase()
    {
        using var bay = Scene(BayItem).WithLauncher("fmcb", Card1Fmcb, Latin1(MenuText(BayItem)));
        var read = await ReadAsync(bay);
        bay.PathReadStatus = path => path == Card1Fmcb ? BayWire.StatusIo : 0;

        var now = await AskAsync(bay, read, SetupScenes.Apps + "/HDLGameInstaller");

        Assert.NotNull(now.File(Card1Fmcb).Error);
        Assert.All(now.Files.Keys, path => Assert.Same(now.File(path), now.File(path.ToLowerInvariant())));
    }

    // ---- Another copy of Loadout Bay that a menu names ----

    // The menu's first path is in OPL's partition, past 128 GiB, where its launcher wasn't seen to start anything; its second is the same file in
    // the partition OPL left.
    private static FakeLoadoutBay TwoCopies()
    {
        const string New = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
        var menu = "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = " + New + "\r\npath2_OSDSYS_ITEM_1 = " + New.Replace("+OPL", "+OLD", StringComparison.Ordinal) + "\r\n";
        return new FakeLoadoutBay
        {
            ConsoleInfo = LaunchersInfo("0") + "config_unparsed=0\nopl_move=ended|move|+OLD|+OPL|1024|2026-12-24|done|0|0|0|5c1e9a02\nopl_left=+OLD|2026-12-24\n"
                + "opl_at=+OPL|268435457|270532609\nopl_at=+OLD|262144|524288\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n",
        }.WithHardDisk().WithLauncher("fmcb", FreeHdBootCnf, Latin1(menu))
            .WithFile("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", Latin1("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"))
            .WithFile("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", AppFixtures.Elf(3000, 72))
            .WithFile(OldCopy, AppFixtures.Elf(3000, 72));
    }

    private const string OldCopy = "hdd0:+OLD/APPS/Loadout-Bay/loadout-bay.elf";

    // Together the two are a sure way only while the second is there: once it is gone, or can't be looked at, neither is.
    [Theory]
    [InlineData("there", true)]
    [InlineData("gone", false)]
    [InlineData("unread", false)]
    public async Task AWayByTheCopyInTheOldPartitionIsSureOnlyWhileThatIsThere(string copy, bool sure)
    {
        using var bay = TwoCopies();
        var read = await ReadAsync(bay);
        Assert.True(BayWays.Sure(read));
        if (copy == "gone")
        {
            bay.PathFiles.Remove(OldCopy);
        }
        else if (copy == "unread")
        {
            CantBeLookedAt(bay, OldCopy);
        }

        var now = await AskAsync(bay, read, FreeHdBootCnf);

        Assert.Equal(sure, BayWays.Sure(now));
        Assert.Equal(copy == "unread" ? [OldCopy] : [], now.Unseen);
    }

    // The second path is what is sure, so that and the partition it is in go together only where the first is known to start.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMenusSecondPathAndThePartitionAreJudgedAsOneChange(bool proven)
    {
        using var bay = TwoCopies();
        var read = await ReadAsync(bay);
        read = proven ? read with { ProvenLaunchers = [new ProvenLauncher("Free HDBoot", "+OPL", 268435457, 270532609)] } : read;
        var one = new Dictionary<string, byte[]?>
        {
            [FreeHdBootCnf] = Latin1("CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\n"),
        };

        Assert.Equal(!proven, BayWays.Removing(read, ["hdd0:+OLD"], one).Refused);

        // Judged after the menu alone, the way that was sure would be no way any more.
        Assert.False(BayWays.Removing(read.With(one), ["hdd0:+OLD"]).Refused);
    }
}
