using System.Globalization;
using System.Text.Json;
using Loadout.Bay;
using Loadout.Updates;

namespace Loadout.Apps;

public sealed class AddAppTests : IDisposable
{
    private const string Bbl = "israpps/PlayStation2-Basic-BootLoader";

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public AddAppTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    private static AppReleaseList Ps2bblList()
    {
        using var json = JsonDocument.Parse(AppFixtures.Release("ps2bbl-releases.json"));
        return AppVersions.List(Bbl, json.RootElement, FollowedApps.ForProject(Bbl));
    }

    [Fact]
    public void TheMenusItemsSayWhatEachWayInTakes()
    {
        Assert.Equal(("From GitHub…", "Paste a project's GitHub link. Loadout installs a release you choose and can update it later."), (AddApp.FromGitHub, AddApp.FromGitHubTip));
        Assert.Equal(("From a file…", "A PS2 program (.elf), or an archive holding one (.zip, .7z), from this PC."), (AddApp.FromFile, AddApp.FromFileTip));
        Assert.Equal(("From a folder…", "A folder on this PC with a PS2 program and the files it needs."), (AddApp.FromFolder, AddApp.FromFolderTip));
        Assert.Equal(("Add an app from GitHub", "Paste the address of the app's page on GitHub, such as https://github.com/owner/app.", "Link", "Next"), (AddApp.LinkTitle, AddApp.LinkBody, AddApp.LinkField, AddApp.LinkConfirm));
        Assert.Equal("Choose the app's folder", AddApp.FolderDialogTitle);
    }

    [Fact]
    public void ReadingAProjectSaysWhyItCantBeAddedInTheLinkDialog()
    {
        Assert.Equal("Reading israpps/PlayStation2-Basic-BootLoader's releases on GitHub…", AddApp.Reading(Bbl));
        // The link dialog comes back with the link in it and one of these, in amber, Next off until the link changes.
        Assert.Equal("GitHub has no public project at this link. Check it, or paste another.", AddApp.NotFound);
        Assert.Equal("israpps/PlayStation2-Basic-BootLoader has published no releases, so there's nothing to install yet.", AddApp.NoReleases(Bbl));
        Assert.Equal(
            "None of israpps/PlayStation2-Basic-BootLoader's releases has a PS2 program Loadout can open. Download one from its releases page, unpack it, then use From a folder… in the Add an app menu.",
            AddApp.NothingUsable(Bbl));
    }

    [Fact]
    public void LookingForProgramsNamesTheRelease()
    {
        var list = Ps2bblList();

        Assert.Equal("Looking for PS2 programs in PlayStation2-Basic-BootLoader's 1.2.0…", AddApp.Looking(Bbl, list.ForTag("v1.2.0")!));
        // PS2BBL has several rolling tags: each build goes by its release's title on GitHub.
        Assert.Equal("Looking for PS2 programs in PlayStation2-Basic-BootLoader's Latest development build · 11 Feb 2026…", AddApp.Looking(Bbl, list.ForTag("latest")!));
        Assert.Equal(
            ("PlayStation2-Basic-BootLoader's 1.2.0 has no PS2 program Loadout can use",
                "None of its files is a PS2 program, or an archive Loadout can open that holds one. Download and unpack it on this PC, then add its folder with From a folder… in the Add an app menu. Nothing on the PS2 changed."),
            AddApp.NoProgram(Bbl, list.ForTag("v1.2.0")!));
        // A project with one rolling tag says only the build's day.
        const string One = "someone/app";
        using var json = JsonDocument.Parse(AppFixtures.Releases(One, ("latest", "2025-01-01T00:00:00Z", true, [("APP.ELF", AppFixtures.Elf(900, 1), true)])));
        var single = AppVersions.List(One, json.RootElement, FollowedApps.ForProject(One));
        Assert.Equal("Looking for PS2 programs in app's build of 1 Jan 2025…", AddApp.Looking(One, single.ForTag("latest")!));
    }

