using System.Globalization;

namespace Loadout.Apps;

/// <summary>
/// What the version dialog is opened for: a known app's preset (<see cref="Preset"/>, as MORE APPS offers it, or the
/// known app a copy is), a GitHub project Loadout follows, or one From GitHub… just read
/// (<see cref="FollowedApps.ForProject"/>), with its project's releases (<see cref="List"/>) and the apps on the PS2,
/// and for Versions…, the copy it was opened from (<see cref="Copy"/>). <see cref="WhyNotInPlace"/>, when not empty, says why the copy
/// can't be replaced, and keeps "In place" off.
/// </summary>
public sealed record VersionChoiceSetup(KnownApp Preset, AppReleaseList List, IReadOnlyList<PsApp> Apps)
{
    public PsApp? Copy { get; init; }

    public string WhyNotInPlace { get; init; } = string.Empty;

    /// <summary>
    /// The release a pasted link named (<see cref="GitHubLink.Tag"/>): the dialog starts on it, by the way of following
    /// whose release it is, else kept as it is.
    /// </summary>
    public string? Tag { get; init; }

    /// <summary>
    /// The releases From GitHub… tried and couldn't install, in the order they were tried (<see cref="AppVersionChoice.Tried"/>):
    /// the dialog comes back with each greyed and the last one's reason.
    /// </summary>
    public IReadOnlyList<TriedRelease> Failed { get; init; } = [];
}

/// <summary>A release tried and found unusable: its tag, the label it is greyed with, and why, the sentence the dialog's note opens with.</summary>
public sealed record TriedRelease(string Tag, string Label, string Note);

/// <summary>What is chosen in the version dialog: how the copy follows its releases, the kept release's tag, where it goes, and its name.</summary>
public sealed record VersionPick(FollowWay Way, string? KeptTag, bool InPlace, string Name);

/// <summary>
/// One of the three ways in the dialog: its label, the version behind it, its note, and whether it can be chosen;
/// <see cref="Tip"/>, when the version is named by its release's title, is the whole line with its tag, as the line may
/// be cut short.
/// </summary>
public sealed record VersionWayView(FollowWay Way, string Label, string Version, string Note, bool Enabled)
{
    public string? Tip { get; init; }
}

/// <summary>
/// A release in the dialog's list, one Loadout can install: its tag and words, TEST BUILD for a pre-release, its note
/// ("On the PS2" for the copy's own, or why it was tried in vain), and its page. One tried in vain can't be chosen
/// (<see cref="Enabled"/>); <see cref="Tip"/> is its tag when it is named by its title.
/// </summary>
public sealed record VersionReleaseView(string Tag, string Text, bool IsTest, string Note, Uri Page)
{
    public bool Enabled { get; init; } = true;

    public string? Tip { get; init; }
}

/// <summary>Everything the version dialog shows for a <see cref="VersionPick"/>.</summary>
public sealed record VersionChoiceView(string Title, string Project, IReadOnlyList<VersionWayView> Ways, IReadOnlyList<VersionReleaseView> Releases)
{
    /// <summary>True with "One release, kept as it is": the release list, its notes and its link show only then.</summary>
    public bool ShowsReleases { get; init; }

    public string RollingNote { get; init; } = string.Empty;

    /// <summary>That releases without a file Loadout can use aren't listed, when some aren't; empty when none was left out.</summary>
    public string LeftOutNote { get; init; } = string.Empty;

    /// <summary>"All releases on GitHub": the project's releases page.</summary>
    public required Uri AllReleases { get; init; }

    /// <summary>WHERE, only from Versions…, when a copy of the app is on the PS2.</summary>
    public bool ShowsWhere { get; init; }

    /// <summary>True from Versions…: the first focus is on the chosen VERSION, so Enter can't install before a choice.</summary>
    public bool StartsOnVersion { get; init; }

    public string BesideLabel { get; init; } = string.Empty;

    public string InPlaceLabel { get; init; } = string.Empty;

    public bool InPlaceEnabled { get; init; } = true;

    /// <summary>The muted line under "In place": what it does with the version chosen, or why it can't be chosen.</summary>
    public string InPlaceNote { get; init; } = string.Empty;

    /// <summary>NAME, only when a new copy is made.</summary>
    public bool ShowsName { get; init; }

    public string Note { get; init; } = string.Empty;

    public bool NoteIsWarning { get; init; }

    /// <summary>"Install" for a new copy, "Replace" in place with another release, "Save" in place with the same one.</summary>
    public string Confirm { get; init; } = "Install";

    public bool CanConfirm { get; init; }
}

