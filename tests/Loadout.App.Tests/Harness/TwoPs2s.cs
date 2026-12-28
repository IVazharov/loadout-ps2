using System.Net;
using System.Text;
using System.Windows.Threading;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// Living room and Bedroom: two PS2s, each with games, an app, OPL's settings, a start-up menu, saves and files of its own, and Loadout, which has met
/// both and has Living room picked. While it lives, whatever the window could draw is looked at: nothing of a PS2 stands there while the other is
/// the one picked.
/// </summary>
internal sealed class TwoPs2s : IDisposable
{
    public const string LivingId = "console_id=0123456789ABCDEF", BedroomId = "console_id=FEDCBA9876543210";

    /// <summary>A Loadout Bay's commands that only read; any other changes something on the PS2.</summary>
    public static readonly uint[] Reads =
    [
        BayWire.CommandHello, BayWire.CommandFreeSpace, BayWire.CommandListGames, BayWire.CommandReadEntry, BayWire.CommandReadSectors, BayWire.CommandChecksumSectors,
        BayWire.CommandFileList, BayWire.CommandFileRead, BayWire.CommandFileRuns, BayWire.CommandFileSpace, BayWire.CommandConsoleInfo, BayWire.CommandPathList,
        BayWire.CommandPathClass, BayWire.CommandPathRead, BayWire.CommandPathTree, BayWire.CommandCardInfo, BayWire.CommandPathBrowse, BayWire.CommandPathClasses,
        BayWire.CommandPlaceSpace, BayWire.CommandPartList, BayWire.CommandOplStatus, BayWire.CommandInstallStatus, BayWire.CommandCheckStatus,
    ];

    private readonly List<string> _wrong = [];
    private readonly HashSet<FakeLoadoutBay> _off = [];
    private readonly Dispatcher _window = Dispatcher.CurrentDispatcher;
    private bool _looks;

    /// <param name="before">What else Loadout finds as it starts.</param>
    /// <param name="met">False for a Loadout that has never met either.</param>
    public TwoPs2s(Action<TestApp>? before = null, bool met = true)
    {
        Living = Ps2Tests.Ps2(out var living);
        LivingAt = living;
        Fill(Living, "Living", "SLUS_200.0", "BASLUS-20675SAVE");
        Bedroom = Ps2Tests.Ps2(out var bedroom);
        BedroomAt = bedroom;
        Bedroom.ConsoleInfo = Bedroom.ConsoleInfo.Replace(LivingId, BedroomId, StringComparison.Ordinal);
        Bedroom.Cards[0] = new FakeCard().WithFolder("BASLUS-30001SAVE").WithFile("BASLUS-30001SAVE/icon.sys", new byte[964]).WithFile("BASLUS-30001SAVE/BASLUS-30001SAVE", new byte[50_000]);
        Bedroom.PathFiles.Remove("mass0:/notes.txt");
        Fill(Bedroom, "Bedroom", "SLUS_300.0", "BASLUS-30001SAVE");
        App = new TestApp(app =>
        {
            Ps2Tests.At(app, LivingAt);
            if (met)
            {
                Assert.True(app.SaveStore.AddPs2(LivingKey, LivingAt, "Living room", DateTimeOffset.UtcNow.AddDays(-2)));
                Assert.True(app.SaveStore.AddPs2(BedroomKey, BedroomAt, "Bedroom", DateTimeOffset.UtcNow.AddDays(-3)));
                app.SettingsStore.Save(app.SettingsStore.Load() with { Ps2Key = LivingKey });

                // Asked already on both: the question isn't what these tests are about.
                app.SaveStore.SetAnswer(LivingKey, false);
                app.SaveStore.SetAnswer(BedroomKey, false);
            }

            // The backups in a folder of its own, not in the one every test shares.
            app.SettingsStore.Save(app.SettingsStore.Load() with { SavesFolder = Path.Combine(app.Folder, "Saves") });
            before?.Invoke(app);
        });
        Listen();
    }

    public static string LivingKey { get; } = BayConsoleInfo.Parse(LivingId + "\n").ConsoleKey!;

    public static string BedroomKey { get; } = BayConsoleInfo.Parse(BedroomId + "\n").ConsoleKey!;

    public FakeLoadoutBay Living { get; }

    public FakeLoadoutBay Bedroom { get; }

    public string LivingAt { get; }

    public string BedroomAt { get; }

    public TestApp App { get; }

    public MainViewModel Main => App.Main;

    /// <summary>One of them is switched off: nothing answers at its address.</summary>
    public void TurnOff(FakeLoadoutBay ps2)
    {
        ps2.Dispose();
        _off.Add(ps2);
    }

