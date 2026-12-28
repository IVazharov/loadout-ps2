using Loadout.Apps;

namespace Loadout.Persistence;

public sealed class FollowedAppStoreTests : IDisposable
{
    private const string Bbl = "israpps/PlayStation2-Basic-BootLoader";

    private const string Isr = "israpps/wLaunchELF_ISR";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-followed-store-").FullName;

    private string Database => Path.Combine(_root, "loadout.sqlite");

    public void Dispose() => TempDirectory.Delete(_root);

    private static FollowedApp PS2BBL(FollowMode? mode = null) => new(Bbl, "PS2BBL", mode ?? FollowMode.Stable, "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF");

    private static FollowedApp IsrApp() => new(Isr, "wLaunchELF ISR", FollowMode.Every, "BOOT.ELF", string.Empty);

    // A copy on the PS2 whose loadout.cfg names a GitHub project and no known app.
    private static PsApp Copy(string folder, string title, AppFollowRecord record, bool removed = false) =>
        new(folder, title, "BOOT.ELF", 1000, record.Sha256, null, null, false, false, [])
        {
            Path = "hdd0:+OPL/APPS/" + folder,
            Follow = record,
            IsRemoved = removed,
        };

    private static AppFollowRecord Record(string repository, FollowMode mode, string release, string file, string program, string? appId = null) =>
        new(repository, mode, release, DateTimeOffset.UnixEpoch, file, program, 1000, new string('a', 64)) { AppId = appId };

    [Fact]
    public void TheFollowedAppsAreKeptInTheOrderTheyWereAdded()
    {
        var store = new FollowedAppStore(Database);
        Assert.Empty(store.List());

        store.Follow(PS2BBL());
        store.Follow(IsrApp());
        // A change of how it follows, or of its file, keeps its place.
        store.Follow(PS2BBL(FollowMode.Keep("v1.2.0")));

        var followed = new FollowedAppStore(Database).List();
        Assert.Equal([PS2BBL(FollowMode.Keep("v1.2.0")), IsrApp()], followed);
    }

    [Fact]
    public void StopFollowingForgetsAnAppAndItIsntLearnedAgainUntilItIsAddedAgain()
    {
        var store = new FollowedAppStore(Database);
        store.Follow(PS2BBL());
        store.Follow(IsrApp());

        store.Stop(Bbl.ToUpperInvariant());

        Assert.Equal([IsrApp()], store.List());
        Assert.True(store.IsStopped(Bbl));
        Assert.False(store.IsStopped(Isr));
        Assert.Empty(store.Learn([Copy("PS2BBL", "PS2BBL", Record(Bbl, FollowMode.Stable, "v1.2.0", "PS2BBL-v1.2.0.7z", "x/PS2BBL.ELF"))]));
        Assert.Equal([IsrApp()], store.List());

        // Added from GitHub again: followed again, after the others.
        store.Follow(PS2BBL());
        Assert.Equal([IsrApp(), PS2BBL()], store.List());
        Assert.False(store.IsStopped(Bbl));
    }

    [Fact]
    public void ACopyThatNamesAProjectThisPcDoesntFollowIsLearnedWithoutAsking()
    {
        var store = new FollowedAppStore(Database);
        store.Follow(IsrApp());
        PsApp[] apps =
        [
            Copy("PS2BBL-1.2.0", "PS2BBL 1.2.0", Record(Bbl, FollowMode.Keep("v1.2.0"), "v1.2.0", "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF")),
            // A second copy of the same project, one this PC follows already, a known app's, and a removed one teach nothing more.
            Copy("PS2BBL", "PS2BBL", Record(Bbl, FollowMode.Every, "latest", "PS2BBL.7z", "y/PS2BBL.ELF")),
            Copy("ISR", "ISR", Record(Isr, FollowMode.Stable, "v1", "BOOT.ELF", string.Empty)),
            Copy("NHDDL", "NHDDL", Record("pcm720/nhddl", FollowMode.Stable, "v1.2.2", "nhddl-v1.2.2.zip", "nhddl.elf", appId: "nhddl")),
            Copy("Gone", "Gone", Record("someone/gone", FollowMode.Stable, "v1", "GONE.ELF", string.Empty), removed: true),
        ];

        var learned = store.Learn(apps);

        var only = Assert.Single(learned);
        Assert.Equal(new FollowedApp(Bbl, "PS2BBL", FollowMode.Keep("v1.2.0"), "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF"), only);
        Assert.Equal([IsrApp(), only], store.List());
        Assert.Empty(store.Learn(apps));
    }

    [Fact]
    public void AFollowedAppStandsAsAPresetForMoreAppsAndItsReleases()
    {
        var preset = PS2BBL().Preset;

        Assert.Equal((FollowedApps.IdFor(Bbl), "PS2BBL", Bbl, FollowMode.Stable), (preset.Id, preset.Title, preset.Repository, preset.Follows));
        Assert.Equal(("PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF"), (preset.AssetPattern, preset.Program));
    }
}