/// <summary>
/// The version dialog's rules and words (§13 of the versions design): which release each way of following installs,
/// what each line says, where the copy goes, its default name, and the confirm button's label. The App's dialog shows a
/// <see cref="VersionChoiceView"/> and hands back the <see cref="VersionPick"/>.
/// </summary>
public static class AppVersionChoice
{
    private const string RollingNote = "GitHub keeps only the newest of these builds, so older ones can't be chosen.";

    private const string RollingNotes = "GitHub keeps only the newest build of each, so older ones can't be chosen.";

    private const string LeftOutNote = "Releases without a file Loadout can use aren't listed.";

    private const string KeptAsPrevious = "Its current version is kept; Restore previous version puts it back.";

    /// <summary>
    /// The dialog's first state: from MORE APPS, the preset's own way; from From GitHub… with a link to a release
    /// (<see cref="VersionChoiceSetup.Tag"/>), that release; from Versions…, the copy's current way and release, beside
    /// it. A way with nothing behind it gives way to the next one. Its name is never one that is taken.
    /// </summary>
    public static VersionPick Initial(VersionChoiceSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Copy is null && setup.Failed.Count > 0)
        {
            // Back after a release was tried in vain: kept as it is, on a release as Keep starts on one.
            var back = new VersionPick(FollowWay.Keep, KeptStart(setup), false, string.Empty);
            return back with { Name = DefaultName(setup, back) };
        }

        if (setup.Copy is null && setup.List.ForTag(setup.Tag) is { Usable: not null } linked)
        {
            // A pasted link's release: the way whose release it is, the stable one first, else kept as it is.
            var linkedWay = new[] { FollowWay.Stable, FollowWay.Every }
                .Where(way => Newest(setup, way == FollowWay.Stable ? FollowMode.Stable : FollowMode.Every)?.Tag == linked.Tag)
                .Select(way => (FollowWay?)way)
                .FirstOrDefault() ?? FollowWay.Keep;
            var chosen = new VersionPick(linkedWay, linked.Tag, false, string.Empty);
            return chosen with { Name = DefaultName(setup, chosen) };
        }

        var mode = setup.Copy is { } copy ? AppsPage.FollowOf(copy) ?? AppVersions.DefaultFollow(setup.Preset) : AppVersions.DefaultFollow(setup.Preset);
        var kept = mode.Tag ?? (setup.Copy is { } current ? setup.List.Releases.FirstOrDefault(release => release.Usable is not null && AppsPage.Same(current, release))?.Tag : null);
        var way = mode.Way;
        if (way == FollowWay.Stable && Newest(setup, FollowMode.Stable) is null)
        {
            way = FollowWay.Every;
        }

