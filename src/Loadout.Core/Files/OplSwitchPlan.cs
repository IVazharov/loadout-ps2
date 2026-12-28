using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// What OPL's runs need beside a connection. <paramref name="Copies"/> records the copies on this PC of the PS2's settings, which go
/// under the folder <paramref name="CopiesRoot"/> gives (<see cref="SetupCopies.RootIn"/>); <paramref name="Read"/> reads the PS2 as PS2
/// Setup does, on a connection to the address given, without judging how the PS2 started (<see cref="Look"/> does that here);
/// <paramref name="BayElf"/> is the Loadout Bay this Loadout brings, null for none.
/// </summary>
public sealed record OplRunParts(
    SetupCopyStore Copies, Func<string> CopiesRoot, Func<LoadoutBayClient, string, CancellationToken, Task<SetupSnapshot>> Read, Func<ReadOnlyMemory<byte>?> BayElf)
{
    public int Port { get; init; } = BayWire.Port;

    /// <summary>The version of <see cref="BayElf"/>.</summary>
    public string BayVersion { get; init; } = string.Empty;

    /// <summary>What keeps how each PS2 was seen to start (<see cref="OplMoveLook.Judged"/>); null for nothing known, with which no partition OPL left goes that a menu names.</summary>
    public OplMoveLook? Look { get; init; }

    /// <summary>The PS2 read again, with what its starts prove.</summary>
    internal async Task<SetupSnapshot> ReadAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken) => (await ReadAsync(bay, host, null, cancellationToken).ConfigureAwait(false)).Read;

    /// <summary>The same with what is known of its start; with <paramref name="run"/>, once the person's yes to the question about that start counted.</summary>
    internal async Task<(SetupSnapshot Read, OplStartSeen? Start)> ReadAsync(LoadoutBayClient bay, string host, string? run, CancellationToken cancellationToken)
    {
        var read = await Read(bay, host, cancellationToken).ConfigureAwait(false);
        return Look?.Started(read, run) ?? (read, null);
    }

    /// <summary>How long after one answer the PS2 is asked again how far it is.</summary>
    internal TimeSpan AskEvery { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a Loadout Bay that starts again is waited for; null for as long as after an update (<see cref="BayUpgrade"/>).</summary>
    internal TimeSpan? RestartWait { get; init; }
}

/// <summary>The switch of OPL from one partition to another it used, or that was made for it, with no copy, as the question put it.</summary>
public sealed record OplSwitchPlan(string From, string To)
{
    /// <summary>Why there is nothing to ask; null with a question.</summary>
    public FilesResult? Refusal { get; init; }

    public FileQuestion? Question { get; init; }

    /// <summary>What becomes of the start-up menus.</summary>
    public OplMenuPlan Menus { get; init; } = OplMenuPlan.None;

    /// <summary>Whether it goes back to the partition of before a move, not on to a newer one.</summary>
    public bool Back { get; init; }

    /// <summary>Whether OPL used <see cref="To"/> before; false for the copy of a move that was cut short right before its switch.</summary>
    public bool Again { get; init; }

    /// <summary>Whether Loadout Bay was started from a partition OPL has left by then, so that it starts again from the other where its file is there too.</summary>
    public bool RestartsBay { get; init; }

    internal SetupSnapshot? Setup { get; init; }
}

/// <summary>
/// What a change of OPL's partition left to do once OPL uses <paramref name="To"/>: Loadout Bay's restart from there, and the start-up
/// menus that still start the programs in a partition OPL left. It needs no question: a menu's old file is kept, on the PS2 and on this PC.
/// </summary>
public sealed record OplFinishPlan(string To)
{
    /// <summary>Why nothing can be done, or that nothing is left; null where something is.</summary>
    public FilesResult? Refusal { get; init; }

    /// <summary>The menus it changes, with the names of their items.</summary>
    public OplMenuPlan Menus { get; init; } = OplMenuPlan.None;

    /// <summary>Whether Loadout Bay starts again from <see cref="To"/>, which has its file.</summary>
    public bool RestartsBay { get; init; }

    internal SetupSnapshot? Setup { get; init; }
}
