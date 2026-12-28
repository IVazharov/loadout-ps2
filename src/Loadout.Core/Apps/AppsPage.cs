using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Files;
using Loadout.Library;
using DeletePlan = Loadout.Files.DeletePlan;

namespace Loadout.Apps;

/// <summary>
/// What the Apps page knows of the PS2 when it shows its apps: the apps in OPL's <c>APPS</c> folder, how the console
/// starts, Loadout Bay's entry in a launcher (<see cref="BayEntryPlan"/>) and the running Loadout Bay's version; the
/// projects' releases Loadout read this run (by the check, or a press of Update… or Versions…), by repository, those
/// being read and those that couldn't be; this Loadout's Loadout Bay version and its changelog's address; and the
/// GitHub projects this PC follows, in the order they were added (<see cref="FollowedApp.Preset"/>).
/// </summary>
public sealed record AppsScene(IReadOnlyList<PsApp> Apps, BayConsoleInfo Info, BayEntryPlan Entry, string BayVersion)
{
    public bool CheckForUpdates { get; init; }

    public IReadOnlyList<KnownApp> Followed { get; init; } = [];

    public IReadOnlyDictionary<string, AppReleaseList> Releases { get; init; } = new Dictionary<string, AppReleaseList>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlySet<string> Checking { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why a project's releases couldn't be read, by repository.</summary>
    public IReadOnlyDictionary<string, string> CouldntCheck { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Loadout Bay this Loadout carries; empty when it carries none.</summary>
    public string OwnBayVersion { get; init; } = string.Empty;

    /// <summary>Loadout's changelog, Loadout Bay's What's new.</summary>
    public string ChangelogUrl { get; init; } = string.Empty;

    /// <summary>The releases read this run of the known app's project, or null.</summary>
    public AppReleaseList? ReleasesOf(KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return Releases.GetValueOrDefault(app.Repository)
            ?? Releases.FirstOrDefault(pair => string.Equals(pair.Key, app.Repository, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>Loadout Bay's own folder in <c>APPS</c>, when it has a <c>title.cfg</c>.</summary>
    public PsApp? Bay => Apps.FirstOrDefault(app => app.IsLoadoutBay);

    /// <summary>True when Loadout Bay is in OPL's Apps tab: its folder has its <c>title.cfg</c> and its ELF.</summary>
    public bool BayOnHardDisk => Bay is { } bay && bay.Files.Any(file => string.Equals(file.Path, bay.ElfPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>The version of the Loadout Bay on the hard disk, which the PS2 starts next time; the running one's where that isn't known.</summary>
    public string SavedBayVersion => BayOnHardDisk && Bay!.Version is { } saved ? saved : BayVersion;

    /// <summary>True while this Loadout's Loadout Bay runs and an older one is saved on the hard disk, as after an update without room.</summary>
    public bool BayIsUnsaved => BayVersion == OwnBayVersion && AppsPage.IsOlder(SavedBayVersion, OwnBayVersion);

    /// <summary>Where the Loadout Bay that answers was started from.</summary>
    public BayPlace BayPlace => PsApps.WhereBayRuns(Info);

    /// <summary>True when a launcher starts Loadout Bay on the hard disk: what <see cref="AppInstaller.Plan"/>'s <c>bayHasLauncherEntry</c> takes.</summary>
    public bool BayHasEntry => BayOnHardDisk && Entry.State == BayEntryState.InMenu;

    /// <summary>
    /// True when Loadout Bay sees OPL's partition on the PS2's hard disk, where apps go; false on a PS2 without a hard
    /// disk, or one without OPL's partition, which Loadout Bay doesn't make.
    /// </summary>
    public bool HasOplPartition => Info.OplPartition.Length > 0;

    /// <summary>
    /// Why nothing in OPL's Apps tab can be changed now, null where it can: it isn't known which partition OPL uses, so this may be the list of
    /// the one it left (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>).
    /// </summary>
    public string? OplWaits { get; init; }
}

/// <summary>What the Loadout Bay row's button does: nothing, add Loadout Bay to a launcher, or put it on the hard disk.</summary>
public enum AppBayAction
{
    None,
    AddEntry,
    PutOnHardDisk,
}

/// <summary>
/// One row of the Apps page's list and its details panel: the columns (<see cref="Title"/>, <see cref="Version"/>,
/// <see cref="Latest"/>, <see cref="Size"/>), a launcher's chip (muted for Loadout Bay's place) and the amber UPDATE
/// chip, the panel's header and its sentences, and which buttons it shows. <see cref="App"/> is null for Loadout Bay
/// when it isn't on the hard disk.
/// </summary>
public sealed record AppRowView(string Title, string Version, string Size, string Chip, bool ChipMuted, bool UpdateChip, string Header, string Details)
{
    /// <summary>The LATEST column: a newer version, "Up to date", "Not checked", "Checking…", "Couldn't check" or "—".</summary>
    public string Latest { get; init; } = "—";

    /// <summary>True when <see cref="Latest"/> is muted: everything but a version.</summary>
    public bool LatestMuted { get; init; } = true;

    public string LatestTip { get; init; } = string.Empty;

    /// <summary>The row's What's new link, only where LATEST shows a version known to be newer; <see cref="NotesUrl"/>.</summary>
    public Uri? LatestLink { get; init; }

    /// <summary>The panel's What's new: release notes, a rolling build's changes, or Loadout's changelog; null for none.</summary>
    public Uri? NotesUrl { get; init; }

    /// <summary>The panel's first sentence for a copy that can follow its releases in more than one way, else empty.</summary>
    public string FollowText { get; init; } = string.Empty;

    /// <summary>True when Versions… shows: a known app's copy whose project offers a choice of version.</summary>
    public bool CanChangeVersion { get; init; }

    /// <summary>True for a Loadout Bay older than this Loadout's: its panel offers Update Loadout Bay.</summary>
    public bool OffersBayUpdate { get; init; }

    public PsApp? App { get; init; }

    public bool IsLoadoutBay { get; init; }

    public bool CanUpdate { get; init; }

    /// <summary>True when a newer version is known: Update… is then the panel's primary button; else a plain one.</summary>
    public bool UpdateIsPrimary { get; init; }

    public bool CanRestore { get; init; }

    public bool CanRemove { get; init; }

    /// <summary>What Update… does, for its tooltip.</summary>
    public string UpdateTip { get; init; } = string.Empty;

    public AppBayAction BayAction { get; init; }

    public string BayActionLabel { get; init; } = string.Empty;

    /// <summary>Why the Loadout Bay row's button is off, as its tooltip; empty while it can be used.</summary>
    public string BayActionWhyNot { get; init; } = string.Empty;
}

/// <summary>A question the Apps page asks: its title, body, the steps or items listed, the action's label, and whether it warns.</summary>
public sealed record AppsQuestion(string Title, string Body, IReadOnlyList<string> Items, string Confirm, bool Warn)
{
    /// <summary>The muted line at its end; empty for none.</summary>
    public string Note { get; init; } = string.Empty;
}

/// <summary>
/// The Apps page's rules and words: what each app's row and details panel show and allow, the apps offered under MORE
/// APPS, and the questions and results of each action, as the page's design gives them. The words never
/// say launcher, ELF or backup file: a launcher goes by its name (Free HDBoot, FreeMcBoot, OSDMenu, PS2BBL), a backup
/// is the previous version.
/// </summary>
public static class AppsPage
{
    /// <summary>
    /// Why nothing can be installed on a PS2 without OPL's partition (<see cref="AppsScene.HasOplPartition"/>): the reason
    /// Install, Choose a version… and Add an app give as their tooltip, and an install's refusal says.
    /// </summary>
    public const string NoHardDisk = "Apps go into OPL's Apps tab on the PS2's hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition.";

    /// <summary>Why Loadout Bay can't go into OPL's Apps tab on a PS2 without OPL's partition: its row's button's tooltip.</summary>
    public const string NoHardDiskForBay = "Loadout Bay doesn't see a hard disk with OPL's partition.";

    /// <summary>The page's Warn while a game installs on the PS2, so it waits (P8's form).</summary>
    public static (string Headline, string Detail) BayInstalling { get; } = ("Loadout Bay is installing a game", "Apps can change when it's done.");

    /// <summary>The card while a game installs and the apps aren't read yet, under <see cref="Setup.SetupTexts.PageWaits"/>.</summary>
    public const string AppsLater = "Its apps can be shown once it's done.";

    /// <summary>The page's Warn while Installed Games reads from Loadout Bay, so it waits (P9's form; J5).</summary>
    public static (string Headline, string Detail) BayReading { get; } = ("Loadout Bay is busy", "Installed Games is reading from it. Try again when it's done.");

    private const string BayStays = "Loadout needs it to reach the PS2, so it stays. Loadout keeps it up to date when you connect.";

    private const string ReachIt = "so you can reach it even when OPL doesn't start.";

    private const string OldOplBack = "If an OPL update ever doesn't start, you can still start Loadout Bay and put the old OPL back.";

    private const string Ps2bblKind = "ps2bbl";

    // The projects whose rolling builds come with no notes: What's new is their list of changes.
    private static readonly string[] BuildsWithoutNotes = [KnownApps.WLaunchElf.Repository, KnownApps.Opl12Beta.Repository];

    // MORE APPS's order: the two OPLs side by side, the stable one first.
    private static readonly KnownApp[] Offered = [KnownApps.WLaunchElf, KnownApps.Nhddl, KnownApps.Opl11, KnownApps.Opl12Beta];

    /// <summary>Loadout Bay's row first, then the apps in OPL's <c>APPS</c> folder, as <see cref="PsApps.ReadAsync"/> orders them.</summary>
    public static IReadOnlyList<AppRowView> Rows(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return [WithBayLatest(scene, BayRow(scene)), .. scene.Apps.Where(app => !app.IsLoadoutBay).Select(app => AppRow(scene, app))];
    }

    /// <summary>
    /// How a copy follows its releases: as its <c>loadout.cfg</c> says when that names the copy's own project, and no
    /// other app (a file left by another app, as after Add from a file put a program in its place, says nothing), else
    /// its known app's way (<see cref="AppVersions.DefaultFollow"/>); null for Loadout Bay and an app Loadout doesn't know.
    /// </summary>
    public static FollowMode? FollowOf(PsApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.IsLoadoutBay || app.Known is not { } known)
        {
            return null;
        }

        return app.Follow is { } record && string.Equals(record.Repository, known.Repository, StringComparison.OrdinalIgnoreCase)
            && (record.AppId is null || (!known.IsFollowed && string.Equals(record.AppId, known.Id, StringComparison.Ordinal)))
            ? record.Mode
            : AppVersions.DefaultFollow(known);
    }

    /// <summary>
    /// True when the copy on the PS2 is this release: by the ELF's SHA-256 when the release tells it before a download
    /// (a rolling build published again with no new code is the same), else by its version. A followed project's copy
    /// is compared with its own file in the release (<see cref="FollowedApps.Same"/>).
    /// </summary>
    public static bool Same(PsApp app, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        if (app.Known is { IsFollowed: true })
        {
            return FollowedApps.Same(app, release);
        }

        return release.ElfSha256 is { } sha
            ? string.Equals(app.Sha256, sha, StringComparison.OrdinalIgnoreCase)
            : string.Equals(app.Version, release.Version, StringComparison.Ordinal);
    }

    /// <summary>
    /// The release Update… puts in the copy's place: the newest of the copy's way, or for a kept copy the release it
    /// keeps, which Update… offers only while the copy's version isn't known, as Update… never moves a kept copy to
    /// another release (Versions… does); null when there is none Loadout can use.
    /// </summary>
    public static ListedRelease? UpdateTarget(PsApp app, AppReleaseList list)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(list);
        return FollowOf(app) switch
        {
            null => null,
            { Way: FollowWay.Keep } kept => VersionKnown(app) ? null : list.ForTag(kept.Tag) is { Usable: not null } release ? release : null,
            var mode => NewestFor(app, list, mode),
        };
    }

    // The release a copy that follows its releases this way is compared with: for a followed project's copy, the newest
    // with its own file in it (FollowedApps.Newest).
    private static ListedRelease? NewestFor(PsApp app, AppReleaseList list, FollowMode mode) =>
        app.Known is { IsFollowed: true } ? FollowedApps.Newest(list, mode, FollowedApps.FileOf(app)) : list.Newest(mode);

    /// <summary>
    /// The projects whose releases the update check reads after a read of the apps: each with a copy on the PS2 that
    /// wasn't read this run, isn't being read and could be, so one first seen later (another PS2, an app another PC
    /// added) is read too; none with the check off.
    /// </summary>
    public static IReadOnlyList<KnownApp> ToCheck(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return !scene.CheckForUpdates ? [] : [.. scene.Apps
            .Where(app => !app.IsRemoved && !app.IsLoadoutBay && app.Known is not null)
            .Select(app => app.Known!)
            .DistinctBy(app => app.Repository, StringComparer.OrdinalIgnoreCase)
            .Where(app => scene.ReleasesOf(app) is null && !scene.Checking.Contains(app.Repository) && !scene.CouldntCheck.ContainsKey(app.Repository))];
    }

    /// <summary>"OPL" for either OPL, else the app's name: what a copy named after its version starts with.</summary>
    public static string Family(KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return SameProject(app, KnownApps.Opl12Beta) ? "OPL" : app.Name;
    }

    /// <summary>
    /// A copy's name after its app and version, as Loadout names one beside another: "NHDDL 1.2.0", "OPL 1.2 beta 26 Nov
    /// 2026", "PS2BBL build of 11 Feb 2026".
    /// </summary>
    public static string VersionName(KnownApp app, string version)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(version);
        var words = VersionWords(app, version).Replace(" · ", " ", StringComparison.Ordinal);
        return Family(app) + " " + (words.StartsWith("Build of ", StringComparison.Ordinal) ? "build" + words["Build".Length..] : words);
    }

    /// <summary>
    /// The title a copy gets when Loadout puts <paramref name="release"/> in its place: one Loadout named after its
    /// version ("NHDDL 1.2.0") takes the new version's ("NHDDL 1.2.2"), and one with an OPL preset's own title ("OPL
    /// 1.1") the new preset's ("OPL 1.2 beta"), with a number after it when another copy has that title; null when it
    /// keeps its title, as a name of the user's own does, and always for an app only a launcher's menu starts, which has
    /// no title.cfg. Only title.cfg changes, so its previous one is kept.
    /// </summary>
    public static string? RenamedTitle(PsApp app, ListedRelease release, IReadOnlyList<PsApp> apps)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(apps);
        if (app.LauncherOnly || app.Known is not { } known || release.Usable?.App is not { } usable)
        {
            return null;
        }

        // A followed project's copy goes by its own app's name, whatever app its releases were read for.
        var next = known.IsFollowed ? known : usable;

        var renamed = VersionKnown(app) && string.Equals(app.Title, VersionName(known, app.Version!), StringComparison.Ordinal) ? VersionName(next, release.Version)
            : string.Equals(app.Title, known.Title, StringComparison.Ordinal) && next.Id != known.Id ? next.Title
            : null;
        if (renamed is null || string.Equals(renamed, app.Title, StringComparison.Ordinal))
        {
            return null;
        }

        bool Taken(string title) => apps.Any(other => !other.IsRemoved && !string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase)
            && string.Equals(other.Title, title, StringComparison.OrdinalIgnoreCase));
        var free = Enumerable.Range(1, apps.Count + 1)
            .Select(n => n == 1 ? renamed : renamed + " (" + n.ToString(CultureInfo.InvariantCulture) + ")")
            .First(title => !Taken(title));
        return AppTitleConfig.IsTitle(free) ? free : null;
    }

    /// <summary>
    /// True when the release is older than the copy's own, by their versions where both have one that tells
    /// (<see cref="AppReleaseList.VersionOf"/>), else by the day each was published: putting it in place goes back, which the
    /// texts say instead of "update". False when the copy's version isn't known.
    /// </summary>
    public static bool IsOlder(PsApp app, ListedRelease release, AppReleaseList list)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(list);
        if (!VersionKnown(app))
        {
            return false;
        }

        if (release.IsStable && AppReleaseList.VersionOf(app.Version) is { } mine && AppReleaseList.VersionOf(release.Version) is { } its && mine.CompareTo(its) != 0)
        {
            return its < mine;
        }

        var own = list.Releases.FirstOrDefault(listed => listed.Usable is not null && Same(app, listed))?.Published
            ?? (app.Follow is { } follow && string.Equals(follow.Sha256, app.Sha256, StringComparison.OrdinalIgnoreCase) && follow.Published > DateTimeOffset.MinValue
                ? follow.Published
                : (DateTimeOffset?)null)
            ?? list.Releases.FirstOrDefault(listed => string.Equals(listed.Version, app.Version, StringComparison.Ordinal))?.Published;
        if (own is { } published)
        {
            return release.Published < published;
        }

        return DateTime.TryParseExact(app.Version, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var day)
            && release.Published.UtcDateTime.Date < day.Date;
    }

    /// <summary>
    /// The result of putting a release in the place of a copy no launcher starts: "NHDDL 1.2.0 is now NHDDL 1.2.2"
    /// when it took the new version's name (<paramref name="renamed"/>), "NHDDL is on 1.2.0 now" for an older release,
    /// else "NHDDL is updated"; each says the one it had is kept.
    /// </summary>
    public static (string Headline, string Detail) Replaced(PsApp app, IReadOnlyList<PsApp> apps, ListedRelease release, string? renamed, bool older)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(release);
        var known = release.Usable?.App ?? app.Known ?? throw new ArgumentException("The release is of no app Loadout knows.", nameof(release));
        var name = AppName(app, apps);
        var kept = app.Known is { } own && VersionKnown(app) ? Capital(Short(own, app.Version!)) + " is kept as its previous version." : "The previous version is kept.";
        return renamed is not null ? (app.Title + " is now " + renamed, kept)
            : older ? (name + " is on " + Short(known, release.Version) + " now", kept)
            : (name + " is updated", "It's " + VersionPhrase(known, release.Version) + " now. The previous version is kept.");
    }