    [Fact]
    public void ThePickerListsEachProgramWithWhereItIsAndWhatGoesWithIt()
    {
        var list = Ps2bblList();
        var release = list.ForTag("v1.2.0")!;
        var programs = AppPrograms.In("PS2BBL-v1.2.0.7z", AppProgramsTests.Ps2bbl("PS2BBL[05-10-2023]-[a063bb3]"));
        var hdd = programs[3] with { Asset = release.Usable!.Asset };
        var bare = AppPrograms.In("OTHER.ELF", AppFixtures.Elf(1_363_149, 1))[0] with { Asset = new Loadout.Drives.LoaderAsset("OTHER.ELF", new Uri("https://github.com/x"), 1_363_149, new string('a', 64)) };

        Assert.Equal("Add PS2BBL to the PS2", AddApp.PickTitle("PS2BBL"));
        Assert.Equal(
            "GitHub's 1.2.0 has 12 PS2 programs. Choose the one OPL's Apps tab starts; if you're not sure, keep the one chosen:",
            AddApp.PickBody(release, 12));
        Assert.Equal("PS2BBL.ELF · 0.1 MB, in PS2BBL-v1.2.0.7z", AddApp.Option(hdd));
        Assert.Equal("OTHER.ELF · 1.3 MB", AddApp.Option(bare));
        Assert.Equal(
            "Also copies 1 file it needs: COMPRESSED_PS2BBL.ELF (0.1 MB). GitHub gives no checksum for this file, so Loadout checks only that it downloads whole and is a PS2 program.",
            AddApp.OptionNote(hdd));
        Assert.Equal(string.Empty, AddApp.OptionNote(bare));
        Assert.Equal("Also copies 3 files it needs: a, b and c (1.1 MB).", AddApp.OptionNote(bare with { Files = [("a", new byte[400_000]), ("b", new byte[400_000]), ("c", new byte[353_000])] }));
        Assert.Equal("Also copies 4 files it needs: a, b and 2 more (1.1 MB).", AddApp.OptionNote(bare with { Files = [("a", new byte[400_000]), ("b", new byte[400_000]), ("c", new byte[353_000]), ("d", [1])] }));
    }

    [Fact]
    public void ThePickersOptionsTellProgramsApartByTheirFoldersBelowTheOnesTheyShare()
    {
        var programs = AppPrograms.In("PS2BBL.7z", AppProgramsTests.Ps2bbl()).ToList();
        var bare = AppPrograms.In("OTHER.ELF", AppFixtures.Elf(1_363_149, 1))[0];
        var wrapped = new AppProgram("OPL.zip", "OPL-v1.1/OPNPS2LD.ELF", AppFixtures.Elf(1_363_149, 2), []);

        // The folder every program of PS2BBL.7z is in goes unsaid; the device folders tell its two PS2BBL.ELFs apart.
        Assert.Equal(
            ["PS2/COMPRESSED_PS2BBL.ELF · 0.1 MB, in PS2BBL.7z", "PS2/PS2BBL.ELF · 0.1 MB, in PS2BBL.7z", "PS2_HDD/COMPRESSED_PS2BBL.ELF · 0.1 MB, in PS2BBL.7z",
             "PS2_HDD/PS2BBL.ELF · 0.1 MB, in PS2BBL.7z", "PSX/PSXBBL.ELF · 0.1 MB, in PS2BBL.7z", "OTHER.ELF · 1.3 MB"],
            AddApp.Options([.. programs, bare]));
        // When they all come from one file, its name goes unsaid on every line.
        Assert.Equal(
            ["PS2/COMPRESSED_PS2BBL.ELF · 0.1 MB", "PS2/PS2BBL.ELF · 0.1 MB", "PS2_HDD/COMPRESSED_PS2BBL.ELF · 0.1 MB", "PS2_HDD/PS2BBL.ELF · 0.1 MB", "PSX/PSXBBL.ELF · 0.1 MB"],
            AddApp.Options(programs));
        // A program alone in its archive's one folder is named by its name, as Option names it.
        Assert.Equal(["OPNPS2LD.ELF · 1.3 MB, in OPL.zip", "OTHER.ELF · 1.3 MB"], AddApp.Options([wrapped, bare]));
        Assert.Equal(AddApp.Option(bare), AddApp.Options([bare])[0]);
    }

    [Fact]
    public void TheUpdatesPickerSaysWhichVersionsAndWhyItAsks()
    {
        var list = Ps2bblList();
        var sha = new string('c', 64);
        var known = FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Every, "PS2BBL-v1.1.0.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF");
        var copy = new PsApp("PS2BBL", "PS2BBL", "PS2BBL.ELF", 400_000, sha, known, "1.1.0", false, false, []) { Path = "hdd0:+OPL/APPS/PS2BBL", KnownBy = AppKnownBy.Hash };