    /// <summary>The router gave the address of <paramref name="at"/> to the other one: that PS2 answers there now, with all that is on it.</summary>
    public void MoveTheOther(FakeLoadoutBay at)
    {
        var other = ReferenceEquals(at, Living) ? Bedroom : Living;
        (at.ConsoleInfo, at.Games, at.Cards[0]) = (other.ConsoleInfo, other.Games, other.Cards[0]);
        Copy(other.PathFiles, at.PathFiles);
        Copy(other.Files, at.Files);
        at.PathFolders.Clear();
        at.PathFolders.UnionWith(other.PathFolders);
    }

    /// <summary>Each answers at the other's address.</summary>
    public void Swap()
    {
        var living = (Living.ConsoleInfo, Living.Games, Card: Living.Cards[0], Paths: new Dictionary<string, byte[]>(Living.PathFiles), Files: new Dictionary<(BayFolder, string), byte[]>(Living.Files), Folders: Living.PathFolders.ToList());
        MoveTheOther(Living);
        (Bedroom.ConsoleInfo, Bedroom.Games, Bedroom.Cards[0]) = (living.ConsoleInfo, living.Games, living.Card);
        Copy(living.Paths, Bedroom.PathFiles);
        Copy(living.Files, Bedroom.Files);
        Bedroom.PathFolders.Clear();
        Bedroom.PathFolders.UnionWith(living.Folders);
    }

    /// <summary>Its own pages, as a person would open them after a Connect: Apps, then PS2 Setup's four tabs.</summary>
    public async Task OpenEveryPage()
    {
        await Ps2Tests.Connect(App);
        await Quiet();
        Main.SelectedPage = Main.Pages[4];
        await Quiet();
        Main.SelectedPage = Main.Pages[5];
        await Quiet();
        Main.Setup.ShowsCardsTab = true;
        await Quiet();
        Main.Setup.ShowsFilesTab = true;
        await Quiet();
        Main.SelectedPage = Main.Pages[3];
        await Quiet();
        Main.SelectedPage = Main.Pages[0];
        await Quiet();
    }

    /// <summary>Nothing reads a PS2 any more, in the background neither, and no pick is on its way.</summary>
    public async Task Quiet()
    {
        for (var i = 0; i < 3; i++)
        {
            await Ui.Idle();
            await Ui.Until(() => Main.Setup.IsIdle && Main.Apps.IsIdle && Main.BayTurn.Holder is null && Main.UpdateWaits() is null && !Main.IsPicking);
        }
    }

    /// <summary>What has a PS2's name or list on it, by page: "Living" or "Bedroom" for each that shows something of one.</summary>
    public IReadOnlyList<(string Page, string Of)> Shown()
    {
        var shown = new List<(string, string)>();
        void See(string page, IEnumerable<string?> texts)
        {
            foreach (var text in texts.OfType<string>())
            {
                foreach (var of in new[] { "Living", "Bedroom" })
                {
                    if (text.Contains(of == "Living" ? "Living " : "Bedroom ", StringComparison.Ordinal) && !text.Contains("Living room", StringComparison.Ordinal)
                        && !text.Contains("Bedroom isn't", StringComparison.Ordinal))
                    {
                        shown.Add((page, of));
                    }
                }
            }
        }

        void Of(string page, string? key)
        {
            if (key == LivingKey)
            {
                shown.Add((page, "Living"));
            }
            else if (key == BedroomKey)
            {
                shown.Add((page, "Bedroom"));
            }
        }

        Of("Installed Games", Main.Installed.Listed?.ConsoleKey);
        See("Installed Games", Main.Installed.Games.Select(game => game.Title));
        See("Artwork", Main.Artwork.Games.Select(game => game.Title));
        Of("Apps", Main.Apps.ListedOn?.ConsoleKey);
        See("Apps", Main.Apps.Apps.Select(app => app.View.App?.Title));
        Of("PS2 Setup", Main.Setup.Snapshot?.Info.ConsoleKey);
        foreach (var card in Main.Setup.MemoryCards.Rows.OfType<CardItem>())
        {
            if (card.Card?.Source.Key is { } source)
            {
                Of("Memory cards", source.StartsWith(LivingKey, StringComparison.Ordinal) ? LivingKey : source.StartsWith(BedroomKey, StringComparison.Ordinal) ? BedroomKey : null);
            }
        }

        See("Files", Main.Setup.Files.Files.Select(row => row.Name.StartsWith("Living", StringComparison.Ordinal) ? "Living " : row.Name.StartsWith("Bedroom", StringComparison.Ordinal) ? "Bedroom " : null));
        return shown;
    }

    /// <summary>From here on: what changed on either PS2, and by which commands.</summary>
    public static void NothingChangedOn(FakeLoadoutBay ps2, int from) =>
        Assert.All(ps2.Commands.Skip(from), command => Assert.Contains(command, Reads));

