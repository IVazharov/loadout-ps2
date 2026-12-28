using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Loadout.Files;

namespace Loadout.Bay;

public enum BayUpgradeStage
{
    Sending,
    Starting,
    WaitingForRestart,
    Saving,
}

/// <param name="Version">The version the new copy names in its greeting.</param>
/// <param name="Saved">
/// Whether the new copy saved itself over the file it was started from. False when saving was not asked
/// for, or when it failed, such as for a copy not started from its own file (loadout-bay.elf, or OPL's
/// APPS/Loadout-Bay) on a USB drive or the hard disk, or for want of room there; the new copy runs either way,
/// and the old file stays whole.
/// </param>
/// <param name="NotSaved">Why a save that was asked for failed, in a sentence; null otherwise.</param>
/// <param name="NextStart">What the PS2 then starts next time, in a sentence; empty where that can't be told.</param>
public sealed record BayUpgradeResult(string Version, bool Saved, string? NotSaved = null, string NextStart = "")
{
    /// <summary>True where the save failed for want of room in OPL's partition, which can be made bigger.</summary>
    public bool NoRoom { get; init; }

    /// <summary>
    /// The partition that had no room for the save where it isn't OPL's, as one that OPL left and the start-up menu still starts Loadout Bay from; null for any
    /// other end.
    /// </summary>
    public string? FullOld { get; init; }
}

/// <summary>OPL's partition's free bytes, and the bytes saving a new Loadout Bay there takes, when they fall short.</summary>
public sealed record BayUpgradeRoom(long FreeBytes, long NeededBytes)
{
    /// <summary>How OPL's game cards there are used, as one no game uses can make the room; null where that isn't known, or they can't be deleted.</summary>
    public OplCardsInUse? Cards { get; init; }
}

/// <summary>
/// Puts a new Loadout Bay on the PS2 over the network. The running copy takes the ELF and starts it
/// from memory with a fresh run tag; once a copy answers with that tag, it gets the ELF again and
/// saves it over the file it was started from, keeping the old one as a backup.
/// </summary>
public static class BayUpgrade
{
    /// <summary>The old copy waits a second before its IOP reset; connecting before then reaches nobody.</summary>
    internal static readonly TimeSpan DefaultFirstWait = TimeSpan.FromSeconds(5);

    internal static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long Loadout looks for the copy it started. Its greeting must reach that copy well inside the 3 minutes after
    /// which a copy started over the network that no PC has greeted starts the saved Loadout Bay again
    /// (<c>UPGRADE_WAY_BACK_SECONDS</c> in ps2/src/upgrade.h).
    /// </summary>
    internal static readonly TimeSpan DefaultRestartTimeout = TimeSpan.FromSeconds(90);

    internal static TimeSpan FirstWait { get; set; } = DefaultFirstWait;

    /// <summary>The wait for the copy started when <see cref="RunAsync"/> is given none. Tests make it shorter.</summary>
    internal static TimeSpan RestartTimeout { get; set; } = DefaultRestartTimeout;

    internal static TimeSpan RetryInterval { get; set; } = DefaultRetryInterval;

    /// <summary>A fresh run tag: what a Loadout Bay started by Loadout, or by a change of OPL's partition, says in its greeting.</summary>
    public static string NewTag() => Convert.ToHexString(RandomNumberGenerator.GetBytes(BayWire.RunTagBytes / 2)).ToLowerInvariant();

    /// <summary>
    /// The connection to the Loadout Bay that starts with the run tag <paramref name="tag"/>, once it answers. Null for
    /// <paramref name="timeout"/> waits <see cref="DefaultRestartTimeout"/>.
    /// </summary>
    /// <exception cref="LoadoutBayException">It didn't answer in that time.</exception>
    public static Task<LoadoutBayClient> WaitForAsync(
        string host, string tag, TimeSpan? timeout = null, int port = BayWire.Port, CancellationToken cancellationToken = default) =>
        WaitForTagAsync(host, port, tag, timeout ?? RestartTimeout, cancellationToken);