        Assert.Equal("Update PS2BBL", AddApp.UpdatePickTitle("PS2BBL"));
        // The question first, then the versions.
        Assert.Equal(
            "Choose the program that replaces PS2BBL.ELF. GitHub's 1.2.0 has several; the PS2 has version 1.1.0:",
            AddApp.UpdatePickBody(copy, known, list.ForTag("v1.2.0")!));
        Assert.Equal(
            "Choose the program that replaces PS2BBL.ELF. GitHub's Latest development build · 11 Feb 2026 has several:",
            AddApp.UpdatePickBody(copy with { KnownBy = AppKnownBy.Project, Version = null }, known, list.ForTag("latest")!));
        // Versions… → In place with the release it has: keep its program, or take another.
        Assert.Equal("Choose PS2BBL's program", AddApp.SwitchTitle("PS2BBL"));
        Assert.Equal(
            "GitHub's Latest development build · 11 Feb 2026 has 8 PS2 programs that can take PS2BBL's place. Choose the one it starts:",
            AddApp.SwitchBody("PS2BBL", list.ForTag("latest")!, 8));
        Assert.Equal("PS2BBL starts this one now. Save changes only how it follows.", AddApp.HasThisOne("PS2BBL"));
        // Another program: what goes with it, and what Replace does with the one it starts now.
        var programs = AppPrograms.In("PS2BBL.7z", AppProgramsTests.Ps2bbl());
        Assert.Equal(
            "Also copies 1 file it needs: COMPRESSED_PS2BBL.ELF (0.1 MB). Replace puts it in place of PS2_HDD/PS2BBL.ELF; Restore previous version puts that one back.",
            AddApp.SwitchNote(programs[1], "PS2_HDD/PS2BBL.ELF"));
        Assert.Equal(
            "Replace puts it in place of PS2_HDD/PS2BBL.ELF; Restore previous version puts that one back.",
            AddApp.SwitchNote(programs[1] with { Files = [] }, "PS2_HDD/PS2BBL.ELF"));
        // Another program of the same release isn't an update.
        Assert.Equal(
            ("PS2BBL starts PS2/PS2BBL.ELF now", "It's another program of the same Latest development build · 11 Feb 2026. The previous one is kept, so Restore previous version puts it back."),
            AddApp.Switched("PS2BBL", "PS2/PS2BBL.ELF", list.ForTag("latest")!));
        Assert.Equal(
            "It's another program of the same 1.2.0. The previous one is kept, so Restore previous version puts it back.",
            AddApp.Switched("PS2BBL", "PS2/PS2BBL.ELF", list.ForTag("v1.2.0")!).Detail);
        // When none of them can take its place, nothing is asked.
        Assert.Equal(
            "None of the programs in GitHub's 1.2.0 can take PS2BBL.ELF's place. Versions… can put it beside PS2BBL as a separate app. Nothing on the PS2 changed.",
            AddApp.NoneCanReplace("PS2BBL", "PS2BBL.ELF", list.ForTag("v1.2.0")!));
    }

    [Fact]
    public void AProgramWhoseFilesHoldOneNamedLikeTheProgramItReplacesCantTakeItsPlace()
    {
        var hdd = AppPrograms.In("PS2BBL.7z", AppProgramsTests.Ps2bbl())[3];

        Assert.Equal(
            "This program can't replace PS2BBL's COMPRESSED_PS2BBL.ELF, because a file of that name comes with it.",
            AddApp.Clash(hdd, "COMPRESSED_PS2BBL.ELF", "PS2BBL"));
        Assert.NotNull(AddApp.Clash(hdd, "compressed_ps2bbl.elf", "PS2BBL"));
        Assert.Null(AddApp.Clash(hdd, "PS2BBL.ELF", "PS2BBL"));
        Assert.Null(AddApp.Clash(hdd, "BOOT.ELF", "PS2BBL"));
    }

    [Fact]
    public void AnArchiveTooBigToOpenAndTheOtherResultsSayWhatToDo()
    {
        Assert.Equal(
            ("Everything.zip is too big for an app", "It's 812 MB, and Loadout opens archives of up to 64 MB. Unpack it on this PC, then add its folder with From a folder… in the Add an app menu."),
            AddApp.ArchiveTooBig("Everything.zip", 851_863_142));
        Assert.Equal(
            ("PS2BBL build of 11 Feb 2026 is up to date", "GitHub's 1.2.0 holds the very program the PS2 has, so there was nothing to update."),
            AddApp.SameProgram("PS2BBL build of 11 Feb 2026", Ps2bblList().ForTag("v1.2.0")!));
        Assert.Equal(
            ("wLaunchELF ISR has no versions to choose", "Its project publishes only its newest builds, and GitHub keeps no older ones, so Update… only ever offers the newest."),
            AddApp.NoChoice("wLaunchELF ISR", onPs2: true));
        Assert.Equal(
            ("wLaunchELF has no versions to choose", "Its project publishes only its newest builds, and GitHub keeps no older ones. Install under MORE APPS gets the newest."),
            AddApp.NoChoice("wLaunchELF", onPs2: false));
        // The dialog asks the program first, then the name.
        Assert.Equal(
            "PS2BBL.7z has 12 PS2 programs. Choose the one to add (if you're not sure, keep the one chosen) and the name OPL's Apps tab shows it under:",
            AddApp.HoldsSeveral("PS2BBL.7z", 12));
    }

    [Fact]
    public void OnlyTheNamesWrittenOnThePs2AreCheckedForWhatLoadoutBayWrites()
    {
        var odd = new AppProgram("PS2BBL[1.2].elf", string.Empty, AppFixtures.Elf(100, 1), []);
        var beside = new AppProgram("app.zip", "app/APP.ELF", AppFixtures.Elf(100, 2), [("Read me!.txt", new byte[] { 1 })]);

        // A program from this PC goes as BOOT.ELF: its own name is never written.
        Assert.Equal(AppInstaller.DefaultElfName, AppPrograms.NameOnPs2(odd));
        Assert.Null(AddApp.CantWrite(odd, AppPrograms.NameOnPs2(odd)));
        // A GitHub project's copy keeps its program's name, so that name is checked.
        Assert.NotNull(AddApp.CantWrite(odd));
        // The files beside the program are written whatever the program's name.
        foreach (var name in new[] { "Read me!.txt", "Leia-me [PT].txt", "Lisez-moi-é.txt", "a-name-that-is-longer-than-fifty-nine-characters-for-sure.txt" })
        {
            Assert.NotNull(AddApp.CantWrite(beside with { Files = [(name, new byte[] { 1 })] }, AppInstaller.DefaultElfName));
        }

        Assert.Equal(
            ("Loadout Bay can't write this name", "Read me!.txt has a character Loadout Bay doesn't write. Only letters, digits, spaces and _ . - + ( ) go."),
            AddApp.CantWrite(beside, AppInstaller.DefaultElfName));
    }

    [Fact]
    public void AProgramThatComesWithABootElfKeepsItsOwnNameInANewFolder()
    {
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=66756608\n");
        var folder = new AppProgram("Tools", "OTHER.ELF", AppFixtures.Elf(100, 1), [("BOOT.ELF", AppFixtures.Elf(100, 2)), ("other.cfg", new byte[] { 1 })]);
        var bbl = new PsApp("PS2BBL", "PS2BBL", "PS2BBL.ELF", 400_000, new string('c', 64), null, null, false, false, [])
        {
            Path = "hdd0:+OPL/APPS/PS2BBL",
            Files = [new("hdd0:+OPL/APPS/PS2BBL/PS2BBL.ELF", 400_000)],
        };

        // BOOT.ELF comes with it, so it goes under its own name, which the plan writes and the dialog checks.
        Assert.Equal("OTHER.ELF", AppPrograms.NameOnPs2(folder));
        Assert.Equal("OTHER.ELF", AppInstaller.Plan([bbl], info, null, "Tools", folder.Bytes, false, folder.MoreFiles, elfName: AppPrograms.NameOnPs2(folder)).ElfName);
        Assert.Equal(("Also copies 2 files it needs: BOOT.ELF and other.cfg (0.1 MB).", false, true, (string?)null), AddApp.FromThisPc([bbl], "Tools", folder, several: true));
        Assert.Equal((string.Empty, false, true, (string?)null), AddApp.FromThisPc([bbl], "Tools", folder, several: false));

        // In place of an app, the program takes that app's program's name; a file of that name with it can't go.
        var clashing = folder with { Files = [("PS2BBL.ELF", AppFixtures.Elf(100, 3))] };
        Assert.Equal("PS2BBL.ELF", AppInstaller.Plan([bbl], info, null, "PS2BBL", clashing.Bytes, false, clashing.MoreFiles, elfName: AppPrograms.NameOnPs2(clashing)).ElfName);
        Assert.Equal(
            ("This program can't replace PS2BBL's PS2BBL.ELF, because a file of that name comes with it. Choose another name to add it beside.", true, false, "Replace"),
            AddApp.FromThisPc([bbl], "PS2BBL", clashing, several: true));

        // The dialog and the plan look for the app the name replaces in one way, so they write the same name: a folder
        // whose program was removed, its backup left, is the plan's too.
        var removed = bbl with { IsRemoved = true, Boot = "OLD.ELF", Folder = "Tools", Title = "Tools", Path = "hdd0:+OPL/APPS/Tools" };
        var named = folder with { Files = [("OLD.ELF", AppFixtures.Elf(100, 4))] };
        Assert.Same(removed, AppInstaller.FromFileTarget([bbl, removed], "Tools"));
        Assert.Equal("OLD.ELF", AppInstaller.Plan([bbl, removed], info, null, "Tools", named.Bytes, false, named.MoreFiles, elfName: AppPrograms.NameOnPs2(named)).ElfName);
        Assert.False(AddApp.FromThisPc([bbl, removed], "Tools", named, several: false).CanConfirm);

        // A name Loadout Bay can't write among the files beside it says so in the dialog, before Add, with the way round.
        var unwritable = folder with { Files = [("skins/dark [hd].png", new byte[] { 1 })] };
        Assert.Equal(
            ("skins/dark [hd].png, a file that comes with OTHER.ELF, has a character Loadout Bay doesn't write (only letters, digits, spaces and _ . - + ( ) go). "
                + "Unpack the archive on this PC, rename that file, then add its folder with From a folder… in the Add an app menu.", true, false, (string?)null),
            AddApp.FromThisPc([bbl], "Tools", unwritable, several: false));
        Assert.Equal(
            "skins/dark [hd].png, a file that comes with OTHER.ELF, has a character Loadout Bay doesn't write (only letters, digits, spaces and _ . - + ( ) go). "
                + "Rename that file in the folder, then choose From a folder… again.",
            AddApp.FromThisPc([bbl], "Tools", unwritable, several: false, folder: true).Note);
        Assert.Equal(
            "skins/a-name-that-is-longer-than-fifty-nine-characters-for-sure.png, a file that comes with OTHER.ELF, is longer than Loadout Bay writes (a name goes up to 59 characters). "
                + "Rename that file in the folder, then choose From a folder… again.",
            AddApp.FromThisPc([bbl], "Tools", unwritable with { Files = [("skins/a-name-that-is-longer-than-fifty-nine-characters-for-sure.png", new byte[] { 1 })] }, several: false, folder: true).Note);
        // The program itself, under its own name since a BOOT.ELF comes with it.
        Assert.Equal(
            "my app!.elf has a character Loadout Bay doesn't write (only letters, digits, spaces and _ . - + ( ) go). Rename that file in the folder, then choose From a folder… again.",
            AddApp.FromThisPc([bbl], "Tools", folder with { Path = "my app!.elf" }, several: false, folder: true).Note);
        // The name's own note comes first.
        Assert.Equal("Loadout Bay uses this name. Choose another.", AddApp.FromThisPc([bbl], "Loadout Bay", folder, several: true).Note);
    }

    [Fact]
    public void TheResultSaysWhichTextFilesWereLeftOut()
    {
        const string Find = "Find it in OPL's Apps tab.";
        var program = new AppProgram("app.zip", "app/APP.ELF", AppFixtures.Elf(100, 1), []);

        Assert.Equal(Find, AddApp.WithLeftOut(Find, program));
        Assert.Equal(Find, AddApp.WithLeftOut(Find, null));
        Assert.Equal(
            "Find it in OPL's Apps tab. Read me!.txt, a text file, was left out, as Loadout Bay can't write its name.",
            AddApp.WithLeftOut(Find, program with { LeftOut = ["Read me!.txt"] }));
        Assert.Equal(
            "Find it in OPL's Apps tab. Read me!.txt and docs [pt]/LEIA-ME.TXT, text files, were left out, as Loadout Bay can't write their names.",
            AddApp.WithLeftOut(Find, program with { LeftOut = ["Read me!.txt", "docs [pt]/LEIA-ME.TXT"] }));
        Assert.Equal(
            "Find it in OPL's Apps tab. a!.txt, b!.md and c!.pdf, text files, were left out, as Loadout Bay can't write their names.",
            AddApp.WithLeftOut(Find, program with { LeftOut = ["a!.txt", "b!.md", "c!.pdf"] }));
    }

    [Fact]
    public void GitHubNotAnsweringKeepsTheLinkToTryAgain()
    {
        Assert.Equal(
            "GitHub didn't answer. Check that this PC is online, then press Next to try again.",
            AddApp.CouldntRead(new GitHubDownloadException("GitHub didn't answer. Check that this PC is online.", new HttpRequestException("No such host is known."))));
        Assert.Equal(
            "GitHub didn't answer. Check that this PC is online, then press Next to try again.",
            AddApp.CouldntRead(new GitHubDownloadException("GitHub didn't answer in time. Check that this PC is online.", new TaskCanceledException())));
        // Its own words otherwise, as for a rate limit.
        Assert.Equal(
            "GitHub is limiting requests from this network for now. Try again in an hour.",
            AddApp.CouldntRead(new GitHubDownloadException("GitHub is limiting requests from this network for now. Try again in an hour.")));
    }

    [Fact]
    public void TheResultSaysWhereToFindTheAppAndHowItIsUpdated()
    {
        Assert.Equal(("PS2BBL is on the PS2", "Find it in OPL's Apps tab. Update… gets newer releases from GitHub."), AddApp.Added("PS2BBL", FollowMode.Stable));
        Assert.Equal(("PS2BBL 1.2.0 is on the PS2", "Find it in OPL's Apps tab. Versions… changes it."), AddApp.Added("PS2BBL 1.2.0", FollowMode.Keep("v1.2.0")));
    }

    [Fact]
    public void ADownloadThatIsntTheFileGitHubGivesSaysSo()
    {
        Assert.Equal(
            ("PS2BBL.7z didn't match GitHub's SHA-256", "The download was damaged on the way. Try again. Nothing on the PS2 changed."),
            AddApp.CheckFailed(new GitHubFileCheckException("PS2BBL.7z", bySize: false, "x")));
        Assert.Equal(
            ("PS2BBL.7z didn't download whole", "Its size isn't the one GitHub gives. Try again. Nothing on the PS2 changed."),
            AddApp.CheckFailed(new GitHubFileCheckException("PS2BBL.7z", bySize: true, "x")));
    }

    [Fact]
    public void ANameLoadoutBayCantWriteStopsTheAdd()
    {
        var program = new AppProgram("x.zip", "app/BOOT.ELF", AppFixtures.Elf(100, 1), [("skins/dark[1].bin", new byte[] { 1 })]);

        Assert.Equal(
            ("Loadout Bay can't write this name", "skins/dark[1].bin has a character Loadout Bay doesn't write. Only letters, digits, spaces and _ . - + ( ) go."),
            AddApp.CantWrite(program));
        Assert.Equal(
            ("Loadout Bay can't write this name", "skins/a-name-that-is-longer-than-fifty-nine-characters-for-sure.bin is longer than Loadout Bay writes: a name goes up to 59 characters."),
            AddApp.CantWrite(program with { Files = [("skins/a-name-that-is-longer-than-fifty-nine-characters-for-sure.bin", new byte[] { 1 })] }));
        Assert.Null(AddApp.CantWrite(program with { Files = [] }));
    }

    [Fact]
    public void AFileOrFolderSaysWhatItHoldsAndWhyItCantBeAdded()
    {
        var program = new AppProgram("OPNPS2LD-v1.1.0.zip", "OPNPS2LD/OPNPS2LD.ELF", AppFixtures.Elf(100, 1), [.. Enumerable.Range(0, 12).Select(n => ("f" + n, new byte[270_000]))]);

        Assert.Equal("OPNPS2LD-v1.1.0.zip: OPNPS2LD.ELF with 12 more files (3.1 MB). OPL's Apps tab will list it under this name:", AddApp.Holds("OPNPS2LD-v1.1.0.zip", program));
        Assert.Equal("SMS: SMS.ELF, 0.1 MB. OPL's Apps tab will list it under this name:", AddApp.Holds("SMS", new AppProgram("SMS", "SMS.ELF", new byte[100_000], [])));
        Assert.Equal(("This archive holds no PS2 program", "app.zip has no PS2 program (.elf) in it. Choose another file."), AddApp.NoProgramInArchive("app.zip"));
        Assert.Equal(("app.7z couldn't be opened", "Loadout can't unpack this archive. Unpack it on this PC, then add its folder with From a folder… in the Add an app menu."), AddApp.CantOpen("app.7z"));
        Assert.Equal(("app.rar couldn't be opened", "Loadout opens .zip and .7z archives only. Unpack this one on this PC, then add its folder with From a folder… in the Add an app menu."), AddApp.OtherArchive("app.rar"));
        Assert.Equal(
            ("No PS2 program in this folder", "Downloads and the folders in it hold no PS2 program (.elf). Choose the folder you unpacked the app into."),
            AddApp.NoProgramInFolder("Downloads"));
        // Too big says the reason that applies: the files, else the room.
        Assert.Equal(
            ("Downloads is too big for an app", "It holds 1,204 files; an app's folder can hold up to 1,000. Choose the folder of the app itself."),
            AddApp.FolderTooBig(new AppFolder("Downloads", 1204, 104_857, []) { TooBig = true, Free = 61_865_984 }));
        Assert.Equal(
            ("Downloads is too big for an app", "It holds 120 MB, and OPL's partition has 59 MB free. Choose the folder of the app itself."),
            AddApp.FolderTooBig(new AppFolder("Downloads", 12, 125_829_120, []) { TooBig = true, Free = 61_865_984 }));
        Assert.Equal(
            ("Downloads is too big for an app", "It holds 812 MB, and an app's folder can hold up to 256 MB. Choose the folder of the app itself."),
            AddApp.FolderTooBig(new AppFolder("Downloads", 12, 851_863_142, []) { TooBig = true, Free = 8_000_000_000 }));
        Assert.Equal("OPNPS2LD", AddApp.NameForArchive(@"C:\Users\x\Downloads\OPNPS2LD-v1.1.0.7z"));
        Assert.Equal("PS2BBL", AddApp.NameForArchive("PS2BBL.7z"));
    }

    [Fact]
    public void StopFollowingAsksFirstAndLeavesThePs2AsItIs()
    {
        var question = AddApp.StopFollowing(FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Stable, "PS2BBL.7z", "x/PS2BBL.ELF"));

        Assert.Equal(
            ("Stop following PS2BBL?",
                "MORE APPS stops offering it on every PS2, and Loadout won't add it back when it reads one. A copy already on a PS2 stays there, and its Update… or Versions… works as before.",
                "Stop following", false),
            (question.Title, question.Body, question.Confirm, question.Warn));
        Assert.Empty(question.Items);
    }

    [Fact]
    public void TheVersionDialogsNoteGivesTheOwnersSentenceWhenGitHubGivesNoChecksumForTheOnlyFile()
    {
        const string Repository = "someone/app";
        var json = AppFixtures.Releases(Repository,
            ("v1.1.0", "2025-01-01T00:00:00Z", false, [("APP.ELF", AppFixtures.Elf(900, 1), false)]),
            ("v1.0.0", "2024-01-01T00:00:00Z", false, [("APP.ELF", AppFixtures.Elf(900, 2), true), ("APP-EXTRA.ELF", AppFixtures.Elf(900, 3), false)]));
        using var document = JsonDocument.Parse(json);
        var list = AppVersions.List(Repository, document.RootElement, FollowedApps.ForProject(Repository));
        var setup = new VersionChoiceSetup(FollowedApps.ForProject(Repository), list, []);

        var stable = AppVersionChoice.View(setup, AppVersionChoice.Initial(setup));

        // 1.1.0's only file has no SHA-256 on GitHub: the owner's note, and Install stays on.
        Assert.Equal((AddApp.NoChecksum, false, true), (stable.Note, stable.NoteIsWarning, stable.CanConfirm));
        Assert.Equal("Choose a version of app", stable.Title);
        Assert.Equal("app", AppVersionChoice.Initial(setup).Name);

        // 1.0.0 has two files, one without a SHA-256, and which one is taken is known only after the download: the
        // note shows here too, as no picker may come up to say it.
        var older = AppVersionChoice.View(setup, new VersionPick(FollowWay.Keep, "v1.0.0", false, "app 1.0.0"));
        Assert.Equal(AddApp.NoChecksum, older.Note);

        // A name note comes first.
        var taken = AppVersionChoice.View(setup, AppVersionChoice.Initial(setup) with { Name = "Loadout Bay" });
        Assert.Equal("Loadout Bay uses this name. Choose another.", taken.Note);
    }

    [Fact]
    public void ThePickerStartsOnTheHardDisksProgramElseThePlainestOneListedFirst()
    {
        var programs = AppPrograms.In("PS2BBL.7z", AppProgramsTests.Ps2bbl());
        string[] names = ["BOOT-EXFAT.ELF", "COMPRESSED_APP.ELF", "BOOT.ELF", "APP_KELF.ELF", "APP-Installer.ELF"];
        var loose = names.Select((name, n) => new AppProgram(name, string.Empty, AppFixtures.Elf(100, n + 1), [])).ToList();
        var marked = loose.Where(program => program.Name is not ("BOOT.ELF" or "BOOT-EXFAT.ELF")).ToList();

        // The program in a folder for the hard disk comes first, the plain one before its compressed twin; the rest keep
        // their order.
        Assert.Equal(
            ["PS2_HDD/PS2BBL.ELF", "PS2/COMPRESSED_PS2BBL.ELF", "PS2/PS2BBL.ELF", "PS2_HDD/COMPRESSED_PS2BBL.ELF", "PSX/PSXBBL.ELF"],
            AddApp.InPickerOrder(programs).Select(program => program.Path[(program.Path.IndexOf('/') + 1)..]));
        // Without one, the plainest name: no COMPRESSED_, KELF or installer, then the shortest.
        Assert.Equal("BOOT.ELF", AddApp.InPickerOrder(loose)[0].Name);
        Assert.Equal(["COMPRESSED_APP.ELF", "APP_KELF.ELF", "APP-Installer.ELF"], AddApp.InPickerOrder(marked).Select(program => program.Name));
    }

    [Fact]
    public void AnAppFromThisPcStartsOnANameNoAppHas()
    {
        static PsApp App(string title) =>
            new(AppInstaller.FolderFor(title), title, "BOOT.ELF", 400_000, new string('c', 64), null, null, false, false, []) { Path = "hdd0:+OPL/APPS/" + AppInstaller.FolderFor(title) };
        PsApp[] apps = [App("PS2BBL"), App("PS2BBL (2)"), App("SMS") with { IsRemoved = true }];

        Assert.Equal("PS2BBL (3)", AddApp.FreeName(apps, "PS2BBL"));
        Assert.Equal("OPNPS2LD", AddApp.FreeName(apps, "OPNPS2LD"));
        // A removed app's name is free, as typing it gives no note either.
        Assert.Equal("SMS", AddApp.FreeName(apps, "SMS"));
        Assert.Equal("Loadout Bay (2)", AddApp.FreeName(apps, "Loadout Bay"));
    }

    [Fact]
    public void TheNameAProgramIsCheckedUnderIsTheOneThePlanWrites()
    {
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=66756608\n");
        var known = FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Every, "PS2BBL.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF");
        var program = new AppProgram("PS2BBL.7z", "PS2BBL/PS2/OTHER.ELF", AppFixtures.Elf(100, 1), []);
        PsApp Copy(string boot) => new("PS2BBL", "PS2BBL", boot, 400_000, new string('c', 64), known, null, false, false, [])
        {
            Path = "hdd0:+OPL/APPS/PS2BBL",
            Files = [new("hdd0:+OPL/APPS/PS2BBL/" + boot, 400_000)],
        };
        string Plan(PsApp copy) => AppInstaller.Plan([copy], info, known, "PS2BBL", program.Bytes, true, 0, copy.Folder).ElfName;

        // A new copy keeps its program's own name; in place of a copy, the copy's program's name, else its app's.
        Assert.Equal("OTHER.ELF", AddApp.WrittenName(null, known, program));
        Assert.Equal(Plan(Copy("PS2BBL.ELF")), AddApp.WrittenName(Copy("PS2BBL.ELF"), known, program));
        var unwritable = Copy("a-program-name-that-is-longer-than-fifty-nine-characters-for-sure.ELF");
        Assert.Equal("PS2BBL.ELF", AddApp.WrittenName(unwritable, known, program));
        Assert.Equal(Plan(unwritable), AddApp.WrittenName(unwritable, known, program));
    }
}
