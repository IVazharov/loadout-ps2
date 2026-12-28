using Loadout.Bay;
using Loadout.Cards;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;
using DeletePlan = Loadout.Files.DeletePlan;

namespace Loadout.Apps;

/// <summary>
/// Remove… on the Apps page: an app's folder goes as the Files tab deletes a folder, by that tab's own plan (<see cref="DeleteFiles.PlanAsync"/>) and
/// engine (<see cref="FilesRunner.DeleteAsync"/>), so all in it is on this PC, whole and checked, before the first of it goes, and a save in it
/// never goes without. What the page adds is which app may go at all.
/// </summary>
public static class AppRemoval
{
    /// <summary>
    /// What removing <paramref name="app"/> takes, or why it stays (<see cref="DeletePlan.Off"/>, <see cref="DeletePlan.Refusal"/>), changing nothing; null where
    /// the PS2 doesn't have it any more as the page listed it. <paramref name="runner"/> connects only to the PS2 of the page's list, and holds no connection
    /// after this. Loadout Bay's own folder is refused, and so is an app a launcher starts, by the PS2 as it is now (<see cref="AppRefusedException"/>), and
    /// one Loadout Bay asks a yes of its own for (<see cref="BayGuardException"/>): the page gives none. None goes while it isn't
    /// known which partition OPL uses and another than the one at hand may be it (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>). <paramref name="before"/> is what an earlier try couldn't read (<see cref="FilesResult.AgainDelete"/>), null for none.
    /// </summary>
    public static async Task<DeletePlan?> PlanAsync(
        FilesRunner runner, PsApp app, string host, LoaderFileStore hashes, ElfHashCache? cache, IReadOnlyList<FollowedApp>? followed, DeleteAgain? before,
        IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(app);
        AppInstaller.ThrowIfItStays(app);
        if (Place.Of(app.Path) is not { } at || at.Inner.LastIndexOf('/') is var slash && slash < 0)
        {
            return null;
        }

        // The partition the page's list is of may be the one OPL left then, or the one it uses, while Loadout Bay lists the other: first of all.
        var (setup, from, waits) = await runner.LookAsync(
            async (bay, ct) => (await SetupReader.ReadAsync(bay, host, hashes, ct, cache, followed).ConfigureAwait(false),
                await FilesReader.ReadFolderAsync(bay, at.Place, at.Inner[..slash], ct).ConfigureAwait(false), await bay.WhyOplWaitsAsync(cancellationToken: ct).ConfigureAwait(false)),
            progress, cancellationToken).ConfigureAwait(false);
        if (waits is { } why)
        {
            return new DeletePlan(from, [app.Folder]) { Setup = setup, Refusal = new FilesResult(FilesTexts.NothingDeleted(why)) };
        }

        if (setup.Apps.FirstOrDefault(now => now.Path == app.Path) is not { } there
            || from.Browse.Entries.FirstOrDefault(entry => entry.IsFolder && from.Place.PathOf(from.Inner + "/" + entry.Wire) == app.Path) is not { } folder)
        {
            return null;
        }

        AppInstaller.ThrowIfItStays(there);
        var plan = await runner.PlanDeleteAsync(from, [folder.Name], new FilesContext(setup, null, null), progress, cancellationToken, before).ConfigureAwait(false);
        return plan.Items.FirstOrDefault(item => item.Confirmed) is { } asks
            ? throw new BayGuardException(BayPathClass.Confirm, asks.Count.Reason, "Loadout Bay deletes " + asks.Name + " only after a yes.", BayWire.StatusCancelled) { Path = app.Path }
            : plan;
    }
}
