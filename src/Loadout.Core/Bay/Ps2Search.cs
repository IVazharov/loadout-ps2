namespace Loadout.Bay;

/// <summary>Which PS2 each Loadout Bay found on the network runs on: one short connection to each more, only where that is needed.</summary>
public static class Ps2Search
{
    /// <summary>How long one is waited for: a PS2 looks at its memory cards before the first answer.</summary>
    public static readonly TimeSpan AskTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Asks every one of <paramref name="found"/> for its console key, all at once and in one turn of Loadout Bay's. One that doesn't answer
    /// within <paramref name="wait"/>, or gives no key, stands there without it.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static async Task<IReadOnlyList<AnsweringPs2>> AskAsync(
        BayTurn turn, IReadOnlyList<FoundBay> found, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentNullException.ThrowIfNull(found);
        cancellationToken.ThrowIfCancellationRequested();
        if (found.Count == 0)
        {
            return [];
        }

        using var held = await turn.TakeAsync(BayUse.InstalledGames, cancellationToken).ConfigureAwait(false);
        return await Task.WhenAll(found.Select(bay => AskAsync(bay, wait, cancellationToken))).ConfigureAwait(false);
    }

    private static async Task<AnsweringPs2> AskAsync(FoundBay found, TimeSpan wait, CancellationToken cancellationToken)
    {
        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        window.CancelAfter(wait);
        try
        {
            using var bay = await LoadoutBayClient.ConnectAsync(found.Address.ToString(), cancellationToken: window.Token).ConfigureAwait(false);
            return new AnsweringPs2(found, (await bay.GetConsoleInfoAsync(window.Token).ConfigureAwait(false)).ConsoleKey);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
            && ex is LoadoutBayException or OperationCanceledException or IOException or System.Net.Sockets.SocketException)
        {
            return new AnsweringPs2(found, null);
        }
    }
}