    /// <summary>A release's version in VERSION's words ("1.2.2", "Build of 26 Nov 2026", "1.2 beta · 26 Nov 2026").</summary>
    public static string ReleaseText(ListedRelease release, KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(release);
        // OPL's rolling build by the number its files carry, as the Version column names an OPL (U5).
        return AppVersions.OplBetaRevision(release.BuildVersion) is { } number && BuildDay(release.Version) is { } day
            ? "1.2 beta " + number.ToString(CultureInfo.InvariantCulture) + " · " + day
            : VersionWords(release.Usable?.App ?? app, release.Version);
    }

    // The build number inside an OPL beta's file; null for any other.
    private static int? FileRevision(PsApp app) => FileVersion(app) is { Is11: false } ? AppVersions.OplBetaRevision(app.ElfFacts?.Version) : null;

    // The same build as the release (U5): the same file by its SHA-256 (Same); else, only while the release doesn't tell
    // its ELF's SHA-256, an OPL whose file holds the whole version text the release's files carry (v1.2.0-Beta-2271-b3a2199,
    // its number and its commit) and whose build day, where Loadout knows one, is the release's. The number alone, or the
    // same text in a file other than the one the release tells, isn't the same build.
    private static bool SameBuild(PsApp app, ListedRelease release) =>
        Same(app, release)
        || (release.ElfSha256 is null
            && release.BuildVersion is { } built
            && string.Equals(app.ElfFacts?.Version, built, StringComparison.Ordinal)
            && (BuildDay(app.Version) is null || string.Equals(app.Version, release.Version, StringComparison.Ordinal)));

