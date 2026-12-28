using System.Net;
using Loadout.Cards;
using Loadout.Files;
using Loadout.Setup;

namespace Loadout.Bay;

/// <summary>
/// The search for the PS2 that Connect and the button beside it share: when Connect looks first, which of those found is taken, and what is
/// said where there is none. Every search here is made up; nothing is sent.
/// </summary>
public sealed class BaySearchTests
{
    private static readonly LocalNetwork Network = new(IPAddress.Parse("127.0.0.5"), 29);

    private static readonly FoundBay First = new(IPAddress.Parse("10.0.0.61"), "0.12.0", BayWire.ProtocolVersion, true);

    private static readonly FoundBay Second = new(IPAddress.Parse("10.0.0.62"), "0.11.2", BayWire.ProtocolVersion, true);

    private static NetworkSearch Search(bool off = false, params FoundBay[] found) =>
        new(off, () => [Network], (_, _, _) => Task.FromResult<IReadOnlyList<FoundBay>>(found));

    [Theory]
    [InlineData("", false, true)]
    [InlineData("  ", false, true)]
    [InlineData("10.0.0.60", false, false)]
    [InlineData("", true, false)]
    [InlineData("10.0.0.60", true, false)]
    public void ConnectLooksForThePs2OnlyWithoutAnAddress(string host, bool off, bool looks) =>
        Assert.Equal(looks, BaySearch.ConnectLooks(host, Search(off)));

    [Fact]
    public async Task WithTheSearchOffNothingIsLookedForAndNothingFound()
    {
        var notes = new List<string>();
        var result = await BaySearch.RunAsync(Search(off: true, First), notes.Add, CancellationToken.None);

        Assert.True(result.Off);
        Assert.Empty(result.Found);
        Assert.Empty(notes);
        Assert.Equal(NetworkSearch.OffLine, BaySearch.NoneFound(result));
    }

    // A page that needs the PS2 and has no address says where to get one; while nothing is searched, never that Connect finds it.
    [Fact]
    public void WithoutAnAddressItSaysWhereToGetOne()
    {
        Assert.Equal("Connect on Installed Games finds the PS2. Or, in Settings, enter the address Loadout Bay shows on the TV.", BaySearch.NoAddress(Search()));
        Assert.Equal("In Settings, enter the address Loadout Bay shows on the TV.", BaySearch.NoAddress(Search(off: true)));
    }

