using System.Text;
using Loadout.Bay;
using Loadout.Drives;
using Loadout.Files;

namespace Loadout.Apps;

/// <summary>What a plan for an app does.</summary>
public enum AppPlanKind
{
    /// <summary>The app goes into a folder no app is in.</summary>
    Install,

    /// <summary>The app replaces the one in its folder, whose files Loadout Bay keeps as backups.</summary>
    Replace,

    /// <summary>
    /// A launcher starts the app it would replace, and Loadout Bay has no entry of its own in a launcher's menu, from
    /// which it could be started to put the old app back if the new one fails: that entry comes first, then a new plan.
    /// Nothing is written for this plan, and no app goes beside the one the launcher starts.
    /// </summary>
    NeedsBayEntry,

    /// <summary>The app can't be replaced; <see cref="AppInstallPlan.Reason"/> says why. Nothing is written for this plan.</summary>
    Refused,
}

/// <summary>
/// Where an app goes and whether it fits, before anything is sent. <see cref="Folder"/> is its folder in <c>APPS</c>
/// (<see cref="Path"/> on the console) and <see cref="ElfName"/> its ELF there; <see cref="Kind"/> says what the plan
/// does. <see cref="Class"/> and <see cref="Reason"/> are what Loadout knows of the guard's judgement:
/// <see cref="BayPathClass.Confirm"/> when the ELF replaced is one a launcher starts, which takes a yes from the user.
/// <see cref="Needed"/> is the room the install takes in OPL's partition, with that kept for Loadout Bay's next update;
/// <see cref="Free"/> the room there; when it doesn't fit, <see cref="BackupsThatWouldFit"/> names the backups whose
/// removal would make room, never removed here, and never those of Loadout Bay or of an app a launcher starts.
/// </summary>
public sealed record AppInstallPlan(
    string Folder,
    string ElfName,
    AppPlanKind Kind,
    BayPathClass Class,
    string Reason,
    long Needed,
    long Free,
    IReadOnlyList<string> BackupsThatWouldFit)
{
    /// <summary>The folder's path, such as <c>hdd0:+OPL/APPS/wLaunchELF</c>.</summary>
    public required string Path { get; init; }

    /// <summary>
    /// Whether Loadout Bay had its own entry in a launcher's menu when the plan was made. Without one, an ELF the guard
    /// unexpectedly wants a yes for, as a launcher might start it, is not replaced.
    /// </summary>
    public bool BayHasLauncherEntry { get; init; }

    /// <summary>The part of <see cref="Needed"/> kept free for Loadout Bay's next update, so a message can tell it from the app's own room.</summary>
    public long KeptForLoadoutBay { get; init; }

    /// <summary>
    /// Whether the install writes the folder's <c>title.cfg</c>: false in place of an app only a launcher's menu starts
    /// (<see cref="PsApp.LauncherOnly"/>), which OPL's Apps tab doesn't list and Loadout never adds to it.
    /// </summary>
    public bool WritesTitle { get; init; } = true;

    /// <summary>True when an app is in the folder already, whose files are then kept as backups.</summary>
    public bool Replaces => Kind != AppPlanKind.Install;

    /// <summary>The ELF's path.</summary>
    public string ElfPath => Path + "/" + ElfName;

    public bool Fits => Free >= Needed;
}

/// <summary>
/// A change to an app that Loadout doesn't make, refused before anything on the PS2 changed. <see cref="NeedsBayEntry"/>
/// is true when it waits for Loadout Bay's own entry in a launcher's menu, so that the app a launcher starts can be put
/// back if the new one fails; <see cref="Reason"/> says why in words for the user, which for a file the guard wants a
/// yes for are Loadout Bay's.
/// </summary>
public sealed class AppRefusedException(string reason, bool needsBayEntry, string message) : InvalidOperationException(message)
{
    public AppRefusedException(string reason, bool needsBayEntry)
        : this(reason, needsBayEntry, reason)
    {
    }

    public string Reason { get; } = reason;

    public bool NeedsBayEntry { get; } = needsBayEntry;
}

