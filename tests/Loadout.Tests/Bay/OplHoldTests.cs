using System.Text;
using Loadout.Fakes;
using Loadout.Files;

namespace Loadout.Bay;

/// <summary>
/// What Loadout writes into OPL's partition while Loadout Bay can't tell which one that is: Loadout Bay goes by <c>+OPL</c> then, which after a
/// move is the partition OPL left. On a PS2 where nothing names another one, everything goes on as it always did.
/// </summary>
public sealed class OplHoldTests
{
    private const string Lost = "OPL's setting is lost. First choose the partition that has OPL's files.";
    private const string Unread = "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.";

    private static readonly byte[] Four = [1, 2, 3, 4];

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    private static void Lose(FakeLoadoutBay bay, bool unread)
    {
        if (unread)
        {
            bay.OplSettingUnreadable = true;
        }
        else
        {
            bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        }
    }

    // OPL is on +OPL2, and nothing but the disk's list tells: neither a record nor this PC.
    private static FakeLoadoutBay Moved(string partition = "+OPL2")
    {
        var bay = OplDisk.Bay();
        bay.Partitions!.Add(new(partition, 1024));
        bay.PathFolders.Add("hdd0:" + partition);
        return bay;
    }

    // Every way to write into OPL's partition, by the name of its command.
    private static IReadOnlyList<(uint Command, Func<LoadoutBayClient, Task> Write)> Writes { get; } =
    [
        .. Enum.GetValues<BayFolder>().Select(folder => (BayWire.CommandFileWrite, (Func<LoadoutBayClient, Task>)(client => client.WriteFileAsync(folder, "a.bin", Four)))),
        (BayWire.CommandFileCommit, client => client.CommitFileAsync(BayFolder.Cfg, "a.cfg", 4)),
        (BayWire.CommandFileDelete, client => client.DeleteFileAsync(BayFolder.Vmc, "old.bin")),
        (BayWire.CommandPathWrite, client => client.WritePathAsync("hdd0:+OPL/conf_opl.cfg", Four, confirmed: true)),
        (BayWire.CommandPathMkdir, client => client.MakeFolderAsync("hdd0:+OPL/APPS/New", confirmed: true)),
        (BayWire.CommandPathRename, client => client.RenamePathAsync("hdd0:+OPL/ART", "hdd0:+OPL/ART2", confirmed: true, TimeSpan.FromSeconds(10))),
        (BayWire.CommandPathDelete, client => client.DeletePathAsync("hdd0:+OPL/OPNPS2LD.ELF", confirmed: true)),
    ];

