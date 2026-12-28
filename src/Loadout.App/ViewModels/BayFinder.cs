using System.Globalization;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// The search for the PS2 that a page's Connect runs where Settings has no address, and its <see cref="BaySearch.Button"/> always, with what
/// follows: the same on Installed Games, Apps and PS2 Setup. The page shows the busy line, and its Cancel stops the search; which PS2 Loadout
/// goes to, and when it asks first, is <see cref="BaySearch.Take"/>'s.
/// </summary>
/// <param name="hostFor">
/// The address in Settings, asked for once the search is over: one typed there while it ran is somebody's own, and goes only by a yes too.
/// </param>
internal sealed class BayFinder(Func<string> hostFor, Func<Question, bool> confirm, Func<Question, int?> choose, Action<FoundBay> useBay, OperationLog log)
{
    /// <summary>Whether Connect looks for the PS2 first: Settings has no address, and the search isn't off.</summary>
    public static bool ConnectLooks(string host) => BaySearch.ConnectLooks(host, StartOptions.Current.Search);

    /// <summary>
    /// Looks on this PC's networks; <paramref name="show"/> gets the busy lines, each after <paramref name="before"/>. Null when it was
    /// cancelled, which Logs says.
    /// </summary>
    public async Task<BaySearchResult?> SearchAsync(Action<PageStatus> show, CancellationToken cancellationToken, string before = "")
    {
        var over = false;
        void Say(string note)
        {
            if (!over && !cancellationToken.IsCancellationRequested)
            {
                show(PageStatus.Busy(BaySearch.Looking, before.Length == 0 ? note : before + " " + note));
            }
        }

        Say(BaySearch.Asking);
        try
        {
            return await BaySearch.RunAsync(StartOptions.Current.Search, Say, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            log.Add(BaySearch.CancelledLine);
            return null;
        }
        finally
        {
            over = true;
        }
    }

    /// <summary>A page's news when the search found no PS2, with the way to Settings, where the address on the TV can be typed.</summary>
    public static PageStatus NoneFound(BaySearchResult result) =>
        PageStatus.Warn(BaySearch.CantFind, BaySearch.NoneFound(result)) with { Link = SetupTexts.SettingsLink };

    /// <summary>
    /// Sets the address of the PS2 found, or of the one chosen of several; false when none was found, or the person kept the address in Settings.
    /// <paramref name="noAnswerAt"/> is the address where Connect got no answer, which the question says while Settings still has it; null for
    /// none. False too where the address stays, as a job on the PS2 there has begun meanwhile (<see cref="SettingsViewModel.WhyAddressStays"/>).
    /// </summary>
    public bool Use(BaySearchResult result, string? noAnswerAt = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Found.Count == 0)
        {
            return false;
        }

        var host = hostFor().Trim();
        var noAnswer = string.Equals(host, noAnswerAt, StringComparison.OrdinalIgnoreCase);
        log.Add("The search found " + string.Join(", ", result.Found.Select(BaySearch.Line)) + ".");
        if (BaySearch.Take(result.Found, host, found => choose(Several(found, host, noAnswer)), bay => confirm(Another(bay, host, noAnswer))) is not { } chosen)
        {
            return false;
        }

        useBay(chosen);
        return BaySearch.IsAt(chosen, hostFor());
    }

    // Asked when Loadout Bay is at another address than the one in Settings, which goes only by a yes.
    private static Question Another(FoundBay bay, string host, bool noAnswer) =>
        new("Loadout Bay is at " + bay.Address,
            noAnswer
                ? "It didn't answer at " + host + ", the address in Settings. Loadout Bay " + bay.Version + " answered at " + bay.Address + "."
                : "Settings has another address for it, " + host + ". Loadout Bay " + bay.Version + " answered at " + bay.Address + ".",
            "_Use " + bay.Address,
            "_Keep " + host);

    private static Question Several(IReadOnlyList<FoundBay> found, string host, bool noAnswer) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Found {found.Count} PS2s"),
            noAnswer ? "None answered at " + host + ". Choose one:" : "Choose the one Loadout connects to:",
            "_Use this one",
            host.Length == 0 ? "_Cancel" : "_Keep " + host,
            Items: found.Select(BaySearch.Line).ToList(),
            ChooseItem: true);
}
