using System.Globalization;
using Loadout.Bay;
using Loadout.Updates;

namespace Loadout.Apps;

/// <summary>
/// The words of the Apps page's "Add an app" menu and its three ways in (From GitHub…, From a file…, From a folder…),
/// as the versions design (§6–§9, 2026-11-26) gives them, and Stop following for a GitHub project Loadout follows. The
/// rules shared with Add from a file (name, room, send, results) stay in <see cref="AppsPage"/>.
/// </summary>
public static class AddApp
{
    /// <summary>The owner's note for a release file GitHub gives no SHA-256 for.</summary>
    public const string NoChecksum = "GitHub gives no checksum for this file, so Loadout checks only that it downloads whole and is a PS2 program.";

    public const string FromGitHub = "From GitHub…";

    public const string FromGitHubTip = "Paste a project's GitHub link. Loadout installs a release you choose and can update it later.";

    public const string FromFile = "From a file…";

    public const string FromFolder = "From a folder…";

    public const string FromFolderTip = "A folder on this PC with a PS2 program and the files it needs.";

    public const string LinkTitle = "Add an app from GitHub";

    public const string LinkBody = "Paste the address of the app's page on GitHub, such as https://github.com/owner/app.";

    public const string LinkField = "Link";

    public const string LinkConfirm = "Next";

    public const string FolderDialogTitle = "Choose the app's folder";

    private const string NothingChanged = " Nothing on the PS2 changed.";

    // The way round an archive Loadout can't open; the menu item mid-sentence, so no text ends in "….".
    private const string AddItsFolder = "then add its folder with " + FromFolder + " in the Add an app menu.";

    // The owner's line for a picker that starts on the program most likely meant.
    private const string NotSure = "if you're not sure, keep the one chosen";

    /// <summary>From a file…'s tooltip, naming the archives from <see cref="AppArchives.Extensions"/>.</summary>
    public static string FromFileTip => "A PS2 program (" + AppArchives.ProgramExtension + "), or an archive holding one (" + string.Join(", ", AppArchives.Extensions) + "), from this PC.";

    /// <summary>The busy line while a project's releases are read: "Reading owner/repo's releases on GitHub…".</summary>
    public static string Reading(string repository) => "Reading " + repository + "'s releases on GitHub…";

    /// <summary>
    /// The link dialog's amber note when GitHub has no public project at the link (<see cref="GitHubNotFoundException"/>):
    /// the dialog comes back with the link in it, Next off until it changes. When GitHub can't be read, the note is its
    /// reason, such as that GitHub didn't answer or is limiting requests.
    /// </summary>
    public const string NotFound = "GitHub has no public project at this link. Check it, or paste another.";

    /// <summary>The link dialog's note when the project has published no release.</summary>
    public static string NoReleases(string repository) => repository + " has published no releases, so there's nothing to install yet.";

    /// <summary>The link dialog's note when no release has a file Loadout can look in, as when a project ships only RAR archives.</summary>
    public static string NothingUsable(string repository) =>
        "None of " + repository + "'s releases has a PS2 program Loadout can open. Download one from its releases page, unpack it, then use " + FromFolder + " in the Add an app menu.";

    /// <summary>The busy line while a release's files are downloaded: "Looking for PS2 programs in PS2BBL's 1.2.0…".</summary>
    public static string Looking(string repository, ListedRelease release) => "Looking for PS2 programs in " + Name(repository) + "'s " + VersionOf(release) + "…";

    /// <summary>The error when none of the release's files is, or holds, a PS2 program; the version dialog comes back after it.</summary>
    public static (string Headline, string Detail) NoProgram(string repository, ListedRelease release) =>
        (Name(repository) + "'s " + VersionOf(release) + " has no PS2 program Loadout can use",
            "None of its files is a PS2 program, or an archive Loadout can open that holds one. Download and unpack it on this PC, " + AddItsFolder + NothingChanged);

    /// <summary>The program picker's title, with the name chosen in the version dialog.</summary>
    public static string PickTitle(string name) => "Add " + name + " to the PS2";

    /// <summary>
    /// The program picker's body, the picker starting on the one most likely meant (<see cref="InPickerOrder"/>):
    /// "GitHub's 1.2.0 has 12 PS2 programs. Choose the one OPL's Apps tab starts; if you're not sure, keep the one chosen:".
    /// </summary>
    public static string PickBody(ListedRelease release, int count) =>
        "GitHub's " + VersionOf(release) + " has " + count.ToString("N0", CultureInfo.CurrentCulture) + " PS2 programs. Choose the one OPL's Apps tab starts; " + NotSure + ":";