    /// <summary>
    /// The apps on the PS2 the list shows: Loadout Bay while it is on the hard disk, the apps OPL's Apps tab lists, and
    /// those only a launcher's menu starts; never a removed app.
    /// </summary>
    public static int Count(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.Apps.Count(app => !app.IsRemoved);
    }

    /// <summary>
    /// The status's headline after a read of the apps, and whether it asks for one to be added: "2 apps in OPL's Apps
    /// tab", counting the apps OPL lists, or "3 apps on the PS2" while a launcher's menu starts one OPL doesn't list.
    /// </summary>
    public static (string Headline, bool AddOne) Counted(IReadOnlyList<PsApp> apps)
    {
        ArgumentNullException.ThrowIfNull(apps);
        var count = apps.Count(app => !app.IsRemoved);
        var others = apps.Count(app => !app.IsRemoved && !app.IsLoadoutBay);
        var where = apps.Any(app => app.LauncherOnly) ? " on the PS2" : " in OPL's Apps tab";
        return others == 0
            ? (count == 0 ? "No apps in OPL's Apps tab yet" : "Only Loadout Bay is in OPL's Apps tab", true)
            : ((count == 1 ? "1 app" : count.ToString(CultureInfo.InvariantCulture) + " apps") + where, false);
    }

    /// <summary>
    /// The page header's summary: "3 APPS · 3.8 MB FREE IN OPL'S PARTITION", or "NO HARD DISK FOR APPS" on a PS2 without
    /// OPL's partition, whose free space means nothing.
    /// </summary>
    public static string Summary(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (!scene.HasOplPartition)
        {
            return "NO HARD DISK FOR APPS";
        }

        var count = Count(scene);
        return (count == 1 ? "1 APP" : count.ToString(CultureInfo.InvariantCulture) + " APPS") + " · "
            + Size(scene.Info.OplFreeBytes).ToUpperInvariant() + " FREE IN OPL'S PARTITION";
    }

    /// <summary>
    /// The status after a read of the apps, and whether it is good news (Ok)
    /// or a plain note: "Connected to the PS2", then Loadout Bay's version, as the header has the count and the free space; with
    /// no app but Loadout Bay, <see cref="Counted"/>'s headline and "Add one below." first; on a PS2 without OPL's partition, "No hard disk for apps" with
    /// <see cref="NoHardDisk"/>, then " · " and Loadout Bay's version, never a free space or "Add one below".
    /// </summary>
    public static (string Headline, string Detail, bool Ok) ReadStatus(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var bay = GamesTexts.Bay(scene.BayVersion);
        if (!scene.HasOplPartition)
        {
            return ("No hard disk for apps", NoHardDisk.TrimEnd('.') + " · " + bay, false);
        }

        var (headline, addOne) = Counted(scene.Apps);
        return addOne ? (headline, "Add one below. " + bay, true) : (GamesTexts.Connected, bay, true);
    }

    /// <summary>
    /// Why MORE APPS' Install, Choose a version… and Add an app are off: <see cref="NoHardDisk"/> without OPL's partition, <see cref="AppsScene.OplWaits"/>
    /// while it isn't known which one that is, else null.
    /// </summary>
    public static string? CantInstall(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.HasOplPartition ? scene.OplWaits : NoHardDisk;
    }

