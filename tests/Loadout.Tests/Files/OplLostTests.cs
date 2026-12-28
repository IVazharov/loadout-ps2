using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// While OPL's setting is lost its files may be in any partition, the newest saves among them (<see cref="OplLost"/>): none of its folders is deleted or
/// renamed, and no partition that has one is removed, until OPL's partition is chosen.
/// </summary>
public sealed class OplLostTests : IDisposable
{
    private const string First = "OPL's setting is lost. First choose the partition that has OPL's files.";
    private const string Mine = "+MINE";
    private const string Root = "hdd0:" + Mine;

    private readonly PartitionRig _rig = new();

    public OplLostTests()
    {
        Bay.Partitions!.Add(new(Mine, 2048));
        Bay.PathFolders.Add(Root);
        _rig.Opens(Mine);
    }

    public void Dispose() => _rig.Dispose();

    private FakeLoadoutBay Bay => _rig.Bay;

    // The setting is gone, with what is left of it beside it, and the page has read the PS2 since; or it is as OPL wrote it.
    private async Task ReadAsync(bool lost)
    {
        Bay.PathFiles[lost ? FakeLoadoutBay.OplLostPath : FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL\r\n"u8.ToArray();
        using var bay = await _rig.Rig.ConnectAsync();
        _rig.Setup = _rig.Setup with { Info = await bay.GetConsoleInfoAsync(), BayVersion = bay.Hello.Version };
        Assert.Equal(lost ? OplSetting.Lost : OplSetting.Named, _rig.Setup.Info.OplSetting);
    }

    private async Task<PlacesRead> PlacesAsync()
    {
        using var bay = await _rig.Rig.ConnectAsync();
        return await FilesReader.ReadPlacesAsync(bay, _rig.Setup, null, CancellationToken.None);
    }

    private PlaceRow Row(PlacesRead places, string name) => Assert.Single(PlacesPane.Rows(places, _rig.Context, ownOpen: true), row => row.Name == name);

    private string? RemoveOff(PlacesRead places, string name) =>
        PlaceMenu.OfRow(Row(places, name), places, _rig.Context, busy: false).Single(item => item.Command == FileCommand.RemovePartition).Reason;

    // By name such a partition is anybody's, with a "+" before it or none: only what is in it tells. The row says so, and why in its tooltip.
    [Theory]
    [InlineData("VMC")]
    [InlineData("CFG")]
    [InlineData("ART")]
    [InlineData("APPS")]
    [InlineData("vmc")]
    [InlineData("VMC", "MINE")]
    public async Task APartitionWithAFolderOfOplsStays(string folder, string mine = Mine)
    {
        if (mine != Mine)
        {
            Bay.Partitions!.Add(new(mine, 2048));
            Bay.PathFolders.Add("hdd0:" + mine);
            _rig.Opens(mine);
        }

        _rig.Rig.Put("hdd0:" + mine + "/" + folder + "/one.bin", 30, 1);
        _rig.Rig.Put("hdd0:+MEDIA/Films/VMC/one.bin", 30, 2);
        await ReadAsync(lost: true);
        var places = await PlacesAsync();

        Assert.Equal((First, null), (RemoveOff(places, mine), RemoveOff(places, "+MEDIA")));
        Assert.Equal("Has OPL's files \u00B7 1 GB free", Row(places, mine).Detail);
        Assert.Contains("OPL's setting is lost, so Loadout can't tell which partition OPL used.", Row(places, mine).Tip, StringComparison.Ordinal);
        Assert.Equal("1 GB free of 2 GB", Row(places, "+MEDIA").Detail);

        // Also where the places were read before that folder was there: a press looks at the partition itself, and copies nothing first.
        var plan = await _rig.PlanAsync(mine);
        Assert.Equal((First, null), (plan.Off, plan.Question));
        Assert.Null((await _rig.PlanAsync("+MEDIA")).Off);
    }

    [Fact]
    public async Task WithItsSettingThereNobodyLooksForThem()
    {
        _rig.Rig.Put(Root + "/VMC/one.bin", 30, 1);
        await ReadAsync(lost: false);
        Bay.PathRequests.Clear();
        var places = await PlacesAsync();

        Assert.DoesNotContain(Bay.PathRequests, request => request.Command == BayWire.CommandPathList);
        Assert.Equal((null, "1 GB free of 2 GB"), (RemoveOff(places, Mine), Row(places, Mine).Detail));
        Assert.Null((await _rig.PlanAsync(Mine)).Off);
    }

    // The folders themselves, in whichever partition; what is in them, others' folders and files, and those on the USB stick stay everybody's.
    [Fact]
    public async Task ItsFoldersAreNeitherRenamedNorDeleted()
    {
        await ReadAsync(lost: true);
        var place = new Place(PlaceKind.Partition, Mine);
        BayBrowseEntry[] entries = [Dir("APPS"), Dir("ART"), Dir("CFG"), Dir("VMC"), Dir("Films"), File("vmc.txt")];
        (string? Rename, string? Delete, string? Copy) Off(FolderRead folder, params string[] names)
        {
            var buttons = FolderPane.Of(folder, Places(), _rig.Context, FolderKnown.Nothing).Select(names, busy: false).Buttons;
            string? Why(FileCommand command) => buttons.Single(button => button.Command == command).Reason;
            return (Why(FileCommand.Rename), Why(FileCommand.Delete), Why(FileCommand.CopyToPc));
        }

        var top = Folder(place, string.Empty, entries);
        foreach (var name in new[] { "APPS", "ART", "CFG", "VMC" })
        {
            Assert.Equal((First, First, null), Off(top, name));
        }

        Assert.Equal(First, Off(top, "Films", "VMC").Delete);
        Assert.Equal((null, null, null), Off(top, "Films"));
        Assert.Equal((null, null, null), Off(top, "vmc.txt"));
        Assert.Equal((null, null, null), Off(Folder(place, "Films", entries), "VMC"));
        Assert.Equal((null, null, null), Off(Folder(Place.Stick, string.Empty, entries), "VMC"));

        // The questions themselves, wherever they are asked from.
        Assert.Equal(First, RenameFiles.Ask(top, "VMC", _rig.Context, new TransferTime()).Off);
        Assert.Null(RenameFiles.Ask(top, "Films", _rig.Context, new TransferTime()).Off);
        _rig.Rig.Put(Root + "/VMC/one.bin", 30, 1);
        using (var bay = await _rig.Rig.ConnectAsync())
        {
            top = await FilesReader.ReadFolderAsync(bay, place, string.Empty, CancellationToken.None);
        }

        var asked = await _rig.Runner.PlanDeleteAsync(top, ["VMC"], _rig.Context, new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
        Assert.Equal((First, null), (asked.Off, asked.Question));

        await ReadAsync(lost: false);
        Assert.Equal((null, null, null), Off(Folder(place, string.Empty, entries), "VMC"));
    }
}
