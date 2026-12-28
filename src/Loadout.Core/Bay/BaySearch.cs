using System.Globalization;
using System.Net;

namespace Loadout.Bay;

/// <summary>
/// What a search for Loadout Bay found, and what to add when it found nothing; <see cref="Off"/> when the search is off
/// (<see cref="NetworkSearch.Variable"/>), so nothing was searched.
/// </summary>
public sealed record BaySearchResult(IReadOnlyList<FoundBay> Found, bool NoNetwork, string CutNote, bool Off = false);

/// <summary>
/// One search for Loadout Bay on this PC's networks, the probe and then the sweep, with what it is doing in words: for Settings, and for
/// each page's Connect and <see cref="Button"/>. And which of those found becomes the PS2 Loadout connects to (<see cref="Take"/>).
/// </summary>
public static class BaySearch
{
    /// <summary>
    /// The button that looks for the PS2, as every page, message, log line and screen reader names it. Its name stands here alone, so another
    /// one is a change of this line, and of the documents that name it, which OldNamesTests reads.
    /// </summary>
    public const string Button = "Find the PS2";

    /// <summary>What a page says after a PS2 that didn't answer, where it doesn't look for it itself.</summary>
    public const string LooksForIt = "Connect on Installed Games looks for it on your network.";

    /// <summary>The button's label, with its access key.</summary>
    public const string ButtonLabel = "_" + Button;

    /// <summary>The label while it looks.</summary>
    public const string Searching = "Searching…";

    /// <summary>What it does, where the page has Connect beside it; Settings' own only sets the address.</summary>
    public const string ButtonTip = "Looks on your network for the PS2 running Loadout Bay, sets its address in Settings and connects.";

    /// <summary>The line of Logs once somebody stopped it.</summary>
    public const string CancelledLine = "The search for the PS2 was cancelled.";

    /// <summary>A page's status while Connect or the button looks, over what the search does now.</summary>
    public const string Looking = "Looking for the PS2 on your network";

    /// <summary>The headline once a page's search found no PS2, over <see cref="NoneFound"/>.</summary>
    public const string CantFind = "Couldn't find the PS2";

    /// <summary>The headline when nothing answered at the address.</summary>
    public const string CantReach = "Couldn't reach the PS2";

    public const string Asking = "Asking the network…";

    public const string NoNetwork = "This PC has no network connection.";

    /// <summary>Settings' row under the address, its box, and what it does.</summary>
    public const string AtStartRow = "At the start";

    public const string ConnectsAtStart = "Connect when Loadout starts";

    private const string OnlyThere = "Only to the address above." + IfOff;

    // From two PS2s on.
    private const string OnlyToIt = "Only to the PS2 chosen above." + IfOff;

    private const string IfOff = " If the PS2 is off, Loadout shows the games it listed last.";

    private const string AddressFirst = "Enter the PS2's address first.";

    /// <summary>The line under that box, which is off while there is no address.</summary>
    public static string AtStartNote(bool hasAddress, bool several = false) => !hasAddress ? AddressFirst : several ? OnlyToIt : OnlyThere;

    /// <summary>The line of a page that isn't connected: what to do on the PS2 and here. Connect looks for a PS2 that has no address yet.</summary>
    public static string Start(bool hasAddress) =>
        hasAddress ? "Start Loadout Bay on the PS2, then Connect." : "Start Loadout Bay on the PS2, then Connect: Loadout finds it on your network.";