    /// <summary>All that is on a PS2, to compare.</summary>
    public static string Everything(FakeLoadoutBay ps2) => string.Join(
        '\n',
        ps2.Games.Select(game => game.Partition + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(game.Header))[..12])
            .Concat(ps2.PathFolders.Order(StringComparer.Ordinal))
            .Concat(ps2.PathFiles.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => file.Key + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Value))[..12]))
            .Concat(ps2.Files.Select(file => file.Key + " " + file.Value.Length).Order(StringComparer.Ordinal))
            .Concat(ps2.Cards[0]!.Names(string.Empty))
            .Concat(ps2.Installed is { Length: > 0 } installed ? [installed.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)] : []));

    public void Dispose()
    {
        try
        {
            App.Dispose();
        }
        finally
        {
            foreach (var ps2 in new[] { Living, Bedroom }.Where(ps2 => !_off.Contains(ps2)))
            {
                ps2.Dispose();
            }
        }

        Assert.True(_wrong.Count == 0, "Something of one PS2 stood under the other's name: " + string.Join("; ", _wrong.Distinct()));
    }

    /// <summary>Both at the search's end, or only those given, so that a Connect that finds nobody, or somebody else, looks further.</summary>
    public static IDisposable Network(params string[] found) =>
        new Search((_, _, _) => Task.FromResult<IReadOnlyList<FoundBay>>([.. found.Select(at => new FoundBay(IPAddress.Parse(at), ProductInfo.Version, 0, true))]));

    /// <summary>A search that goes on until it is cancelled.</summary>
    public static IDisposable NetworkWithoutAnEnd() => new Search(async (_, _, stop) =>
    {
        await Task.Delay(Timeout.Infinite, stop);
        return [];
    });

    private static void Copy<TKey>(Dictionary<TKey, byte[]> from, Dictionary<TKey, byte[]> to)
        where TKey : notnull
    {
        to.Clear();
        foreach (var (key, value) in from)
        {
            to[key] = value;
        }
    }

    private static void Fill(FakeLoadoutBay ps2, string name, string ids, string save)
    {
        ps2.Games =
        [
            ("PP." + ids.Replace('_', '-').Replace(".", string.Empty, StringComparison.Ordinal) + "1.HDL.One", BayGameTests.Synthetic(name + " one", ids + "1")),
            ("PP." + ids.Replace('_', '-').Replace(".", string.Empty, StringComparison.Ordinal) + "2.HDL.Two", BayGameTests.Synthetic(name + " two", ids + "2")),
        ];
        Ps2Tests.PutApp(ps2, name.ToUpperInvariant(), name + " app");
        ps2.PathFiles["mass0:/" + name + ".txt"] = new byte[40];
        ps2.WithFile("hdd0:+OPL/conf_opl.cfg", Encoding.ASCII.GetBytes("scrolling=1\r\nremember_last=0\r\n"));
        ps2.WithLauncher("fmcb", SetupScenes.FreeHdBootCnf, Encoding.ASCII.GetBytes(SetupScenes.MenuText(
            "Open PS2 Loader|hdd0:+OPL:pfs:/APPS/" + name.ToUpperInvariant() + "/BOOT.ELF", name + " item|mass:/B.ELF")));
        Assert.NotNull(ps2.Cards[0]);
        Assert.Contains(save, ps2.Cards[0]!.Names(string.Empty));
    }

    // Looked at once the window would draw it, not in the middle of what changes it.
    private void Listen()
    {
        void Heard(object? sender, EventArgs e)
        {
            if (_looks || !_window.CheckAccess())
            {
                return;
            }

            _looks = true;
            _ = _window.BeginInvoke(DispatcherPriority.Render, Look);
        }

        Main.Installed.PropertyChanged += Heard;
        Main.Installed.Games.CollectionChanged += Heard;
        Main.Artwork.Games.CollectionChanged += Heard;
        Main.Apps.PropertyChanged += Heard;
        Main.Apps.Apps.CollectionChanged += Heard;
        Main.Setup.PropertyChanged += Heard;
        Main.Setup.MemoryCards.PropertyChanged += Heard;
        Main.Setup.Files.PropertyChanged += Heard;
        Main.Ps2s.PropertyChanged += Heard;
    }

    private void Look()
    {
        _looks = false;
        var picked = Main.Ps2s.PickedKey;
        var other = picked == LivingKey ? "Bedroom" : picked == BedroomKey ? "Living" : null;
        _wrong.AddRange(Shown().Where(shown => shown.Of == other).Select(shown => shown.Page + " showed " + shown.Of + "'s"));
    }

    private sealed class Search : IDisposable
    {
        private readonly StartOptions _before = StartOptions.Current;

        public Search(NetworkSearch.Finder finds) => StartOptions.Current = _before with
        {
            Search = new NetworkSearch(off: false, () => [new LocalNetwork(IPAddress.Loopback, 8)], finds),
        };

        public void Dispose() => StartOptions.Current = _before;
    }
}
