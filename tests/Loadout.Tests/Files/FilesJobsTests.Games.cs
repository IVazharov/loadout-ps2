using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>A PS2 game among the files added on the tab: asked about before anything is planned, by what is in the file, and only where OPL wouldn't list it.</summary>
public sealed partial class FilesJobsTests
{
    private const string OneBody = "OPL doesn't list a game that is only copied here. Install puts it where OPL finds it.";
    private const string SeveralBody = "OPL doesn't list games that are only copied here. Install puts them where OPL finds them.";

    // A game's image on this PC, or with no ID a disc of something else.
    private string Game(string name, string? id, string folder = "from")
    {
        var path = Path.Combine(_rig.Rig.Beside(folder), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, DiscImageBuilder.Build("GAME", id is null ? null : "BOOT2 = cdrom0:\\" + id + ";1\n"));
        return path;
    }

    private static FileAnswer CopyHere => new(0, 0, string.Empty) { Alternate = true };

    [Fact]
    public Task AGameIsOfferedToInstallAndNothingIsCopied() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var game = Game("Burnout 3 - Takedown (USA).iso", "SLUS_210.50");
        var connections = _rig.Rig.Connections;
        await _jobs.AddAsync(_ => [game]);
        var asked = Assert.Single(_page.Asked);
        Assert.Equal(("Burnout 3 - Takedown is a game. Install it instead?", OneBody), (asked.Title, asked.Body));
        Assert.Equal(("_Add to Install", "_Copy here anyway", "Cancel", CardQuestionKind.Question, false), (asked.Confirm, asked.Alternate, asked.Cancel, asked.Kind, asked.CancelIsDefault));
        Assert.Equal([game], Assert.Single(_page.Installs));
        Assert.Equal((CardNewsKind.Info, "Nothing was copied here", "Burnout 3 - Takedown went to the Install page."), (_page.Result!.News.Kind, _page.Result.News.Headline, _page.Result.News.Detail));
        Assert.Equal(connections, _rig.Rig.Connections);
        Assert.Null(_rig.Get(Stick + Path.GetFileName(game)));
    });

    [Fact]
    public Task CopyHereAnywayCopiesAndCancelDoesNothing() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var game = Game("a.iso", "SLUS_210.50");
        _page.Answers = _ => null;
        await _jobs.AddAsync(_ => [game]);
        Assert.Null(_page.Result);
        Assert.Null(_rig.Get(Stick + "a.iso"));

        _page.Answers = question => question.Alternate is null ? FileAnswer.Yes : CopyHere;
        await _jobs.AddAsync(_ => [game]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.NotNull(_rig.Get(Stick + "a.iso"));
        Assert.Empty(_page.Installs);
    });

    // A drop into a folder of the tab, of a folder with games and other files in it: those go nowhere, which the question says.
    [Fact]
    public Task GamesInADroppedFolderAreCountedAndTheOtherFilesNamed() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var (one, two) = (Game(@"Mine\one.iso", "SLUS_210.50"), Game(@"Mine\deep\two.iso", "SLUS_210.51"));
        PcFile(@"Mine\read me.txt");
        PcFile(@"Mine\cover.jpg");
        await _jobs.DropAsync(_files.DropOn("APPS")!, [Path.Combine(_rig.Rig.Beside("from"), "Mine")]);
        var asked = Assert.Single(_page.Asked);
        Assert.Equal(("2 of these are games. Install them instead?", SeveralBody + " The other 2 files aren't copied then."), (asked.Title, asked.Body));
        Assert.Equal([two, one], Assert.Single(_page.Installs).Order(StringComparer.Ordinal));
        Assert.Equal("The games went to the Install page.", _page.Result!.News.Detail);
    });

    // The bin a cue names is the same game, not another file.
    [Fact]
    public Task ACueWithItsBinIsOneGame() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var bin = Game("cd.bin", "SLUS_210.50");
        var cue = Path.ChangeExtension(bin, ".cue");
        await File.WriteAllTextAsync(cue, "FILE \"cd.bin\" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n");
        await _jobs.AddAsync(_ => [bin, cue]);
        Assert.Equal(OneBody, Assert.Single(_page.Asked).Body);
        Assert.Equal([cue], Assert.Single(_page.Installs));
    });

    // OPL lists what is in the stick's DVD and CD folders, however it gets there; and a card image or another disc is no game.
    [Theory]
    [InlineData("into")]
    [InlineData("with")]
    [InlineData("no game")]
    [InlineData("small bin")]
    public Task NothingIsAskedWhereACopyIsRight(string what) => RunAsync(async () =>
    {
        _rig.Set(Stick + "DVD/x.txt", Made(5, 1));
        await OpenStickAsync();
        _page.Answers = _ => null;
        if (what == "into")
        {
            await _jobs.DropAsync(_files.DropOn("DVD")!, [Game("a.iso", "SLUS_210.50")]);
        }
        else
        {
            await _jobs.AddAsync(_ => [what switch
            {
                "with" => Path.GetDirectoryName(Game(@"cd\a.iso", "SLUS_210.50"))!,
                "no game" => Game("film.iso", null),
                _ => Game("a.bin", "SLUS_210.50"),
            }]);
        }

        Assert.DoesNotContain(_page.Asked, question => question.Alternate is not null);
        Assert.Empty(_page.Installs);
    });

    [Fact]
    public Task APs2WithoutAHardDiskIsAskedNothing() => RunAsync(async () =>
    {
        _rig.Bay.PartListStatus = BayWire.StatusNoDevice;
        await OpenStickAsync();
        await _jobs.AddAsync(_ => [Game("a.iso", "SLUS_210.50")]);
        Assert.Empty(_page.Installs);
        Assert.NotNull(_rig.Get(Stick + "a.iso"));
    });

    // While it isn't known which partition OPL uses, nothing goes into the one at hand: said at once, not after the question about Install.
    [Fact]
    public Task GamesForOplsPartitionAreRefusedAtOnceWhileOplMayUseAnother() => RunAsync(async () =>
    {
        _rig.Bay.Version = Loadout.Core.ProductInfo.Version;
        LoseTheSetting();
        await OpenAsync("+OPL");
        var game = Game("a.iso", "SLUS_210.50");
        await _jobs.DropAsync(_files.DropOn(null)!, [game]);
        Assert.Empty(_page.Asked);
        Assert.Empty(_page.Installs);
        Assert.Equal((CardNewsKind.Warn, "This has to wait"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.EndsWith("Nothing was copied.", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Null(_rig.Get("hdd0:+OPL/a.iso"));

        // Elsewhere they are asked about as ever.
        await OpenStickAsync();
        await _jobs.AddAsync(_ => [game]);
        Assert.Equal([game], Assert.Single(_page.Installs));
    });

    // Of hundreds only the first are looked at; the rest go with them, as Install looks at each itself.
    [Fact]
    public Task OfManyFilesTheRestGoesAlong() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var games = Enumerable.Range(10, 25).Select(i => Game("g" + i + ".iso", "SLUS_210." + i)).ToList();
        await _jobs.AddAsync(_ => games);
        Assert.Equal(("20 or more of these are games. Install them instead?", SeveralBody), (_page.Asked.Single().Title, _page.Asked.Single().Body));
        Assert.Equal(games, Assert.Single(_page.Installs).Order(StringComparer.Ordinal));
    });
}