    /// <summary>
    /// Whether Connect looks for the PS2 first, as Settings has no address: not while the search is off, when it says so and links to
    /// Settings.
    /// </summary>
    public static bool ConnectLooks(string host, NetworkSearch search)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(search);
        return string.IsNullOrWhiteSpace(host) && !search.Off;
    }

    /// <summary>A page that needs the PS2 while Settings has no address.</summary>
    public const string NoAddressHeadline = "No PS2 address";

    /// <summary>
    /// What to do then: Connect on Installed Games looks for the PS2, or its address is typed in Settings; only that while the search is off,
    /// and so a Connect says it that couldn't look.
    /// </summary>
    public static string NoAddress(NetworkSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        const string Type = "n Settings, enter the address Loadout Bay shows on the TV.";
        return search.Off ? "I" + Type : "Connect on Installed Games finds the PS2. Or, i" + Type;
    }

    /// <summary>
    /// The one of those found that Loadout connects to from now on; null for none. The only one is taken unasked where Settings has no address
    /// (<paramref name="host"/>) or has this one: an address set there goes only by a yes (<paramref name="replace"/>). Of several the person
    /// chooses (<paramref name="choose"/>).
    /// </summary>
    public static FoundBay? Take(IReadOnlyList<FoundBay> found, string host, Func<IReadOnlyList<FoundBay>, int?> choose, Func<FoundBay, bool> replace)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(replace);
        return found.Count switch
        {
            0 => null,
            1 => string.IsNullOrWhiteSpace(host) || IsAt(found[0], host.Trim()) || replace(found[0]) ? found[0] : null,
            _ => choose(found) is { } index ? found[index] : null,
        };
    }

    /// <summary>Why a search found no PS2, and what to look at, under <see cref="CantFind"/>.</summary>
    public static string NoneFound(BaySearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Off ? NetworkSearch.OffLine
            : result.NoNetwork ? NoNetwork
            : (LookAt + " " + result.CutNote).TrimEnd();
    }

    // What keeps a PS2 from being found, for somebody who sees its screen and for somebody who doesn't. Short: a status has two lines for it
    // beside the link to Settings (StatusFitTests).
    private const string LookAt =
        "Is Loadout Bay's screen on the TV? Is the PS2 on this PC's network? Does Windows Firewall let Loadout through?";

    private const string NothingAnswered = "Nothing answered at ";

    private const string IsItOn = ". Is the PS2 on, with Loadout Bay's screen on the TV?";

    /// <summary>Nothing took the connection at the address: what to look at. The port and Windows' own words are for the Logs page.</summary>
    public static string NoAnswer(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return NothingAnswered + host + IsItOn;
    }

    /// <summary>Whether a line is what the Connect of a job says that reached nobody (<see cref="NoAnswer"/>, <see cref="OnButSilent"/>), and nothing else.</summary>
    internal static bool IsNoAnswer(string line) =>
        line == OnButSilent || (line.StartsWith(NothingAnswered, StringComparison.Ordinal) && line.EndsWith(IsItOn, StringComparison.Ordinal));

    /// <summary>
    /// The PS2 is off, or its Loadout Bay isn't started, as Loadout starts and connects by itself (<see cref="ConnectsAtStart"/>): no failure of
    /// anybody's, so what to do next and no more.
    /// </summary>
    public static string NoAnswerAtStart(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return "The PS2 didn't answer at " + host + ". Turn it on, start Loadout Bay, then Connect.";
    }

    /// <summary>The headline of a page's Connect where Loadout Bay's port took the connection and no answer came, over <see cref="OnButSilent"/>.</summary>
    public const string DoesntAnswer = "Loadout Bay doesn't answer";

    /// <summary>
    /// What to do then. Loadout can't tell why: Loadout Bay takes the connection of a second PC and answers it once the first has left, it ends what it
    /// was at when a PC went (a game's check, a big folder, OPL's new partition being made) before it takes the next one, or it hangs. The TV can,
    /// by its figures going on, but not where another PC copies files: that shows none, only that the PS2 must stay on, for as long as the copy takes. A PS2
    /// switched off in the middle of any of it is worse than no advice, so that comes last, only where no other PC uses it, and only after the longest single
    /// request Loadout allows (<see cref="LoadoutBayClient.PartitionRepairTimeout"/>).
    /// </summary>
    public const string OnButSilent =
        "Loadout Bay is on but doesn't answer. It may be busy, also for another PC. Look at the TV: once it's done, press Connect. "
        + "Switch the PS2 off and on only if no other PC uses it and the TV still says the same after 15 minutes.";

    /// <summary>Whether a line says <see cref="OnButSilent"/>, whatever stands before or after it: it is long, and none of it may be cut.</summary>
    public static bool SaysOnButSilent(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Contains(OnButSilent[..^1], StringComparison.Ordinal);
    }

    /// <summary>A failed Connect's line under <see cref="CantReach"/>, beside the link to Settings, where the address is that the TV must show.</summary>
    public static string NoAnswerCheckAddress(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return NothingAnswered + host + ". Is Loadout Bay's screen on the TV, and does it show this address?";
    }

    /// <summary>The same once Loadout looked on the network too, and found none, or couldn't look.</summary>
    public static string NoAnswerNorFound(string host, BaySearchResult result)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(result);
        return result.NoNetwork ? NothingAnswered + host + ". " + NoNetwork
            : result.Off ? NoAnswerCheckAddress(host)
            : NothingAnswered + host + " or elsewhere. " + LookAt;
    }

    /// <summary>
    /// Runs the search from the UI thread; <paramref name="note"/> hears "Asking the network…" and then the
    /// sweep's progress, on the UI thread. With the search off it sends nothing and hears nothing: the result is
    /// <see cref="BaySearchResult.Off"/>.
    /// </summary>
    public static async Task<BaySearchResult> RunAsync(NetworkSearch search, Action<string> note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(note);
        if (search.Off)
        {
            return new BaySearchResult([], false, "", Off: true);
        }

        var networks = search.Networks();
        if (networks.Count == 0)
        {
            return new BaySearchResult([], true, "");
        }

        var ranges = networks.Select(BayDiscovery.SweepRangeOf).OfType<SweepRange>().ToList();
        note(Asking);
        // Reports from the sweep's tasks can arrive out of order; the count shown only goes up.
        var shown = -1;
        var progress = new Progress<SweepProgress>(step =>
        {
            if (step.Checked > shown && !cancellationToken.IsCancellationRequested)
            {
                shown = step.Checked;
                note(Checking(ranges, step));
            }
        });
        var found = await search.FindAsync(networks, progress, cancellationToken).ConfigureAwait(true);
        return new BaySearchResult(found, false, CutNote(ranges));
    }

    /// <summary>"Checking 10.0.0.1 – 10.0.1.254 (312 of 510)…", naming the first range and how many more there are.</summary>
    public static string Checking(IReadOnlyList<SweepRange> ranges, SweepProgress progress)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentNullException.ThrowIfNull(progress);
        var where = ranges.Count == 0 ? "the network"
            : ranges[0].First + " – " + ranges[0].Last
              + (ranges.Count == 1 ? "" : ranges.Count == 2 ? " and 1 more network" : string.Create(CultureInfo.InvariantCulture, $" and {ranges.Count - 1} more networks"));
        return string.Format(CultureInfo.InvariantCulture, "Checking {0} ({1:N0} of {2:N0})…", where, progress.Checked, progress.Total);
    }

    /// <summary>"Searched 10.0.0.0/24 of a larger network." for each range the sweep cut, or empty.</summary>
    public static string CutNote(IReadOnlyList<SweepRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        return string.Join(" ", ranges.Where(range => range.Cut).Select(range =>
            string.Create(CultureInfo.InvariantCulture, $"Searched {range.Network}/{range.PrefixLength} of a larger network.")));
    }

    /// <summary>"10.0.0.60 · Loadout Bay 0.9.0", a line of a list of found Bays.</summary>
    public static string Line(FoundBay bay)
    {
        ArgumentNullException.ThrowIfNull(bay);
        return bay.Address + " · Loadout Bay " + bay.Version;
    }

    public static bool IsAt(FoundBay bay, string host) =>
        IPAddress.TryParse(host, out var address) && address.Equals(bay.Address);
}
