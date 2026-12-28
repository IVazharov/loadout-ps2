using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>"Choose the partition…" while OPL's setting is lost, from a press to what is read again.</summary>
public sealed partial class FilesJobsTests
{
    private readonly List<(string? Key, FilesResult Result)> _oplChanged = [];

    private FilesJobs OplJobs() => new(
        _page, _files, _rig.Rig.Turn, ConnectAsync, _rig.Rig.Copies, _rig.Rig.Records, _putRights, files => _rig.Rig.Recycle(files), _ => true, _rig.Rig.Log, _unexpected.Add, _clock)
    {
        OplChanged = (key, result) => _oplChanged.Add((key, result)),
    };

    // OPL is on +OPL2, by the disk and by what this PC knows, and its setting names nothing.
    private void LoseTheSetting()
    {
        _rig.Bay.Partitions!.Add(new("+OPL2", 1024));
        _rig.Bay.PathFolders.UnionWith(["hdd0:__common", "hdd0:__common/OPL", "hdd0:+OPL/ART", "hdd0:+OPL2", "hdd0:+OPL2/ART"]);
        _rig.Set("hdd0:+OPL/conf_opl.cfg", Made(20, 1));
        _rig.Set("hdd0:+OPL2/conf_opl.cfg", Made(20, 2));
        _rig.Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "nothing here"u8.ToArray();
    }

    private string Setting => Encoding.ASCII.GetString(_rig.Bay.PathFiles[FakeLoadoutBay.OplSettingPath]).TrimEnd();

    [Fact]
    public Task TheChosenPartitionIsWrittenAndEverythingReadAgain() => RunAsync(async () =>
    {
        LoseTheSetting();
        await OpenStickAsync();
        var asked = new List<string?>();

        await OplJobs().ChooseOplAsync(key =>
        {
            asked.Add(key);
            return "+OPL2";
        });

        // The one OPL used by what this PC knows comes first, and the yes takes it.
        Assert.Equal([_rig.Setup.Info.ConsoleKey], asked);
        var question = Assert.Single(_page.Asked);
        Assert.Equal("Which partition has OPL's files?", question.Title);
        Assert.StartsWith("+OPL2", question.Picker!.Options[0], StringComparison.Ordinal);
        Assert.Equal("hdd_partition=+OPL2", Setting);
        Assert.Equal((CardNewsKind.Ok, "OPL uses +OPL2 again"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.Equal((1, 1), (_page.SetupReads, _page.DiskReads));

        // What the Connect found is over, and the PC knows where OPL is.
        var (key, result) = Assert.Single(_oplChanged);
        Assert.Equal((_rig.Setup.Info.ConsoleKey, "+OPL2"), (key, result.OplUses));
    });

    // The connection went as the choice was written, and its answer with it: pressed again, there is nothing to choose, and every page still shows what
    // Loadout Bay went by before.
    [Fact]
    public Task AChoiceWhoseAnswerWasLostIsFoundWritten() => RunAsync(async () =>
    {
        LoseTheSetting();
        await OpenStickAsync();
        _rig.Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL2\r\n"u8.ToArray();

        await OplJobs().ChooseOplAsync(_ => null);

        Assert.Empty(_page.Asked);
        Assert.Equal(FilesTexts.OplSettingThere, _page.Result!.News);
        Assert.Equal((1, 1, 1), (_page.SetupReads, _page.AppReads, _page.DiskReads));
        Assert.True(Assert.Single(_oplChanged).Result.OplMoved);
    });

    [Fact]
    public Task ANoLeavesTheSettingAsItIs() => RunAsync(async () =>
    {
        LoseTheSetting();
        await OpenStickAsync();
        _page.Answers = _ => null;

        await OplJobs().ChooseOplAsync(_ => null);

        Assert.Equal((1, "nothing here", null), (_page.Asked.Count, Setting, _page.Result));
        Assert.Empty(_oplChanged);
        Assert.Equal(0, _page.SetupReads);
    });

    // What the Connect found may tell of a partition that is removed here.
    [Fact]
    public Task ARemovedPartitionIsToldToTheLook() => RunAsync(async () =>
    {
        await OpenStickAsync();

        await OplJobs().RemovePartitionAsync(MediaPlace);

        Assert.False(IsOnDisk("+MEDIA"));
        var (key, result) = Assert.Single(_oplChanged);
        Assert.Equal((_rig.Setup.Info.ConsoleKey, "+MEDIA"), (key, result.Removed));
    });

    // Changes of the other tabs are of the settings in the partition Loadout goes by now: the read after the choice would drop them. Saving them
    // waits for the choice, so only undoing them helps.
    [Fact]
    public Task WithUnsavedChangesItWaits() => RunAsync(async () =>
    {
        LoseTheSetting();
        await OpenStickAsync();
        _page.Unsaved = new UnsavedSetup(Changed(_rig.Setup), []);

        await OplJobs().ChooseOplAsync(_ => null);

        Assert.Empty(_page.Asked);
        Assert.Equal("nothing here", Setting);
        Assert.Equal((CardNewsKind.Warn, "First undo your changes in PS2 Setup."), (_page.Result!.News.Kind, _page.Result.News.Detail));
        Assert.Empty(_oplChanged);
    });
}
