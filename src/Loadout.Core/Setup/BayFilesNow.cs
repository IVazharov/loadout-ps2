using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>A file a way to start Loadout Bay goes by couldn't be looked at, so nobody can tell whether it is the last: the change isn't made. The message names the file.</summary>
internal sealed class WayNotSeenException(string path, LoadoutBayException inner)
    : LoadoutBayException("Loadout couldn't check " + (Files.Place.Named(path) ?? path) + ", which starts Loadout Bay: " + inner.Message, inner.Status, inner);

/// <summary>
/// The ways to start Loadout Bay as the PS2 has them now, asked of it right before a rule about the last of them is judged (<see cref="BayWays"/>).
/// The page's read may be old: the read after a change failed or was cancelled, another PC changed the PS2, or an answer never came. And
/// Loadout Bay names the file it was started from (<see cref="BayConsoleInfo.BayPath"/>) out of its memory, whether it is still there or not.
/// </summary>
internal static class BayFilesNow
{
    /// <summary>
    /// <paramref name="setup"/> as the PS2 is now in all a way goes by, asked on <paramref name="bay"/>, the connection the change is made on:
    /// without the file Loadout Bay was started from, its app and the OPLs in OPL's <c>APPS</c> where they went, and with the launchers' and OPL's
    /// settings files as they read now. A stick, card or partition that is out has none of its files: nothing starts from it, and nothing is
    /// deleted there. One that only gives errors has no way anybody could be sure of either, unless the change itself is on it, but what the
    /// page read there may still be one. A change of <paramref name="paths"/> that touches no way gets <paramref name="setup"/> back, with
    /// nothing more asked. A file that can't be looked at throws <see cref="WayNotSeenException"/>: taken for gone, it could be deleted itself.
    /// Not so an OPL, or another program that shows its menu, that no launcher names, as far as every launcher's file could be read: no way goes
    /// through it, and one that a change would make isn't sure (<see cref="SetupSnapshot.Unseen"/>). Nor another copy of Loadout Bay that a menu
    /// names, as in a partition OPL left: a way through that one is never sure then.
    /// </summary>
    public static async Task<SetupSnapshot> AskAsync(LoadoutBayClient bay, SetupSnapshot setup, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(paths);
        var thisRead = SetupRead.On(bay.Id);
        var info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
        if (!Touch(setup with { Info = info }, paths))
        {
            return setup;
        }

        setup = setup with { Info = info, Read = thisRead };

        var gone = new List<string>();
        var entry = LauncherConfigs.BayEntryPath(info) is { } launchers ? MenuTargets.HardDiskPath(launchers) : null;
        var bays = setup.Apps.Where(app => app.IsLoadoutBay).SelectMany(app => app.Files.Select(file => file.Path).Where(IsProgram).Append(app.Path + "/title.cfg"));
        var others = setup.Apps.Where(app => !app.IsLoadoutBay && app.Files.Any(file => BayWays.MaybeIsOpl(setup, file.Path) || MenuTargets.ChainedLauncher(file.Path) is not null))
            .SelectMany(app => app.Files.Select(file => file.Path).Where(IsProgram)).Where(BayWire.IsPath).ToHashSet(StringComparer.Ordinal);
        var own = new[] { info.BayPath, entry }.Concat(bays).OfType<string>().Where(BayWire.IsPath).ToHashSet(StringComparer.Ordinal);

        // Any other copy a menu names on the hard disk, as the one in a partition OPL left, which the rule takes for there until it is seen missing.
        var copies = BayWays.NamedCopies(setup).Where(path => path.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase) && BayWire.IsPath(path)).Except(own).ToHashSet(StringComparer.Ordinal);
        var unseen = new List<(string Path, WayNotSeenException Why)>();
        foreach (var path in own.Concat(copies).Concat(others).Distinct(StringComparer.Ordinal))
        {
            try
            {
                if (!await IsThereAsync(bay, path, IsAway(path, paths), cancellationToken).ConfigureAwait(false))
                {
                    gone.Add(path);
                }
            }
            catch (WayNotSeenException ex) when (!own.Contains(path))
            {
                // Whether it matters, the launchers' files tell, which are read next.
                unseen.Add((path, ex));
            }
        }

        var now = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        var unread = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var launched = info.Launchers.Select(launcher => launcher.ConfigPath);
        foreach (var path in SetupReader.OplFolders(info).Select(folder => SetupReader.Join(folder, "conf_opl.cfg")).Concat(launched)
            .Where(BayWire.IsPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (read, (content, error)) = (setup.File(path), await ReadAsync(bay, setup, path, IsAway(path, paths), cancellationToken).ConfigureAwait(false));
            if (error is not null)
            {
                // What the page read of it: nobody can be sure of its ways now, but it may start Loadout Bay again a moment later, so what it
                // starts isn't deleted as if nothing did.
                (unread[path], content) = (error, read.Content);
            }

            var same = read.Content is { } was ? content is not null && was.AsSpan().SequenceEqual(content) : content is null;

            // Also one the page's read didn't look for, which a launcher new since then reads.
            if (!same || !setup.Files.ContainsKey(path))
            {
                now[path] = content;
            }
        }

        setup = now.Count == 0 ? setup : setup.With(now);
        if (unread.Count > 0)
        {
            setup = setup with { Files = setup.Files.Values.Select(file => unread.TryGetValue(file.Path, out var error) ? file with { Error = error } : file)
                .ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase) };
        }

