namespace Loadout.Persistence;

/// <summary>
/// Each store writes a row, then writes the same key again. The second write must
/// replace the first without adding a row. The stores do this without
/// <c>ON CONFLICT ... DO UPDATE</c>, which older Windows 10 SQLite builds lack.
/// </summary>
public sealed class UpsertTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-upsert-").FullName;

    private string Database => Path.Combine(_root, "queue.sqlite");

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void SavingSettingsTwiceKeepsOneRowWithTheSecondValues()
    {
        var store = new AppSettingsStore(Database);
        store.Save(AppSettings.Defaults with { Ps2Host = "192.168.0.10", Theme = ThemeChoice.Dark });
        store.Save(AppSettings.Defaults with { Ps2Host = "192.168.0.11", Theme = ThemeChoice.Light });

        var loaded = new AppSettingsStore(Database).Load();

        Assert.Equal("192.168.0.11", loaded.Ps2Host);
        Assert.Equal(ThemeChoice.Light, loaded.Theme);
        Assert.True(store.HasRow());
    }

    // The title a game had when it was removed names its card after it, before one looked up; it is no answer of the
    // title database, so the next look-up of the disc still asks there, and neither loses the other.
    [Fact]
    public void ARemovedGamesTitleStaysKnownBesideTheLookUps()
    {
        var cache = new DiscTitleCache(Database);
        cache.Store(new DiscTitleEntry("SLUS-20745", "BIONICLE", Found: true));
        cache.Store(new DiscTitleEntry("SLUS-20818", null, Found: false));
        Assert.Equal(("BIONICLE", null, null), (cache.KnownTitle("SLUS-20745"), cache.KnownTitle("SLUS-20818"), cache.KnownTitle("SLUS-21572")));

        cache.KeepOfRemoved([("SLUS-21572", "Surf's Up"), ("SLUS-20745", "Bionicle"), ("SLUS-20818", "Old title"), ("", "No ID"), ("SLUS-20002", " "), ("SLUS-20003", "SLUS-20003"), ("SLUS-20004", Loadout.Bay.BayGame.UnreadableTitle)]);
        cache.KeepOfRemoved([("SLUS-20818", "Bionicle Heroes")]);

        var again = new DiscTitleCache(Database);
        Assert.Equal(("Surf's Up", "Bionicle", "Bionicle Heroes"), (again.KnownTitle("SLUS-21572"), again.KnownTitle("SLUS-20745"), again.KnownTitle("SLUS-20818")));
        Assert.Equal((null, null, null), (again.KnownTitle("SLUS-20002"), again.KnownTitle("SLUS-20003"), again.KnownTitle("SLUS-20004")));
        Assert.Null(again.TryGet("SLUS-21572"));
        Assert.Equal("BIONICLE", again.TryGet("SLUS-20745")!.Title);
        Assert.False(again.TryGet("SLUS-20818")!.Found);
    }

    [Fact]
    public void StoringATitleTwiceKeepsTheSecondAnswer()
    {
        var cache = new DiscTitleCache(Database);
        cache.Store(new DiscTitleEntry("SLUS-20745", null, Found: false));
        cache.Store(new DiscTitleEntry("SLUS-20745", "Gnome 2", Found: true));

        var entry = new DiscTitleCache(Database).TryGet("SLUS-20745");

        Assert.NotNull(entry);
        Assert.True(entry.Found);
        Assert.Equal("Gnome 2", entry.Title);
    }
}