    /// <summary>
    /// The programs as the picker lists them: the one most likely meant first, the others in their order. That is the
    /// one in a folder for the hard disk (its name holds "HDD", as PS2BBL's <c>PS2_HDD</c>), as Loadout's PS2 has one,
    /// else any; of those the plainest, whose name says no <c>COMPRESSED</c>, <c>KELF</c> or installer, the shortest of
    /// them; else the first.
    /// </summary>
    public static IReadOnlyList<AppProgram> InPickerOrder(IReadOnlyList<AppProgram> programs)
    {
        ArgumentNullException.ThrowIfNull(programs);
        if (programs.Count < 2)
        {
            return programs;
        }

        var first = programs
            .Select((program, index) => (program, index))
            .OrderBy(each => ForHardDisk(each.program) ? 0 : 1)
            .ThenBy(each => Marked(each.program.Name) ? 1 : 0)
            .ThenBy(each => Marked(each.program.Name) ? 0 : each.program.Name.Length)
            .ThenBy(each => each.index)
            .First().program;
        return [first, .. programs.Where(program => !ReferenceEquals(program, first))];
    }

    /// <summary>
    /// The name a GitHub project's program is written under, as <see cref="AppInstaller.Plan"/> writes it: a new copy's
    /// own (its app is named after it), or in a copy's place (<paramref name="copy"/>) the copy's program's name, else
    /// its app's (<see cref="AppInstaller.ElfNameFor"/>). The picker checks a program under it.
    /// </summary>
    public static string WrittenName(PsApp? copy, KnownApp app, AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(program);
        return copy is null ? program.Name : AppInstaller.ElfNameFor(copy, app.ElfName);
    }

    /// <summary>The picker's title from Versions… → In place, with the release a followed copy has, when it holds several programs.</summary>
    public static string SwitchTitle(string name) => "Choose " + name + "'s program";

    /// <summary>
    /// That picker's body, the count being of the programs that can take the copy's program's place; its notes say what
    /// Save and Replace do (<see cref="HasThisOne"/>, <see cref="SwitchNote"/>).
    /// </summary>
    public static string SwitchBody(string name, ListedRelease release, int count)
    {
        ArgumentNullException.ThrowIfNull(release);
        return "GitHub's " + VersionOf(release) + " has " + count.ToString("N0", CultureInfo.CurrentCulture) + " PS2 programs that can take " + name + "'s place. Choose the one it starts:";
    }

    /// <summary>
    /// The result when that picker put another program of the same release in the copy's place (<paramref name="program"/>,
    /// as the picker names it): not an update, and the way back.
    /// </summary>
    public static (string Headline, string Detail) Switched(string name, string program, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        return (name + " starts " + program + " now",
            "It's another program of the same " + VersionOf(release) + ". The previous one is kept, so Restore previous version puts it back.");
    }

    /// <summary>That picker's note for the program the copy has.</summary>
    public static string HasThisOne(string name) => name + " starts this one now. Save changes only how it follows.";

    /// <summary>
    /// That picker's note for another program: what goes with it (<see cref="OptionNote"/>), and that Replace puts it in
    /// place of the one the copy starts now (<paramref name="current"/>, as the picker names it), which is kept.
    /// </summary>
    public static string SwitchNote(AppProgram program, string current)
    {
        ArgumentNullException.ThrowIfNull(program);
        var replace = "Replace puts it in place of " + current + "; Restore previous version puts that one back.";
        return OptionNote(program) is { Length: > 0 } with ? with + " " + replace : replace;
    }

    /// <summary>
    /// A result's detail with the readme or other text files left out of the program's files after it
    /// (<see cref="AppProgram.LeftOut"/>), as Loadout Bay can't write their names; the detail as it is when none was.
    /// </summary>
    public static string WithLeftOut(string detail, AppProgram? program)
    {
        ArgumentNullException.ThrowIfNull(detail);
        if (program is not { LeftOut: { Count: > 0 } left })
        {
            return detail;
        }

        // Said to be text files, so nobody takes one for a file the program needs.
        var names = left.Count == 1 ? left[0] : string.Join(", ", left.Take(left.Count - 1)) + " and " + left[^1];
        var said = names + (left.Count == 1
            ? ", a text file, was left out, as Loadout Bay can't write its name."
            : ", text files, were left out, as Loadout Bay can't write their names.");
        return detail.Length == 0 ? said : detail + " " + said;
    }

