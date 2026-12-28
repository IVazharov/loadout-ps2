namespace Loadout.Drives;

/// <summary>
/// A game's new name on a drive, as paths from the drive's root: its file in <c>DVD\</c> or <c>CD\</c>, and its NHDDL
/// settings file in <c>nhddl\</c> when it has one, which NHDDL finds by the game's name.
/// </summary>
public sealed record DriveRename(string From, string To, string? SettingsFrom = null, string? SettingsTo = null);

/// <summary>What renaming a drive's games did: the renames done, and why any weren't.</summary>
public sealed record DriveRenameResult(IReadOnlyList<DriveRename> Done, IReadOnlyList<string> Problems)
{
    public int Renamed => Done.Count;
}

/// <summary>
/// Gives a drive's games the names its loader lists them by when the loader changes between OPL's names and NHDDL's
/// (<see cref="DriveGameNames"/>): <c>SLUS_208.18.Bionicle.iso</c> for OPL, or for OPL and NHDDL together, and
/// <c>Bionicle (USA).iso</c> for NHDDL alone. Split games keep their parts' names (only OPL reads them), and a ZSO
/// keeps OPL's name when the drive goes to NHDDL, which doesn't read it. A game whose disc ID is unknown, or whose new
/// name another file already has, keeps its name.
/// </summary>
public static class DriveGameRenamer
{
    /// <summary>
    /// The renames for <paramref name="games"/> (as <see cref="DriveGameScanner"/> read them) on a drive whose loader
    /// is now <paramref name="loader"/>. <paramref name="redumpName"/> gives a game's Redump name, if known, for NHDDL;
    /// <paramref name="title"/> its title, if known, for OPL (else its file's name, tidied).
    /// </summary>
    public static IReadOnlyList<DriveRename> Plan(
        string root,
        DriveLoader loader,
        IReadOnlyList<DriveGame> games,
        Func<DriveGame, string?> redumpName,
        Func<DriveGame, string?> title)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(redumpName);
        ArgumentNullException.ThrowIfNull(title);
        var plan = new List<DriveRename>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in games)
        {
            if (game.IsUsbExtreme || !Loadout.Core.DiscId.TryParse(game.DiscId, out var discId))
            {
                continue;
            }

            var zso = Path.GetExtension(game.FileName).Equals(".zso", StringComparison.OrdinalIgnoreCase);
            string name;
            if (loader == DriveLoader.Nhddl)
            {
                if (!game.NamedWithId || zso)
                {
                    continue;
                }

                name = DriveGameNames.FileName(DriveLoader.Nhddl, discId, game.Title, redumpName(game));
            }
            else
            {
                if (game.NamedWithId)
                {
                    continue;
                }

                var given = Loadout.Metadata.GameNames.FirstName(title(game), Loadout.Metadata.GameNames.Tidy(game.Title)) ?? string.Empty;
                name = zso ? DriveGameNames.ZsoFileName(discId, given) : DriveGameNames.FileName(DriveLoader.Opl, discId, given, null);
            }

            var from = Path.Combine(game.Folder, game.FileName);
            var to = Path.Combine(game.Folder, name);
            if (string.Equals(from, to, StringComparison.Ordinal) || !taken.Add(to) || (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, to))))
            {
                continue;
            }

            var settingsFrom = Path.Combine(NhddlGameSettings.Folder, NhddlGameSettings.FileName(game.FileName));
            var settingsTo = Path.Combine(NhddlGameSettings.Folder, NhddlGameSettings.FileName(name));
            var settings = File.Exists(Path.Combine(root, settingsFrom)) && !File.Exists(Path.Combine(root, settingsTo));
            plan.Add(new DriveRename(from, to, settings ? settingsFrom : null, settings ? settingsTo : null));
        }

        return plan;
    }

    /// <summary>Renames each game, then its NHDDL settings file; a rename that fails is told and the rest go on.</summary>
    public static DriveRenameResult Apply(string root, IReadOnlyList<DriveRename> renames)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(renames);
        var done = new List<DriveRename>();
        var problems = new List<string>();
        foreach (var rename in renames)
        {
            try
            {
                File.Move(Path.Combine(root, rename.From), Path.Combine(root, rename.To));
                done.Add(rename);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(rename.From + " kept its name: " + ex.Message.TrimEnd());
                continue;
            }

            if (rename.SettingsFrom is { } settingsFrom && rename.SettingsTo is { } settingsTo)
            {
                try
                {
                    File.Move(Path.Combine(root, settingsFrom), Path.Combine(root, settingsTo));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add(settingsFrom + " kept its name: " + ex.Message.TrimEnd());
                }
            }
        }

        return new DriveRenameResult(done, problems);
    }
}
