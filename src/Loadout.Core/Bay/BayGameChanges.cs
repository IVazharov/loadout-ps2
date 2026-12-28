using Loadout.Core;
using Loadout.Library;

namespace Loadout.Bay;

/// <summary>
/// Removes and edits games on the PS2. Each call opens one connection to Loadout Bay and closes it
/// again, the way <see cref="BayLibrary.ReadAsync"/> does, and Loadout Bay checks every game again
/// before it changes anything. Each change takes the PS2 its list was read from and goes only to that one
/// (<see cref="ListedPs2.ConnectAsync"/>): the same game has the same partition name on every PS2.
/// </summary>
public static class BayGameChanges
{
    /// <summary>True for a game Remove can take: an incomplete install, or a whole game named like one.</summary>
    public static bool CanRemove(InstalledGameRow game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return game.Incomplete || CanEdit(game);
    }

    /// <summary>True for a whole game whose header Loadout Bay read: one named like a game, not an incomplete install.</summary>
    public static bool CanEdit(InstalledGameRow game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return !game.Incomplete && game.Title != BayGame.UnreadableTitle && BayGame.DiscIdOfName(game.PartitionName) is not null;
    }

    /// <summary>
    /// Removes each game over one connection: a whole game with DELETE_GAME, an incomplete install with
    /// REMOVE_INCOMPLETE. A game Loadout Bay refuses does not stop the others.
    /// </summary>
    public static async Task<BayRemoval> RemoveAsync(
        ListedPs2 ps2, string host, IReadOnlyList<InstalledGameRow> games, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(games);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        var removed = new List<InstalledGameRow>();
        var failed = new List<BayRemovalFailure>();
        foreach (var game in games)
        {
            try
            {
                if (game.Incomplete)
                {
                    await bay.RemoveIncompleteAsync(game.PartitionName, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await bay.DeleteGameAsync(game.PartitionName, cancellationToken).ConfigureAwait(false);
                }

                removed.Add(game);
            }
            catch (LoadoutBayException ex)
            {
                failed.Add(new BayRemovalFailure(game, ex.Message) { MayStillGo = ex.ChangeHeld });
            }
        }

        return new BayRemoval(removed, failed)
        {
            // Asked only for a game whose memory card stays, as the question after it says where to delete it.
            CardsCanBeDeleted = removed.Any(game => game.MemoryCard is { Card: not null } or { Card2: not null })
                && await BayMemoryCards.CardsCanBeDeletedAsync(bay, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Reads the game's header again, applies <paramref name="change"/> to its current values, and
    /// writes it, all over one connection. Returns the game as the PS2's disk now holds it. Where its OPL settings are saved after it
    /// (<paramref name="settingsToo"/>) and they have to wait (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>), its header waits too: a save changes both or neither.
    /// </summary>
    public static async Task<InstalledGameRow> EditAsync(
        ListedPs2 ps2, string host, string partitionName, Func<BayGameEdit, BayGameEdit> change, int port = BayWire.Port, bool settingsToo = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(change);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        if (settingsToo)
        {
            await bay.ThrowIfOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var current = await bay.ReadGameAsync(partitionName, cancellationToken).ConfigureAwait(false);
        if (current.Header is null)
        {
            throw new LoadoutBayException("Loadout Bay found no game header to edit in " + partitionName + ".");
        }

        var game = await bay.UpdateGameAsync(partitionName, change(BayGameEdit.Of(current.Header)), cancellationToken).ConfigureAwait(false);
        return game.ToInstalledGameRow();
    }

    /// <summary>
    /// The game's settings file in OPL's CFG folder, or <see cref="OplGameSettings.Empty"/> when it has
    /// none. A PS2 without OPL's partition is an error, not empty settings, and so is another PS2 than <paramref name="ps2"/>, the one the
    /// game is listed from (<see cref="OtherPs2Exception"/>): its settings for the game are its own.
    /// </summary>
    public static async Task<OplGameSettings> ReadSettingsAsync(
        ListedPs2 ps2, string host, DiscId discId, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        return await ReadSettingsAsync(bay, discId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The same for a game of Installed Games; null where OPL keeps its settings under another name than Loadout writes
    /// (<see cref="OplGameSettings.HasUsualFile"/>). A saved list doesn't say that (<see cref="InstalledGameRow.Startup"/>): the game's header does, read first.
    /// </summary>
    public static async Task<OplGameSettings?> ReadSettingsAsync(
        ListedPs2 ps2, string host, InstalledGameRow game, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(game);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        var row = game.Startup is not null ? game : game with
        {
            Startup = (await bay.ReadGameAsync(game.PartitionName, cancellationToken).ConfigureAwait(false)).ToInstalledGameRow().Startup,
        };
        return DiscId.TryParse(game.DiscId, out var id) && OplGameSettings.HasUsualFile(row)
            ? await ReadSettingsAsync(bay, id, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Writes the game's compatibility modes and transfer mode into its settings file, over the file as
    /// the PS2 holds it now, keeping its other lines. Nothing is written when they are already set.
    /// Returns the settings as written.
    /// </summary>
    public static async Task<OplGameSettings> SaveSettingsAsync(
        ListedPs2 ps2, string host, DiscId discId, byte compatibilityModes, int dma, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        var there = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
        return await SaveSettingsAsync(bay, discId, there, settings => settings.With(compatibilityModes, dma), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes the settings of several games over one connection, each game's own file as the PS2 holds it now, and in it only what
    /// <paramref name="change"/> touches; nothing is written where the file says so already. A game whose file can't be read or written stays as it
    /// is and doesn't stop the others. A connection lost on the way ends it: the result then says which games were changed, and doing the whole of it
    /// again does no harm, as each file is read again first. Two games of one disc have one file. Throws where nothing was changed yet: no answer, no
    /// OPL partition, one that isn't known (<see cref="LoadoutBayException.WaitsForOpl"/>), or another PS2 than <paramref name="ps2"/>.
    /// <paramref name="progress"/> gets how many games are over.
    /// </summary>
    public static async Task<SettingsChanged<InstalledGameRow>> ChangeSettingsAsync(
        ListedPs2 ps2,
        string host,
        IReadOnlyList<InstalledGameRow> games,
        SettingsChange change,
        IProgress<int>? progress = null,
        int port = BayWire.Port,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(change);
        var files = games.GroupBy(game => DiscId.TryParse(game.DiscId, out var id) && OplGameSettings.HasUsualFile(game)
            ? id : throw new ArgumentException("Loadout doesn't write the settings of " + game.PartitionName + ".", nameof(games))).ToList();
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        await bay.ThrowIfOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var there = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
        var done = new List<(InstalledGameRow, OplModes)>();
        var failed = new List<(InstalledGameRow, string)>();
        foreach (var file in files)
        {
            try
            {
                var now = OplModes.Of(await SaveSettingsAsync(bay, file.Key, there, settings => settings.With(change), cancellationToken).ConfigureAwait(false));
                done.AddRange(file.Select(game => (game, now)));
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                failed.AddRange(file.Select(game => (game, LoadoutBayException.LogTextOf(ex))));
            }
            catch (LoadoutBayException ex)
            {
                return new SettingsChanged<InstalledGameRow>(done, failed, ex);
            }

            progress?.Report(done.Count + failed.Count);
        }

        return new SettingsChanged<InstalledGameRow>(done, failed, null);
    }

    // A game's settings as change makes them of its file, one of those there; nothing is written where the file has those modes and that transfer already.
    private static async Task<OplGameSettings> SaveSettingsAsync(
        LoadoutBayClient bay, DiscId discId, IReadOnlyList<BayFile> there, Func<OplGameSettings, byte[]> change, CancellationToken cancellationToken)
    {
        var name = OplGameSettings.FileName(discId);
        var current = await BayLeftovers.SettingsAsync(bay, name, there, cancellationToken).ConfigureAwait(false);
        var content = change(current);
        var changed = OplGameSettings.Parse(content);
        if (OplModes.Of(changed) == OplModes.Of(current))
        {
            return current;
        }

        if (content.Length == 0)
        {
            // Nothing left but the defaults: OPL reads a missing file the same way. Listed now, as an unfinished write may have got its name back.
            var left = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
            await BayLeftovers.DeleteSettingsAsync(bay, name, left.Select(file => file.Name), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await bay.WriteFileAsync(BayFolder.Cfg, name, content, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return changed;
    }

    /// <summary>
    /// Deletes these games' files in OPL's partition: every <c>ART/&lt;startup&gt;_*</c> image and
    /// <c>CFG/&lt;startup&gt;.cfg</c>, over one connection. Files of other games are never touched, nor those of a game the PS2
    /// still lists another copy of, which uses them too.
    /// Returns the files deleted, and each one Loadout Bay refused, with the reason.
    /// </summary>
    public static async Task<BayFileRemoval> RemoveOplFilesAsync(
        ListedPs2 ps2, string host, IReadOnlyList<DiscId> discs, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(discs);
        using var bay = await ps2.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        await bay.ThrowIfOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var staying = (await bay.ListGamesAsync(cancellationToken).ConfigureAwait(false))
            .Select(game => DiscId.TryParse(game.ToInstalledGameRow().DiscId, out var id) ? id : (DiscId?)null)
            .OfType<DiscId>()
            .ToHashSet();
        var art = await bay.ListFilesAsync(BayFolder.Art, cancellationToken).ConfigureAwait(false);
        var cfg = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
        var targets = new List<(BayFolder Folder, string Name)>();
        foreach (var discId in discs.Distinct().Where(disc => !staying.Contains(disc)))
        {
            var stem = discId.OplFileStem;
            targets.AddRange(art.Where(file => file.Name.StartsWith(stem + "_", StringComparison.Ordinal)).Select(file => (BayFolder.Art, file.Name)));
            var settings = OplGameSettings.FileName(discId);
            targets.AddRange(cfg.Where(file => file.Name == settings || file.Name == settings + ".part").Select(file => (BayFolder.Cfg, file.Name)));
        }

        var deleted = new List<string>();
        var failed = new List<(string Name, string Reason)>();
        foreach (var (folder, name) in targets)
        {
            var path = folder.ToString().ToUpperInvariant() + "/" + name;
            try
            {
                await bay.DeleteFileAsync(folder, name, cancellationToken).ConfigureAwait(false);
                deleted.Add(path);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                failed.Add((path, ex.Message));
            }
        }

        return new BayFileRemoval(deleted, failed);
    }

    private static async Task<OplGameSettings> ReadSettingsAsync(LoadoutBayClient bay, DiscId discId, CancellationToken cancellationToken)
    {
        var name = OplGameSettings.FileName(discId);
        var files = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
        return files.FirstOrDefault(file => file.Name == name) is { } listed
            ? OplGameSettings.Parse(await WholeFile.ReadAsync(bay, BayFolder.Cfg, listed, cancellationToken).ConfigureAwait(false))
            : OplGameSettings.Empty;
    }
}

/// <summary>What Remove did: the games Loadout Bay removed, and each it refused, with the reason.</summary>
public sealed record BayRemoval(IReadOnlyList<InstalledGameRow> Removed, IReadOnlyList<BayRemovalFailure> Failed)
{
    /// <summary>True when PS2 Setup's Memory cards tab can delete the cards the removed games leave on this PS2 (<see cref="BayMemoryCards.CardsCanBeDeletedAsync"/>).</summary>
    public bool CardsCanBeDeleted { get; init; }

    /// <summary>The page's line for the games that weren't removed, those that may still go apart; empty for none.</summary>
    public string NotRemoved
    {
        get
        {
            static string Named(IEnumerable<BayRemovalFailure> failures) => string.Join(", ", failures.Select(failure => failure.Game.Title));
            var stay = Failed.Where(failure => !failure.MayStillGo).ToList();
            var wait = Failed.Where(failure => failure.MayStillGo).ToList();
            return Failed.Count == 0 ? string.Empty
                : (stay.Count > 0 ? "Not removed: " + Named(stay) + ". " : string.Empty)
                    + (wait.Count > 0 ? "Not removed yet: " + Named(wait) + ", which may still go when Loadout Bay next starts. " : string.Empty)
                    + GamesTexts.Why(Failed.Select(failure => failure.Reason));
        }
    }
}

public sealed record BayRemovalFailure(InstalledGameRow Game, string Reason)
{
    /// <summary>True when the hard disk took only a part of a change (<see cref="LoadoutBayException.ChangeHeld"/>): the game is there, and may still go.</summary>
    public bool MayStillGo { get; init; }
}

/// <summary>Which of OPL's files a clean-up deleted, as <c>ART/name</c> or <c>CFG/name</c>, and each it could not.</summary>
public sealed record BayFileRemoval(IReadOnlyList<string> Deleted, IReadOnlyList<(string Name, string Reason)> Failed);
