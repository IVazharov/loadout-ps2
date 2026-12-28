using System.Text.RegularExpressions;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Library;

namespace Loadout.Bay;

/// <summary>F-I1: a change made from a page's list goes only to the PS2 the list was read from.</summary>
public sealed class ListedPs2Tests
{
    private const string Host = "127.0.0.1";

    private const string Partition = "PP.SLUS-20675.HDL.Mythic_s_Keep_";

    private static readonly InstalledGameRow Game = new(Partition, "Mythic's Keep", "SLUS-20675", 0, 0x40, 4, 0x14, 1);

    private static string Console(string id) =>
        "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n" + (id.Length == 0 ? "" : "console_id=" + id + "\n");

    private static FakeLoadoutBay Ps2(string id)
    {
        var bay = new FakeLoadoutBay(disk: new BayFreeSpace(1_953_525_168, 1_000_000_000)) { ConsoleInfo = Console(id) };
        bay.Files[(BayFolder.Art, "SLUS_206.75_COV.png")] = [1];
        bay.Files[(BayFolder.Cfg, "SLUS_206.75.cfg")] = [.. "$DMA=3\r\n"u8];
        return bay;
    }

    private static string? Key(string id) => BayConsoleInfo.Parse(Console(id)).ConsoleKey;

    [Fact]
    public async Task EveryChangeIsRefusedOnAnotherPs2BeforeItsFirstChange()
    {
        // Both PS2s have the game, under the same partition name, and answer at one address.
        using var bay = Ps2("BBBB");
        var list = ListedPs2.WithoutOpl(Host, Key("AAAA"));

        await RefusedAsync(() => BayGameChanges.RemoveAsync(list, Host, [Game], bay.Port));
        await RefusedAsync(() => BayGameChanges.EditAsync(list, Host, Partition, edit => edit with { Title = "New" }, bay.Port));
        await RefusedAsync(() => BayGameChanges.SaveSettingsAsync(list, Host, DiscOf("SLUS-20675"), 1, 3, bay.Port));
        await RefusedAsync(() => BayGameChanges.RemoveOplFilesAsync(list, Host, [DiscOf("SLUS-20675")], bay.Port));
        await RefusedAsync(() => BayUpgrade.PutOnHardDiskAsync(list, Host, new byte[] { 1 }, port: bay.Port));
        await RefusedAsync(() => list.ConnectAsync(Host, bay.Port));

        // Each asked which PS2 it is, and sent nothing else.
        Assert.All(bay.Commands, command => Assert.Contains(command, new[] { BayWire.CommandHello, BayWire.CommandConsoleInfo }));
        Assert.Equal(2, bay.Files.Count);
    }