/// <summary>
/// Puts apps into OPL's <c>APPS</c> folder on the PS2 through Loadout Bay, each in its own folder with a
/// <c>title.cfg</c> that lists it in OPL's Apps tab; restores an app's previous ELF, and removes apps. Loadout Bay's
/// guard judges every change, and Loadout Bay's own folder is never touched.
/// </summary>
public static class AppInstaller
{
    /// <summary>The room a file or a folder takes in a PFS partition beyond its bytes: its inode's zone and part of its last zone.</summary>
    public const long FileOverheadBytes = 16 * 1024;

    /// <summary>The ELF's name for an app from a file, which names none.</summary>
    public const string DefaultElfName = "BOOT.ELF";

    // A folder Loadout names after a title is at most this long.
    private const int FolderMaxLength = 32;

    private const string LauncherStarts = "A launcher starts this app from its menu.";

    /// <summary>
    /// Plans putting an app with <paramref name="elfBytes"/> to write (with NHDDL, Neutrino's files too, or a GitHub or
    /// archive app's files beside its program, of which there are <paramref name="extraFiles"/>) into <c>APPS</c>. A known app replaces the one of its kind on the PS2 (the
    /// one a launcher starts first, then the one in its own folder), else goes into its own folder; an app from a file
    /// (<paramref name="app"/> null) goes into a folder named after <paramref name="title"/>; <paramref name="folder"/>
    /// names the app to replace instead. The ELF is written under the name of the one it replaces (<see cref="ElfNameFor"/>),
    /// else the known app's, else <paramref name="elfName"/> (a program from this PC's, <see cref="AppPrograms.NameOnPs2"/>),
    /// else <see cref="DefaultElfName"/>. The ELF a launcher starts is replaced in place, after a yes, only while Loadout
    /// Bay has its own launcher entry (<paramref name="bayHasLauncherEntry"/>), so that it can still be started to put
    /// the old one back; without one the plan is <see cref="AppPlanKind.NeedsBayEntry"/>, and no app ever goes beside
    /// it. Loadout Bay's folder is refused (<see cref="ArgumentException"/>), as is a title OPL can't show.
    /// </summary>
    public static AppInstallPlan Plan(
        IReadOnlyList<PsApp> apps,
        BayConsoleInfo info,
        KnownApp? app,
        string title,
        long elfBytes,
        bool bayHasLauncherEntry,
        int extraFiles = 0,
        string? folder = null,
        string? elfName = null)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(elfBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(extraFiles);
        if (!AppTitleConfig.IsTitle(title))
        {
            throw new ArgumentException("An app's title is one line of 1 to 64 characters.", nameof(title));
        }

        var appsFolder = PsApps.AppsFolder(info);
        PsApp? target;
        string name;
        if (folder is not null)
        {
            target = InFolder(apps, folder);
            name = target?.Folder ?? folder;
        }
        else if (app is not null)
        {
            var same = apps.Where(other => !other.IsLoadoutBay && other.Known?.Id == app.Id).ToList();
            target = same.FirstOrDefault(other => other.StartedBy.Count > 0)
                ?? same.FirstOrDefault(other => string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase))
                ?? same.FirstOrDefault()
                ?? InFolder(apps, app.Folder);
            name = target?.Folder ?? app.Folder;
        }
        else
        {
            target = FromFileTarget(apps, title);
            name = target?.Folder ?? FolderFor(title);
        }

        RefuseLoadoutBay(name, target);
        if (!BayWire.IsPathName(name) || !BayWire.IsPath(appsFolder + "/" + name))
        {
            throw new ArgumentException("An app's folder is named with 1 to 64 letters, digits, spaces, '_', '.', '-', '+', '(' or ')'.", nameof(folder));
        }

        var launched = target is { StartedBy.Count: > 0 };
        var kind = target is null ? AppPlanKind.Install : AppPlanKind.Replace;
        var reason = string.Empty;
        var written = ElfNameFor(target, app?.ElfName ?? elfName ?? DefaultElfName);
        if (launched && !IsWritableName(written))
        {
            kind = AppPlanKind.Refused;
            reason = "A launcher starts this app, and its file's name is too long for Loadout Bay to replace it.";
        }
        else if (launched && !bayHasLauncherEntry)
        {
            kind = AppPlanKind.NeedsBayEntry;
            reason = LauncherStarts + " " + BayEntryFirst("that menu");
        }
        else if (launched)
        {
            reason = LauncherStarts + " The old file is kept as a backup.";
        }