    /// <summary>
    /// The link dialog's note when GitHub couldn't be read for a reason that may pass (<see cref="GitHubDownloadException"/>,
    /// not <see cref="GitHubNotFoundException"/>): Next stays on, so the same link can be tried again. GitHub not
    /// answering says so; any other reason, as a rate limit, in its own words.
    /// </summary>
    public static string CouldntRead(GitHubDownloadException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.InnerException is HttpRequestException or TaskCanceledException
            ? "GitHub didn't answer. Check that this PC is online, then press Next to try again."
            : error.Message;
    }

    /// <summary>
    /// The update's error when none of the release's programs can take the copy's program's place, each coming with a
    /// file of its name (<see cref="Clash"/>): nothing is asked, and Versions… can put the release beside it.
    /// </summary>
    public static string NoneCanReplace(string name, string elfName, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        return "None of the programs in GitHub's " + VersionOf(release) + " can take " + elfName + "'s place. Versions… can put it beside " + name + " as a separate app." + NothingChanged;
    }

    /// <summary>A program in the picker: "OPNPS2LD.ELF · 1.3 MB, in OPNPS2LD.7z", or a bare ELF's name and size.</summary>
    public static string Option(AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return program.Name + " · " + AppsPage.Size(program.Elf.Length) + (program.Path.Length > 0 ? ", in " + program.Source : string.Empty);
    }

    /// <summary>
    /// The picker's options, one per program: as <see cref="Option"/> names it, but a program in an archive's folders by
    /// its path below the folders all of that archive's programs share, so PS2BBL's <c>PS2_HDD/PS2BBL.ELF</c> and
    /// <c>PS2/PS2BBL.ELF</c> stay apart.
    /// </summary>
    public static IReadOnlyList<string> Options(IReadOnlyList<AppProgram> programs)
    {
        ArgumentNullException.ThrowIfNull(programs);
        // All from the one file chosen, or the one release file: its name would only repeat on every line.
        var oneFile = programs.Select(program => program.Source).Distinct(StringComparer.Ordinal).Count() == 1;
        return [.. programs.Select(program =>
        {
            if (program.Path.Length == 0)
            {
                return Option(program);
            }

            var shared = SharedFolders(programs.Where(other => other.Path.Length > 0 && string.Equals(other.Source, program.Source, StringComparison.Ordinal)));
            return program.Path[shared.Length..] + " · " + AppsPage.Size(program.Elf.Length) + (oneFile ? string.Empty : ", in " + program.Source);
        })];
    }

    /// <summary>The program picker's title for an update whose program Loadout can't find by itself.</summary>
    public static string UpdatePickTitle(string name) => "Update " + name;

    /// <summary>
    /// The program picker's body for an update (§9 rule 4) when Loadout can't tell which of the release's programs takes
    /// the place of the one on the PS2: the question first, then the versions.
    /// </summary>
    public static string UpdatePickBody(PsApp app, KnownApp known, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(release);
        return "Choose the program that replaces " + app.Boot + ". GitHub's " + VersionOf(release) + " has several"
            + (app.KnownBy == AppKnownBy.Hash && app.Version is { } version ? "; the PS2 has " + AppsPage.VersionPhrase(known, version) : string.Empty) + ":";
    }