    public static async Task<BayUpgradeResult> RunAsync(
        string host,
        ReadOnlyMemory<byte> elf,
        bool save,
        IProgress<BayUpgradeStage>? stage = null,
        int port = BayWire.Port,
        TimeSpan? restartTimeout = null,
        CancellationToken cancellationToken = default)
    {
        var tag = NewTag();
        stage?.Report(BayUpgradeStage.Sending);
        using (var running = await LoadoutBayClient.ConnectForUpgradeAsync(host, port, cancellationToken).ConfigureAwait(false))
        {
            await running.SendElfAsync(elf, cancellationToken: cancellationToken).ConfigureAwait(false);
            stage?.Report(BayUpgradeStage.Starting);
            await running.RunElfAsync(tag, cancellationToken).ConfigureAwait(false);
        }

        stage?.Report(BayUpgradeStage.WaitingForRestart);
        using var started = await WaitForAsync(host, tag, restartTimeout, port, cancellationToken).ConfigureAwait(false);
        if (!save)
        {
            return new BayUpgradeResult(started.Hello.Version, Saved: false);
        }

        stage?.Report(BayUpgradeStage.Saving);
        try
        {
            await started.SendElfAsync(elf, cancellationToken: cancellationToken).ConfigureAwait(false);
            await started.SaveElfAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotPermitted)
        {
            // Not started from its own file on a USB drive or the hard disk, or from one the guard never lets it
            // change: the new copy runs, and the old file stays.
            return new BayUpgradeResult(
                started.Hello.Version, Saved: false, "It saves its update only over its own file, loadout-bay.elf, on the hard disk or a USB stick.",
                OldStarts);
        }
        catch (LoadoutBayException ex)
        {
            // The new copy runs all the same, and Loadout Bay writes the new file whole before it touches the old one.
            var info = await InfoAsync(started, cancellationToken).ConfigureAwait(false);
            var file = info?.BayPath;
            var full = ex.Status == BayWire.StatusNoSpace && info is { OplPartition.Length: > 0 } && Place.Of(file ?? string.Empty) is { Place: { Kind: PlaceKind.Partition } at } ? at.Name : null;
            var isOpls = string.Equals(full, info?.OplPartition, StringComparison.OrdinalIgnoreCase);
            return new BayUpgradeResult(
                started.Hello.Version, Saved: false, WhyNotSaved(ex, file),
                ex is BayStickSwappedException ? string.Empty : await NextStartAsync(started, file, cancellationToken).ConfigureAwait(false))
                {
                    NoRoom = full is not null && isOpls, FullOld = isOpls ? null : full,
                };
        }

        return new BayUpgradeResult(started.Hello.Version, Saved: true);
    }

    private const string OldStarts = "The PS2 starts the old one next time.";

