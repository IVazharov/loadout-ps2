namespace Loadout.Bay;

/// <summary>
/// The search for Loadout Bay on this PC's networks, which Find the PS2 runs, and Connect where Settings has no address or no Loadout Bay
/// answers at it. For testing, <c>LOADOUT_NO_NETWORK_SEARCH=1</c> in Loadout's environment turns every search
/// off, so a test copy whose Loadout Bay doesn't answer never reaches another PS2 on the network: nothing is sent, and
/// Find the PS2 says so in <see cref="OffLine"/>.
/// </summary>
public sealed class NetworkSearch
{
    public const string Variable = "LOADOUT_NO_NETWORK_SEARCH";

    /// <summary>What Find the PS2 says while the search is off.</summary>
    public const string OffLine = "The network search is off on this PC (" + Variable + "=1), so Loadout searched nothing.";

    private readonly Func<IReadOnlyList<LocalNetwork>> _networks;
    private readonly Finder _find;

    public NetworkSearch(bool off, Func<IReadOnlyList<LocalNetwork>> networks, Finder find)
    {
        ArgumentNullException.ThrowIfNull(networks);
        ArgumentNullException.ThrowIfNull(find);
        Off = off;
        _networks = networks;
        _find = find;
    }

    /// <summary>The search itself: the probe, then the sweep, as <see cref="BayDiscovery.FindAsync(IReadOnlyList{LocalNetwork}, IProgress{SweepProgress}?, CancellationToken)"/>.</summary>
    public delegate Task<IReadOnlyList<FoundBay>> Finder(IReadOnlyList<LocalNetwork> networks, IProgress<SweepProgress>? progress, CancellationToken cancellationToken);

    /// <summary>True while <see cref="Variable"/> is 1: no search runs.</summary>
    public bool Off { get; }

    /// <summary>The search as Loadout runs it, on or off as <paramref name="variable"/> gives <see cref="Variable"/>.</summary>
    public static NetworkSearch FromEnvironment(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new NetworkSearch(string.Equals(variable(Variable)?.Trim(), "1", StringComparison.Ordinal), BayDiscovery.LocalNetworks, BayDiscovery.FindAsync);
    }

    /// <summary>This PC's networks the search would cover; none while it is off.</summary>
    public IReadOnlyList<LocalNetwork> Networks() => Off ? [] : _networks();

    /// <summary>Probes and sweeps <paramref name="networks"/>; while the search is off, finds nothing and sends nothing.</summary>
    public Task<IReadOnlyList<FoundBay>> FindAsync(IReadOnlyList<LocalNetwork> networks, IProgress<SweepProgress>? progress, CancellationToken cancellationToken) =>
        Off ? Task.FromResult<IReadOnlyList<FoundBay>>([]) : _find(networks, progress, cancellationToken);
}