        // The ELF, its title.cfg and its loadout.cfg each take a file's room, as does each file beside them.
        var kept = LoadoutBayUpdateRoom(apps);
        var needed = elfBytes + ((3 + extraFiles) * FileOverheadBytes) + kept;
        var free = info.OplFreeBytes;
        return new AppInstallPlan(
            name,
            written,
            kind,
            launched ? BayPathClass.Confirm : BayPathClass.Free,
            reason,
            needed,
            free,
            free >= needed ? [] : BackupsThatWouldFit(apps, needed - free))
        {
            Path = appsFolder + "/" + name,
            BayHasLauncherEntry = bayHasLauncherEntry,
            KeptForLoadoutBay = kept,
            WritesTitle = target is not { LauncherOnly: true },
        };
    }

    /// <summary>
    /// Puts the app on the PS2 as planned: its folders, any <paramref name="extraFiles"/> (paths inside the app's folder,
    /// such as Neutrino's <c>neutrino/neutrino.elf</c>), the ELF, and last its <c>title.cfg</c>, so OPL lists it only
    /// once it is all there. A file already there is kept as its backup; a <c>title.cfg</c> is always written when the
    /// plan writes one, over one there with its other lines as they were (<see cref="AppTitleConfig.Update"/>; its title too with
    /// <paramref name="keepTitle"/>), and in place of an app only a launcher's menu starts none is written
    /// (<see cref="AppInstallPlan.WritesTitle"/>). Its <c>loadout.cfg</c> is <paramref name="follow"/>; without one, a
    /// record left by the program replaced is replaced by one naming no release (<see cref="AppFollow.WriteNone"/>). <paramref name="confirmed"/> is a yes from the user to the guard's
    /// warning: without it, a change the guard wants a yes for throws <see cref="BayGuardException"/> before anything
    /// changes, as does one it never allows. A plan that is <see cref="AppPlanKind.NeedsBayEntry"/> or
    /// <see cref="AppPlanKind.Refused"/> throws <see cref="AppRefusedException"/> before anything is sent, and so does
    /// replacing an ELF the guard wants a yes for although no launcher Loadout knows of starts it (a launcher's settings
    /// Loadout Bay couldn't read might), while Loadout Bay has no launcher entry of its own: nothing on the PS2 changes.
    /// <paramref name="progress"/> gets the bytes sent so far; <paramref name="changes"/> notes the app's folder when
    /// it is made and each file as it is written, so a failure halfway can say what changed.
    /// </summary>
    public static async Task InstallAsync(
        LoadoutBayClient bay,
        AppInstallPlan plan,
        byte[] elf,
        string title,
        bool confirmed,
        IProgress<long>? progress,
        CancellationToken cancellationToken,
        IReadOnlyList<(string RelativePath, byte[] Content)>? extraFiles = null,
        AppChanges? changes = null,
        AppFollowRecord? follow = null,
        bool keepTitle = false)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(elf);
        RefuseLoadoutBay(plan.Folder, null);
        if (plan.Kind is AppPlanKind.NeedsBayEntry or AppPlanKind.Refused)
        {
            throw new AppRefusedException(plan.Reason, plan.Kind == AppPlanKind.NeedsBayEntry);
        }

        if (!PsElf.IsPs2Elf(elf))
        {
            throw new ArgumentException("This file isn't a PS2 program: a 32-bit little-endian MIPS ELF.", nameof(elf));
        }

        var titleConfig = Encoding.UTF8.GetBytes(AppTitleConfig.Write(title, plan.ElfName));
        var extras = extraFiles ?? [];
        foreach (var (relativePath, content) in extras)
        {
            var path = plan.Path + "/" + relativePath;
            var fileName = relativePath.Split('/')[^1];
            if (content is null || content.Length == 0 || !BayWire.IsPath(path) || fileName.Length > BayWire.PathWriteNameMaxBytes
                || relativePath.Split('/').Any(segment => !BayWire.IsPathName(segment))
                || relativePath.Equals(plan.ElfName, StringComparison.OrdinalIgnoreCase)
                || relativePath.Equals(AppTitleConfig.FileName, StringComparison.OrdinalIgnoreCase)
                || relativePath.Equals(AppFollow.FileName, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(relativePath + " can't be written into the app's folder.", nameof(extraFiles));
            }
        }

        var (pathClass, reason) = await bay.ClassifyPathAsync(plan.ElfPath, cancellationToken).ConfigureAwait(false);
        if (pathClass == BayPathClass.Confirm && plan.Class == BayPathClass.Free && !plan.BayHasLauncherEntry
            && (plan.Replaces || await IsThereAsync(bay, plan.Path, plan.ElfName, cancellationToken).ConfigureAwait(false)))
        {
            // The guard wants a yes for an ELF Loadout saw no launcher start: one whose settings Loadout Bay couldn't
            // read might. Replacing it without a way back through Loadout Bay's own entry could leave the PS2 unable
            // to start it.
            var why = reason.Length > 0 ? reason : LauncherStarts;
            throw new AppRefusedException(why, needsBayEntry: true, why + " " + BayEntryFirst("the launcher's menu"));
        }

        ThrowIfGuardRefuses(plan.ElfPath, pathClass, reason, confirmed);
        if (plan is { Replaces: true, WritesTitle: true }
            && await ReadOrNullAsync(bay, plan.Path + "/" + AppTitleConfig.FileName, cancellationToken).ConfigureAwait(false) is { Length: > 0 } own)
        {
            // Read before anything changes, so one that can't be read or written as asked stops here.
            titleConfig = AppTitleConfig.Update(own, title, keepTitle, plan.ElfName);
        }

        // A folder asked for may be made even when its reply never comes, so it is noted before, and a Cancel stops
        // only between them.
        foreach (var made in FoldersFor(plan.Path, extras.Select(file => file.RelativePath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!plan.Replaces && string.Equals(made, plan.Path, StringComparison.OrdinalIgnoreCase))
            {
                changes?.FolderMade();
            }

            await bay.MakeFolderAsync(made, confirmed, CancellationToken.None).ConfigureAwait(false);
        }

        long sent = 0;
        foreach (var (relativePath, content) in extras)
        {
            await WriteAsync(plan.Path + "/" + relativePath, content).ConfigureAwait(false);
        }

        await WriteAsync(plan.ElfPath, elf).ConfigureAwait(false);
        var followPath = plan.Path + "/" + AppFollow.FileName;
        if (follow is not null)
        {
            // After the ELF it describes, so it never names a program that isn't there yet.
            var followText = Encoding.UTF8.GetBytes(AppFollow.Write(follow));
            if (!plan.Replaces || !(await ReadOrNullAsync(bay, followPath, cancellationToken).ConfigureAwait(false) ?? []).AsSpan().SequenceEqual(followText))
            {
                await WriteAsync(followPath, followText).ConfigureAwait(false);
            }
        }
        else if (plan.Replaces && await ReadOrNullAsync(bay, followPath, cancellationToken).ConfigureAwait(false) is { Length: > 0 } old
            && AppFollow.Read(Encoding.UTF8.GetString(old)) is not null)
        {
            // A program from this PC in place of one a record describes: the record would make it that project's. One
            // naming no release goes in its place, and Loadout Bay keeps the record as loadout.cfg.bak, which Restore
            // previous version puts back with the program it describes.
            await WriteAsync(followPath, Encoding.UTF8.GetBytes(AppFollow.WriteNone())).ConfigureAwait(false);
        }

        var titlePath = plan.Path + "/" + AppTitleConfig.FileName;
        if (plan.WritesTitle)
        {
            // Always, even when it says the same, so Loadout Bay's title.cfg.bak is the title of the program the ELF's
            // backup holds, and Restore previous version never brings back a name from before an earlier rename.
            await WriteAsync(titlePath, titleConfig).ConfigureAwait(false);
        }

        // A file is noted as perhaps written once the request that makes it the new one goes, as Loadout Bay may make it
        // although its reply never comes, and as written once it answers.
        async Task WriteAsync(string path, byte[] content)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var before = sent;
            await bay.WritePathAsync(
                path, content, confirmed, progress is null ? null : new Offset(progress, before), () => changes?.FileWriting(plan.Replaces), cancellationToken)
                .ConfigureAwait(false);
            changes?.FileWritten(plan.Replaces);
            sent += content.Length;
        }
    }

    /// <summary>
    /// Writes a copy's <c>loadout.cfg</c> alone, when only how it follows its releases changes (the version dialog's
    /// Save): Loadout Bay keeps the old one as its backup, and the program isn't touched. A file that already says the
    /// same is left as it is. <paramref name="changes"/> notes the write.
    /// </summary>
    public static async Task SaveFollowAsync(LoadoutBayClient bay, PsApp app, AppFollowRecord follow, CancellationToken cancellationToken, AppChanges? changes = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(follow);
        RefuseLoadoutBay(app.Folder, app);
        var path = app.Path + "/" + AppFollow.FileName;
        var text = Encoding.UTF8.GetBytes(AppFollow.Write(follow));
        if ((await ReadOrNullAsync(bay, path, cancellationToken).ConfigureAwait(false) ?? []).AsSpan().SequenceEqual(text))
        {
            return;
        }

        var (pathClass, reason) = await bay.ClassifyPathAsync(path, cancellationToken).ConfigureAwait(false);
        ThrowIfGuardRefuses(path, pathClass, reason, confirmed: false);
        await bay.WritePathAsync(path, text, false, null, () => changes?.FileWriting(true), cancellationToken).ConfigureAwait(false);
        changes?.FileWritten(true);
    }

    /// <summary>
    /// Puts the app's previous version back: every file in its folder that has a backup (<c>&lt;name&gt;.bak</c>), the
    /// ELF and files such as Neutrino's alike, gets the backup written over it, which Loadout Bay keeps as the new
    /// backup, so no file is ever missing and restoring again goes back. A rename can't do it, as Loadout Bay never
    /// renames onto a name that is taken. The ELF goes last but for <c>title.cfg</c>; a removed app
    /// (<see cref="PsApp.IsRemoved"/>) gets a <c>title.cfg</c> again, titled after the known app or else the folder, and
    /// an app only a launcher's menu starts (<see cref="PsApp.LauncherOnly"/>) never gets one, not even from a backup.
    /// Each file is judged by the guard first, so one it never allows, or wants a yes (<paramref name="confirmed"/>)
    /// for, throws <see cref="BayGuardException"/> before anything changes; so does an ELF backup that isn't a PS2
    /// program (<see cref="InvalidDataException"/>). <paramref name="changes"/> notes each file put back, and
    /// <paramref name="cache"/> the ELF put back, so the next read of the apps doesn't read it again.
    /// </summary>
    public static async Task RestoreAsync(
        LoadoutBayClient bay, PsApp app, bool confirmed, CancellationToken cancellationToken, AppChanges? changes = null, ElfHashCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(app);
        RefuseLoadoutBay(app.Folder, app);
        var files = await PsApps.ListFilesAsync(bay, app.Path, cancellationToken).ConfigureAwait(false);
        var titlePath = app.Path + "/" + AppTitleConfig.FileName;
        // A backup's own backup isn't restored, nor an empty one, which Loadout Bay doesn't write; nor a title.cfg for an
        // app only a launcher's menu starts, which would put it in OPL's Apps tab.
        var launcherStarts = app.LauncherOnly || app.StartedBy.Count > 0;
        var restored = files
            .Where(file => file.Size > 0 && file.Path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) && !file.Path[..^4].EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            .Select(file => file.Path[..^4])
            .Where(path => !launcherStarts || !string.Equals(path, titlePath, StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => string.Equals(path, titlePath, StringComparison.OrdinalIgnoreCase) ? 2 : string.Equals(path, app.ElfPath, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(path => path, StringComparer.Ordinal)
            .ToList();
        if (restored.Count == 0)
        {
            throw new InvalidOperationException(app.Title + " has no previous version on the PS2 to put back.");
        }

        var newTitle = launcherStarts
            || files.Any(file => string.Equals(file.Path, titlePath, StringComparison.OrdinalIgnoreCase))
            || restored.Contains(titlePath, StringComparer.OrdinalIgnoreCase)
            ? null
            : Encoding.UTF8.GetBytes(AppTitleConfig.Write(app.Known?.Name ?? app.Folder, app.Boot));
        foreach (var path in newTitle is null ? restored : [.. restored, titlePath])
        {
            var (pathClass, reason) = await bay.ClassifyPathAsync(path, cancellationToken).ConfigureAwait(false);
            ThrowIfGuardRefuses(path, pathClass, reason, confirmed);
        }

        var elf = restored.FirstOrDefault(path => string.Equals(path, app.ElfPath, StringComparison.OrdinalIgnoreCase));
        var elfBackup = elf is null ? null : await BackupAsync(elf).ConfigureAwait(false);
        if (elfBackup is not null && !PsElf.IsPs2Elf(elfBackup))
        {
            throw new InvalidDataException("The backup of " + app.ElfPath + " isn't a PS2 program, so it wasn't put back.");
        }

        // Every backup read whole before the first is put back, as Loadout Bay then keeps the newer file in its place: one that
        // doesn't read leaves the app as it is, with its whole previous version beside it.
        var backups = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var path in restored)
        {
            backups[path] = path == elf ? elfBackup! : await BackupAsync(path).ConfigureAwait(false);
        }

        // Each file is noted as perhaps put back once the request that makes it so goes, as InstallAsync's writes are.
        foreach (var path in restored)
        {
            var backup = backups[path];
            await bay.WritePathAsync(path, backup, confirmed, null, () => changes?.FileRestoring(), cancellationToken).ConfigureAwait(false);
            changes?.FileRestored();
            if (path == elf && cache is not null)
            {
                // Off the caller's thread, which may be a page's: noting it may unpack an OPL's ELF.
                await Task.Run(() => cache.Written(path, backup), CancellationToken.None).ConfigureAwait(false);
            }
        }

        if (newTitle is not null)
        {
            await bay.WritePathAsync(titlePath, newTitle, confirmed, null, () => changes?.FileRestoring(), cancellationToken).ConfigureAwait(false);
            changes?.FileRestored();
        }

        Task<byte[]> BackupAsync(string path) =>
            WholeFile.ReadAsync(bay, path + ".bak", files.First(file => string.Equals(file.Path, path + ".bak", StringComparison.OrdinalIgnoreCase)).Size, cancellationToken);
    }

    /// <summary>
    /// Makes room for a plan that doesn't fit: deletes, for good, the previous versions the user agreed to delete
    /// (<paramref name="agreed"/>) that the plan still names, notes each in <paramref name="changes"/> by its app's name,
    /// and gives the plan with the free room read again, and the paths deleted. A plan that fits is given back as it is.
    /// </summary>
    public static async Task<(AppInstallPlan Plan, IReadOnlyList<string> Deleted)> MakeRoomAsync(
        LoadoutBayClient bay, AppInstallPlan plan, IReadOnlyList<string> agreed, IReadOnlyList<PsApp> apps, AppChanges? changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(agreed);
        ArgumentNullException.ThrowIfNull(apps);
        if (plan.Fits)
        {
            return (plan, []);
        }

        // A delete sent may be made even when its reply never comes, so it is noted as perhaps made first, and a Cancel
        // stops only between them.
        var deleted = new List<string>();
        foreach (var path in plan.BackupsThatWouldFit.Where(path => agreed.Contains(path, StringComparer.OrdinalIgnoreCase)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var owner = apps.FirstOrDefault(app => path.StartsWith(app.Path + "/", StringComparison.OrdinalIgnoreCase));
            var name = owner is null ? "An app" : AppsPage.AppName(owner, apps);
            changes?.BackupDeleting(name);
            await bay.DeletePathAsync(path, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            deleted.Add(path);
            changes?.BackupDeleted(name);
        }

        return deleted.Count == 0 ? (plan, deleted) : (plan with { Free = await bay.GetOplFreeBytesAsync(cancellationToken).ConfigureAwait(false) }, deleted);
    }

    /// <summary>
    /// Refuses an app that is never removed: one a launcher starts (<see cref="PsApp.CanRemove"/>), with an <see cref="AppRefusedException"/>, and
    /// Loadout Bay's own folder. <see cref="AppRemoval"/> asks before anything is sent.
    /// </summary>
    internal static void ThrowIfItStays(PsApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        RefuseLoadoutBay(app.Folder, app);
        if (!app.CanRemove)
        {
            throw new AppRefusedException("A launcher starts this app from its menu, so Loadout doesn't remove it.", needsBayEntry: false);
        }
    }

    /// <summary>Neutrino's files for NHDDL's folder, under <c>neutrino/</c>, where NHDDL looks for it beside its ELF. Empty files are left out.</summary>
    public static IReadOnlyList<(string RelativePath, byte[] Content)> NeutrinoFiles(NhddlPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return [.. package.Neutrino
            .Where(entry => !entry.IsDirectory && entry.Data.Length > 0)
            .Select(entry => (NhddlOnDrive.NeutrinoFolder + "/" + entry.Name, entry.Data))];
    }

    /// <summary>
    /// A folder name for an app named <paramref name="title"/>: its letters, digits and <c>_ . - + ( )</c>, spaces as
    /// <c>-</c>, at most 32 characters; <c>App</c> when nothing is left.
    /// </summary>
    public static string FolderFor(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var name = new StringBuilder();
        foreach (var c in title.Trim())
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '+' or '(' or ')' or '-')
            {
                name.Append(c);
            }
            else if (c == ' ' && name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }

        var folder = name.ToString();
        folder = folder[..Math.Min(folder.Length, FolderMaxLength)].Trim('-', '.');
        return folder.Length == 0 ? "App" : folder;
    }

    // The folders to make, from the partition's root down: a root is there, and making one is refused.
    private static List<string> FoldersFor(string appPath, IEnumerable<string> extraPaths)
    {
        var folders = new List<string>();
        var root = appPath.IndexOf('/', StringComparison.Ordinal);
        for (var slash = appPath.IndexOf('/', root + 1); slash > 0; slash = appPath.IndexOf('/', slash + 1))
        {
            folders.Add(appPath[..slash]);
        }

        folders.Add(appPath);
        var inside = extraPaths
            .SelectMany(path =>
            {
                var parts = path.Split('/');
                return Enumerable.Range(1, parts.Length - 1).Select(count => string.Join('/', parts[..count]));
            })
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path.Count(c => c == '/'))
            .ThenBy(path => path, StringComparer.Ordinal);
        folders.AddRange(inside.Select(path => appPath + "/" + path));
        return folders;
    }

    private static string BayEntryFirst(string menu) =>
        "Loadout Bay needs an entry of its own in " + menu + " first, so that it can still be started to put the old app back.";

    // A change the guard never allows, or wants a yes for that wasn't given, refused before anything changes.
    private static void ThrowIfGuardRefuses(string path, BayPathClass pathClass, string reason, bool confirmed)
    {
        if (pathClass == BayPathClass.Never || (pathClass == BayPathClass.Confirm && !confirmed))
        {
            var never = pathClass == BayPathClass.Never;
            var name = Place.Named(path) ?? path;
            var refusal = never ? "Loadout Bay never changes " + name + "." : "Loadout Bay changes " + name + " only after a yes.";
            throw new BayGuardException(
                pathClass, reason, reason.Length > 0 ? refusal + " " + reason : refusal, never ? BayWire.StatusAccessDenied : BayWire.StatusCancelled)
            {
                Path = path,
            };
        }
    }

    // True when the folder holds a file of that name, in any case, as the guard matches names.
    private static async Task<bool> IsThereAsync(LoadoutBayClient bay, string folder, string name, CancellationToken cancellationToken)
    {
        try
        {
            return (await bay.ListPathAsync(folder, cancellationToken).ConfigureAwait(false))
                .Any(entry => !entry.IsFolder && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return false;
        }
    }

    // A small file to compare with what is about to be written: null when it isn't there, or can't be read whole (-EIO, as at a
    // bad spot), so a text to write differs from it and is written over, Loadout Bay keeping the old file as its backup.
    private static async Task<byte[]?> ReadOrNullAsync(LoadoutBayClient bay, string path, CancellationToken cancellationToken)
    {
        try
        {
            return await bay.ReadPathAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusIo)
        {
            return null;
        }
    }

    /// <summary>
    /// The bytes of OPL's partition kept for Loadout Bay's next update; 0 when it isn't there. A new Loadout Bay is saved beside
    /// the old one, whose backup it deletes first when it needs the room (<see cref="BayUpgrade.CheckRoomAsync"/>): that room
    /// is kept, as large as the copy in <c>APPS/Loadout-Bay</c>.
    /// </summary>
    internal static long LoadoutBayUpdateRoom(IReadOnlyList<PsApp> apps)
    {
        var bay = apps.FirstOrDefault(app => app.IsLoadoutBay);
        if (bay is null)
        {
            return 0;
        }

        var elf = bay.Files.FirstOrDefault(file => string.Equals(file.Path, bay.ElfPath, StringComparison.OrdinalIgnoreCase))?.Size ?? 0;
        var backup = bay.Files.FirstOrDefault(file => string.Equals(file.Path, bay.ElfPath + ".bak", StringComparison.OrdinalIgnoreCase))?.Size ?? 0;
        return elf == 0 ? 0 : Math.Max(0, elf + BayUpgrade.SaveOverheadBytes - backup);
    }

    // The fewest backups, largest first, whose removal frees the room missing; none when all of them wouldn't.
    // Loadout Bay's own backup stays: its folder is never changed by these commands. So does the previous version of an
    // app a launcher starts, by any settings file, read or not: it is the way back an update of that app promised. A
    // copy's title.cfg and loadout.cfg backups aren't a previous version: Restore puts them back with the program, and
    // deleting them frees next to nothing.
    private static List<string> BackupsThatWouldFit(IReadOnlyList<PsApp> apps, long missing)
    {
        var chosen = new List<string>();
        long freed = 0;
        foreach (var backup in apps.Where(app => !app.IsLoadoutBay && app.StartedBy.Count == 0)
            .SelectMany(app => app.Backups.Where(file => !IsSettingsBackup(app, file)))
            .OrderByDescending(file => file.Size).ThenBy(file => file.Path, StringComparer.Ordinal))
        {
            chosen.Add(backup.Path);
            freed += backup.Size;
            if (freed >= missing)
            {
                return chosen;
            }
        }

        return [];
    }

    private static bool IsSettingsBackup(PsApp app, PsAppFile file) =>
        string.Equals(file.Path, app.Path + "/" + AppTitleConfig.FileName + ".bak", StringComparison.OrdinalIgnoreCase)
        || string.Equals(file.Path, app.Path + "/" + AppFollow.FileName + ".bak", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The app an app from this PC named <paramref name="title"/> goes in place of: the one in the folder its name gives,
    /// a removed one's left backup too, as <see cref="Plan"/> finds it. The name dialog looks it up here, so it checks
    /// the name the plan writes.
    /// </summary>
    public static PsApp? FromFileTarget(IReadOnlyList<PsApp> apps, string title)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(title);
        return InFolder(apps, FolderFor(title.Trim()));
    }

    private static PsApp? InFolder(IReadOnlyList<PsApp> apps, string folder) =>
        apps.FirstOrDefault(app => string.Equals(app.Folder, folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The ELF's name in an app's folder: in place of an app (<paramref name="target"/>), its program's name, which a
    /// launcher may start, while Loadout Bay can write it or a launcher starts it; else <paramref name="name"/>.
    /// </summary>
    public static string ElfNameFor(PsApp? target, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return target is not null && (target.StartedBy.Count > 0 || IsWritableName(target.Boot)) ? target.Boot : name;
    }

    private static bool IsWritableName(string name) => BayWire.IsPathName(name) && name.Length <= BayWire.PathWriteNameMaxBytes;

    private static void RefuseLoadoutBay(string folder, PsApp? app)
    {
        if (PsApps.IsLoadoutBayFolder(folder) || app?.IsLoadoutBay == true)
        {
            throw new ArgumentException("Loadout Bay's own folder is changed only by its update.", nameof(folder));
        }
    }

    // Reports a file's bytes after those of the files before it.
    private sealed class Offset(IProgress<long> progress, long before) : IProgress<long>
    {
        public void Report(long value) => progress.Report(before + value);
    }
}