    [Theory]
    [InlineData(false, Lost)]
    [InlineData(true, Unread)]
    public async Task NothingGoesIntoThePartitionOplMayHaveLeft(bool unread, string why)
    {
        foreach (var (command, write) in Writes)
        {
            using var bay = Moved();
            Lose(bay, unread);
            var there = OplDisk.Of(bay, "+OPL");
            using var client = await ConnectAsync(bay);

            var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => write(client));

            Assert.Equal((why, BayBusyWith.OplNotKnown, true), (refused.Message, refused.BusyWith, refused.WaitsForOpl));
            Assert.DoesNotContain(command, bay.Commands);
            Assert.Equal(there, OplDisk.Of(bay, "+OPL"));
            Assert.Empty(bay.Files);

            // The connection goes on, and what only reads does.
            Assert.NotEmpty(await client.ListPathAsync("hdd0:+OPL"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APs2ThatNeverMovedOplIsWrittenAsEver(bool unread)
    {
        foreach (var (command, write) in Writes)
        {
            // Loadout Bay itself refuses its folders of OPL's partition while the setting can't be read; what is asked for goes out all the same.
            using var bay = OplDisk.Bay();
            Lose(bay, unread);
            bay.Files[(BayFolder.Cfg, "a.cfg.part")] = Four;
            bay.Files[(BayFolder.Vmc, "old.bin")] = Four;
            using var client = await ConnectAsync(bay);

            var refused = await Record.ExceptionAsync(() => write(client));

            Assert.Contains(command, bay.Commands);
            Assert.False(refused is LoadoutBayException { WaitsForOpl: true });
            Assert.Equal(unread && command is BayWire.CommandFileWrite or BayWire.CommandFileCommit or BayWire.CommandFileDelete, refused is not null);
        }
    }

    [Theory]
    [InlineData("mc0:/OPL/conf_opl.cfg")]
    [InlineData("mass0:/conf_opl.cfg")]
    [InlineData("hdd0:__sysconf/FMCB/FREEHDB.CNF")]
    [InlineData("hdd0:+MEDIA/a.txt")]
    [InlineData("hdd0:+OPL2/conf_opl.cfg")]
    [InlineData("hdd0:+OPLX/conf_opl.cfg")]
    public async Task OtherPlacesAreWrittenMeanwhile(string path)
    {
        using var bay = Moved();
        var slash = path.LastIndexOf('/');
        bay.PathFolders.Add(path[..slash].Split('/')[0]);
        bay.PathFolders.Add(path[..slash]);
        Lose(bay, unread: true);
        using var client = await ConnectAsync(bay);

        await client.WritePathAsync(path, Four, confirmed: true);

        Assert.Equal(Four, bay.PathFiles[path]);
    }

    // ---- What names another partition ----

    [Theory]
    [InlineData("+OPL2", true)]
    [InlineData("+OPL12", true)]
    [InlineData("+OPLOLD", false)]
    [InlineData("+GAMES", false)]
    public async Task TheDisksListNamesOneByLoadoutsOwnNames(string partition, bool waits)
    {
        using var bay = Moved(partition);
        Lose(bay, unread: false);
        using var client = await ConnectAsync(bay);

        Assert.Equal(waits ? Lost : null, await client.WhyOplWaitsAsync(null, CancellationToken.None));
    }

    // A partition somebody chose by hand has any name: this PC saw OPL use it. One that is gone is no other place.
    [Theory]
    [InlineData("+GAMES", true, true)]
    [InlineData("+GAMES", false, false)]
    [InlineData("+OPL", true, false)]
    public async Task ThisPcsOwnNoteNamesOne(string noted, bool there, bool waits)
    {
        var id = Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();
        using var bay = there ? Moved("+GAMES") : OplDisk.Bay();
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("0123456789ABCDEF", id, StringComparison.Ordinal);
        Lose(bay, unread: true);
        OplHold.Note(BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!, noted);
        using var client = await ConnectAsync(bay);

        Assert.Equal(waits ? Unread : null, await client.WhyOplWaitsAsync(null, CancellationToken.None));
    }

    // Where the disk's list can't be read, what the record or this PC names counts by itself.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordNamesOneAlsoWithoutTheDisksList(bool record)
    {
        using var bay = Moved();
        if (record)
        {
            bay.PathFiles.Remove(FakeLoadoutBay.OplSettingPath);
            bay.ConsoleInfo += "opl_move=elsewhere|move|+OPL|+OPL2|1024|2026-12-22|done|0|0|0|0123456789abcdef\nopl_whole=+OPL2\nopl_setting=lost\n";
        }
        else
        {
            Lose(bay, unread: false);
        }

        bay.PartListStatus = BayWire.StatusIo;
        using var client = await ConnectAsync(bay);

        Assert.Equal(record ? Lost : null, await client.WhyOplWaitsAsync(null, CancellationToken.None));
    }

    // ---- What it costs ----

    [Fact]
    public async Task ItIsAskedOnceAConnectionAndTheListOnlyWhereTheSettingIsntKnown()
    {
        using var bay = Moved();
        using (var client = await ConnectAsync(bay))
        {
            await client.WriteFileAsync(BayFolder.Cfg, "a.cfg", Four);
            await client.WriteFileAsync(BayFolder.Cfg, "b.cfg", Four);
        }

        Assert.Single(bay.Commands, command => command == BayWire.CommandConsoleInfo);
        Assert.DoesNotContain(BayWire.CommandPartList, bay.Commands);

        Lose(bay, unread: false);
        bay.Commands.Clear();
        using (var client = await ConnectAsync(bay))
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteFileAsync(BayFolder.Cfg, "a.cfg", Four));
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteFileAsync(BayFolder.Cfg, "b.cfg", Four));
        }

        Assert.Single(bay.Commands, command => command == BayWire.CommandConsoleInfo);
        Assert.Single(bay.Commands, command => command == BayWire.CommandPartList);
    }

    // Such a Loadout Bay never moved OPL and tells nothing of its setting.
    [Fact]
    public async Task AnOlderLoadoutBayIsntAsked()
    {
        using var bay = OplDisk.Bay(version: "0.12.0-dev.352");
        using var client = await ConnectAsync(bay);
        await client.WriteFileAsync(BayFolder.Cfg, "a.cfg", Four);

        Assert.DoesNotContain(BayWire.CommandConsoleInfo, bay.Commands);
    }

    [Fact]
    public async Task OnceAPartitionIsChosenTheWritesGo()
    {
        using var bay = Moved();
        bay.PathFolders.Add("hdd0:+OPL2/CFG");
        Lose(bay, unread: false);
        using var client = await ConnectAsync(bay);
        await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteFileAsync(BayFolder.Cfg, "a.cfg", Four));

        await client.ChooseOplAsync("+OPL2");
        await client.WriteFileAsync(BayFolder.Cfg, "a.cfg", Four);

        Assert.Equal(Four, bay.Files[(BayFolder.Cfg, "a.cfg")]);
    }

    // What a connection was told holds until it changes OPL's partition itself: then the next write asks anew, and may have to wait.
    [Fact]
    public async Task AChangeOfOplsPartitionIsAskedAboutAnew()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        await client.WriteFileAsync(BayFolder.Cfg, "a.cfg", Four);

        await client.MoveOplAsync("+OPL2", 1024, "+OPL", null, "1111111111111111", OplDisk.NoEarlier);
        bay.StepOplJob(100_000);
        Lose(bay, unread: false);
        bay.Commands.Clear();

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteFileAsync(BayFolder.Cfg, "b.cfg", Four));
        Assert.Equal((Lost, true), (refused.Message, refused.WaitsForOpl));
        Assert.DoesNotContain(BayWire.CommandFileWrite, bay.Commands);
    }
}