    /// <summary>
    /// Why the program can't take the place of <paramref name="name"/>'s program on the PS2, named <paramref name="elfName"/>:
    /// a file of that name comes with it, as PS2BBL's <c>PS2BBL.ELF</c> beside its <c>COMPRESSED_PS2BBL.ELF</c>; null
    /// when none does.
    /// </summary>
    public static string? Clash(AppProgram program, string elfName, string name)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(elfName);
        return program.Files.Any(file => file.RelativePath.Equals(elfName, StringComparison.OrdinalIgnoreCase))
            ? "This program can't replace " + name + "'s " + elfName + ", because a file of that name comes with it."
            : null;
    }

    /// <summary>The error dialog for an archive larger than Loadout opens (<see cref="AppArchives.MaxUnpackedBytes"/>), not read.</summary>
    public static (string Title, string Body) ArchiveTooBig(string file, long bytes) =>
        (file + " is too big for an app",
            "It's " + AppsPage.Size(bytes) + ", and Loadout opens archives of up to " + AppsPage.Size(AppArchives.MaxUnpackedBytes) + ". Unpack it on this PC, " + AddItsFolder);

    /// <summary>
    /// Versions… or Choose a version… for a followed project found to publish only rolling builds, or wLaunchELF
    /// (<see cref="AppVersions.HasChoice(KnownApp, AppReleaseList?)"/>): there is nothing to choose, and what gets the
    /// newest, Update… when a copy is on the PS2 (<paramref name="onPs2"/>), else Install under MORE APPS.
    /// </summary>
    public static (string Headline, string Detail) NoChoice(string name, bool onPs2) =>
        (name + " has no versions to choose",
            "Its project publishes only its newest builds, and GitHub keeps no older ones" + (onPs2 ? ", so Update… only ever offers the newest." : ". Install under MORE APPS gets the newest."));

    /// <summary>
    /// The name dialog's body for a file or a folder with several programs: its picker, above the name, starts on the
    /// one most likely meant (<see cref="InPickerOrder"/>).
    /// </summary>
    public static string HoldsSeveral(string source, int count) =>
        source + " has " + count.ToString("N0", CultureInfo.CurrentCulture) + " PS2 programs. Choose the one to add (" + NotSure + ") and the name OPL's Apps tab shows it under:";

    /// <summary>
    /// A name for an app from this PC that no app on the PS2 has, as the version dialog's: <paramref name="name"/> while
    /// typing it would give no note (<see cref="AppsPage.NameCheck"/>), else with a number after it: "PS2BBL (2)". Typing
    /// a taken name still replaces that app, after its note.
    /// </summary>
    public static string FreeName(IReadOnlyList<PsApp> apps, string name)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(name);
        var trimmed = name.Trim();
        return new[] { trimmed }
            .Concat(Enumerable.Range(2, apps.Count + 1).Select(n => Numbered(trimmed, n)))
            .FirstOrDefault(each => AppsPage.NameCheck(apps, each) is { CanConfirm: true, ConfirmLabel: null })
            ?? trimmed;
    }

    // What a copy of a project Loadout stopped following does from then on, wherever it is.
    private const string CopyStays = "A copy already on a PS2 stays there, and its Update… or Versions… works as before.";

    /// <summary>
    /// The result of Stop following, by the copies of the project among the apps on this PS2 (<paramref name="apps"/>)
    /// and the way each follows (<see cref="AppsPage.FollowOf"/>, its own <c>loadout.cfg</c>'s): one that follows its
    /// releases still does, so only MORE APPS stops offering it; one kept on a release stays on it, in the words of
    /// its row (<see cref="AppsPage.KeptOn"/>), and Versions… changes it, as Update… offers it nothing; with no copy
    /// here, what a copy on another PS2 does.
    /// </summary>
    public static (string Headline, string Detail) StoppedFollowing(KnownApp app, IReadOnlyList<PsApp> apps)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(apps);
        var copies = apps
            .Where(copy => !copy.IsRemoved && copy.Known is { } its && AppsPage.SameProject(its, app))
            .Select(copy => (Copy: copy, Mode: AppsPage.FollowOf(copy)))
            .Where(each => each.Mode is not null)
            .ToList();
        if (copies.Count == 0)
        {
            return ("Loadout no longer follows " + app.Name, "MORE APPS doesn't offer it any more. " + CopyStays);
        }

        const string NotBack = "Loadout won't add it back when it reads a PS2. ";
        var here = app.Name + " on this PS2 ";
        return ("MORE APPS no longer offers " + app.Name,
            copies.All(each => each.Mode!.Way == FollowWay.Keep)
                ? NotBack + here + "stays on " + AppsPage.KeptOn(copies[0].Copy, copies[0].Mode!) + "; Versions… changes it."
                : NotBack + here + "still follows its releases, so Update… still works for it.");
    }

    /// <summary>
    /// True when an app from this PC can't go whatever name is typed: the name is one that can be used, and a file
    /// that comes with the program has a name Loadout Bay can't write (<see cref="FromThisPc"/>'s note with the way
    /// round it). The name dialog then starts on Cancel, not on a name that can't help.
    /// </summary>
    public static bool FileStops(IReadOnlyList<PsApp> apps, string title, AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(program);
        if (!AppsPage.NameCheck(apps, title).CanConfirm)
        {
            return false;
        }

        var target = AppInstaller.FromFileTarget(apps, title);
        var written = AppInstaller.ElfNameFor(target, AppPrograms.NameOnPs2(program));
        return Clash(program, written, target?.Title ?? title.Trim()) is null && AppPrograms.Unwritable(program, written) is not null;
    }

    /// <summary>
    /// The result of an update whose download holds the program already on the PS2, as when a project's archive is built
    /// again with no change: the program isn't sent, and only the copy's <c>loadout.cfg</c> names the new release, so
    /// its row is up to date from then on.
    /// </summary>
    public static (string Headline, string Detail) SameProgram(string name, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        return (name + " is up to date", "GitHub's " + VersionOf(release) + " holds the very program the PS2 has, so there was nothing to update.");
    }

    /// <summary>
    /// The picker's note for the program chosen: what goes with it, by name ("Also copies 1 file it needs:
    /// lang/German.lng (0.4 MB)."), and the owner's note when GitHub gives no SHA-256 for its file.
    /// </summary>
    public static string OptionNote(AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var with = AlsoCopies(program);
        return string.Join(" ", new[] { with, program.Unchecked ? NoChecksum : string.Empty }.Where(text => text.Length > 0));
    }

    /// <summary>The result of an app added from GitHub: where to find it, and that Update… gets newer releases, or for a kept one that Versions… changes it.</summary>
    public static (string Headline, string Detail) Added(string name, FollowMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return (name + " is on the PS2", "Find it in OPL's Apps tab. " + (mode.Way == FollowWay.Keep ? "Versions… changes it." : "Update… gets newer releases from GitHub."));
    }

    /// <summary>The error when a download isn't the file GitHub gives: its SHA-256 or its size.</summary>
    public static (string Headline, string Detail) CheckFailed(GitHubFileCheckException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.BySize
            ? (error.FileName + " didn't download whole", "Its size isn't the one GitHub gives. Try again." + NothingChanged)
            : (error.FileName + " didn't match GitHub's SHA-256", "The download was damaged on the way. Try again." + NothingChanged);
    }

    /// <summary>
    /// What the name dialog of an app from this PC (From a file…, From a folder…) says as the name is typed, checked
    /// against the apps read last: the name's own note (<see cref="AppsPage.NameCheck"/>: taken, with Replace; Loadout
    /// Bay's; a launcher's app's); else, for the program written under the name it takes there
    /// (<see cref="AppInstaller.ElfNameFor"/> with <see cref="AppPrograms.NameOnPs2"/>), why it can't go
    /// (<see cref="Clash"/>, a name Loadout Bay can't write, with the way round it for an archive or a
    /// <paramref name="folder"/>), with Add off; else, when the picker shows (<paramref name="several"/>), what goes with
    /// the program chosen.
    /// </summary>
    public static (string Note, bool Warns, bool CanConfirm, string? ConfirmLabel) FromThisPc(IReadOnlyList<PsApp> apps, string title, AppProgram program, bool several, bool folder = false)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(program);
        var (note, warns, can, label) = AppsPage.NameCheck(apps, title);
        if (!can)
        {
            return (note, warns, false, label);
        }

        // The app it goes in place of is found as the plan finds it, so the name checked is the name written.
        var target = AppInstaller.FromFileTarget(apps, title);
        var written = AppInstaller.ElfNameFor(target, AppPrograms.NameOnPs2(program));
        if (Clash(program, written, target?.Title ?? title.Trim()) is { } clash)
        {
            return (clash + " Choose another name to add it beside.", true, false, label);
        }

        if (AppPrograms.Unwritable(program, written) is { } path)
        {
            // The name, why, and the way round: the file renamed on this PC.
            var what = path == written ? path : path + ", a file that comes with " + program.Name + ",";
            var why = path.Split('/').All(BayWire.IsPathName)
                ? " is longer than Loadout Bay writes (a name goes up to " + BayWire.PathWriteNameMaxBytes + " characters)."
                : " has a character Loadout Bay doesn't write (only letters, digits, spaces and _ . - + ( ) go).";
            var way = folder
                ? " Rename that file in the folder, then choose " + FromFolder + " again."
                : " Unpack the archive on this PC, rename that file, " + AddItsFolder;
            return (what + why + way, true, false, label);
        }

        return note.Length > 0 || !several ? (note, warns, true, label) : (OptionNote(program), false, true, label);
    }

    /// <summary>
    /// The error dialog when a name in the app Loadout Bay can't write stops the add before anything is sent
    /// (<see cref="AppPrograms.Unwritable"/>), the program checked under the name it is written (<paramref name="elfName"/>,
    /// its own when not given); null when it can write them all.
    /// </summary>
    public static (string Title, string Body)? CantWrite(AppProgram program, string? elfName = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (AppPrograms.Unwritable(program, elfName) is not { } path)
        {
            return null;
        }

        return path.Split('/').All(BayWire.IsPathName)
            ? ("Loadout Bay can't write this name", path + " is longer than Loadout Bay writes: a name goes up to " + BayWire.PathWriteNameMaxBytes + " characters.")
            : ("Loadout Bay can't write this name", path + " has a character Loadout Bay doesn't write. Only letters, digits, spaces and _ . - + ( ) go.");
    }

    /// <summary>
    /// The name dialog's body for an app from a file or a folder: "OPNPS2LD-v1.1.0.zip: OPNPS2LD.ELF with 12 more files
    /// (3.1 MB). OPL's Apps tab will list it under this name:", or with nothing beside it, the program's size.
    /// </summary>
    public static string Holds(string source, AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return source + ": " + program.Name + (program.MoreFiles == 0 ? ", " + AppsPage.Size(program.Elf.Length) : " with " + MoreFiles(program)) + ". OPL's Apps tab will list it under this name:";
    }

    /// <summary>The error dialog for an archive with no PS2 program in it.</summary>
    public static (string Title, string Body) NoProgramInArchive(string file) =>
        ("This archive holds no PS2 program", file + " has no PS2 program (" + AppArchives.ProgramExtension + ") in it. Choose another file.");

    /// <summary>The error dialog for an archive Loadout can't open (<see cref="AppArchiveException"/>): damaged, encrypted, or a kind it doesn't unpack.</summary>
    public static (string Title, string Body) CantOpen(string file) =>
        (file + " couldn't be opened", "Loadout can't unpack this archive. Unpack it on this PC, " + AddItsFolder);

    /// <summary>The error dialog for an archive of a kind Loadout doesn't open (<see cref="AppArchives.IsOtherArchive"/>), such as a .rar.</summary>
    public static (string Title, string Body) OtherArchive(string file) =>
        (file + " couldn't be opened",
            "Loadout opens " + string.Join(" and ", AppArchives.Extensions) + " archives only. Unpack this one on this PC, then add its folder with " + FromFolder + " in the Add an app menu.");

    /// <summary>The error dialog for a folder with no PS2 program in it or in its folders.</summary>
    public static (string Title, string Body) NoProgramInFolder(string folder) =>
        ("No PS2 program in this folder", folder + " and the folders in it hold no PS2 program (" + AppArchives.ProgramExtension + "). Choose the folder you unpacked the app into.");

    /// <summary>
    /// The error dialog for a folder too big for an app (<see cref="AppFolder.TooBig"/>), by the reason that applies:
    /// more files than an app's folder holds, else more bytes than OPL's partition has free, else than an app's folder holds.
    /// </summary>
    public static (string Title, string Body) FolderTooBig(AppFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        const string ItsOwn = " Choose the folder of the app itself.";
        var why = folder.FileCount > AppArchives.MaxFiles
            ? "It holds " + folder.FileCount.ToString("N0", CultureInfo.CurrentCulture) + " files; an app's folder can hold up to " + AppArchives.MaxFiles.ToString("N0", CultureInfo.CurrentCulture) + "."
            : folder.Free < AppPrograms.MaxFolderBytes
                ? "It holds " + AppsPage.Sizes(folder.Bytes, folder.Free).First + ", and OPL's partition has " + AppsPage.Sizes(folder.Bytes, folder.Free).Second + " free."
                : "It holds " + AppsPage.Size(folder.Bytes) + ", and an app's folder can hold up to " + AppsPage.Size(AppPrograms.MaxFolderBytes) + ".";
        return (folder.Name + " is too big for an app", why + ItsOwn);
    }

    /// <summary>An archive's app's first name: the archive's name without its extension or a trailing version, as <c>OPNPS2LD-v1.1.0.7z</c> is <c>OPNPS2LD</c>.</summary>
    public static string NameForArchive(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = FollowedApps.WithoutVersion(Path.GetFileNameWithoutExtension(path));
        return name.Length > AppTitleConfig.TitleMaxLength ? name[..AppTitleConfig.TitleMaxLength].Trim() : name;
    }

    /// <summary>The question before Loadout stops following a GitHub project: it only forgets it on this PC.</summary>
    public static AppsQuestion StopFollowing(KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return new AppsQuestion(
            "Stop following " + app.Name + "?",
            "MORE APPS stops offering it on every PS2, and Loadout won't add it back when it reads one. " + CopyStays,
            [],
            "Stop following",
            Warn: false);
    }

    /// <summary>The log line when a copy's <c>loadout.cfg</c> taught this PC a project to follow.</summary>
    public static string Learned(FollowedApp app, PsApp copy)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(copy);
        return "Loadout follows " + app.Repository + " now, as " + app.Name + ": " + copy.Path + "/" + AppFollow.FileName + " names it.";
    }

    // "Also copies 1 file it needs: lang/German.lng (0.4 MB).", the files by their paths from the app's folder, two and
    // "2 more" beyond three; empty with none.
    private static string AlsoCopies(AppProgram program)
    {
        var paths = program.Files.Select(file => file.RelativePath).ToList();
        if (paths.Count == 0)
        {
            return string.Empty;
        }

        var named = paths.Count switch
        {
            1 => paths[0],
            <= 3 => string.Join(", ", paths.Take(paths.Count - 1)) + " and " + paths[^1],
            _ => string.Join(", ", paths.Take(2)) + " and " + (paths.Count - 2).ToString("N0", CultureInfo.CurrentCulture) + " more",
        };
        return "Also copies " + (paths.Count == 1 ? "1 file" : paths.Count.ToString("N0", CultureInfo.CurrentCulture) + " files") + " it needs: "
            + named + " (" + AppsPage.Size(program.MoreBytes) + ").";
    }

    // "3 more files (1.1 MB)", "1 more file (0.1 MB)".
    private static string MoreFiles(AppProgram program) =>
        program.MoreFiles.ToString("N0", CultureInfo.CurrentCulture) + (program.MoreFiles == 1 ? " more file (" : " more files (") + AppsPage.Size(program.MoreBytes) + ")";

    // The folders at the top of every path, with their '/': "PS2BBL[11-02-2026]-[d2e81fa]/" for PS2BBL's programs; a
    // program's own name is never part of them.
    private static string SharedFolders(IEnumerable<AppProgram> programs)
    {
        var folders = programs.Select(program => program.Path.Split('/')[..^1]).ToList();
        var count = 0;
        while (folders.Count > 0 && folders.All(parts => parts.Length > count && parts[count] == folders[0][count]))
        {
            count++;
        }

        return folders.Count == 0 ? string.Empty : string.Concat(folders[0].Take(count).Select(part => part + "/"));
    }

    // "PS2BBL (2)", cut so that it stays a title OPL can show.
    private static string Numbered(string name, int n)
    {
        var suffix = " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
        var room = AppTitleConfig.TitleMaxLength - suffix.Length;
        return (name.Length > room ? name[..room].TrimEnd() : name) + suffix;
    }

    // A program meant for the hard disk: a folder of its path says HDD.
    private static bool ForHardDisk(AppProgram program) =>
        program.Path.Split('/')[..^1].Any(folder => folder.Contains("HDD", StringComparison.OrdinalIgnoreCase));

    // A name that says it is a variant: compressed, a KELF, or an installer.
    private static bool Marked(string name) =>
        name.Contains("COMPRESSED", StringComparison.OrdinalIgnoreCase)
        || name.Contains("KELF", StringComparison.OrdinalIgnoreCase)
        || name.Contains("INSTALL", StringComparison.OrdinalIgnoreCase);

    // A repository's name without its owner.
    private static string Name(string repository) => repository[(repository.IndexOf('/') + 1)..];

    // A release in a sentence: its version, or a rolling build's "build of 11 Feb 2026", or of a project with several,
    // its name and day, "Latest development build · 11 Feb 2026", as the version dialog lists it.
    private static string VersionOf(ListedRelease release)
    {
        var day = release.Published.UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return !release.IsRolling ? release.Version : release.BuildName.Length > 0 ? release.BuildName + " · " + day : "build of " + day;
    }
}
