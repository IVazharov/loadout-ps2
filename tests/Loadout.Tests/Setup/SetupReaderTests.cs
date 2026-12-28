using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class SetupReaderTests : IDisposable
{
    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    private const string Ps2bblIni = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string OplsReason = "OPL keeps its settings in this file.";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-setup-reader-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private Task<SetupSnapshot> ReadAsync(FakeLoadoutBay bay) => SetupScenes.ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));

    // Loadout Bay names the file it was started from out of its memory, whether it is still there or not: every rule about the last way goes by
    // the read. On a stick or card that is out it may be there again.
    [Theory]
    [InlineData("hdd0:+OPL/mine/BAY.ELF", true, true)]
    [InlineData("hdd0:+OPL/mine/BAY.ELF", false, false)]
    [InlineData("mc0:/BAY.ELF", false, false)]
    [InlineData("mc1:/BAY.ELF", false, true)]
    public async Task TheFileLoadoutBayStartedFromIsKnownOnlyWhileItIsThere(string path, bool there, bool known)
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.ConsoleInfo = bay.ConsoleInfo.TrimEnd('\n') + "\nbay=" + path + "\n";
        if (there)
        {
            bay.WithFile(path, Latin1("x"));
        }

        Assert.Equal(known ? path : null, (await ReadAsync(bay)).Info.BayPath);
    }

    // What an answer about a start goes by (OplStarts.Answered): a later read, and where the PS2's clock tells no time, one on the same connection.
    [Fact]
    public async Task EveryReadTellsItsConnectionAndItsPlaceAmongTheReads()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk();
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        SetupRead first, second;
        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            first = (await SetupReader.ReadAsync(client, Host, hashes, CancellationToken.None)).Read!;
            second = (await SetupReader.ReadAsync(client, Host, hashes, CancellationToken.None)).Read!;
        }

        var third = (await ReadAsync(bay)).Read!;
        Assert.Equal(first.Connection, second.Connection);
        Assert.NotEqual(second.Connection, third.Connection);
        Assert.True(first.Number < second.Number && second.Number < third.Number);
    }

    // It holds CONSOLE_INFO as it is then, so it is that read: a run it tells of isn't the older one's.
    [Fact]
    public async Task ThePs2AskedAgainBeforeAChangeIsALaterRead()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk();
        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var now = await BayFilesNow.AskAsync(client, read, ["hdd0:+OPL"], CancellationToken.None);
        Assert.NotEqual(read.Read!.Connection, now.Read!.Connection);
        Assert.True(read.Read.Number < now.Read.Number);
    }

    // One that can't be looked at just now isn't gone.
    [Fact]
    public async Task TheFileLoadoutBayStartedFromStaysWhereItCantBeRead()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk();
        const string Path = "hdd0:+OPL/mine/BAY.ELF";
        bay.ConsoleInfo = bay.ConsoleInfo.TrimEnd('\n') + "\nbay=" + Path + "\n";
        bay.PathTreeStatus = _ => BayWire.StatusIo;
        Assert.Equal(Path, (await ReadAsync(bay)).Info.BayPath);
    }

    [Fact]
    public async Task TheReadFindsOplsFilesOnEveryDeviceWithTheirBackups()
    {
        var card = Latin1("usb_mode=2\r\nhdd_mode=0\r\n");
        var disk = Latin1("hdd_mode=0\r\n");
        var network = Latin1("eth_mode=1\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile(CardSettings, card)
            .WithFile(CardSettings + ".bak", Latin1("usb_mode=2\r\n"))
            .WithFile("hdd0:+OPL/conf_opl.cfg", disk)
            .WithFile("hdd0:+OPL/conf_network.cfg", network)
            .WithFile("mass0:/conf_opl.cfg.part", Latin1("usb_"));

        var snapshot = await ReadAsync(bay);

        Assert.Equal((Host, bay.Version), (snapshot.Host, snapshot.BayVersion));
        Assert.Equal((true, true, false, false, true), (snapshot.Card1, snapshot.Card1HasOplFolder, snapshot.Card2, snapshot.Card2HasOplFolder, snapshot.Stick));
        var onCard = snapshot.File(CardSettings);
        Assert.Equal(card, onCard.Content);
        Assert.Equal("usb_mode=2\r\nhdd_mode=0\r\n", onCard.Text);
        Assert.True(onCard.HasBak);
        Assert.False(onCard.HasPart);
        Assert.Null(onCard.Error);
        Assert.Null(snapshot.File("mc0:/OPL/conf_network.cfg").Content);
        Assert.Equal(disk, snapshot.File("hdd0:+OPL/conf_opl.cfg").Content);
        Assert.Equal(network, snapshot.File("hdd0:+OPL/conf_network.cfg").Content);
        Assert.False(snapshot.File("hdd0:+OPL/conf_opl.cfg").HasBak);
        var onStick = snapshot.File("mass0:/conf_opl.cfg");
        Assert.Null(onStick.Content);
        Assert.Equal(string.Empty, onStick.Text);
        Assert.True(onStick.HasPart);
        Assert.False(onStick.HasBak);
        Assert.Null(onStick.Error);
        // A path in any case finds the file, and the stick's root joins its files with one slash.
        Assert.Same(onCard, snapshot.File("MC0:/opl/CONF_OPL.CFG"));
        Assert.Contains("mass0:/conf_opl.cfg", snapshot.Files.Keys);
        Assert.DoesNotContain(snapshot.Files.Keys, key => key.Contains("//", StringComparison.Ordinal));
        Assert.True(snapshot.HasOplPartition);
        Assert.Equal("hdd0:+OPL", snapshot.HardDiskOplFolder);
        Assert.Equal(["mc0:/OPL", "mc1:/OPL", "mass0:/", "hdd0:+OPL"], SetupReader.OplFolders(snapshot.Info));
    }

    [Fact]
    public async Task ACommonPartitionKeepsOplsFilesInItsOplFolder()
    {
        var disk = Latin1("hdd_mode=0\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk("__common")
            .WithFile("hdd0:__common/OPL/conf_opl.cfg", disk)
            .WithFile("hdd0:__common/conf_opl.cfg", Latin1("not OPL's\r\n"));

        var snapshot = await ReadAsync(bay);

        Assert.Equal("hdd0:__common/OPL", snapshot.HardDiskOplFolder);
        Assert.Equal(["mc0:/OPL", "mc1:/OPL", "mass0:/", "hdd0:__common/OPL"], SetupReader.OplFolders(snapshot.Info));
        Assert.Equal(disk, snapshot.File("hdd0:__common/OPL/conf_opl.cfg").Content);
        Assert.DoesNotContain("hdd0:__common/conf_opl.cfg", snapshot.Files.Keys);
    }

    [Fact]
    public async Task TheReadFindsTheIpConfigDatFilesOplFallsBackOnWithoutAskingTheGuard()
    {
        var card = Latin1("192.168.1.20 255.255.255.0 192.168.1.1\r\n");
        var stick = Latin1("10.0.0.5 255.0.0.0 10.0.0.1\r\n");
        var disk = Latin1("172.16.0.9 255.255.0.0 172.16.0.1\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithCard(2)
            .WithFile("mc0:/SYS-CONF/IPCONFIG.DAT", card)
            .WithFile("mass0:/IPCONFIG.DAT", stick)
            .WithFile("hdd0:+OPL/IPCONFIG.DAT", disk);
        bay.Guard = (_, _) => (BayWire.StatusCancelled, OplsReason);

        var snapshot = await ReadAsync(bay);

        Assert.Equal(["mc0:/SYS-CONF/IPCONFIG.DAT", "mc1:/SYS-CONF/IPCONFIG.DAT", "mass0:/IPCONFIG.DAT", "hdd0:+OPL/IPCONFIG.DAT"], SetupReader.IpConfigFiles(snapshot.Info));
        Assert.Equal(card, snapshot.File("mc0:/SYS-CONF/IPCONFIG.DAT").Content);
        Assert.Equal(stick, snapshot.File("mass0:/IPCONFIG.DAT").Content);
        Assert.Equal(disk, snapshot.File("hdd0:+OPL/IPCONFIG.DAT").Content);
        // Card 2 has none, which is no error.
        Assert.Contains("mc1:/SYS-CONF/IPCONFIG.DAT", snapshot.Files.Keys);
        Assert.Null(snapshot.File("mc1:/SYS-CONF/IPCONFIG.DAT").Content);
        Assert.Null(snapshot.File("mc1:/SYS-CONF/IPCONFIG.DAT").Error);
        // Loadout only reads them, so the guard isn't asked; OPL's own files still are.
        Assert.All(SetupReader.IpConfigFiles(snapshot.Info), path => Assert.Equal(BayPathClass.Free, snapshot.File(path).Class));
        Assert.Equal(BayPathClass.Confirm, snapshot.File("hdd0:+OPL/conf_opl.cfg").Class);

        // In __common, OPL's prefix is its OPL folder; without OPL's partition there is none on the hard disk.
        Assert.Equal("hdd0:__common/OPL/IPCONFIG.DAT", SetupReader.IpConfigFiles(BayConsoleInfo.Parse("opl_partition=__common\n"))[^1]);
        Assert.Equal(["mc0:/SYS-CONF/IPCONFIG.DAT", "mc1:/SYS-CONF/IPCONFIG.DAT", "mass0:/IPCONFIG.DAT"], SetupReader.IpConfigFiles(BayConsoleInfo.Parse("opl_partition=\n")));
    }

    [Fact]
    public async Task ACardThatIsntThereIsNotAnError()
    {
        var card = Latin1("usb_mode=2\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, card);

        var snapshot = await ReadAsync(bay);

        Assert.Equal((true, true), (snapshot.Card1, snapshot.Card1HasOplFolder));
        Assert.Equal((false, false, false), (snapshot.Card2, snapshot.Card2HasOplFolder, snapshot.Stick));
        Assert.Equal(card, snapshot.File(CardSettings).Content);
        // Nothing is asked of a card or a stick that isn't there.
        Assert.DoesNotContain(snapshot.Files.Keys, key => key.StartsWith("mc1:", StringComparison.Ordinal) || key.StartsWith("mass0:", StringComparison.Ordinal));
        Assert.Null(snapshot.File("mc1:/OPL/conf_opl.cfg").Content);
    }

    [Fact]
    public async Task TheReadKeepsWhatCardInfoSaysOfEachSlot()
    {
        // Memory card 1 in, a card in slot 2 that isn't formatted, which its listing alone can't tell from no card.
        var card = Latin1("usb_mode=2\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, card);
        bay.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.Ps2Unformatted, freeKb1: 7_974);

        var snapshot = await ReadAsync(bay);

        Assert.Equal(bay.CardSlots, snapshot.CardSlots);
        Assert.Equal((true, false), (snapshot.Card1, snapshot.Card2));
        Assert.Contains(BayWire.CommandCardInfo, bay.Commands);
    }

    [Theory]
    [InlineData(BayWire.StatusIo)]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusNotImplemented)]
    public async Task CardInfoThatFailsWithAStatusStillGivesASnapshotWithoutTheSlots(int status)
    {
        // -EIO when one slot's look failed (it fails both), -EBUSY, and -ENOSYS from a Loadout Bay before CARD_INFO.
        var card = Latin1("usb_mode=2\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, card);
        bay.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.Ps2Unformatted);
        bay.CardInfoStatus = status;

        var snapshot = await ReadAsync(bay);

        Assert.Null(snapshot.CardSlots);
        Assert.Equal((true, true, false), (snapshot.Card1, snapshot.Card1HasOplFolder, snapshot.Card2));
        Assert.Equal(card, snapshot.File(CardSettings).Content);

        // A Loadout Bay that doesn't know the command at all.
        using var older = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, card);
        older.KnowsCards = false;
        var read = await ReadAsync(older);
        Assert.Null(read.CardSlots);
        Assert.Equal(card, read.File(CardSettings).Content);
    }

    [Fact]
    public async Task ALostConnectionAtCardInfoFailsTheRead()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true);
        bay.HangUpOn = (BayWire.CommandCardInfo, 1);

        await Assert.ThrowsAsync<LoadoutBayException>(() => ReadAsync(bay));
    }

    [Fact]
    public async Task NoHardDiskIsNotAnError()
    {
        var card = Latin1("usb_mode=2\r\n");
        using var bay = Slim().WithCard(1).WithCard(2, oplFolder: true).WithFile("mc1:/OPL/conf_opl.cfg", card);

        var snapshot = await ReadAsync(bay);

        Assert.False(snapshot.HasOplPartition);
        Assert.Null(snapshot.HardDiskOplFolder);
        Assert.Empty(snapshot.Apps);
        Assert.Equal(["mc0:/OPL", "mc1:/OPL", "mass0:/"], SetupReader.OplFolders(snapshot.Info));
        Assert.Equal((true, false, true, true), (snapshot.Card1, snapshot.Card1HasOplFolder, snapshot.Card2, snapshot.Card2HasOplFolder));
        Assert.Equal(card, snapshot.File("mc1:/OPL/conf_opl.cfg").Content);
        Assert.DoesNotContain(snapshot.Files.Keys, key => key.StartsWith("hdd0:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EveryLaunchersFileIsRead()
    {
        var freeHdBoot = Fixture("FREEHDB-1966.CNF");
        var ps2bbl = Fixture("PS2BBL.INI");
        using var bay = OwnersFreeHdBoot()
            .WithLauncher("ps2bbl", Ps2bblIni, ps2bbl)
            .WithFile(FreeHdBootCnf + ".bak", Fixture("FREEHDB-sample.CNF"));

        var snapshot = await ReadAsync(bay);

        Assert.Equal([FreeHdBootCnf, Ps2bblIni], snapshot.Info.Launchers.Select(launcher => launcher.ConfigPath));
        Assert.Equal(freeHdBoot, snapshot.File(FreeHdBootCnf).Content);
        Assert.Equal(Encoding.Latin1.GetString(freeHdBoot), snapshot.File(FreeHdBootCnf).Text);
        Assert.True(snapshot.File(FreeHdBootCnf).HasBak);
        Assert.Equal(ps2bbl, snapshot.File(Ps2bblIni).Content);
        Assert.False(snapshot.File(Ps2bblIni).HasBak);
        // The apps, for names and for Add item: the OPL and HDLGameInstaller Free HDBoot starts, and Loadout Bay.
        Assert.Equal(["HDLGameInstaller", "Loadout Bay for PS2", "Open PS2 Loader"], snapshot.Apps.Select(app => app.Title));
    }

    [Fact]
    public async Task AFileThatFailsToReadDoesntFailTheRead()
    {
        var ps2bbl = Fixture("PS2BBL.INI");
        var card = Latin1("usb_mode=2\r\n");
        using var bay = OwnersFreeHdBoot().WithLauncher("ps2bbl", Ps2bblIni, ps2bbl).WithCard(1, oplFolder: true).WithFile(CardSettings, card);
        bay.PathReadStatus = path => path == FreeHdBootCnf ? BayWire.StatusIo : 0;

        var snapshot = await ReadAsync(bay);

        var failed = snapshot.File(FreeHdBootCnf);
        Assert.Null(failed.Content);
        Assert.Equal(BayWire.DescribeStatus(BayWire.StatusIo), failed.Error);
        Assert.Equal(ps2bbl, snapshot.File(Ps2bblIni).Content);
        Assert.Null(snapshot.File(Ps2bblIni).Error);
        Assert.Equal(card, snapshot.File(CardSettings).Content);
        Assert.Null(snapshot.File(CardSettings).Error);
    }

    // An app whose program can't be read whole, at a bad spot on the hard disk read as fileXio reads it, is that program
    // unread, never PS2 Setup's read, which reads the apps first: every app is listed, that one with no SHA-256, and the
    // settings files are read as ever.
    [Fact]
    public async Task AnAppsProgramThatCantBeReadWholeDoesntFailTheRead()
    {
        const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";
        var disk = Latin1("hdd_mode=0\r\n");
        using var bay = OwnersFreeHdBoot().WithFile(DiskSettings, disk);
        bay.PathReadLimit = BayPathTests.BadSector(SetupScenes.Apps + "/OPL/OPNPS2LD.ELF", 2_048);

        var snapshot = await ReadAsync(bay);

        Assert.Equal(["HDLGameInstaller", "Loadout Bay for PS2", "Open PS2 Loader"], snapshot.Apps.Select(app => app.Title));
        Assert.Null(snapshot.Apps.Single(app => app.Folder == "OPL").Sha256);
        Assert.Equal(
            AppFixtures.Sha256(bay.PathFiles[SetupScenes.Apps + "/HDLGameInstaller/HDLGameInstaller.elf"]),
            snapshot.Apps.Single(app => app.Folder == "HDLGameInstaller").Sha256);
        Assert.Equal(disk, snapshot.File(DiskSettings).Content);
        Assert.Null(snapshot.File(DiskSettings).Error);
    }

    [Fact]
    public async Task EachFileCarriesWhatTheGuardSaysOfChangingIt()
    {
        const string multiInstall = "This memory card holds several ways to start the PS2, so Loadout only reads it.";
        var freeMcBoot = Fixture("FREEMCB-1966.CNF");
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithLauncher("fmcb", "mc0:/SYS-CONF/FREEMCB.CNF", freeMcBoot)
            .WithCard(2)
            .WithFile("hdd0:+OPL/conf_opl.cfg", Latin1("hdd_mode=0\r\n"));
        bay.Guard = (path, _) =>
            path.StartsWith("mc0:", StringComparison.Ordinal) ? (BayWire.StatusAccessDenied, multiInstall)
            : path.EndsWith(".cfg", StringComparison.Ordinal) ? (BayWire.StatusCancelled, OplsReason)
            : (0, string.Empty);

        var snapshot = await ReadAsync(bay);

        var menu = snapshot.File("mc0:/SYS-CONF/FREEMCB.CNF");
        Assert.Equal(freeMcBoot, menu.Content);
        Assert.Equal((BayPathClass.Never, multiInstall), (menu.Class, menu.Reason));
        // OPL's files are judged where OPL reads them or Loadout would make them, there or not.
        var cardOpl = snapshot.File(CardSettings);
        Assert.Null(cardOpl.Content);
        Assert.Equal((BayPathClass.Never, multiInstall), (cardOpl.Class, cardOpl.Reason));
        Assert.Equal((BayPathClass.Confirm, OplsReason), (snapshot.File("mc1:/OPL/conf_opl.cfg").Class, snapshot.File("mc1:/OPL/conf_opl.cfg").Reason));
        Assert.Equal((BayPathClass.Confirm, OplsReason), (snapshot.File("hdd0:+OPL/conf_opl.cfg").Class, snapshot.File("hdd0:+OPL/conf_opl.cfg").Reason));
        Assert.Equal(BayPathClass.Confirm, snapshot.File("hdd0:+OPL/conf_network.cfg").Class);
        // A path no read looked at says nothing of the guard.
        Assert.Equal((BayPathClass.Free, string.Empty), (snapshot.File("mass0:/conf_opl.cfg").Class, snapshot.File("mass0:/conf_opl.cfg").Reason));
    }

    [Fact]
    public void ABayBeforeTheStickRuleIsTooOld()
    {
        Assert.Equal("0.12.0-dev.70", SetupReader.MinBayVersion);
        Assert.True(SetupReader.TooOld(new BayHello(8, "0.12.0-dev.60", true)));
        Assert.False(SetupReader.TooOld(new BayHello(8, SetupReader.MinBayVersion, true)));
        Assert.False(SetupReader.TooOld(new BayHello(8, "0.12.0-dev.73", false)));
        Assert.False(SetupReader.TooOld(new BayHello(8, "0.12.0", true)));
    }

    [Fact]
    public void WithGivesThePs2AsItWouldBe()
    {
        var read = Snapshot(
            FileOf("hdd0:+OPL/conf_opl.cfg", "hdd_mode=0\r\n") with { Class = BayPathClass.Confirm, Reason = OplsReason },
            FileOf("hdd0:+OPL/conf_network.cfg", "eth_mode=1\r\n", hasBak: true),
            new SetupFile(FreeHdBootCnf, null, true, false, "The PS2's hard disk driver reported an error."));

        var after = read.With(new Dictionary<string, byte[]?>
        {
            ["hdd0:+OPL/conf_opl.cfg"] = Latin1("hdd_mode=1\r\n"),
            ["HDD0:+OPL/conf_network.cfg"] = null,
            [FreeHdBootCnf] = Fixture("FREEHDB-sample.CNF"),
            [CardSettings] = Latin1("usb_mode=2\r\n"),
        });

        Assert.Equal("hdd_mode=1\r\n", after.File("hdd0:+OPL/conf_opl.cfg").Text);
        Assert.Equal((BayPathClass.Confirm, OplsReason), (after.File("hdd0:+OPL/conf_opl.cfg").Class, after.File("hdd0:+OPL/conf_opl.cfg").Reason));
        Assert.Null(after.File("hdd0:+OPL/conf_network.cfg").Content);
        Assert.True(after.File("hdd0:+OPL/conf_network.cfg").HasBak);
        Assert.Equal(Fixture("FREEHDB-sample.CNF"), after.File(FreeHdBootCnf).Content);
        Assert.Null(after.File(FreeHdBootCnf).Error);
        Assert.Equal("usb_mode=2\r\n", after.File(CardSettings).Text);
        // A file put in a card's OPL folder means the card and the folder are there.
        Assert.Equal((true, true), (after.Card1, after.Card1HasOplFolder));

        // The read stays as it was.
        Assert.Equal("hdd_mode=0\r\n", read.File("hdd0:+OPL/conf_opl.cfg").Text);
        Assert.Equal("eth_mode=1\r\n", read.File("hdd0:+OPL/conf_network.cfg").Text);
        Assert.Null(read.File(FreeHdBootCnf).Content);
        Assert.NotNull(read.File(FreeHdBootCnf).Error);
        Assert.Null(read.File(CardSettings).Content);
        Assert.Equal((false, false), (read.Card1, read.Card1HasOplFolder));
    }
}
