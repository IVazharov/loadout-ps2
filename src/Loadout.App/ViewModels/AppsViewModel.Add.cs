using System.IO;
using System.Windows.Input;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Updates;

namespace Loadout.App;

/// <summary>
/// The Apps page's "Add an app ▾" (§6–§9 of the versions design): From GitHub… (a project's link, its releases, the
/// version dialog, then the program in the release), From a file… (a PS2 program, or a zip or 7z holding one) and From
/// a folder…; the program a followed GitHub project's release holds, for its Install and Update…; and MORE APPS' Stop
/// following. <see cref="AddApp"/> holds the words.
/// </summary>
public sealed partial class AppsViewModel
{
    // The longest link the link dialog takes: a project's address with a release's tag after it fits.
    private const int LinkMaxLength = 300;

    public ICommand AddFromGitHubCommand { get; }

    public ICommand AddFromFileCommand { get; }

    public ICommand AddFromFolderCommand { get; }

    // --- From GitHub… ---

    // The link, the project's releases, the version dialog, the program and the send. A link GitHub can't serve brings
    // the link dialog back with the link in it and why, Next off until it changes, or on when the same link may work
    // again, as when GitHub didn't answer; a release with no PS2 program Loadout can use brings the version dialog back
    // on another release. A link to an app Loadout knows opens that app's own versions. The project is followed once
    // its app is on the PS2.
    private async Task AddFromGitHubAsync()
    {
        await MenuClosedAsync();
        if (!CanStart(out var host) || _read is not { } read)
        {
            return;
        }

        var followed = Scene(read).Followed;
        // A GitHub project's address copied just before starts the box, selected, so typing replaces it.
        var start = GitHubLink.FromClipboard(ClipboardText());
        var refused = (Link: (string?)null, Note: string.Empty, Retry: false);
        while (true)
        {
            var failed = refused;
            var link = _askText(new Question(
                AddApp.LinkTitle,
                AddApp.LinkBody,
                "_" + AddApp.LinkConfirm,
                "_Cancel",
                Text: new QuestionText(AddApp.LinkField, start, LinkMaxLength)
                {
                    Check = text =>
                    {
                        // The link GitHub couldn't serve says why, in amber, Next off until the link changes, unless the
                        // same link may work again.
                        if (failed.Link is not null && string.Equals(text.Trim(), failed.Link, StringComparison.Ordinal))
                        {
                            return new QuestionTextView(failed.Note, true, failed.Retry, null);
                        }

                        var check = GitHubLink.Check(text, followed);
                        return new QuestionTextView(check.Note, check.Warns, check.Repository is not null, null);
                    },
                }));
            var checkedLink = GitHubLink.Check(link, followed);
            if (link is null || checkedLink.Repository is not { } repository)
            {
                return;
            }

            if (checkedLink.Known is { } known)
            {
                await KnownVersionsAsync(known);
                return;
            }

            var (list, why, retry) = await ReadProjectAsync(repository);
            if (list is not null)
            {
                await InstallFromGitHubAsync(host, link, repository, list);
                return;
            }

            if (why is null)
            {
                return;
            }

            (start, refused) = (link, (link.Trim(), why, retry));
        }
    }

    // Next on a link to an app Loadout knows: its own version dialog, as Versions… on its row opens it while a copy of
    // it is on the PS2 with a choice of version, else as Choose a version… under MORE APPS does. An app with no
    // versions to choose, as wLaunchELF, says so, its row selected while a copy is on the PS2, so Update… is in view.
    private async Task KnownVersionsAsync(KnownApp known)
    {
        var copies = Apps.Where(row => row is { App: { IsRemoved: false, Known: { } its } } && AppsPage.SameProject(its, known)).ToList();
        if (copies.FirstOrDefault(row => row.CanChangeVersion) is { App: { Known: { } own } copy } there)
        {
            SelectedApp = there;
            await ChoiceAsync(own, copy, ask: true);
        }
        else
        {
            if (copies.FirstOrDefault() is { } shown)
            {
                SelectedApp = shown;
            }

            await ChoiceAsync(known, null, ask: true);
        }
    }