        setup = gone.Count == 0 ? setup : BayWays.Without(setup, gone);
        return unseen.Count == 0 ? setup
            : unseen.Find(each => !copies.Contains(each.Path) && MayStart(setup, each.Path)) is { Why: { } why } ? throw why
            : setup with { Unseen = [.. unseen.Select(each => each.Path)] };
    }

    // Whether a launcher starts what is at a path, or may, by all there is to tell it: CONSOLE_INFO, any value in a launcher's file, in any case, and
    // the rule itself. A launcher's file nobody could read may.
    private static bool MayStart(SetupSnapshot setup, string path)
    {
        var info = setup.Info;
        var launchers = info.Launchers.Select(launcher => launcher.ConfigPath).Concat(StartupMenus.Of(setup).Menus.SelectMany(menu => menu.Paths))
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(setup.File).ToList();
        return info.ConfigUnparsed || launchers.Exists(file => file is { Content: null, Error: not null })
            || info.LaunchPaths.Concat(info.LaunchBy.Select(pair => pair.TargetPath)).Any(IsIt)
            || launchers.Any(file => file.Content is { } content && LauncherLines.Read(content).Lines.Any(line => Names(line.Value)))
            || BayWays.Removing(setup, [path]) is { Refused: true } or { Gone.Count: > 0 };

        bool IsIt(string other) => MenuTargets.IsAtOrUnder(other, path, anyCase: true);

        bool Names(string? value) => value is not null && MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(value)) is { } named && IsIt(named);
    }

    // Whether a file is there; false too where its stick, card or partition is out, and with away where it can't be looked at.
    private static async Task<bool> IsThereAsync(LoadoutBayClient bay, string path, bool away, CancellationToken cancellationToken)
    {
        try
        {
            await bay.CountTreeAsync(path, null, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (LoadoutBayException ex) when (IsGone(ex) || (away && IsOfTheFile(ex)))
        {
            return false;
        }
        catch (LoadoutBayException ex) when (IsOfTheFile(ex))
        {
            throw new WayNotSeenException(path, ex);
        }
    }

    /// <summary>Whether a program is there now, a file with bytes in it by that very name, as its folder lists it; null where it can't be looked at.</summary>
    /// <exception cref="LoadoutBayException">The connection was lost.</exception>
    internal static async Task<bool?> SeesProgramAsync(LoadoutBayClient bay, string path, CancellationToken cancellationToken)
    {
        var slash = path.LastIndexOf('/');
        try
        {
            return (await bay.ListPathAsync(path[..slash], cancellationToken).ConfigureAwait(false))
                .Any(entry => entry is { IsFolder: false, Size: > 0 } && string.Equals(entry.Name, path[(slash + 1)..], StringComparison.Ordinal));
        }
        catch (LoadoutBayException ex) when (IsGone(ex))
        {
            return false;
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusBusy || IsOfTheFile(ex))
        {
            return null;
        }
    }

    // A settings file's bytes now, null where it isn't there. One the page couldn't read either stays unread, which the rule knows; and so is one
    // that is away, but on a card or stick the page took for out, by an error of its top folder: that has none.
    private static async Task<(byte[]? Content, string? Error)> ReadAsync(LoadoutBayClient bay, SetupSnapshot setup, string path, bool away, CancellationToken cancellationToken)
    {
        try
        {
            return (await WholeFile.ReadAsync(bay, path, cancellationToken).ConfigureAwait(false), null);
        }
        catch (LoadoutBayException ex) when (IsGone(ex))
        {
            return (null, null);
        }
        catch (LoadoutBayException ex) when (IsOfTheFile(ex) && (away || setup.File(path).Error is not null))
        {
            var isIn = path[..path.IndexOf(':', StringComparison.Ordinal)] switch { "mc0" => setup.Card1, "mc1" => setup.Card2, "mass0" => setup.Stick, _ => true };
            return (null, isIn ? ex.Message : null);
        }
        catch (LoadoutBayException ex) when (IsOfTheFile(ex))
        {
            throw new WayNotSeenException(path, ex);
        }
    }

    // Whether a file is on a memory card or the USB stick, and nothing of the change is.
    private static bool IsAway(string path, IReadOnlyList<string> paths)
    {
        var device = path[..(path.IndexOf(':', StringComparison.Ordinal) + 1)];
        return !device.StartsWith("hdd", StringComparison.OrdinalIgnoreCase) && !paths.Any(each => each.StartsWith(device, StringComparison.OrdinalIgnoreCase));
    }

    // Whether what is at these paths, or comes there, may be a part of a way: all that the launchers and OPL read or start, OPL's apps, and what
    // the rule itself says of them.
    private static bool Touch(SetupSnapshot setup, IReadOnlyList<string> paths)
    {
        var info = setup.Info;
        IEnumerable<string?> parts =
        [
            info.BayPath, .. setup.Files.Keys, .. info.Launchers.Select(launcher => launcher.ConfigPath), .. info.LaunchPaths,
            .. setup.HasOplPartition ? [PsApps.AppsFolder(info)] : Array.Empty<string>(),
        ];
        return parts.OfType<string>().Any(part => paths.Any(path => MenuTargets.IsAtOrUnder(part, path, anyCase: true) || MenuTargets.IsAtOrUnder(path, part, anyCase: true)))
            || BayWays.Removing(setup, paths) is { Refused: true } or { Gone.Count: > 0 };
    }

    private static bool IsProgram(string path) => path.EndsWith(".elf", StringComparison.OrdinalIgnoreCase);

    private static bool IsGone(LoadoutBayException failure) =>
        failure.Status is BayWire.StatusNotFound or BayWire.StatusNoDevice or BayWire.StatusBadOplPartition;

    // Not that the connection was lost, nor that a game installs: those are no word of the file.
    private static bool IsOfTheFile(LoadoutBayException failure) => failure.Status is not (0 or BayWire.StatusBusy) && !Cards.Ps2CardReader.Lost(failure);
}