        var pick = new VersionPick(way, kept, false, string.Empty);
        return pick with { Name = DefaultName(setup, pick) };
    }

    /// <summary>
    /// What MORE APPS' Install puts on the PS2 without asking: the release of the preset's own way (a kept preset's
    /// own release, as OPL 1.1's 1.1.0, never the newest of its kind), how it follows, and its default name, which is
    /// never taken; null when that can't be installed, or may take a file GitHub gives no SHA-256 for
    /// (<see cref="ListedRelease.Unchecked"/>), and the dialog asks instead, with the owner's note.
    /// </summary>
    public static (ListedRelease Release, FollowMode Mode, string Name)? OneClick(VersionChoiceSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var pick = Initial(setup);
        return Target(setup, pick) is { Unchecked: false } target && Mode(setup, pick) is { } mode && View(setup, pick).CanConfirm ? (target, mode, pick.Name.Trim()) : null;
    }

    /// <summary>
    /// The setup after From GitHub… tried <paramref name="release"/> in vain: it had no PS2 program Loadout can use, or
    /// (<paramref name="unwritable"/>) its program comes with a file whose name Loadout Bay can't write. The dialog
    /// comes back with it greyed, on another release, its note the reason and the release chosen now.
    /// </summary>
    public static VersionChoiceSetup Tried(VersionChoiceSetup setup, ListedRelease release, bool unwritable)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(release);
        var named = Opening(setup, release);
        var tried = unwritable
            ? new TriedRelease(release.Tag, "Name Loadout Bay can't write", named + " has a file whose name Loadout Bay can't write.")
            : new TriedRelease(release.Tag, "No PS2 program", named + " has no PS2 program Loadout can use.");
        return setup with { Failed = [.. setup.Failed.Where(failed => failed.Tag != release.Tag), tried] };
    }

    /// <summary>
    /// The pick once another way of following is chosen in the dialog, its name left as it is: a release chosen before
    /// stays chosen, and "One release, kept as it is" starts on the release Newest build names, else the newest stable
    /// one, else the first not tried in vain (<see cref="KeptStart"/>), so another rolling build, as PS2BBL's OpenTuna
    /// installer, is chosen only on purpose.
    /// </summary>
    public static VersionPick Choose(VersionChoiceSetup setup, VersionPick pick, FollowWay way)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(pick);
        return pick with { Way = way, KeptTag = pick.KeptTag ?? (way == FollowWay.Keep ? KeptStart(setup) : null) };
    }

    // The release "One release, kept as it is" starts on: the one Newest build names (a project's release tagged
    // latest while it has several rolling tags), else the newest stable one, else the first, each while it wasn't tried
    // in vain; the first Loadout can use when all were.
    private static string? KeptStart(VersionChoiceSetup setup)
    {
        var usable = setup.List.Releases.Where(release => release.Usable is not null).ToList();
        return new[] { Newest(setup, FollowMode.Every), Newest(setup, FollowMode.Stable) }
            .Concat(usable)
            .FirstOrDefault(release => release is not null && !IsFailed(setup, release.Tag))?.Tag
            ?? usable.FirstOrDefault()?.Tag;
    }

    /// <summary>The release the pick installs: the newest stable one, the newest of any kind, or the kept one; null when there is none Loadout can use.</summary>
    public static ListedRelease? Target(VersionChoiceSetup setup, VersionPick pick)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(pick);
        return pick.Way switch
        {
            FollowWay.Stable => Newest(setup, FollowMode.Stable),
            FollowWay.Every => Newest(setup, FollowMode.Every),
            _ => setup.List.ForTag(pick.KeptTag) is { Usable: not null } kept ? kept : null,
        };
    }

    // The newest stable release or build: for a followed project, the newest with the copy's file (or the project's,
    // from MORE APPS) in it, as Update… later offers (FollowedApps.Newest).
    private static ListedRelease? Newest(VersionChoiceSetup setup, FollowMode mode) =>
        setup.Copy is { Known.IsFollowed: true } copy ? FollowedApps.Newest(setup.List, mode, FollowedApps.FileOf(copy))
        : setup.Preset.IsFollowed ? FollowedApps.Newest(setup.List, mode, setup.Preset.AssetPattern)
        : setup.List.Newest(mode);

    /// <summary>How the copy follows its releases after the dialog; a kept one by its release's tag.</summary>
    public static FollowMode? Mode(VersionChoiceSetup setup, VersionPick pick)
    {
        ArgumentNullException.ThrowIfNull(pick);
        return pick.Way switch
        {
            FollowWay.Stable => FollowMode.Stable,
            FollowWay.Every => FollowMode.Every,
            _ => Target(setup, pick) is { } kept ? FollowMode.Keep(kept.Tag) : null,
        };
    }

    /// <summary>True when the pick changes only how the copy follows its releases: in place, with the release it has.</summary>
    public static bool IsSave(VersionChoiceSetup setup, VersionPick pick)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(pick);
        return pick.InPlace && setup.Copy is { } copy && Target(setup, pick) is { } target && AppsPage.Same(copy, target);
    }

    /// <summary>
    /// A new copy's name, never one another app on the PS2 has: the app's title for a copy from MORE APPS that follows
    /// stable releases or every build (or the preset's own way, as OPL 1.1 kept on 1.1.0) while it is free, else the app
    /// and the version, such as "NHDDL 1.2.0", and while that is taken too, with a number after it: "NHDDL 1.2.0 (2)".
    /// </summary>
    public static string DefaultName(VersionChoiceSetup setup, VersionPick pick)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(pick);
        var target = Target(setup, pick);
        // A followed project goes by the name of the app the dialog is for, whatever app its releases were read for.
        var app = setup.Preset.IsFollowed ? setup.Preset : target?.Usable?.App ?? setup.Preset;
        var named = target is null ? AppsPage.Family(setup.Preset) : AppsPage.VersionName(app, target.Version);
        List<string> names = setup.Copy is null && (pick.Way != FollowWay.Keep || Mode(setup, pick) == AppVersions.DefaultFollow(app)) ? [app.Title, named] : [named];
        names.AddRange(Enumerable.Range(2, setup.Apps.Count + 1).Select(n => named + " (" + n.ToString(CultureInfo.InvariantCulture) + ")"));
        return names.FirstOrDefault(name => NameCheck(setup.Apps, name).Can) ?? named;
    }

    public static VersionChoiceView View(VersionChoiceSetup setup, VersionPick pick)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(pick);
        var family = AppsPage.Family(setup.Preset);
        var stable = Newest(setup, FollowMode.Stable);
        var any = Newest(setup, FollowMode.Every);
        VersionWayView[] ways =
        [
            new(FollowWay.Stable, "Newest stable release", stable is null ? string.Empty : Line(stable, setup.Preset),
                stable is null ? "None yet: " + family + " publishes test builds only." : "Update… offers each new stable release.", stable is not null)
            {
                // Cut short as the next line is when it is long: the tooltip has it whole.
                Tip = stable is null ? null : Line(stable, setup.Preset),
            },
            new(FollowWay.Every, "Newest build, test builds too", any is null ? string.Empty : Label(setup, any), "Update… offers each new build, beta or daily.", any is not null)
            {
                // The line is cut short when a title is long: the tooltip has it whole, with its tag.
                Tip = any is not null && Tip(setup, any) is { } tag ? Label(setup, any) + " (tag " + tag + ")" : null,
            },
            new(FollowWay.Keep, "One release, kept as it is", string.Empty, "Update… offers nothing; Versions… changes it later.", any is not null),
        ];
        var copy = setup.Copy;
        var showsName = copy is null || !pick.InPlace;
        var target = Target(setup, pick);
        var (note, warn, can) = showsName ? NameCheck(setup.Apps, pick.Name) : (string.Empty, false, true);
        if (note.Length == 0 && copy is not null && !pick.InPlace && target is not null && AppsPage.Same(copy, target))
        {
            // The release the copy has, beside it, would only be a second copy of the same.
            (note, warn, can) = (copy.Title + " has this release. Choose another one, or In place to change only how it follows.", false, false);
        }

        if (target is null)
        {
            (note, warn, can) = note.Length > 0 ? (note, warn, false) : ("Choose a release Loadout can use.", false, false);
        }
        else if (setup.Failed.FirstOrDefault(failed => failed.Tag == target.Tag) is { } tried && (note.Length == 0 || can))
        {
            // Tried in vain already: it can't be installed again.
            (note, warn, can) = (tried.Note + " Choose another release, or Cancel.", true, false);
        }
        else if (note.Length == 0 && target.Unchecked)
        {
            // The file is known and GitHub gives no SHA-256 for it: the owner's note, in the note's place.
            note = AddApp.NoChecksum;
        }

        if (note.Length == 0 && setup.Failed.Count > 0 && target is not null)
        {
            // Why the dialog came back, and what Install takes now: a release is chosen already.
            (note, warn) = (setup.Failed[^1].Note + " " + Opening(setup, target) + " is chosen now; " + (showsName ? "Install" : "Replace") + " takes it, or choose another.", true);
        }

        if (pick.InPlace && setup.WhyNotInPlace.Length > 0)
        {
            can = false;
        }

        return new VersionChoiceView("Choose a version of " + family, setup.List.Repository + " on GitHub", ways, Releases(setup))
        {
            ShowsReleases = pick.Way == FollowWay.Keep,
            RollingNote = SeveralRollingTags(setup) ? RollingNotes
                : setup.List.Releases.Any(release => release.IsRolling && release.Usable is not null) ? RollingNote
                : string.Empty,
            LeftOutNote = setup.List.Releases.Any(release => release.Usable is null) ? LeftOutNote : string.Empty,
            AllReleases = setup.List.ReleasesPage,
            ShowsWhere = copy is not null,
            StartsOnVersion = copy is not null,
            BesideLabel = copy is null ? string.Empty : "Beside " + copy.Title + ", as a separate app",
            InPlaceLabel = copy is null ? string.Empty : "In place of " + copy.Title,
            InPlaceEnabled = setup.WhyNotInPlace.Length == 0,
            InPlaceNote = copy is null ? string.Empty : setup.WhyNotInPlace.Length > 0 ? setup.WhyNotInPlace : InPlaceLine(setup, copy, target),
            ShowsName = showsName,
            Note = note,
            NoteIsWarning = warn,
            Confirm = showsName ? "Install" : IsSave(setup, pick) ? "Save" : "Replace",
            CanConfirm = can,
        };
    }

    // The releases Loadout can install, newest first, the same for every pick, so the list keeps its place and focus as
    // the choice changes; the copy's own release says so. A project with several rolling tags (a GitHub project's
    // "latest" beside "arcade") names each by its tag.
    private static List<VersionReleaseView> Releases(VersionChoiceSetup setup) =>
        [.. setup.List.Releases.Where(release => release.Usable is not null).Take(AppVersions.PerPage).Select(release => new VersionReleaseView(
            release.Tag,
            !release.IsRolling || SeveralRollingTags(setup) ? Label(setup, release) : "Newest build · " + Day(release),
            release.IsTest,
            setup.Failed.FirstOrDefault(failed => failed.Tag == release.Tag) is { } tried ? tried.Label
                : setup.Copy is { } copy && AppsPage.Same(copy, release) ? "On the PS2" : string.Empty,
            release.Page)
        {
            Enabled = !IsFailed(setup, release.Tag),
            Tip = Tip(setup, release),
        })];

    // The tag of a build named by its release's title, for the tooltip; null when the words are the tag's own.
    private static string? Tip(VersionChoiceSetup setup, ListedRelease release) =>
        release.IsRolling && SeveralRollingTags(setup) && release.BuildName.Length > 0 && release.BuildName != release.Tag ? release.Tag : null;

    private static bool IsFailed(VersionChoiceSetup setup, string tag) => setup.Failed.Any(failed => failed.Tag == tag);

    // A release named in a sentence, as the dialog's list names it: "1.2.0", a rolling build of a project with several by
    // its title ("Latest development build · 11 Feb 2026"), else "The build of 11 Feb 2026".
    private static string InSentence(VersionChoiceSetup setup, ListedRelease release) =>
        !release.IsRolling ? release.Version
        : SeveralRollingTags(setup) ? Label(setup, release)
        : "The build of " + Day(release);

    // A release that opens a sentence: a title starts with a capital, "Latest KELF Binaries · 27 Jul 2023".
    private static string Opening(VersionChoiceSetup setup, ListedRelease release) =>
        InSentence(setup, release) is { Length: > 0 } words ? char.ToUpperInvariant(words[0]) + words[1..] : string.Empty;

    // A release in the dialog's words: "1.2.2 · 5 Apr 2026", or for a project with several rolling tags, the title of
    // the build's release on GitHub (else its tag), "Latest PS2BBL + OpenTuna · 11 Feb 2026", so the way's line and the
    // list say which.
    private static string Label(VersionChoiceSetup setup, ListedRelease release) =>
        release.IsRolling && SeveralRollingTags(setup) ? (release.BuildName.Length > 0 ? release.BuildName : release.Tag) + " · " + Day(release) : Line(release, setup.Preset);

    private static bool SeveralRollingTags(VersionChoiceSetup setup) =>
        setup.List.Releases.Count(release => release.IsRolling && release.Usable is not null) > 1;

    // What "In place" does with the version chosen: only how it follows changes, or the copy takes the new version's
    // name, or its current version is kept.
    private static string InPlaceLine(VersionChoiceSetup setup, PsApp copy, ListedRelease? target)
    {
        if (target is null)
        {
            return KeptAsPrevious;
        }

        if (AppsPage.Same(copy, target))
        {
            return "Only how Loadout follows it changes; the app on the PS2 stays as it is.";
        }

        return AppsPage.RenamedTitle(copy, target, setup.Apps) is { } renamed
            ? "It becomes " + renamed + "; " + AppsPage.VersionText(copy) + " is kept, so Restore previous version puts it back."
            : KeptAsPrevious;
    }

    // A new copy's name is never one another app has: the dialog adds copies and never replaces an app by its name.
    private static (string Note, bool Warn, bool Can) NameCheck(IReadOnlyList<PsApp> apps, string name)
    {
        var trimmed = name.Trim();
        if (!AppTitleConfig.IsTitle(trimmed))
        {
            return (string.Empty, false, false);
        }

        var folder = AppInstaller.FolderFor(trimmed);
        if (PsApps.IsLoadoutBayFolder(folder))
        {
            return ("Loadout Bay uses this name. Choose another.", true, false);
        }

        if (!Bay.BayWire.IsPathName(folder))
        {
            return ("Loadout Bay can't write this name. Choose a shorter one.", true, false);
        }

        return apps.FirstOrDefault(app => !app.IsRemoved && string.Equals(app.Folder, folder, StringComparison.OrdinalIgnoreCase)) is { } there
            ? ("An app named " + there.Title + " is on the PS2 already. Choose another name.", true, false)
            : (string.Empty, false, true);
    }

    // "1.2.2 · 5 Apr 2026"; a rolling build's words carry its day already ("1.2 beta · 26 Nov 2026").
    private static string Line(ListedRelease release, KnownApp app) =>
        release.IsRolling ? AppsPage.ReleaseText(release, app) : AppsPage.ReleaseText(release, app) + " · " + Day(release);

    private static string Day(ListedRelease release) => release.Published.UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