    [Fact]
    public async Task TheRefusalSaysThatAnotherPs2AnswersAndToConnectAgain()
    {
        using var bay = Ps2("BBBB");

        var other = await RefusedAsync(() => ListedPs2.WithoutOpl(Host, Key("AAAA")).ConnectAsync(Host, bay.Port));
        Assert.Equal("Another PS2 answers at 127.0.0.1 now", other.Headline);
        Assert.Equal("The list is another PS2's, so nothing on this one was changed. Connect again to see what's on it.", other.Detail);

        // One that can't be told from another isn't called another.
        var perhaps = await RefusedAsync(() => ListedPs2.WithoutOpl(Host, null).ConnectAsync(Host, bay.Port));
        Assert.Equal("This may be another PS2", perhaps.Headline);
        Assert.EndsWith("so nothing on it was changed. Connect again, then try again.", perhaps.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSamePs2PassesAlsoAtANewAddress()
    {
        using var bay = Ps2("AAAA");

        (await ListedPs2.WithoutOpl("192.168.0.77", Key("AAAA")).ConnectAsync(Host, bay.Port)).Dispose();
        var removal = await BayGameChanges.RemoveOplFilesAsync(ListedPs2.WithoutOpl(Host, Key("AAAA")), Host, [DiscOf("SLUS-20675")], bay.Port);

        Assert.Equal(2, removal.Deleted.Count);
    }

    [Fact]
    public async Task APs2WithoutAnIdPassesAtTheListsAddressAlone()
    {
        using var bay = Ps2("");

        (await ListedPs2.WithoutOpl(Host + " ", null).ConnectAsync(Host, bay.Port)).Dispose();
        await RefusedAsync(() => ListedPs2.WithoutOpl("192.168.0.77", null).ConnectAsync(Host, bay.Port));
        await RefusedAsync(() => ListedPs2.None.ConnectAsync(Host, bay.Port));

        // A list with an ID never goes to a PS2 without one, nor the other way round: connecting again settles it.
        await RefusedAsync(() => ListedPs2.WithoutOpl(Host, Key("AAAA")).ConnectAsync(Host, bay.Port));
        bay.ConsoleInfo = Console("AAAA");
        await RefusedAsync(() => ListedPs2.WithoutOpl(Host, null).ConnectAsync(Host, bay.Port));
    }

    [Fact]
    public async Task TheListKnowsItsPs2WithoutBeingAsked()
    {
        using var bay = Ps2("AAAA");

        var library = await BayLibrary.ReadAsync(Host, bay.Port);

        Assert.Equal(ListedPs2.WithoutOpl(Host, Key("AAAA")), library.Ps2);
        Assert.False(library.LimitTold);
    }

    // The rule holds only where the pages ask for it: the Apps page connects by itself for Connect's own read and the read
    // after a change alone, and every other connection of it, and each of Installed Games' own, goes through ListedPs2.
    [Fact]
    public void ThePagesConnectForAChangeOnlyThroughTheirList()
    {
        const string Direct = "LoadoutBayClient.ConnectAsync(";
        var pages = Path.Combine(RepoRoot(), "src", "Loadout.App", "ViewModels");
        var apps = File.ReadAllText(Path.Combine(pages, "AppsViewModel.cs"));
        Assert.Equal(2, Regex.Count(apps, Regex.Escape(Direct)));
        Assert.Contains(Direct, Method(apps, "RefreshAsync"), StringComparison.Ordinal);
        Assert.Contains(Direct, Method(apps, "ReadAgainAsync"), StringComparison.Ordinal);
        Assert.DoesNotContain(Direct, File.ReadAllText(Path.Combine(pages, "AppsViewModel.Add.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain(Direct, File.ReadAllText(Path.Combine(pages, "InstalledGamesViewModel.cs")), StringComparison.Ordinal);

        // Small fixes 7: the Memory cards tab, its reads too, and the answers about a save that may not be whole.
        Assert.All(
            [.. Directory.GetFiles(pages, "CardsTabViewModel*.cs"), Path.Combine(pages, "CardPutRights.cs")],
            file => Assert.DoesNotContain(Direct, File.ReadAllText(file), StringComparison.Ordinal));
    }

    // Nothing connected yet, a Loadout Bay that gives no ID, or another address typed since: what is at the address is what was meant.
    [Fact]
    public void AnInstallKeepsThePs2ShownOnlyWhereItIsTheOneAtItsAddress()
    {
        var shown = ListedPs2.WithoutOpl("192.168.0.20", "aaaa");

        Assert.Equal(shown, InstallTarget.Ps2("192.168.0.20", shown).Listed);
        Assert.Equal(shown, InstallTarget.Ps2(" 192.168.0.20 ", shown).Listed);
        Assert.Null(InstallTarget.Ps2("192.168.0.21", shown).Listed);
        Assert.Null(InstallTarget.Ps2("192.168.0.20", ListedPs2.WithoutOpl(shown.Host, null)).Listed);
        Assert.Null(InstallTarget.Ps2("192.168.0.20", ListedPs2.WithoutOpl(shown.Host, string.Empty)).Listed);
        Assert.Null(InstallTarget.Ps2("192.168.0.20").Listed);

        // Where Loadout knows several, one that isn't known to be there is no target at all; and by neither rule does the partition of the read come along.
        var there = InstallTarget.Ps2("192.168.0.20", ListedPs2.Of("192.168.0.20", "aaaa", "+OPL"), several: true).Listed!;
        Assert.Equal(("aaaa", null), (there.ConsoleKey, there.OplPartition));
        Assert.Equal(ListedPs2.WithoutOpl("192.168.0.21", null), InstallTarget.Ps2("192.168.0.21", shown, several: true).Listed);
        Assert.Equal(ListedPs2.WithoutOpl("192.168.0.20", null), InstallTarget.Ps2("192.168.0.20", several: true).Listed);
    }

    private static string Method(string source, string name)
    {
        var at = source.IndexOf("private async Task " + name + "(", StringComparison.Ordinal);
        return source[at..source.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    private static async Task<OtherPs2Exception> RefusedAsync(Func<Task> change) => await Assert.ThrowsAsync<OtherPs2Exception>(change);

    private static DiscId DiscOf(string id) => DiscId.TryParse(id, out var disc) ? disc : throw new ArgumentException("Not a disc ID.", nameof(id));

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Loadout.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository's root (Loadout.slnx) was not found above " + AppContext.BaseDirectory);
    }

    // A new address is no other PS2, and one that can't be told isn't called another.
    [Fact]
    public void TwoPagesListsAreOfOnePs2ByItsKey()
    {
        var apps = ListedPs2.WithoutOpl("192.168.0.21", "aaaa");

        Assert.Null(apps.Other(ListedPs2.WithoutOpl("192.168.0.20", "AAAA")));
        Assert.Null(ListedPs2.WithoutOpl("192.168.0.20", null).Other(ListedPs2.WithoutOpl("192.168.0.20 ", null)));
        Assert.Equal("Another PS2 answers at 192.168.0.21 now", ListedPs2.WithoutOpl("192.168.0.20", "bbbb").Other(apps)!.Headline);
        Assert.Equal("This may be another PS2", ListedPs2.WithoutOpl("192.168.0.21", null).Other(apps)!.Headline);
        Assert.Equal("This may be another PS2", ListedPs2.WithoutOpl("192.168.0.20", null).Other(ListedPs2.WithoutOpl("192.168.0.21", null))!.Headline);
    }

    // To read again, or to lead back to a page's list: the key, or where one of the two has none, the address.
    [Fact]
    public void OneWithoutAKeyMayBeTheOneAtItsAddress()
    {
        var shown = ListedPs2.WithoutOpl("192.168.0.20", "aaaa");
        Assert.True(shown.MayBe(ListedPs2.WithoutOpl("192.168.0.21", "AAAA")));
        Assert.False(shown.MayBe(ListedPs2.WithoutOpl("192.168.0.20", "bbbb")));
        foreach (var unnamed in new[] { null, string.Empty })
        {
            Assert.Equal((true, true), (shown.MayBe(ListedPs2.WithoutOpl("192.168.0.20 ", unnamed)), ListedPs2.WithoutOpl("192.168.0.20 ", unnamed).MayBe(shown)));
            Assert.Equal((false, false), (shown.MayBe(ListedPs2.WithoutOpl("192.168.0.21", unnamed)), ListedPs2.WithoutOpl("192.168.0.21", unnamed).MayBe(shown)));
        }
    }

    // A refused Save asks to connect again, which reads the list again: the changes come back with the game.
    [Fact]
    public void UnsavedChangesComeBackWithTheirGameOnTheirPs2()
    {
        var edits = new HeldGameEdits(ListedPs2.WithoutOpl("192.168.0.20", "aaaa"), Partition, "New", null, null, 3);

        Assert.Same(Game, edits.In(ListedPs2.WithoutOpl("192.168.0.21", "aaaa"), [Game]));
        Assert.Null(edits.In(ListedPs2.WithoutOpl("192.168.0.20", "bbbb"), [Game]));
        Assert.Null(edits.In(ListedPs2.WithoutOpl("192.168.0.20", "aaaa"), [Game with { PartitionName = "PP.OTHER" }]));

        // A list that named no key, or no PS2, at the address the game is found at now: only shown again, never written unasked.
        Assert.Same(Game, (edits with { Ps2 = ListedPs2.WithoutOpl("192.168.0.20", null) }).In(ListedPs2.WithoutOpl("192.168.0.20", "aaaa"), [Game]));
        Assert.Null((edits with { Ps2 = ListedPs2.WithoutOpl("192.168.0.20", null) }).In(ListedPs2.WithoutOpl("192.168.0.21", "aaaa"), [Game]));
        Assert.Same(Game, (edits with { Ps2 = null }).In(ListedPs2.WithoutOpl("192.168.0.21", "aaaa"), [Game]));
    }

    // The yes to empty cards was given for another PS2's.
    [Fact]
    public async Task AnInstallAskedAboutAnotherPs2sMemoryCardsSendsNothing()
    {
        using var bay = Ps2("BBBB");
        var cards = new MemoryCardRequest(8, [], ReplaceExisting: true) { Ps2 = ListedPs2.WithoutOpl(Host, Key("AAAA")) };

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => BayQueueInstaller.RunAsync(Host, [], port: bay.Port, dataPort: bay.DataPort, memoryCards: cards));

        Assert.Equal("Another PS2 answers at 127.0.0.1 now. The memory cards Loadout asked about are another PS2's, so nothing was installed. Choose Install again.", failure.Message);
        await BayQueueInstaller.RunAsync(Host, [], port: bay.Port, dataPort: bay.DataPort, memoryCards: cards with { Ps2 = bay.Listed });
    }

    [Fact]
    public async Task TheMemoryCardsPlanNamesItsPs2()
    {
        using var bay = Ps2("AAAA");

        var (plans, ps2, waits) = await BayMemoryCards.PlanWithPs2Async(Host, [], bay.Port);
        Assert.Null(waits);

        Assert.Empty(plans);
        Assert.Equal(bay.Listed, ps2);
    }

    // A Loadout Bay too old to say which PS2 it runs on, and a refusal's connection.
    [Fact]
    public async Task ALoadoutBayThatCantSayWhichPs2ItIsPassesAtTheListsAddress()
    {
        using var bay = Ps2("AAAA");
        bay.KnowsPaths = false;

        (await ListedPs2.WithoutOpl(Host, null).ConnectAsync(Host, bay.Port)).Dispose();
        await Assert.ThrowsAsync<LoadoutBayException>(() => ListedPs2.WithoutOpl(Host, Key("AAAA")).ConnectAsync(Host, bay.Port));
    }

    [Fact]
    public async Task ARefusalLeavesNoConnectionOpen()
    {
        using var bay = Ps2("BBBB");
        await RefusedAsync(() => ListedPs2.WithoutOpl(Host, Key("AAAA")).ConnectAsync(Host, bay.Port));

        // Loadout Bay serves one connection at a time: another gets its answer only once the last is closed.
        using var next = await LoadoutBayClient.ConnectAsync(Host, bay.Port).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.NotNull(await next.GetConsoleInfoAsync().WaitAsync(TimeSpan.FromSeconds(3)));
    }

    // The App has no tests: what it must hand on, by its source.
    [Fact]
    public void ThePagesHandOnWhatTheRulesNeed()
    {
        var pages = Path.Combine(RepoRoot(), "src", "Loadout.App", "ViewModels");
        // The rest of it is held by the App's own tests (Ps2Tests).
        var installed = File.ReadAllText(Path.Combine(pages, "InstalledGamesViewModel.cs"));
        Assert.Contains("CanEdit => _listed is not null &&", installed, StringComparison.Ordinal);
    }

    // R3: only what isn't saved is said to be, and modes held before stay held.
    [Fact]
    public void HeldChangesLeaveOutWhatTheGameHasAndKeepTheModes()
    {
        var edits = new HeldGameEdits(ListedPs2.WithoutOpl(Host, "aaaa"), Partition, "New", 0x12, null, null);

        Assert.Null(edits.Over(Game with { Title = "New", DiscType = 0x12 }));
        Assert.Equal(edits with { DiscType = null }, edits.Over(Game with { DiscType = 0x12 }));
        Assert.Equal(edits with { Title = null, DiscType = null, Dma = 3 }, (edits with { Dma = 3 }).Over(Game with { Title = "New", DiscType = 0x12 }));

        var before = new HeldGameEdits(ListedPs2.WithoutOpl("192.168.0.9", "AAAA"), Partition, "Older", null, 0x81, 2);
        Assert.Equal(edits with { CompatibilityModes = 0x81, Dma = 2 }, edits.With(before));
        Assert.Equal(edits with { CompatibilityModes = 0x01, Dma = 2 }, (edits with { CompatibilityModes = 0x01 }).With(before));
        Assert.Equal(edits, edits.With(null));
        Assert.Equal(edits, edits.With(before with { PartitionName = "PP.OTHER" }));
        Assert.Equal(edits, edits.With(before with { Ps2 = ListedPs2.WithoutOpl(Host, "bbbb") }));
    }

    // R6: a PS2 that can't be told isn't called another.
    [Fact]
    public async Task AnInstallOnAPs2ThatCantBeToldSaysMayBe()
    {
        using var bay = Ps2("BBBB");
        var cards = new MemoryCardRequest(8, [], ReplaceExisting: true) { Ps2 = ListedPs2.WithoutOpl(Host, null) };

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => BayQueueInstaller.RunAsync(Host, [], port: bay.Port, dataPort: bay.DataPort, memoryCards: cards));

        Assert.Equal("This may be another PS2. The memory cards Loadout asked about may be another PS2's, so nothing was installed. Choose Install again.", failure.Message);
    }

    // More of what the App must hand on, by its source: each compiles without it.
    [Fact]
    public void ThePagesHandOnWhatTheReCheckFoundUntested()
    {
        string Page(string name) => File.ReadAllText(Path.Combine(RepoRoot(), "src", "Loadout.App", "ViewModels", name));
        var install = Page("InstallViewModel.cs");
        Assert.Contains("(plans, ps2, waits) = await BayMemoryCards.PlanWithPs2Async(", install, StringComparison.Ordinal);
        Assert.Contains("Ps2 = ps2 }", install, StringComparison.Ordinal);
        Assert.Contains("keepTitle: renamed is null", Page("AppsViewModel.cs"), StringComparison.Ordinal);
        var main = Page("MainViewModel.cs");
        Assert.Contains("Installed.ShowRead(titled, titled.Host);", main, StringComparison.Ordinal);

        // R4: after Put Loadout Bay on the hard disk, PS2 Setup reads the address the Apps page used, not that of its last read.
        var setup = Page("SetupViewModel.cs");
        var put = setup[setup.IndexOf("private async Task PutBayAsync(", StringComparison.Ordinal)..];
        put = put[..put.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("_hostFor().Trim()", put, StringComparison.Ordinal);
        Assert.DoesNotContain(".Host", put, StringComparison.Ordinal);
    }
}