    /// <summary>
    /// Update…, Versions…, Restore previous version and Remove… of an app while it isn't known which partition OPL uses: Warn
    /// <paramref name="headline"/> ("wLaunchELF wasn't updated") / <see cref="AppsScene.OplWaits"/>; null where that is known.
    /// </summary>
    public static CardNews? NotNow(AppsScene scene, string headline)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.OplWaits is { } why ? new CardNews(CardNewsKind.Warn, headline, why) : null;
    }

    /// <summary>
    /// The error when Loadout Bay can't be put on the hard disk, checked before its question: on a PS2 without OPL's
    /// partition, "Loadout Bay wasn't put on the hard disk" / <see cref="NoHardDiskForBay"/>, which what changed follows
    /// (never a free space or "Remove an app you don't use"), or with <see cref="AppsScene.OplWaits"/>; null when it can be.
    /// </summary>
    public static (string Headline, string Detail)? PutBayRefusal(AppsScene scene) => WhyNotPutBay(scene) is { } why ? ("Loadout Bay wasn't put on the hard disk", why) : null;

    private static string? WhyNotPutBay(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.HasOplPartition ? scene.OplWaits : NoHardDiskForBay;
    }

    /// <summary>
    /// The apps MORE APPS offers: each known app not on the PS2, in the order wLaunchELF, NHDDL, OPL 1.1, OPL 1.2 beta,
    /// then each GitHub project this PC follows, in the order it was added. A row hides while a copy of its project that
    /// follows the row's way is on the PS2; a removed app doesn't hide its row, and the two OPLs never hide each other;
    /// an OPL known only by its file's name is the 1.2 beta's place, as its own Update… puts the 1.2 beta there.
    /// </summary>
    public static IReadOnlyList<KnownApp> Available(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return [.. Offered.Concat(scene.Followed).Where(preset => !scene.Apps.Any(app =>
            !app.IsRemoved && app.Known is { } known && SameProject(known, preset) && FollowOf(app) == AppVersions.DefaultFollow(preset)))];
    }

    /// <summary>True for two known apps of one project, such as OPL 1.1 and the OPL 1.2 beta.</summary>
    public static bool SameProject(KnownApp app, KnownApp other)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(app.Repository, other.Repository, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// MORE APPS' line for a row: what Install adds while a copy of the app is on the PS2 already ("Another copy,
    /// following stable releases"; for a project kept on a release, "Another copy, kept on 1.2.0", or "Another copy of
    /// the newest build, kept as it is" when its tag is no version), else its own line. The two OPL rows keep theirs, as
    /// they offer two OPLs.
    /// </summary>
    public static string Line(KnownApp app, AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(scene);
        if (SameProject(app, KnownApps.Opl12Beta) || !scene.Apps.Any(copy => !copy.IsRemoved && copy.Known is { } known && SameProject(known, app)))
        {
            return Line(app);
        }

        var mode = AppVersions.DefaultFollow(app);
        return mode.Way switch
        {
            FollowWay.Stable => "Another copy, following stable releases",
            FollowWay.Every => "Another copy, following every new build",
            _ => AppVersions.TagVersion(mode.Tag) is { } version ? "Another copy, kept on " + version : "Another copy of the newest build, kept as it is",
        };
    }

    /// <summary>The one plain line MORE APPS gives each app: a followed project's says where it comes from.</summary>
    public static string Line(KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.IsFollowed ? "From " + app.Repository + " on GitHub" : app.Id switch
        {
            "wlaunchelf" => "A file manager for the PS2",
            "nhddl" => "Starts games with Neutrino, another loader",
            "opl-1.1" => "The stable release",
            "opl-1.2-beta" => "Also reads exFAT drives and ZSO games",
            _ => string.Empty,
        };
    }

    /// <summary>
    /// The VERSION column: a rolling build's day ("Build of 20 Nov 2026", OPL's "1.2 beta · 26 Nov 2026"), a release's
    /// version ("1.1.0"), an OPL's by the version inside its file ("1.2 beta 2271", with its build's day when Loadout
    /// knows that too: "1.2 beta 2271 · 26 Nov 2026"), "Not known" when Loadout knows the app only by its name, or
    /// "Removed".
    /// </summary>
    public static string VersionText(PsApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.IsRemoved)
        {
            return "Removed";
        }

        if (FileVersion(app) is { } read)
        {
            return VersionKnown(app) && BuildDay(app.Version) is { } day ? read.Words + " · " + day : read.Words;
        }

        if (app.KnownBy != AppKnownBy.Hash || app.Version is null || app.Known is null)
        {
            return "Not known";
        }

        return VersionWords(app.Known, app.Version);
    }

    private static string VersionWords(KnownApp app, string version) =>
        BuildDay(version) is { } day
            ? app.Id == KnownApps.Opl12Beta.Id ? "1.2 beta · " + day : "Build of " + day
            : version;

    /// <summary>
    /// What an update puts on the PS2, such as "OPL 1.2 beta, built 26 Nov 2026" or "wLaunchELF, build of 26 Nov 2026";
    /// without a <paramref name="version"/> read yet, "OPL 1.2 beta, the newest build". OPL 1.1 is always "OPL 1.1". Any
    /// other app is named with its version, or its build's day: "PS2BBL 1.2.0", "PS2BBL, build of 11 Feb 2026".
    /// </summary>
    public static string Target(KnownApp app, string? version)
    {
        ArgumentNullException.ThrowIfNull(app);
        var day = BuildDay(version);
        return app.Id switch
        {
            "opl-1.1" => "OPL 1.1",
            "opl-1.2-beta" => day is null ? "OPL 1.2 beta, the newest build" : "OPL 1.2 beta, built " + day,
            "wlaunchelf" => day is null ? "wLaunchELF, the newest build" : "wLaunchELF, build of " + day,
            "nhddl" => version is null ? "the newest NHDDL" : "NHDDL " + version,
            _ => version is null ? app.Title : day is null ? app.Title + " " + version : app.Title + ", build of " + day,
        };
    }

    /// <summary>The app's name in sentences: "OPL" for any Open PS2 Loader, else its title.</summary>
    public static string AppName(PsApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return IsOpl(app) ? "OPL" : app.Title;
    }

    /// <summary>
    /// The app's name where a text points at this one app among <paramref name="apps"/>: "OPL", or its title when another
    /// copy of the same app is on the PS2 too, so "Open PS2 Loader" and "OPL 1.1", or "NHDDL" and "NHDDL 1.2.0", stay apart.
    /// </summary>
    public static string AppName(PsApp app, IReadOnlyList<PsApp> apps)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(apps);
        return app.Known is { } known
            && apps.Any(other => other.Known is { } its && SameProject(its, known) && !string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase))
            ? app.Title
            : AppName(app);
    }

    /// <summary>
    /// What the name dialog of Add from a file says about <paramref name="title"/>, checked against the apps read last:
    /// nothing for a free name; that it replaces an app of that name, with Replace as the button; or why it can't be used
    /// (Loadout Bay's own name, or an app the PS2 starts from a menu), with the button off.
    /// </summary>
    public static (string Note, bool NoteIsWarning, bool CanConfirm, string? ConfirmLabel) NameCheck(IReadOnlyList<PsApp> apps, string title)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(title);
        var trimmed = title.Trim();
        if (!AppTitleConfig.IsTitle(trimmed))
        {
            return (string.Empty, false, false, null);
        }

        var folder = AppInstaller.FolderFor(trimmed);
        if (PsApps.IsLoadoutBayFolder(folder))
        {
            return ("Loadout Bay uses this name. Choose another.", true, false, null);
        }

        var there = apps.FirstOrDefault(app => string.Equals(app.Folder, folder, StringComparison.OrdinalIgnoreCase));
        if (there is { StartedBy.Count: > 0 })
        {
            return ("Your PS2 starts an app with this name from a menu. Choose another.", true, false, null);
        }

        return there is { IsRemoved: false }
            ? ("An app named " + there.Title + " is on the PS2 already. Adding replaces it; Restore previous version on its row brings it back.", true, true, "Replace")
            : (string.Empty, false, true, null);
    }

    /// <summary>A version in a sentence: "the build of 20 Nov 2026", "the 1.2 beta built 20 Nov 2026" or "version 1.2.2".</summary>
    public static string VersionPhrase(KnownApp app, string version)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(version);
        return BuildDay(version) is { } day
            ? app.Id == KnownApps.Opl12Beta.Id ? "the 1.2 beta built " + day : "the build of " + day
            : "version " + version;
    }

    /// <summary>
    /// Megabytes in the PC's culture: with one decimal below 10 MB, as the other pages show sizes, at least 0.1 MB for
    /// anything; whole from 10 MB up ("64 MB", not "64.0 MB"); in gigabytes from 1,000 MB up ("1.0 GB").
    /// </summary>
    public static string Size(long bytes) => Size(bytes, whole: true);

    /// <summary>
    /// Two sizes said together, as what an app needs and the room there is: each as <see cref="Size(long)"/> gives it,
    /// unless they would read the same while they aren't, when both keep their tenths ("59.4 MB" and "59.2 MB").
    /// </summary>
    public static (string First, string Second) Sizes(long first, long second)
    {
        var (a, b) = (Size(first), Size(second));
        return a == b && first != second ? (Size(first, whole: false), Size(second, whole: false)) : (a, b);
    }

    private static string Size(long bytes, bool whole)
    {
        var mb = Math.Round(bytes / 1048576.0, 1, MidpointRounding.AwayFromZero);
        var megabytes = Math.Round(bytes / 1048576.0, MidpointRounding.AwayFromZero);
        return whole && megabytes >= 1000 ? (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : whole && mb >= 10 ? megabytes.ToString("0", CultureInfo.InvariantCulture) + " MB"
            : (bytes > 0 && mb < 0.1 ? 0.1 : mb).ToString("N1", CultureInfo.InvariantCulture) + " MB";
    }

    /// <summary>
    /// The warning before the app a launcher starts is updated (journey (c)): what is replaced and with what, the way
    /// back through Loadout Bay's own item, and the steps when more happens than the replacement: putting Loadout Bay
    /// on the hard disk (<paramref name="putOnHardDisk"/>), adding its item, replacing the app. From the version
    /// dialog's Replace (<paramref name="replace"/>) it asks to replace, and for an older release (<paramref name="backTo"/>,
    /// its version) to put the app back to it, with Replace as its button.
    /// </summary>
    public static AppsQuestion UpdateLauncherApp(
        AppsScene scene, PsApp app, string target, bool putOnHardDisk, bool replace = false, string? backTo = null, bool noChecksum = false)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(app);
        var name = AppName(app);
        var launcher = OneLauncher(app);
        var missing = scene.Entry.State == BayEntryState.CanAdd ? scene.Entry.Missing : [];
        var items = new List<string>();
        if (putOnHardDisk || missing.Count > 0)
        {
            if (putOnHardDisk)
            {
                items.Add("Put Loadout Bay on the hard disk");
            }

            items.AddRange(AddSteps(missing));
            items.Add("Replace " + name);
        }

        var kept = new List<string> { "the old " + name };
        kept.AddRange(missing.Select(spot => spot.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Select(file => "the old " + file));
        var subject = launcher is null ? "the " + name + " your PS2 starts" : "the " + name + " " + launcher + " starts";
        return new AppsQuestion(
            backTo is not null ? "Put " + subject + " back to " + backTo + "?" : (replace ? "Replace " : "Update ") + subject + "?",
            (launcher is null ? "The " + name + " your PS2 starts" : launcher + "'s " + name) + " will be replaced with " + target + ". "
            + WayBack(scene.Entry.Targets, "it") + " Loadout keeps " + Join(kept, "and") + "." + StickNote(missing) + Unchecked(noChecksum),
            items,
            replace || backTo is not null ? "Replace" : "Update " + name,
            Warn: true);
    }

    /// <summary>
    /// The result of that update: "OPL 1.2 beta is on the PS2" / "FreeMcBoot starts it as before, and Loadout Bay is in
    /// FreeMcBoot's menu.", or with Loadout Bay put on the hard disk first (<paramref name="putOnHardDisk"/>), "FreeMcBoot
    /// starts it as before. Loadout Bay is on the hard disk now, and in FreeMcBoot's menu."
    /// </summary>
    public static (string Headline, string Detail) UpdatedLauncherApp(PsApp app, KnownApp target, IReadOnlyList<BayEntrySpot> added, bool putOnHardDisk = false)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(added);
        var starts = (OneLauncher(app) ?? "Your PS2") + " starts it as before";
        if (!putOnHardDisk)
        {
            return (target.Title + " is on the PS2", starts + (added.Count > 0 ? ", and " + InItsMenu(added) : string.Empty) + ".");
        }

        var where = added.Count == 0 ? string.Empty
            : added.All(spot => !spot.IsMenu) ? ", and PS2BBL starts it when you hold " + added[0].Key
            : ", and " + InItsMenu(added)["Loadout Bay is ".Length..];
        return (target.Title + " is on the PS2", starts + ". Loadout Bay is on the hard disk now" + where + ".");
    }

    /// <summary>
    /// The question before Loadout Bay's item is added to the launchers (journey (b)): the menu or PS2BBL's button, why,
    /// and each settings file that changes, the old one kept.
    /// </summary>
    public static AppsQuestion AddEntry(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var missing = scene.Entry.Missing;
        if (missing.Count == 0)
        {
            throw new InvalidOperationException("No settings file can take Loadout Bay's item.");
        }

        var only = missing.Count == 1
            ? "Only " + missing[0].Launcher + "'s settings file " + missing[0].Place + " changes (" + missing[0].FileName + "), and the old one is kept."
            : "Only the settings files " + Files(missing) + " change, and the old ones are kept.";
        if (missing.All(spot => !spot.IsMenu))
        {
            return new AppsQuestion(
                "Let PS2BBL start Loadout Bay?",
                "PS2BBL will start Loadout Bay when you hold " + missing[0].Key + " while the PS2 starts, so you can start it without OPL. " + OldOplBack + " " + only + StickNote(missing),
                [],
                "Add to PS2BBL",
                Warn: true);
        }

        var names = missing.Select(spot => spot.Launcher).Distinct().ToList();
        var menus = Join(names.Select(launcher => launcher + "'s").ToList(), "and") + (names.Count == 1 ? " menu" : " menus");
        return new AppsQuestion(
            "Add Loadout Bay to " + menus + "?",
            menus + (names.Count == 1 ? " gets" : " each get") + " one new item, Loadout Bay, so you can start it without OPL. " + OldOplBack + " " + only + StickNote(missing),
            [],
            "Add to menu",
            Warn: true);
    }

    /// <summary>The result of adding Loadout Bay's item: "Loadout Bay is in Free HDBoot's menu", or for PS2BBL "PS2BBL starts Loadout Bay".</summary>
    public static (string Headline, string Detail) Added(IReadOnlyList<BayEntrySpot> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        return added.Count > 0 && added.All(spot => !spot.IsMenu)
            ? ("PS2BBL starts Loadout Bay", "Hold " + added[0].Key + " while the PS2 starts.")
            : (InItsMenu(added), "You'll see it the next time the PS2 starts.");
    }

    /// <summary>
    /// Why the version dialog can't put a release in place of this copy, empty when it can: the app a launcher starts is
    /// replaced only where its update could be (Loadout Bay can write its file's name, and its item can be added).
    /// </summary>
    public static string WhyNotInPlace(AppsScene scene, PsApp app)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(app);
        if (app.StartedBy.Count == 0)
        {
            return string.Empty;
        }

        if (!BayWire.IsPathName(app.Boot) || app.Boot.Length > BayWire.PathWriteNameMaxBytes)
        {
            return "Loadout doesn't replace it: its file's name is longer than Loadout Bay can write.";
        }

        return scene.Entry.State == BayEntryState.CantAdd
            ? ("Loadout doesn't replace it: if a new one didn't start, Loadout Bay couldn't be started to put the old one back. " + scene.Entry.Why).TrimEnd()
            : string.Empty;
    }

    /// <summary>The result of the version dialog's Save: how the copy follows its releases now, and that the app is as it was.</summary>
    public static (string Headline, string Detail) Saved(string name, FollowMode mode, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(release);
        var how = mode.Way switch
        {
            FollowWay.Stable => " follows stable releases now",
            FollowWay.Every => " follows every new build now",
            _ => " stays on " + (AppVersions.TagVersion(release.Tag) ?? "the build of " + BuildDay(release.Version)) + " now",
        };
        return (name + how, "Only how Loadout follows it changed; the app on the PS2 is as it was." + (mode.Way == FollowWay.Keep ? " Versions… changes it." : " Update… offers newer releases."));
    }

    /// <summary>
    /// The question before an app no launcher starts is updated (§7f): the versions, or that the version isn't known,
    /// and the name it takes (<paramref name="renamed"/>). An older release (<paramref name="older"/>) is no update:
    /// "Put NHDDL back to 1.2.0?", with Replace as its button. A file GitHub gives no SHA-256 for
    /// (<paramref name="noChecksum"/>) adds the note.
    /// </summary>
    public static AppsQuestion UpdateApp(
        PsApp app, IReadOnlyList<PsApp> apps, KnownApp known, string? latestVersion, string target, string? renamed = null, bool older = false, bool noChecksum = false)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(known);
        var name = AppName(app, apps);
        var becomes = renamed is null ? string.Empty : " It becomes " + renamed + ".";
        if (older && VersionKnown(app) && latestVersion is not null && app.Known is { } own)
        {
            var now = Short(own, app.Version!);
            var back = Short(known, latestVersion);
            return new AppsQuestion(
                "Put " + name + " back to " + back + "?",
                name + " has " + now + " now; this puts the older " + back + " in its place." + becomes + " " + Capital(now) + " is kept, so Restore previous version puts it back." + Unchecked(noChecksum),
                [],
                "Replace",
                Warn: false);
        }

        var body = VersionKnown(app) && latestVersion is not null
            ? "The PS2 has " + VersionPhrase(known, app.Version!) + "; GitHub has " + VersionPhrase(known, latestVersion) + "."
            : FileVersion(app) is { } read ? "The PS2 has " + read.Name + "; this puts " + Appositive(target) + " in its place."
            : "Its version isn't known; this puts " + Appositive(target) + " in its place.";
        return new AppsQuestion("Update " + name + "?", body + becomes + " The current one is kept, so Restore previous version puts it back." + Unchecked(noChecksum), [], "Update", Warn: false);
    }

    /// <summary>
    /// True when putting <paramref name="release"/> in the copy's place may take a file GitHub gives no SHA-256 for, so
    /// Update…'s question carries the note (<see cref="UpdateApp"/>, <see cref="UpdateLauncherApp"/>): the
    /// release's own (<see cref="ListedRelease.Unchecked"/>), or for a followed project's copy, its own file's
    /// (<see cref="FollowedApps.Unchecked"/>).
    /// </summary>
    public static bool NoChecksum(PsApp app, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        return app.Known is { IsFollowed: true } ? FollowedApps.Unchecked(app, release) : release.Unchecked;
    }

    // The note for a file GitHub gives no SHA-256 for, at the end of a question.
    private static string Unchecked(bool noChecksum) => noChecksum ? " " + AddApp.NoChecksum : string.Empty;

    /// <summary>The question before an app's previous version is put back (journey (e)); a warning for the app a launcher starts.</summary>
    public static AppsQuestion Restore(AppsScene scene, PsApp app)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(app);
        var name = AppName(app, scene.Apps);
        if (app.IsRemoved)
        {
            return new AppsQuestion("Restore " + name + "?", name + " goes back into OPL's Apps tab, as the version it had before it was removed.", [], "Restore", app.StartedBy.Count > 0);
        }

        if (app.StartedBy.Count == 0)
        {
            return new AppsQuestion(
                "Restore the previous " + name + "?",
                name + " goes back to the version it had before the last update. The current one is kept, so you can switch back the same way.",
                [],
                "Restore",
                Warn: false);
        }

        var launcher = OneLauncher(app);
        return new AppsQuestion(
            "Restore the previous " + name + "?",
            (launcher is null ? "The " + name + " your PS2 starts" : launcher + "'s " + name) + " goes back to the version it had before the last update. The current one is kept."
            + (scene.BayHasEntry ? " " + WayBack(scene.Entry.Targets, "it") : string.Empty),
            [],
            "Restore",
            Warn: true);
    }

    /// <summary>
    /// The question before an app is removed, or for a removed app, what is left of it: the Files tab's own about deleting its folder
    /// (<see cref="AppRemoval"/>), under the app's name, with the saves in it named, and that its previous version goes too.
    /// </summary>
    public static FileQuestion Remove(PsApp app, IReadOnlyList<PsApp> apps, DeletePlan plan)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(plan);
        var question = plan.Question ?? throw new ArgumentException("This app isn't removed.", nameof(plan));
        var name = AppName(app, apps);
        var forGood = Button(question.Confirm) == RemoveForGood;
        return question with
        {
            Title = "Remove " + (app.IsRemoved ? "what's left of " : string.Empty) + name + (forGood ? " for good?" : app.IsRemoved ? "?" : " from the PS2?"),
            Body = Body(question.Body),
            Confirm = Button(question.Confirm),
            Show = question.Show is not { } show ? null : answer =>
            {
                var view = show(answer);
                return view with { Body = view.Body is { } body ? Body(body) : null, Confirm = Button(view.Confirm) };
            },
        };

        string Body(string text) => FilesTexts.Text(
            text,
            plan.SavesToName.Count == 0 ? string.Empty : FilesTexts.MayHoldSaves(plan.SavesToName),
            app is { HasBackup: true, IsRemoved: false } ? "Its previous version goes too." : string.Empty,
            InstallAgain(app));

        static string Button(string label) => label == FilesTexts.DeleteButton(DeleteWay.WithoutCopy) ? RemoveForGood
            : label == FilesTexts.DeleteButton(DeleteWay.CopyFirst) ? "_Remove" : label;
    }

    private const string RemoveForGood = "_Remove for good";

    private static string InstallAgain(PsApp app) => app is { Known: not null, IsRemoved: false } ? "You can install it again from MORE APPS." : string.Empty;

    /// <summary>How removing an app ended (<paramref name="result"/>, the Files tab's), by the app's name: where its copy is, or what stopped it.</summary>
    public static CardNews Removed(PsApp app, IReadOnlyList<PsApp> apps, DeleteWay way, FilesResult result)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(result);
        var name = AppName(app, apps);
        return result.News.Kind != CardNewsKind.Ok ? NotRemoved(name, result.News) : result.News with
        {
            Headline = name + " is no longer on the PS2",
            Detail = FilesTexts.Text(way == DeleteWay.WithoutCopy ? "It was deleted for good." : result.News.Detail, InstallAgain(app)),
        };
    }

    /// <summary>Why an app isn't removed, before it is asked about: the Files tab's reason, under the app's name.</summary>
    public static CardNews NotRemoved(string name, DeletePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return NotRemoved(name, plan.Refusal?.News ?? FilesTexts.DeleteIsOff(plan.Off ?? string.Empty));
    }

    /// <summary>News of the Files tab's that nothing was deleted or changed, by the app's name; any other says itself what became of it.</summary>
    public static CardNews NotRemoved(string name, CardNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        const string Deleted = "Nothing was deleted";
        return news.Headline is Deleted or "Nothing was changed" ? news with { Headline = name + " wasn't removed" }
            : news.Headline.StartsWith(Deleted + ": ", StringComparison.Ordinal) ? news with { Headline = name + " wasn't removed" + news.Headline[Deleted.Length..] }
            : news;
    }

    /// <summary>The question before Loadout Bay is put on the hard disk, into OPL's Apps tab (state C), or saved over an older one there.</summary>
    public static AppsQuestion PutOnHardDisk(AppsScene scene, string version)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.BayIsUnsaved)
        {
            return new AppsQuestion(
                "Save Loadout Bay " + version + " on the PS2?",
                "It replaces " + scene.SavedBayVersion + " on the PS2's hard disk, so the PS2 starts " + version + " from then on.",
                [],
                "Save it",
                Warn: false);
        }

        return scene.BayPlace == BayPlace.UsbStick
            ? new AppsQuestion(
                "Put Loadout Bay on the hard disk?",
                "Loadout Bay " + version + " goes onto the PS2's hard disk, replacing any copy there. OPL lists it in its Apps tab once Settings → Applications Start Mode is on, so it starts without the USB stick. The copy on the hard disk gets its address from your router, even if the stick's copy has a fixed one.",
                [],
                "Put it on the hard disk",
                Warn: false)
            : new AppsQuestion(
                scene.BayPlace == BayPlace.HardDiskElsewhere ? "Put Loadout Bay in OPL's Apps tab?" : "Put Loadout Bay on the hard disk?",
                "Loadout Bay " + version + " goes onto the PS2's hard disk, into OPL's Apps tab, replacing any copy there. OPL lists it there once Settings → Applications Start Mode is on. The copy on the hard disk gets its address from your router, even if the one running now has a fixed one.",
                [],
                "Put it on the hard disk",
                Warn: false);
    }

    /// <summary>
    /// The question when an app doesn't fit and deleting previous versions would make room (journey (d)); with <paramref name="bigger"/>, its note has the
    /// link that makes OPL's partition bigger instead.
    /// </summary>
    public static AppsQuestion MakeRoom(string appName, AppInstallPlan plan, IReadOnlyList<PsApp> apps, bool bigger = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(apps);
        var items = plan.BackupsThatWouldFit
            .GroupBy(path => apps.FirstOrDefault(app => path.StartsWith(app.Path + "/", StringComparison.OrdinalIgnoreCase)))
            .Select(group => (group.Key is { } owner ? AppName(owner, apps) : "An app") + ": previous version · "
                + Size(group.Sum(path => group.Key?.Files.FirstOrDefault(file => file.Path == path)?.Size ?? 0)))
            .ToList();
        return new AppsQuestion(
            "Make room for " + appName + "?",
            Room(plan) + " Deleting these previous versions makes room; they can't be restored afterwards.",
            items,
            "Delete and install",
            Warn: true)
        {
            Note = bigger ? FilesTexts.MakeOplBigger + " to keep them." : string.Empty,
        };
    }

    /// <summary>
    /// The error when an app doesn't fit and deleting previous versions wouldn't make room: what it needs and what is
    /// free, and what to do. What changed on the PS2, or that nothing did, follows it (<see cref="AppChanges"/>). With <paramref name="bigger"/> its
    /// link makes OPL's partition bigger, here and in the two below.
    /// </summary>
    public static (string Headline, string Detail) DoesntFit(string appName, AppInstallPlan plan, bool bigger = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return (appName + " doesn't fit", Room(plan) + " " + ThenAgain(bigger));
    }

    private static string ThenAgain(bool bigger) => (bigger ? "Make the partition bigger, or remove" : "Remove") + " an app you don't use, then try again.";

    /// <summary>
    /// The detail of a change made whose apps couldn't be read again afterwards: its own detail, then that the list is
    /// from before and Connect again reads it, unless the detail says to connect again itself.
    /// </summary>
    public static string ListNotReadAgain(string detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        const string Stale = "The list is from before; Connect again reads it.";
        return detail.Contains("Connect again", StringComparison.Ordinal) ? detail.Trim() : detail.Trim().Length == 0 ? Stale : detail.Trim() + " " + Stale;
    }

    /// <summary>The error when an app and Loadout Bay's copy, which an update puts on the hard disk first, don't fit together.</summary>
    public static (string Headline, string Detail) DoesntFitWithBay(string appName, long needed, long free, bool bigger = false) =>
        (appName + " and Loadout Bay don't fit",
            "Together they need " + Sizes(needed, free).First + "; OPL's partition has " + Sizes(needed, free).Second + " free. " + ThenAgain(bigger));

    /// <summary>The error when Loadout Bay's own copy, put on the hard disk, doesn't fit.</summary>
    public static (string Headline, string Detail) BayDoesntFit(long needed, long free, bool bigger = false) =>
        ("Loadout Bay doesn't fit", "It needs " + Sizes(needed, free).First + "; OPL's partition has " + Sizes(needed, free).Second + " free. " + ThenAgain(bigger));

    /// <summary>
    /// Whether OPL's partition is getting full: less is free than the room Loadout Bay's next update takes (<see cref="AppInstaller.LoadoutBayUpdateRoom"/>)
    /// and 16 MB, a memory card or two. Only then the page's read offers a bigger one by itself.
    /// </summary>
    public static bool IsGettingFull(AppsScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.HasOplPartition && scene.Info.OplFreeBytes < AppInstaller.LoadoutBayUpdateRoom(scene.Apps) + (16L << 20);
    }

    /// <summary>The detail of such a read; how much is free the page's top line says.</summary>
    public static string AlmostFull(string detail) => detail + " · OPL's partition is almost full";

    /// <summary>
    /// The result of installing a known app from MORE APPS: where to find it, and that another OPL stays as it is when
    /// one is on the PS2 already.
    /// </summary>
    public static (string Headline, string Detail) Installed(KnownApp app, IReadOnlyList<PsApp> before, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(before);
        var name = title ?? app.Title;
        var isOpl = app.Id is "opl-1.1" or "opl-1.2-beta";
        return before.Any(other => !other.IsRemoved && other.Known is { } known && SameProject(known, app))
            ? (name + " is on the PS2 as a separate app", "Your other " + (isOpl ? "OPL" : app.Name) + " stays as it is. Find this one in OPL's Apps tab.")
            : (name + " is on the PS2", "Start OPL and open its Apps tab to find it.");
    }

    /// <summary>The button that saves the Loadout Bay that runs over an older one saved on the hard disk.</summary>
    internal const string SaveBay = "Save it on the PS2…";

    internal static bool IsOlder(string version, string than) =>
        Updates.AppVersion.TryParse(version, out var theirs) && Updates.AppVersion.TryParse(than, out var ours) && theirs < ours;

    // LATEST for Loadout Bay: this Loadout's when the saved one is older, with Update Loadout Bay in its panel where the running one is, else the way to save
    // the one that runs; What's new is Loadout's changelog.
    private static AppRowView WithBayLatest(AppsScene scene, AppRowView row)
    {
        var older = IsOlder(scene.BayVersion, scene.OwnBayVersion);
        var oldSaved = IsOlder(scene.SavedBayVersion, scene.OwnBayVersion);
        row = scene.SavedBayVersion == scene.BayVersion ? row
            : row with
            {
                Details = scene.BayVersion + " runs now; " + scene.SavedBayVersion + " is saved on the PS2's hard disk. "
                    + (scene.BayIsUnsaved ? "Save the new one there, so the PS2 starts it from then on." : row.Details),
            };
        row = !scene.BayIsUnsaved ? row
            : row with { BayAction = AppBayAction.PutOnHardDisk, BayActionLabel = SaveBay, BayActionWhyNot = WhyNotPutBay(scene) ?? string.Empty };
        return row with
        {
            Details = older ? row.Details + " This Loadout comes with Loadout Bay " + scene.OwnBayVersion + "." : row.Details,
            Latest = oldSaved ? scene.OwnBayVersion : "Up to date",
            LatestMuted = !oldSaved,
            NotesUrl = Uri.TryCreate(scene.ChangelogUrl, UriKind.Absolute, out var changelog) ? changelog : null,
            OffersBayUpdate = older,
        };
    }

    /// <summary>
    /// Where Loadout Bay runs while it isn't in OPL's Apps tab on the hard disk, and what putting it there gives, as its
    /// row says (states C and D); PS2 Setup's line beside "Put Loadout Bay on the hard disk…" says the same.
    /// </summary>
    public static string BayRunsLine(BayPlace place) => place switch
    {
        BayPlace.UsbStick =>
            "Loadout Bay runs from the USB stick. Once it's on the hard disk, it starts from OPL's Apps tab without the stick, and Loadout keeps it up to date.",
        BayPlace.HardDiskElsewhere =>
            "Loadout Bay runs from another folder on the hard disk, which OPL's Apps tab doesn't list. Once it's in OPL's Apps tab, it starts from there, and Loadout keeps it up to date.",
        BayPlace.MemoryCard =>
            "Loadout Bay runs from a memory card. Once it's on the hard disk, it starts from OPL's Apps tab, and Loadout keeps it up to date.",
        _ => "Loadout Bay isn't on the hard disk. Once it is, it starts from OPL's Apps tab, and Loadout keeps it up to date.",
    };

    // Where Loadout Bay runs, the first sentence of BayRunsLine, for a PS2 without OPL's partition.
    private static string BayRunsFrom(BayPlace place) => place switch
    {
        BayPlace.UsbStick => "Loadout Bay runs from the USB stick.",
        BayPlace.HardDiskElsewhere => "Loadout Bay runs from another folder on the hard disk, which OPL's Apps tab doesn't list.",
        BayPlace.MemoryCard => "Loadout Bay runs from a memory card.",
        _ => "Loadout Bay isn't on the hard disk.",
    };

    // Loadout Bay's row: where it runs and whether a launcher starts it (states A to D). Without OPL's partition its button
    // stays, off, with why, as the details say.
    private static AppRowView BayRow(AppsScene scene)
    {
        if (!scene.BayOnHardDisk)
        {
            var (chip, label) = scene.BayPlace switch
            {
                BayPlace.UsbStick => ("ONLY ON THE USB STICK", "Put on the hard disk…"),
                BayPlace.HardDiskElsewhere => ("NOT IN OPL'S APPS TAB", "Put in OPL's Apps tab…"),
                BayPlace.MemoryCard => ("ONLY ON A MEMORY CARD", "Put on the hard disk…"),
                _ => ("NOT ON THE HARD DISK", "Put on the hard disk…"),
            };
            var details = scene.HasOplPartition
                ? BayRunsLine(scene.BayPlace)
                : BayRunsFrom(scene.BayPlace) + " It can't go into OPL's Apps tab: " + NoHardDiskForBay;
            return new AppRowView("Loadout Bay", scene.BayVersion, "—", chip, true, false, "Loadout Bay · " + scene.BayVersion, details)
            {
                IsLoadoutBay = true,
                BayAction = AppBayAction.PutOnHardDisk,
                BayActionLabel = label,
                BayActionWhyNot = WhyNotPutBay(scene) ?? string.Empty,
            };
        }

        var bay = scene.Bay!;
        var header = "Loadout Bay · " + scene.SavedBayVersion + " · " + Size(bay.Size);
        var entry = scene.Entry;
        switch (entry.State)
        {
            case BayEntryState.InMenu:
            {
                var targets = entry.Targets;
                var names = targets.Select(spot => spot.Launcher).Distinct().ToList();
                var buttons = targets.All(spot => !spot.IsMenu);
                var chip = buttons ? "STARTED BY PS2BBL" : names.Count == 1 ? "IN " + names[0].ToUpperInvariant() + "'S MENU" : "IN A START-UP MENU";

                // After a change of OPL's partition a menu left as it was starts the Loadout Bay in the other one.
                var starts = targets.Select(spot => spot.From).Distinct().ToList() is [{ } from]
                    ? " the one in " + BayWire.NameText(from) + (FilesTexts.IsBack(from, scene.Info.OplPartition) ? ", OPL's old partition" : ", which OPL used before")
                    : " it too";
                var details = buttons
                    ? "PS2BBL starts" + starts + (starts.Contains(',') ? "," : string.Empty) + " when you hold " + targets[0].Key + " while the PS2 starts, " + ReachIt
                    : Join(names.Select(name => name + "'s").ToList(), "and") + (names.Count == 1 ? " menu starts" : " menus start") + starts + ", " + ReachIt;
                return new AppRowView("Loadout Bay", scene.SavedBayVersion, Size(bay.Size), chip, false, false, header, BayStays + " " + details)
                {
                    App = bay,
                    IsLoadoutBay = true,
                };
            }

            case BayEntryState.CanAdd:
            {
                var missing = entry.Missing;
                var names = missing.Select(spot => spot.Launcher).Distinct().ToList();
                var buttons = missing.All(spot => !spot.IsMenu);
                var menus = Join(names.Select(name => name + "'s").ToList(), "and") + (names.Count == 1 ? " menu" : " menus");
                return new AppRowView(
                    "Loadout Bay",
                    scene.SavedBayVersion,
                    Size(bay.Size),
                    string.Empty,
                    false,
                    false,
                    header,
                    BayStays + " " + (buttons
                        ? "Let PS2BBL start it when you hold " + missing[0].Key + ", to reach it even when OPL doesn't start."
                        : "Add it to " + menus + " to reach it even when OPL doesn't start."))
                {
                    App = bay,
                    IsLoadoutBay = true,
                    BayAction = AppBayAction.AddEntry,
                    BayActionLabel = buttons ? "Add to PS2BBL…" : "Add to " + menus + "…",
                };
            }

            default:
                return new AppRowView(
                    "Loadout Bay",
                    scene.SavedBayVersion,
                    Size(bay.Size),
                    string.Empty,
                    false,
                    false,
                    header,
                    entry.Why.Length == 0 ? BayStays : BayStays + " Loadout can't set it to start without OPL. " + entry.Why)
                {
                    App = bay,
                    IsLoadoutBay = true,
                };
        }
    }

    // An app's row: what it is, who starts it, and what can be done with it.
    private static AppRowView AppRow(AppsScene scene, PsApp app)
    {
        var backups = app.Backups.Sum(file => file.Size);
        if (app.IsRemoved)
        {
            return new AppRowView(
                app.Title,
                "Removed",
                Size(backups),
                string.Empty,
                false,
                false,
                app.Title + " · removed · " + Size(backups),
                "It's no longer in OPL's Apps tab. Its previous version is still on the PS2 (" + Size(backups) + ").")
            {
                App = app,
                CanRestore = app.HasBackup,
                CanRemove = app.CanRemove,
            };
        }

        var version = VersionText(app);
        var own = Size(app.Size - backups);
        var lines = new List<string>();
        var (chip, starts) = Starter(app);
        var update = (Can: false, Chip: false, Primary: false);
        var mode = FollowOf(app);
        var list = app.Known is { } project ? scene.ReleasesOf(project) : null;
        var newest = mode is null || list is null ? null : NewestFor(app, list, mode);
        var updateTo = UpdateWords(app, mode, list, newest);
        if (app.StartedBy.Count > 0)
        {
            lines.Add(starts);
            if (!BayWire.IsPathName(app.Boot) || app.Boot.Length > BayWire.PathWriteNameMaxBytes)
            {
                lines.Add("Loadout doesn't update it: its file's name is longer than Loadout Bay can write.");
            }
            else if (scene.Entry.State == BayEntryState.CantAdd)
            {
                lines.Add(("Loadout doesn't update it: if a new one didn't start, Loadout Bay couldn't be started to put the old one back. " + scene.Entry.Why).TrimEnd());
            }
            else
            {
                update = Update(scene, app, mode, newest, updateTo, lines);
            }
        }
        else
        {
            update = Update(scene, app, mode, newest, updateTo, lines);
        }

        if (app.HasBackup)
        {
            lines.Add("The previous version is kept (" + Size(backups) + ").");
        }

        if (lines.Count == 0)
        {
            lines.Add("Start it from OPL's Apps tab.");
        }

        var follow = FollowText(app, mode, list);
        var (latest, muted, tip, newer) = Latest(scene, app, mode, list, newest);
        var notes = NotesUrl(app, mode, newer);
        return new AppRowView(
            app.Title,
            version,
            own,
            chip,
            false,
            update.Chip,
            app.Title + " · " + Lower(version) + " · " + own,
            string.Join(" ", follow.Length > 0 ? [follow, .. lines] : lines))
        {
            App = app,
            CanUpdate = update.Can,
            UpdateIsPrimary = update.Primary,
            CanRestore = app.HasBackup,
            CanRemove = app.CanRemove,
            UpdateTip = !update.Can || app.Known is null ? string.Empty
                : scene.CheckForUpdates || mode is { Way: FollowWay.Keep } ? "Puts " + updateTo + " on the PS2 in place of this one. The current one is kept."
                : "Asks GitHub for a newer " + AppName(app) + ". Loadout doesn't ask by itself while Settings' update check is off.",
            Latest = latest,
            LatestMuted = muted,
            LatestTip = tip,
            LatestLink = newer is null ? null : notes,
            NotesUrl = notes,
            FollowText = follow,
            // A copy kept on a release keeps Versions… even when its project has no other choice: the way back to its builds.
            CanChangeVersion = app.Known is { } chosen && (AppVersions.HasChoice(chosen, list) || (chosen.IsFollowed && mode is { Way: FollowWay.Keep })),
        };
    }

    /// <summary>
    /// What a copy kept on one release stays on, as a sentence names it: its release's version ("1.2.0"), else "the
    /// build of 11 Feb 2026" by the build it has, never the release's title or tag on GitHub.
    /// </summary>
    public static string KeptOn(PsApp app, FollowMode mode)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(mode);
        return AppVersions.TagVersion(mode.Tag) ?? (BuildDay(app.Version) is { } day ? "the build of " + day : "the build it has");
    }

    // The panel's first sentence: how the copy follows its releases, for an app with a choice of version, once Loadout
    // knows the copy's version or its loadout.cfg says; a copy known only by its name gets Update…'s sentence alone. A
    // followed GitHub project's names the project: "Follows israpps/PS2BBL's stable releases."
    private static string FollowText(PsApp app, FollowMode? mode, AppReleaseList? list)
    {
        // A followed copy kept on a release says so even when its project has no other choice, as it keeps Versions….
        if (mode is null || app.Known is not { } known || (!AppVersions.HasChoice(known, list) && !(known.IsFollowed && mode.Way == FollowWay.Keep))
            || (app.Follow is null && (app.KnownBy != AppKnownBy.Hash || app.Version is null)))
        {
            return string.Empty;
        }

        var kept = KeptOn(app, mode);
        if (known.IsFollowed)
        {
            return mode.Way switch
            {
                FollowWay.Stable => "Follows " + known.Repository + "'s stable releases.",
                FollowWay.Every => "Follows every new build of " + known.Repository + ", test builds too.",
                _ => "Stays on " + known.Repository + "'s " + (kept.StartsWith("the ", StringComparison.Ordinal) ? kept[4..] : kept) + ".",
            };
        }

        return mode.Way switch
        {
            FollowWay.Stable => "Follows stable releases.",
            FollowWay.Every => "Follows every new build, test builds too.",
            _ => "Stays on " + kept + ".",
        };
    }

    // LATEST, its style and tooltip, and the newer release it shows, if any. OPL 1.1 kept on its own release needs no
    // GitHub: no newer stable OPL is out until GitHub says so.
    private static (string Text, bool Muted, string Tip, ListedRelease? Newer) Latest(
        AppsScene scene, PsApp app, FollowMode? mode, AppReleaseList? list, ListedRelease? newest)
    {
        if (app.IsRemoved || app.Known is not { } known || mode is null)
        {
            return ("—", true, app.IsRemoved ? string.Empty : "Loadout has no release of it to follow.", null);
        }

        var versionKnown = app.KnownBy == AppKnownBy.Hash && app.Version is not null;
        if (list is null)
        {
            if (versionKnown && known.Pinned is not null && mode.Way == FollowWay.Keep && string.Equals(mode.Tag, known.Tag, StringComparison.Ordinal))
            {
                return ("Up to date", true, string.Empty, null);
            }

            if (scene.Checking.Contains(known.Repository))
            {
                return ("Checking…", true, string.Empty, null);
            }

            if (scene.CouldntCheck.TryGetValue(known.Repository, out var why))
            {
                return ("Couldn't check", true, AppName(app) + "'s latest release couldn't be read on GitHub: " + why, null);
            }

            return scene.CheckForUpdates
                ? ("Checking…", true, string.Empty, null)
                : ("Not checked", true, "Settings' update check is off, so Loadout doesn't ask GitHub by itself. " + (mode.Way == FollowWay.Keep ? "Versions…" : "Update…") + " asks it.", null);
        }

        if (newest is null)
        {
            return ("—", true, "GitHub has no release of " + AppName(app) + " Loadout can use.", null);
        }

        if (!versionKnown)
        {
            return SameBuild(app, newest) ? ("Up to date", true, string.Empty, null) : (ReleaseText(newest, known), false, string.Empty, null);
        }

        return Same(app, newest) ? ("Up to date", true, string.Empty, null) : (ReleaseText(newest, known), false, string.Empty, IsOlder(app, newest, list) ? null : newest);
    }

    // What's new: a rolling build of wLaunchELF or OPL has no notes, so its list of changes, since the build on the PS2
    // while a newer one is out; else the project's releases page, every release's notes.
    private static Uri? NotesUrl(PsApp app, FollowMode? mode, ListedRelease? newer)
    {
        if (app.IsRemoved || app.Known is not { } known || mode is null)
        {
            return null;
        }

        var rolling = mode.Way == FollowWay.Every || (mode.Way == FollowWay.Keep && AppVersions.TagVersion(mode.Tag) is null);
        if (rolling && BuildsWithoutNotes.Contains(known.Repository, StringComparer.OrdinalIgnoreCase))
        {
            return AppVersions.GitHubPage(known.Repository, "/commits", newer is not null && app.KnownBy == AppKnownBy.Hash && BuildDay(app.Version) is not null ? "since=" + app.Version : null);
        }

        return AppVersions.GitHubPage(known.Repository, "/releases");
    }

    // Whether Update… shows, the amber chip with it (only with the update check on), whether Update… is the primary
    // button (a newer version is known), and the sentence that goes with them. Releases read once in this run, by the
    // check or by a press of Update…, settle it: an app that is up to date has no Update… for the rest of the run. A
    // kept copy has no chip, and no Update… but while its version isn't known, when Update… puts back the release it
    // keeps (never a newer one); Versions… changes it.
    private static (bool Can, bool Chip, bool Primary) Update(AppsScene scene, PsApp app, FollowMode? mode, ListedRelease? newest, string updateTo, List<string> lines)
    {
        if (app.Known is not { } known || app.Sha256 is null || mode is null)
        {
            return (false, false, false);
        }

        if (!VersionKnown(app))
        {
            // An OPL whose file tells its version shows it, though Loadout can't tell which release it came from; where the
            // latest build's files carry its version, Loadout compares them (U5): the same build (SameBuild) has nothing to update.
            if (newest is not null && SameBuild(app, newest))
            {
                return (false, false, false);
            }

            var newer = newest is not null && FileRevision(app) is { } mine && AppVersions.OplBetaRevision(newest.BuildVersion) is { } latest && latest > mine;
            lines.Add((FileVersion(app) is null ? "Its version isn't known." : newer ? "A newer build is out: " + ReleaseText(newest!, known) + "." : "Loadout can't tell whether it's the newest.")
                + " Update… puts " + Appositive(updateTo) + " in its place.");
            return (true, false, false);
        }

        if (mode.Way == FollowWay.Keep)
        {
            if (newest is not null && !Same(app, newest) && !Older(newest))
            {
                lines.Add(BuildDay(newest.Version) is { } built ? "A newer build is out: " + built + "." : "A newer release is out: " + ReleaseText(newest, known) + ".");
            }

            return (false, false, false);
        }

        if (newest is not null)
        {
            if (Same(app, newest))
            {
                return (false, false, false);
            }

            if (Older(newest))
            {
                // The copy's own release was taken back, or is from another line: Versions… puts back an older one.
                lines.Add("Its project's newest release is " + ReleaseText(newest, known) + ".");
                return (false, false, false);
            }

            lines.Add(BuildDay(newest.Version) is { } day ? "A newer build is out: " + day + "." : "A newer version is out: " + newest.Version + ".");
            return (true, scene.CheckForUpdates, true);
        }

        return (true, false, false);

        bool Older(ListedRelease release) => scene.Releases.TryGetValue(known.Repository, out var list) && IsOlder(app, release, list);
    }

    private static bool IsOpl(PsApp app) => KnownApps.IsOpl(app.Known);

    // The launcher chip and the sentence saying who starts the app.
    private static (string Chip, string Starts) Starter(PsApp app)
    {
        if (app.StartedBy.Count == 0)
        {
            return (string.Empty, string.Empty);
        }

        var name = AppName(app);
        var launchers = Starting(app);
        var names = launchers.Select(launcher => launcher.Name).Distinct().ToList();
        if (names is [{ } one])
        {
            return launchers[0].Kind == "fmcb"
                ? ("IN " + one.ToUpperInvariant() + "'S MENU", one + " starts this " + name + " from its menu.")
                : ("STARTED BY " + one.ToUpperInvariant(), one + " starts this " + name + ".");
        }

        var known = names.OfType<string>().ToList();
        return known.Count >= 2
            ? ("IN A START-UP MENU", app.StartedByGuessed
                ? Join(known, "or") + " starts this " + name + "."
                : Join(known, "and") + " start this " + name + ".")
            : ("IN A START-UP MENU", "A start-up menu on your PS2 starts this " + name + ".");
    }

    // The launchers that start the app: those whose files are read, or every one when none is.
    private static List<AppLauncher> Starting(PsApp app)
    {
        var read = app.StartedBy.Where(launcher => launcher.IsRead).ToList();
        return read.Count > 0 ? read : [.. app.StartedBy];
    }

    // The one launcher that starts the app, by name; null when it is several or one Loadout doesn't know.
    private static string? OneLauncher(PsApp app) =>
        Starting(app).Select(launcher => launcher.Name).Distinct().ToList() is [{ } one] ? one : null;

    // How to start Loadout Bay when the app put in place doesn't start ("the new one" after an update, "it" after a
    // restore): its menu item, or PS2BBL's button.
    private static string WayBack(IReadOnlyList<BayEntrySpot> targets, string subject = "the new one")
    {
        if (targets.Count > 0 && targets.All(spot => !spot.IsMenu))
        {
            return "If " + subject + " doesn't start, hold " + targets[0].Key + " while the PS2 starts to start Loadout Bay, and choose Restore previous version here.";
        }

        var names = targets.Select(spot => spot.Launcher).Distinct().Select(name => name + "'s").ToList();
        return names.Count == 0
            ? "If " + subject + " doesn't start, start Loadout Bay and choose Restore previous version here."
            : "If " + subject + " doesn't start, start Loadout Bay from " + Join(names, "or") + " menu and choose Restore previous version here.";
    }

    // The update warning's step for each launcher that gets Loadout Bay's item.
    private static IEnumerable<string> AddSteps(IReadOnlyList<BayEntrySpot> missing)
    {
        foreach (var group in missing.GroupBy(spot => spot.Launcher))
        {
            var spots = group.ToList();
            var change = Files(spots) + (spots.Count == 1 ? " changes" : " change");
            yield return spots[0].IsMenu
                ? "Add Loadout Bay to " + group.Key + "'s menu (" + change + ")"
                : "Let PS2BBL start Loadout Bay when you hold " + spots[0].Key + " (" + change + ")";
        }
    }

    /// <summary>The busy line while Loadout Bay's item is added: "Adding Loadout Bay to FreeMcBoot's menu…".</summary>
    public static string Adding(IReadOnlyList<BayEntrySpot> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        return missing.Count > 0 && missing.All(spot => !spot.IsMenu)
            ? "Letting PS2BBL start Loadout Bay…"
            : "Adding Loadout Bay to " + Join(missing.Select(spot => spot.Launcher).Distinct().Select(name => name + "'s").ToList(), "and")
                + (missing.Select(spot => spot.Launcher).Distinct().Count() == 1 ? " menu…" : " menus…");
    }

    /// <summary>"Loadout Bay is in FreeMcBoot's menu", or "PS2BBL starts Loadout Bay when you hold L2": what adding the item did.</summary>
    public static string InItsMenu(IReadOnlyList<BayEntrySpot> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        if (added.Count > 0 && added.All(spot => !spot.IsMenu))
        {
            return "PS2BBL starts Loadout Bay when you hold " + added[0].Key;
        }

        var names = added.Select(spot => spot.Launcher).Distinct().ToList();
        return "Loadout Bay is in " + Join(names.Select(name => name + "'s").ToList(), "and") + (names.Count == 1 ? " menu" : " menus");
    }

    // "FREEMCB.CNF on memory card 1", or several such joined with "and".
    private static string Files(IReadOnlyList<BayEntrySpot> spots) =>
        spots.Select(spot => spot.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
            ? spots[0].FileName + " " + Join(spots.Select(spot => spot.Place).ToList(), "and")
            : Join(spots.Select(spot => spot.FileName + " " + spot.Place).ToList(), "and");

    // Settings on the USB stick: the item is there only while that stick is in the PS2.
    private static string StickNote(IReadOnlyList<BayEntrySpot> spots) =>
        !spots.Any(spot => spot.OnStick) ? string.Empty
        : spots.All(spot => spot.Kind == Ps2bblKind) ? " This works while this USB stick is in the PS2."
        : " The item is there while this USB stick is in the PS2.";

    // "It needs 8.0 MB; OPL's partition has 1.5 MB free." The room kept for Loadout Bay's next update is named only where it
    // decides: when the app alone would fit.
    private static string Room(AppInstallPlan plan)
    {
        var own = plan.Needed - plan.KeptForLoadoutBay;
        var reserveDecides = plan.KeptForLoadoutBay > 0 && plan.Free >= own;
        var (needs, free) = Sizes(own, plan.Free);
        return "It needs " + needs
            + (reserveDecides ? ", and " + Size(plan.KeptForLoadoutBay) + " stays free for Loadout Bay's next update" : string.Empty)
            + "; OPL's partition has " + free + " free.";
    }

    // "A", "A or B", "A, B or C".
    private static string Join(List<string> words, string last) =>
        words.Count <= 1 ? string.Concat(words) : string.Join(", ", words.Take(words.Count - 1)) + " " + last + " " + words[^1];

    /// <summary>A target with a comma in it ("OPL 1.2 beta, the newest build") with the comma that closes that aside, for the middle of a sentence.</summary>
    public static string Appositive(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Contains(',', StringComparison.Ordinal) ? target + "," : target;
    }

    // What Update… puts in the copy's place, in words: the newest of its way, or for a kept copy the release it keeps.
    private static string UpdateWords(PsApp app, FollowMode? mode, AppReleaseList? list, ListedRelease? newest)
    {
        if (app.Known is not { } known || mode is null)
        {
            return string.Empty;
        }

        if (mode.Way != FollowWay.Keep)
        {
            return Target(newest?.Usable?.App ?? known, newest?.Version);
        }

        var kept = list?.ForTag(mode.Tag);
        var keptApp = kept?.Usable?.App ?? KnownApps.All.FirstOrDefault(other => SameProject(other, known) && string.Equals(other.Tag, mode.Tag, StringComparison.Ordinal)) ?? known;
        return Target(keptApp, kept?.Version ?? AppVersions.TagVersion(mode.Tag));
    }

    private static bool VersionKnown(PsApp app) => app.KnownBy == AppKnownBy.Hash && app.Version is not null;

    // An OPL's version as the file on the PS2 holds it, when Loadout knows that version (OplVersion.Of).
    // The version inside an OPL's file, under any name: PsApps looks into every ELF it reads (PsApp.ElfFacts).
    private static OplVersion? FileVersion(PsApp app) => OplVersion.Of(app.ElfFacts);

    // A version as a sentence names it shortly: "1.2.0", "the build of 20 Nov 2026", "the 1.2 beta built 20 Nov 2026".
    private static string Short(KnownApp app, string version) => BuildDay(version) is null ? version : VersionPhrase(app, version);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // The version in the panel's header: "build of 20 Nov 2026", "version not known", "removed".
    private static string Lower(string version) =>
        version == "Not known" ? "version not known"
        : version.StartsWith("Build of ", StringComparison.Ordinal) || version == "Removed" ? char.ToLowerInvariant(version[0]) + version[1..]
        : version;

    // A rolling build's version is the day it was published, yyyy-MM-dd: "26 Nov 2026".
    private static string? BuildDay(string? version) =>
        DateTime.TryParseExact(version, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : null;
}