    // Nobody typed an address: the only PS2 there is becomes it, without a question.
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("10.0.0.61")]
    [InlineData(" 10.0.0.61 ")]
    public void TheOnlyOneFoundIsTakenWhereNoOtherAddressIsSet(string host) =>
        Assert.Same(First, BaySearch.Take([First], host, _ => throw new InvalidOperationException("chosen"), _ => throw new InvalidOperationException("asked")));

    private const string LookAt =
        "Is Loadout Bay's screen on the TV? Is the PS2 on this PC's network? Does Windows Firewall let Loadout through?";

    // An address somebody typed goes only by a yes, whoever answers on the network.
    [Theory]
    [InlineData("10.0.0.60")]
    [InlineData("my-ps2.local")]
    public void AnAddressSetInSettingsGoesOnlyByAYes(string host)
    {
        var asked = new List<FoundBay>();
        Assert.Null(BaySearch.Take([First], host, _ => 0, bay => { asked.Add(bay); return false; }));
        Assert.Equal([First], asked);
        Assert.Same(First, BaySearch.Take([First], host, _ => null, _ => true));
    }

    [Fact]
    public void OfSeveralThePersonChooses()
    {
        Assert.Same(Second, BaySearch.Take([First, Second], "", _ => 1, _ => throw new InvalidOperationException("asked")));
        Assert.Null(BaySearch.Take([First, Second], "", _ => null, _ => true));
        Assert.Null(BaySearch.Take([], "", _ => 0, _ => true));
    }

    [Fact]
    public void WhereNoneIsFoundItSaysWhatToLookAt()
    {
        Assert.Equal("Couldn't find the PS2", BaySearch.CantFind);
        Assert.Equal(LookAt, BaySearch.NoneFound(new BaySearchResult([], false, "")));
        Assert.EndsWith("through? Searched 10.0.0.0/24 of a larger network.", BaySearch.NoneFound(new BaySearchResult([], false, "Searched 10.0.0.0/24 of a larger network.")), StringComparison.Ordinal);
        Assert.Equal("This PC has no network connection.", BaySearch.NoneFound(new BaySearchResult([], true, "")));
    }

    // A failed Connect in plain words: no port, none of Windows' own, and what was looked for only where it was.
    [Fact]
    public void AFailedConnectSaysWhatToLookAt()
    {
        const string Host = "192.168.77.2";
        Assert.Equal("Couldn't reach the PS2", BaySearch.CantReach);
        Assert.Equal("Nothing answered at 192.168.77.2. Is the PS2 on, with Loadout Bay's screen on the TV?", BaySearch.NoAnswer(Host));
        Assert.Equal("Nothing answered at 192.168.77.2. Is Loadout Bay's screen on the TV, and does it show this address?", BaySearch.NoAnswerCheckAddress(Host));

        // With an address or without one, the same causes: a PS2 that is on is kept away by another network or by Windows Firewall.
        Assert.Equal("Nothing answered at 192.168.77.2 or elsewhere. " + LookAt, BaySearch.NoAnswerNorFound(Host, new BaySearchResult([], false, "")));
        Assert.Equal("Nothing answered at 192.168.77.2. This PC has no network connection.", BaySearch.NoAnswerNorFound(Host, new BaySearchResult([], true, "")));
        Assert.Equal(BaySearch.NoAnswerCheckAddress(Host), BaySearch.NoAnswerNorFound(Host, new BaySearchResult([], false, "", Off: true)));
    }

    // Connect finds a PS2 that has no address yet, so no page sends anybody to Settings first.
    [Fact]
    public void EveryPageThatIsntConnectedSaysTheSame()
    {
        Assert.Equal("Start Loadout Bay on the PS2, then Connect.", BaySearch.Start(hasAddress: true));
        Assert.Equal("Start Loadout Bay on the PS2, then Connect: Loadout finds it on your network.", BaySearch.Start(hasAddress: false));
        foreach (var has in new[] { false, true })
        {
            Assert.Equal(BaySearch.Start(has), SetupTexts.NotConnected(has).Detail);
        }

        // PS2 Setup's status says it on every tab, so no tab's card says it again: the card says what the tab is for.
        foreach (var card in new[] { SetupTexts.NotConnectedCard(), CardTexts.NotConnectedCard(), FilesTexts.NotConnectedCard() })
        {
            Assert.StartsWith("Connect to see the PS2's ", card.Headline, StringComparison.Ordinal);
            Assert.DoesNotContain("Start Loadout Bay", card.Detail, StringComparison.Ordinal);
            Assert.Equal(["Connect", BaySearch.Button], card.Buttons);
        }
    }

    // A new name for the button is one line: nothing else in the app writes it out.
    [Fact]
    public void TheButtonsNameStandsInOnePlace()
    {
        Assert.Equal("Find the PS2", BaySearch.Button);
        Assert.Equal("_" + BaySearch.Button, BaySearch.ButtonLabel);
        Assert.Equal("Looks on your network for the PS2 running Loadout Bay, sets its address in Settings and connects.", BaySearch.ButtonTip);
        var sources = Path.Combine(Root(), "src");
        var written = Directory.EnumerateFiles(sources, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => File.ReadLines(path).Select(line => (Path: Path.GetFileName(path), Line: line.Trim())))
            .Where(line => !line.Line.StartsWith("//", StringComparison.Ordinal) && !line.Line.StartsWith("<!--", StringComparison.Ordinal))
            .Where(line => line.Line.Split('"').Where((_, at) => at % 2 == 1).Any(text => text.Contains(BaySearch.Button, StringComparison.Ordinal)))
            .ToList();

        Assert.Equal("BaySearch.cs", Assert.Single(written).Path);
    }

    // What was found are PS2s, wherever a person reads or hears it, as on Settings.
    [Fact]
    public void WhatWasFoundIsNeverCalledLoadoutBays()
    {
        var sources = Path.Combine(Root(), "src");
        Assert.DoesNotContain(
            Directory.EnumerateFiles(sources, "*.*", SearchOption.AllDirectories)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".xaml", StringComparison.Ordinal))
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .SelectMany(path => File.ReadLines(path).Select(line => line.Trim()))
                .Where(line => !line.StartsWith("//", StringComparison.Ordinal) && !line.StartsWith("<!--", StringComparison.Ordinal)),
            line => line.Contains("Loadout Bays", StringComparison.Ordinal));
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Loadout.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("The repository's root was not found.");
    }
}