    // A project's releases for From GitHub…, read away from the window with Cancel: the list when it has a release
    // Loadout can use; else null and the link dialog's note saying why, and whether the same link may work again (GitHub
    // didn't answer, or limits requests for now); no note when Cancel stopped it, or a failure the status reports.
    private async Task<(AppReleaseList? List, string? Why, bool Retry)> ReadProjectAsync(string repository)
    {
        using var work = Begin(PageWork.Reads);
        string? why;
        var retry = false;
        try
        {
            Status = PageStatus.Busy(AddApp.Reading(repository), "Nothing on the PS2 changes until Loadout sends it.");
            // Not kept for the rows: they read the releases for the app the copy becomes.
            var list = await _source.Releases(FollowedApps.ForProject(repository), work.Token);
            why = list.Releases.Count == 0 ? AddApp.NoReleases(repository)
                : !list.Releases.Any(release => release.Usable is not null) ? AddApp.NothingUsable(repository)
                : null;
            if (why is null)
            {
                return (list, null, false);
            }
        }
        catch (GitHubNotFoundException)
        {
            why = AddApp.NotFound;
        }
        catch (GitHubDownloadException ex)
        {
            (why, retry) = (AddApp.CouldntRead(ex), true);
        }
        catch (OperationCanceledException)
        {
            return (null, null, false);
        }
        catch (Exception ex) when (Reported(ex))
        {
            // Any other failure the page reports, in its status as before.
            var title = FollowedApps.ForProject(repository).Title;
            Status = Failure(ex, title + " wasn't installed", new AppChanges(title));
            _log.Add(AddApp.FromGitHub + " " + repository + ": " + ex.Message);
            return (null, null, false);
        }
        finally
        {
            End();
        }

        _log.Add(AddApp.FromGitHub + " " + repository + ": " + why);
        return (null, why, retry);
    }