    // With the file the new copy saves over, as the PATH commands name it; null where nothing of it can be told.
    private static async Task<BayConsoleInfo?> InfoAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            return await BayLibrary.ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException)
        {
            return null;
        }
    }

    // ELF_SAVE's answer is a number alone: a device's own error is told of the device the file is on.
    private static string WhyNotSaved(LoadoutBayException failure, string? file) =>
        failure.Status == BayWire.StatusIo ? LoadoutBayClient.ReadFailed(file).Message
        : failure.Status == BayWire.StatusNoDevice && Place.Of(file ?? string.Empty) is { Place.Kind: PlaceKind.Stick } ? "Loadout Bay found no USB stick in the PS2."
        : failure.WaitsForOpl ? failure.Message
        : failure.Status == BayWire.StatusBusy && Place.Of(file ?? string.Empty) is { Place.Kind: PlaceKind.Partition } ? OplNotSettled
        : failure.Message;

    // Where OPL's setting is, in __common, and in a new partition the settle takes away, Loadout Bay writes nothing until a cut change of
    // OPL's partition is settled. The client looks and says so itself; this is for a look that failed, as the two names, which that
    // status tells of otherwise, are the USB stick's alone.
    private const string OplNotSettled =
        "A change of OPL's partition was cut short, so the new Loadout Bay wasn't saved. Connect again, then update Loadout Bay again.";

    // The old one while its file is still there: the device may have failed between the two renames that put the new one in its place.
    private static async Task<string> NextStartAsync(LoadoutBayClient bay, string? file, CancellationToken cancellationToken)
    {
        if (file is null || Place.Of(file) is not { } at)
        {
            return string.Empty;
        }

        try
        {
            return await bay.CountTreeAsync(file, null, cancellationToken).ConfigureAwait(false) is { Files: 1, Folders: 0 } ? OldStarts : string.Empty;
        }
        catch (LoadoutBayException ex)
        {
            return ex.Status != BayWire.StatusNotFound ? string.Empty
                : Place.Named(file) + " isn't " + (at.Place.Kind == PlaceKind.Partition ? "in " : "on ") + at.Place.InWords
                    + " any more: copy it there again, or the PS2 can't start Loadout Bay next time.";
        }
    }

    /// <summary>Room PFS takes beyond the ELF's own bytes: its inode and the rounding to whole zones.</summary>
    public const long SaveOverheadBytes = 64 * 1024;

    /// <summary>
    /// Whether OPL's partition lacks room to save a new Loadout Bay of <paramref name="elfBytes"/> beside the one running,
    /// which saves itself over its own file (<see cref="BayConsoleInfo.BayPath"/>): the new file is written whole while
    /// the old one is still there. The new copy is the one that saves, and it deletes the old backup
    /// (<c>loadout-bay.elf.bak</c>) first when it needs its room, so the backup counts as room; the needed bytes
    /// given are those beyond it. Null when there is room, or when it can't be told: started from a USB stick, a memory card
    /// or another partition, whose room isn't measured, whatever copy OPL's <c>APPS/Loadout-Bay</c> holds; one that doesn't
    /// say where it started from, with no copy in that folder; or a Loadout Bay whose protocol differs from this Loadout's.
    /// Then the update goes ahead, and a failed save says why.
    /// </summary>
    public static async Task<BayUpgradeRoom?> CheckRoomAsync(string host, long elfBytes, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        try
        {
            using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            var info = await BayLibrary.ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false);
            long backup;
            if (info?.BayPath is { } running)
            {
                if (info.OplPartition.Length == 0 || !running.StartsWith("hdd0:" + info.OplPartition + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var slash = running.LastIndexOf('/');
                var beside = await bay.ListPathAsync(running[..slash], cancellationToken).ConfigureAwait(false);
                backup = beside.FirstOrDefault(file => !file.IsFolder && file.Name == running[(slash + 1)..] + ".bak")?.Size ?? 0;
            }
            else
            {
                var files = await bay.ListFilesAsync(BayFolder.App, cancellationToken).ConfigureAwait(false);
                if (!files.Any(file => file.Name == HardDiskElfName))
                {
                    return null;
                }

                backup = files.FirstOrDefault(file => file.Name == HardDiskElfName + ".bak")?.Size ?? 0;
            }

            var free = await bay.GetOplFreeBytesAsync(cancellationToken).ConfigureAwait(false);
            var needed = elfBytes + SaveOverheadBytes - backup;
            return free >= needed ? null
                : new BayUpgradeRoom(free, needed) { Cards = await BayMemoryCards.ReadUseAsync(bay, [], cancellationToken).ConfigureAwait(false) };
        }
        catch (LoadoutBayException)
        {
            return null;
        }
    }

    /// <summary>The ELF's name in <see cref="BayFolder.App"/>.</summary>
    public const string HardDiskElfName = "loadout-bay.elf";

    /// <summary>What OPL reads from <c>APPS/Loadout-Bay/title.cfg</c> to list Loadout Bay under Apps.</summary>
    public const string HardDiskTitleConfig = "title=Loadout Bay for PS2\nboot=" + HardDiskElfName + "\n";

    /// <summary>
    /// Puts Loadout Bay on the PS2's hard disk as an OPL app: the ELF and its <c>title.cfg</c> in
    /// <c>APPS/Loadout-Bay</c> in OPL's partition, replacing a copy already there. OPL lists it under Apps
    /// when its Applications start mode is on. No <c>loadout-bay.cfg</c> goes with it, so that copy takes
    /// its address over DHCP until one is put beside it. It goes only to <paramref name="ps2"/>, the one asked about.
    /// </summary>
    public static async Task PutOnHardDiskAsync(
        ListedPs2 ps2, string host, ReadOnlyMemory<byte> elf, IProgress<long>? progress = null, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        await bay.WriteFileAsync(BayFolder.App, HardDiskElfName, elf, progress, cancellationToken).ConfigureAwait(false);
        await bay.WriteFileAsync(BayFolder.App, "title.cfg", Encoding.ASCII.GetBytes(HardDiskTitleConfig), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    // The new copy loads its modules and asks for its address again, which takes a while.
    private static async Task<LoadoutBayClient> WaitForTagAsync(string host, int port, string tag, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        await Task.Delay(FirstWait, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            string reason;
            try
            {
                // Never what a Connect says of one that doesn't answer, to look at the TV and switch the PS2 off: it goes back by itself.
                var client = await LoadoutBayClient.ConnectOnceAsync(host, port, cancellationToken).ConfigureAwait(false);
                if (client.Hello.RunTag == tag)
                {
                    return client;
                }

                client.Dispose();
                reason = "the Loadout Bay that answers is not the one just sent.";
            }
            catch (LoadoutBayException ex)
            {
                reason = ex.Message;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new LoadoutBayException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The new Loadout Bay did not answer within {timeout.TotalSeconds:0} seconds: {reason} The PS2 goes back to the Loadout Bay saved on it by itself within about 3 minutes; Connect again then."));
            }

            await Task.Delay(RetryInterval, cancellationToken).ConfigureAwait(false);
        }
    }
}