    // The version dialog for a project's releases, then the program and the send; a release tried in vain (no PS2
    // program, or one with a name Loadout Bay can't write) brings the dialog back with it greyed, on another release.
    private async Task InstallFromGitHubAsync(string host, string link, string repository, AppReleaseList list)
    {
        if (_read is not { } read)
        {
            return;
        }

        // A link to a release's page starts the dialog on that release, and its file is the app's when it is known. The
        // app starts with its short name when its releases' files share one, as PS2BBL, else its project's.
        var tag = GitHubLink.Tag(link);
        var app = FollowedApps.ForLink(repository, list, tag);
        var run = new Run(new AppChanges(app.Title), app.Title + " wasn't installed");
        using var work = Begin(PageWork.Changes(app.Title));
        try
        {
            var setup = new VersionChoiceSetup(app, list, read.Apps) { Tag = tag };
            // The dialog stands for itself: what the page showed before stays behind it, or why the release chosen
            // last had nothing Loadout could use, for after it closes.
            Status = _before;
            while (_chooseVersion(setup) is { } pick && AppVersionChoice.Target(setup, pick) is { } chosen && AppVersionChoice.Mode(setup, pick) is { } way)
            {
                var title = pick.Name.Trim();
                (run.NoProgram, run.Unwritable) = (false, false);
                await InstallCopyAsync(host, For(app, chosen), way, title, AppInstaller.FolderFor(title), run, work.Token);
                if (!run.NoProgram)
                {
                    return;
                }

                setup = AppVersionChoice.Tried(setup, chosen, run.Unwritable);
            }
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, run.Headline, run.Changes, run.Update);
        }
        finally
        {
            await FinishAsync(run);
        }
    }

    // The clipboard's text, or nothing when it holds none or can't be read now.
    private static string? ClipboardText()
    {
        try
        {
            return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    // --- A followed project's program ---

    // The program a followed project's release holds, downloaded and checked: for a copy, the one at the place of its
    // own (the file of the same name but for its numbers, as its loadout.cfg names it), else the only one; else the user
    // picks one, the picker starting on the one most likely meant (AddApp.InPickerOrder). In a copy's place, a program
    // that comes with a file named like the copy's program can't take its place, and isn't offered: when one is left it
    // is taken, and when none is, the status says so. Null when none was found (the status says so, and From GitHub…
    // asks for another release) or the pick was cancelled.
    private async Task<(AppProgram Program, bool Picked)?> ProgramAsync(ListedRelease release, PsApp? copy, string name, Run run, CancellationToken cancellationToken)
    {
        var known = release.Usable!.App;
        var file = copy is null ? known.AssetPattern : FollowedApps.FileOf(copy);
        var program = copy?.Follow?.Program is { Length: > 0 } own ? own : known.Program;
        Status = PageStatus.Busy(AddApp.Looking(known.Repository, release), "Nothing on the PS2 changes until Loadout sends it.");
        var found = await _source.Programs(release, file.Length > 0 ? file : null, program.Length > 0 ? program : null, cancellationToken);
        if (found.Programs.Count == 0)
        {
            var (headline, detail) = AddApp.NoProgram(known.Repository, release);
            Status = PageStatus.Error(headline, detail);
            run.NoProgram = true;
            return null;
        }

        // The name each program is written under, as the plan writes it: a new copy's own, or in a copy's place, the
        // name of its program. A name Loadout Bay can't write among its files keeps it from going.
        string? WhyNot(AppProgram each) => AddApp.CantWrite(each, AddApp.WrittenName(copy, known, each))?.Body;

        IReadOnlyList<AppProgram> programs = copy is null
            ? found.Programs
            : [.. found.Programs.Where(each => AddApp.Clash(each, AddApp.WrittenName(copy, known, each), name) is null)];
        if (found.Chosen is null && programs.Count == 0 && copy is not null)
        {
            Status = PageStatus.Error(run.Headline, AddApp.NoneCanReplace(name, AddApp.WrittenName(copy, known, found.Programs[0]), release));
            return null;
        }

        if ((found.Chosen ?? (programs.Count == 1 ? programs[0] : null)) is { } chosen)
        {
            if (AddApp.CantWrite(chosen, AddApp.WrittenName(copy, known, chosen)) is { } cant)
            {
                // Nothing was sent; From GitHub… asks for another release.
                Status = _before;
                ShowError(cant.Title, cant.Body);
                (run.NoProgram, run.Unwritable) = (true, true);
                return null;
            }

            return (chosen, false);
        }

        var ordered = AddApp.InPickerOrder(programs);
        QuestionView Show(int index)
        {
            var why = WhyNot(ordered[index]);
            return new QuestionView([], why ?? AddApp.OptionNote(ordered[index]), why is not null, why is null);
        }

        // The question stands for itself: what the page showed before stays behind it. It starts on the program most
        // likely meant, else the first that can go.
        Status = _before;
        var first = WhyNot(ordered[0]) is null ? 0 : Math.Max(0, ordered.ToList().FindIndex(each => WhyNot(each) is null));
        var picked = _choose(new Question(
            copy is null ? AddApp.PickTitle(name) : AddApp.UpdatePickTitle(name),
            copy is null ? AddApp.PickBody(release, ordered.Count) : AddApp.UpdatePickBody(copy, known, release),
            copy is null ? "_Install" : "_Update",
            "_Cancel",
            Picker: new QuestionPicker("Program", AddApp.Options(ordered), first, Show)));
        return picked is { } index ? (ordered[index], true) : null;
    }

    // Versions… → In place with the release a followed copy has, when that release holds several PS2 programs that can
    // take its program's place: the picker, on the copy's own program. Another one goes in its place, the old one kept;
    // true when that ran, or the pick was cancelled. False when there is nothing to choose, the release's files can't
    // be had now (offline, a rate limit, a damaged download) or the copy's own program isn't among them, or it was
    // kept: then only how it follows changes (Save).
    private async Task<bool> SwitchProgramAsync(
        string host, Snapshot read, PsApp copy, ListedRelease release, FollowMode mode, AppReleaseList list, Run run, CancellationToken cancellationToken)
    {
        if (release.Files.Count == 1 && AppArchives.IsProgram(release.Files[0].Name))
        {
            return false;
        }

        var known = release.Usable!.App;
        var name = AppsPage.AppName(copy, read.Apps);
        Status = PageStatus.Busy(AddApp.Looking(known.Repository, release), "Nothing on the PS2 changes until Loadout sends it.");
        ReleaseProgramsFound found;
        try
        {
            found = await _source.Programs(release, null, null, cancellationToken);
        }
        catch (GitHubDownloadException ex)
        {
            // Save needs nothing from GitHub: only how the copy follows changes.
            _log.Add(name + "'s other programs in GitHub's release couldn't be looked at (" + ex.Message + "), so only how it follows changes.");
            return false;
        }

        var fits = found.Programs.Where(each => AddApp.Clash(each, AddApp.WrittenName(copy, known, each), name) is null).ToList();
        var current = fits.FirstOrDefault(each => string.Equals(each.Sha256, copy.Sha256, StringComparison.OrdinalIgnoreCase))
            ?? fits.FirstOrDefault(each => string.Equals(each.Path, copy.Follow?.Program, StringComparison.Ordinal));
        if (fits.Count < 2 || current is null)
        {
            return false;
        }

        IReadOnlyList<AppProgram> ordered = [current, .. fits.Where(each => !ReferenceEquals(each, current))];
        var options = AddApp.Options(ordered);
        QuestionView Show(int index)
        {
            var each = ordered[index];
            if (ReferenceEquals(each, current))
            {
                return new QuestionView([], AddApp.HasThisOne(name), false, true, "_Save");
            }

            var why = AddApp.CantWrite(each, AddApp.WrittenName(copy, known, each))?.Body;
            return new QuestionView([], why ?? AddApp.SwitchNote(each, ProgramOf(options[0])), why is not null, why is null, "_Replace");
        }

        // The question stands for itself: what the page showed before stays behind it.
        Status = _before;
        if (_choose(new Question(
            AddApp.SwitchTitle(name),
            AddApp.SwitchBody(name, release, ordered.Count),
            "_Save",
            "_Cancel",
            Picker: new QuestionPicker("Program", options, 0, Show))) is not { } index)
        {
            return true;
        }

        if (index == 0)
        {
            return false;
        }

        var picked = ordered[index];
        await ReplaceAsync(host, read, copy, release, mode, list, run, cancellationToken, fromDialog: true,
            ready: new Payload(picked.Elf, picked.Files, picked.Path) { Found = picked, Picked = true },
            switchedTo: ProgramOf(options[index]));
        return true;
    }

    // A picker's option without its size: "PS2_HDD/PS2BBL.ELF".
    private static string ProgramOf(string option) =>
        option.IndexOf(" · ", StringComparison.Ordinal) is var at and >= 0 ? option[..at] : option;

    // The page has read the PS2 and nothing runs: an action can start. With no address in Settings, the status says so.
    private bool CanStart(out string host)
    {
        host = _hostFor().Trim();
        if (!IsIdle || _read is null)
        {
            return false;
        }

        if (host.Length == 0)
        {
            Status = PageStatus.NoAddress;
            return false;
        }

        return !BayIsBusy();
    }

    // --- From a file… and From a folder… ---

    // A PS2 program, or a zip or 7z holding one, from this PC: the program (picked when there are several) and the
    // files beside it go into a folder named after the name given; a .elf alone goes as it did before. Every file can
    // be chosen: an archive of another kind, such as a .rar, says how to add it.
    private async Task AddFromFileAsync()
    {
        await MenuClosedAsync();
        if (!CanStart(out var host) || _read is not { } last)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add an app to the PS2",
            Filter = AppArchives.FileFilter,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var path = dialog.FileName;
        var file = Path.GetFileName(path);
        if (AppArchives.IsOtherArchive(file))
        {
            var (otherTitle, otherBody) = AddApp.OtherArchive(file);
            ShowError(otherTitle, otherBody);
            return;
        }

        if (!AppArchives.IsArchive(file))
        {
            await AddElfAsync(host, last, path);
            return;
        }

        long size;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error(file + " couldn't be read", ex.Message);
            return;
        }

        if (size > AppArchives.MaxUnpackedBytes)
        {
            var (title, body) = AddApp.ArchiveTooBig(file, size);
            ShowError(title, body);
            return;
        }

        // An archive is opened away from the window, which stays responsive and can cancel.
        IReadOnlyList<AppProgram>? programs;
        try
        {
            programs = await ReadOnThisPcAsync(
                "Looking for PS2 programs in " + file + "…",
                file,
                async cancellationToken => AppPrograms.In(file, await File.ReadAllBytesAsync(path, cancellationToken)));
        }
        catch (AppArchiveException)
        {
            var (title, body) = AddApp.CantOpen(file);
            ShowError(title, body);
            return;
        }

        if (programs is null)
        {
            return;
        }

        if (programs.Count == 0)
        {
            var (title, body) = AddApp.NoProgramInArchive(file);
            ShowError(title, body);
            return;
        }

        if (AskProgram(last, file, programs, AddApp.FreeName(last.Apps, AddApp.NameForArchive(path)), AddApp.Holds, folder: false) is { } chosen)
        {
            await AddProgramAsync(host, file, chosen.Program, chosen.Title);
        }
    }

    // A .elf from this PC, as Add from a file took it before: read only up to a PS2 program's size, its file's name
    // (or its folder's, for BOOT.ELF and such) its first name, unless an app has it.
    private async Task AddElfAsync(string host, Snapshot last, string path)
    {
        var file = Path.GetFileName(path);
        byte[] elf = [];
        try
        {
            // A PS2 program is a few MB at most; a larger file isn't read whole.
            if (new FileInfo(path).Length <= AppReleases.MaxElfBytes)
            {
                elf = await File.ReadAllBytesAsync(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error(file + " couldn't be read", ex.Message);
            return;
        }

        if (!PsElf.IsPs2Elf(elf))
        {
            ShowError("This isn't a PS2 program", file + " isn't made for the PS2. Choose another PS2 program.");
            return;
        }

        var program = new AppProgram(file, string.Empty, elf, []);
        if (AskProgram(last, file, [program], AddApp.FreeName(last.Apps, NameFor(path)), (source, _) => source + ", " + AppsPage.Size(elf.Length) + ". OPL's Apps tab will list it under this name:", folder: false) is { } chosen)
        {
            await AddProgramAsync(host, file, chosen.Program, chosen.Title);
        }
    }

    // A folder on this PC with the PS2 programs in it or in its folders, read away from the window, as an archive is
    // read: too big, or without a program, says so; else as From a file…, the folder chosen naming the app.
    private async Task AddFromFolderAsync()
    {
        await MenuClosedAsync();
        if (!CanStart(out var host) || _read is not { } last)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = AddApp.FolderDialogTitle };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var path = dialog.FolderName;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        var room = last.Info.OplFreeBytes;
        var folder = await ReadOnThisPcAsync("Reading " + name + "…", name, _ => Task.FromResult(AppPrograms.ReadFolder(path, room)));
        if (folder is null)
        {
            return;
        }

        if (folder.TooBig)
        {
            var (title, body) = AddApp.FolderTooBig(folder);
            ShowError(title, body);
            return;
        }

        if (folder.Programs.Count == 0)
        {
            var (title, body) = AddApp.NoProgramInFolder(folder.Name);
            ShowError(title, body);
            return;
        }

        var first = folder.Name.Length > AppTitleConfig.TitleMaxLength ? folder.Name[..AppTitleConfig.TitleMaxLength].Trim() : folder.Name;
        if (AskProgram(last, folder.Name, folder.Programs, AddApp.FreeName(last.Apps, first), AddApp.Holds, folder: true) is { } chosen)
        {
            await AddProgramAsync(host, folder.Name, chosen.Program, chosen.Title);
        }
    }

    // Reads a file or a folder on this PC away from the window, the page busy with Cancel meanwhile; null when it was
    // cancelled, or couldn't be read, which the status says. A read that Cancel left goes on to its end unseen.
    private async Task<T?> ReadOnThisPcAsync<T>(string busy, string what, Func<CancellationToken, Task<T>> read)
        where T : class
    {
        using var work = Begin(PageWork.Reads);
        try
        {
            Status = PageStatus.Busy(busy, "Nothing on the PS2 changes until Loadout sends it.");
            return await Task.Run(() => read(work.Token), work.Token).WaitAsync(work.Token);
        }
        catch (OperationCanceledException)
        {
            Status = _before;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error(what + " couldn't be read", ex.Message);
            return null;
        }
        finally
        {
            End();
        }
    }

    // The name dialog for a program from this PC, checked against the apps read last as it is typed (AddApp.FromThisPc:
    // a name Loadout Bay or a launcher's app uses, a program that can't go under the name it would be written, or a
    // name Loadout Bay can't write among its files can't be confirmed, with the way round it for an archive or a
    // folder, and one an app has makes the button Replace), with the program picker above the name when there are
    // several, starting on the one most likely meant (AddApp.InPickerOrder); then the program and the name, or null for
    // Cancel.
    private (AppProgram Program, string Title)? AskProgram(
        Snapshot last, string source, IReadOnlyList<AppProgram> found, string name, Func<string, AppProgram, string> holds, bool folder)
    {
        var programs = AddApp.InPickerOrder(found);
        var selected = 0;
        var typed = name;

        // The note shows one thing, for the name and the program chosen together.
        (string Note, bool Warns, bool Can, string? Label) Look() => AddApp.FromThisPc(last.Apps, typed, programs[selected], programs.Count > 1, folder);

        var text = new QuestionText("Name", name, AppTitleConfig.TitleMaxLength)
        {
            Check = value =>
            {
                typed = value;
                var (note, warns, can, label) = Look();
                return new QuestionTextView(note, warns, can, label is null ? null : "_" + label)
                {
                    // A file of the app that Loadout Bay can't write: no name changes that.
                    TextCantHelp = AddApp.FileStops(last.Apps, typed, programs[selected]),
                };
            },
        };
        string? title;
        AppProgram program;
        if (programs.Count == 1)
        {
            program = programs[0];
            title = _askText(new Question("Add an app to the PS2", holds(source, program), "_Add", "_Cancel", Text: text) { Over = Ps2Name() })?.Trim();
        }
        else
        {
            var answer = _answer(new Question(
                "Add an app to the PS2",
                AddApp.HoldsSeveral(source, programs.Count),
                "_Add",
                "_Cancel",
                Picker: new QuestionPicker("Program", AddApp.Options(programs), 0, index =>
                {
                    selected = index;
                    var (note, warns, can, _) = Look();
                    return new QuestionView([], note, warns, can && typed.Any(char.IsLetterOrDigit));
                }),
                Text: text,
                PickerFirst: true) { Over = Ps2Name() });
            program = answer is null ? programs[0] : programs[answer.Option];
            title = answer?.Text.Trim();
        }

        return title is null || !AppTitleConfig.IsTitle(title) ? null : (program, title);
    }

    // Puts a program from this PC and the files beside it on the PS2 under its name, planned again on the connection
    // that sends; with no loadout.cfg of its own, as Loadout follows no release of it.
    private async Task AddProgramAsync(string host, string source, AppProgram program, string title)
    {
        using var work = Begin(PageWork.Changes(title));
        var select = (string?)null;
        var touched = false;
        var changes = new AppChanges(title);
        try
        {
            Status = PageStatus.Busy("Adding " + title + " to the PS2…");
            var read = await ReadForPlanAsync(host, work.Token);
            if (!PlanFromFile(read, title, program, out var plan))
            {
                return;
            }

            if (!RoomFor(plan, read, title, changes))
            {
                return;
            }

            // The change is planned again on the connection that makes it.
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await ConnectToListedAsync(host, work.Token);
            var now = await ReadAsync(bay, host, work.Token);
            if (!PlanFromFile(now, title, program, out var final) || !SamePlace(plan, final))
            {
                Status = Status.Kind == StatusKind.Error ? Status : Changed(title + " wasn't added");
                return;
            }

            touched = true;
            if (await SendAsync(bay, final, plan.Fits ? [] : plan.BackupsThatWouldFit, now.Apps, new Payload(program.Elf, program.Files), title, title, title, confirmed: false, changes, work.Token))
            {
                Status = PageStatus.Ok(title + " is on the PS2", AddApp.WithLeftOut("Find it in OPL's Apps tab.", program));
                select = final.Folder;
                _log.Add(source + (program.Path.Length > 0 ? "'s " + program.Path : string.Empty) + " was put on the PS2 as " + title + ", in " + final.Path
                    + (program.MoreFiles > 0 ? ", with the " + program.MoreFiles + " files beside it." : ".")
                    + (program.LeftOut.Count > 0 ? " Left out, as Loadout Bay can't write their names: " + string.Join(", ", program.LeftOut) + "." : string.Empty));
            }
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, title + " wasn't added", changes);
        }
        finally
        {
            try
            {
                LogResult();
                if (touched)
                {
                    await ReadAgainAsync(select);
                }
            }
            finally
            {
                End();
            }
        }
    }

    // The plan for an app from this PC, or false with the status saying why it can't go where its name puts it, as the
    // PS2 is now: Loadout Bay's own folder, an app a launcher starts, or an app whose program's name comes with it.
    private bool PlanFromFile(Snapshot read, string title, AppProgram program, out AppInstallPlan plan)
    {
        plan = null!;
        if (AppsPage.NameCheck(read.Apps, title) is { CanConfirm: false, Note: var note })
        {
            Status = PageStatus.Error(title + " wasn't added", (note.Length > 0 ? note : "That name can't be used.") + " Nothing on the PS2 changed.");
            return false;
        }

        plan = AppInstaller.Plan(read.Apps, read.Info, null, title, program.Bytes, Scene(read).BayHasEntry, program.MoreFiles, elfName: AppPrograms.NameOnPs2(program));
        if (plan.Kind is AppPlanKind.NeedsBayEntry or AppPlanKind.Refused || plan.Class != BayPathClass.Free)
        {
            Status = PageStatus.Error(title + " wasn't added", "Your PS2 starts an app with this name from a menu. Choose another name. Nothing on the PS2 changed.");
            return false;
        }

        if (AddApp.Clash(program, plan.ElfName, AppInstaller.FromFileTarget(read.Apps, title)?.Title ?? title) is { } clash)
        {
            Status = PageStatus.Error(title + " wasn't added", clash + " Choose another name to add it beside. Nothing on the PS2 changed.");
            return false;
        }

        if (AddApp.CantWrite(program, plan.ElfName) is { } cant)
        {
            Status = PageStatus.Error(title + " wasn't added", cant.Body + " Nothing on the PS2 changed.");
            return false;
        }

        return true;
    }

    // The name a file's app gets at first: its file's name, or for BOOT.ELF and such, its folder's.
    private static string NameFor(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.ToUpperInvariant() is "BOOT" or "MAIN" or "START" or "LAUNCHER" or "APP" or "RUN" or "PS2" && Path.GetFileName(Path.GetDirectoryName(path)) is { Length: > 0 } folder)
        {
            name = folder;
        }

        return name.Length > AppTitleConfig.TitleMaxLength ? name[..AppTitleConfig.TitleMaxLength].Trim() : name;
    }

    // A menu item's command runs inside the menu's click: the menu closes first, so it doesn't stay open behind the
    // dialog the command opens.
    private static async Task MenuClosedAsync() => await Task.Yield();

    // An error dialog with OK: what the user chose can't be added, and nothing was sent.
    private void ShowError(string title, string body) => _confirm(new Question(title, body, string.Empty, "_OK", QuestionKind.Error));

    // --- Stop following ---

    // MORE APPS ▾ → Stop following…: forgets a followed GitHub project on this PC, after a question; the PS2 is left
    // as it is, and no PS2 teaches it again.
    private async Task StopFollowingAsync(KnownApp preset)
    {
        await MenuClosedAsync();
        if (!IsIdle || !_confirm(Ask(AddApp.StopFollowing(preset), destructive: false)))
        {
            return;
        }

        try
        {
            _followed.Stop(preset.Repository);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Status = PageStatus.Error("Loadout still follows " + preset.Name, ex.Message);
            return;
        }

        _followedApps = ListFollowed();
        // A copy on this PS2 that names the project goes on as its own loadout.cfg says: following, or kept.
        var (headline, detail) = AddApp.StoppedFollowing(preset, _read?.Apps ?? []);
        Status = PageStatus.Ok(headline, detail);
        _log.Add(headline + " (" + preset.Repository + ").");
        Rebuild();
    }
}
