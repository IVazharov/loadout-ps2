using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// What the Files tab offers of the partition OPL uses, here <c>+OPL2</c>, and of those it left (<see cref="OplPane"/>): the rows, the menus, the notes
/// and why each is off. OPL left <c>+OPL</c> last, and <c>+OPL0</c> before it.
/// </summary>
public sealed class OplPaneTests
{
    private const string BayFile = "/APPS/Loadout-Bay/loadout-bay.elf";
    private const string OplFile = "/APPS/OPL/OPNPS2LD.ELF";
    private const string Moved = "ended|move|+OPL|+OPL2|1024|2027-01-04|done|0|0|0|5c1e9a02";
    private const string Lefts = "opl_left=+OPL|2027-01-04\nopl_left=+OPL0|2026-11-02\n";

    private static readonly Place New = new(PlaceKind.Partition, "+OPL2");
    private static readonly Place Older = new(PlaceKind.Partition, "+OPL0");

    private static BayPartitions Hard => Disk(
        Part("__system", false, false), Part("+APPS2", megabytes: 1024), Part("__common", removes: false, reason: "Kept."), Part("+OPL0", megabytes: 256), Part("+OPL"), Part("+OPL2", removes: false, megabytes: 1024, reason: "OPL keeps its apps here."));

    private static PlacesRead On(BayPartitions? disk = null) => new(
        "ps2", "key", disk ?? Hard, 412 * Gb, Slots(BayCardKind.Ps2, BayCardKind.None), true,
        new Dictionary<string, BayPlaceSpace> { ["hdd0:+OPL2"] = Room(900 * Mb, 1024 * Mb), ["hdd0:+OPL"] = Room(3_984_589, 128 * Mb), ["hdd0:+OPL0"] = Room(5 * Mb, 256 * Mb) },
        DateTimeOffset.UnixEpoch);

    // Each item starts Loadout Bay or OPL from the partitions named, in that order.
    private static string Menu(params (string File, string[] Partitions)[] items) => "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n" + string.Concat(items.Select((item, at) =>
        $"name_OSDSYS_ITEM_{at + 1} = {(item.File == BayFile ? "Loadout Bay" : "OPL")}\r\n"
            + string.Concat(item.Partitions.Select((partition, n) => $"path{n + 1}_OSDSYS_ITEM_{at + 1} = hdd0:{partition}:pfs:{item.File}\r\n"))));

    private static FilesContext Read(string menu, string move = Moved, string lefts = Lefts, string bay = "+OPL2", string more = "", string opl = "+OPL2", OplStart? start = null)
    {
        var setup = Snapshot(
            "romver=0160EC20020319\nhdd_boot=1\nopl_partition=" + opl + "\nopl_free=66756608\napa_jail=0\nconsole_id=ABC\nbay=hdd0:" + bay + BayFile + "\nopl_move=" + move + "\n" + lefts
                + "opl_at=+OPL2|262144|2359296\nlauncher=fmcb|" + FreeHdBootCnf + "\n" + more,
            FileOf(FreeHdBootCnf, menu));
        PsAppFile[] files = [new("hdd0:" + opl + BayFile, 3000), new("hdd0:" + opl + OplFile, 5000)];
        return new FilesContext(
            setup with { BayVersion = "0.12.0", Apps = [.. new[] { BayInApps(), AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF") }.Select((app, at) => app with { Path = files[at].Path[..files[at].Path.LastIndexOf('/')], Files = [files[at]] })] },
            null, null)
        {
            Start = start is { } verdict ? new OplStartSeen("+OPL2", 262144, "hash", "100", verdict) : null,
        };
    }

    private static readonly string Done = Menu((BayFile, ["+OPL2", "+OPL"]), (OplFile, ["+OPL2", "+OPL"]));
    private static readonly string Left = Menu((BayFile, ["+OPL"]), (OplFile, ["+OPL"]));

    private static PlaceRow Row(string name, FilesContext context, PlacesRead? places = null) => Assert.Single(PlacesPane.Rows(places ?? On(), context, true), row => row.Name == name);

    private static IReadOnlyList<FileCommandState> OfRow(string name, FilesContext context, PlacesRead? places = null, OplHeld held = default, bool busy = false) =>
        PlaceMenu.OfRow(Row(name, context, places), places ?? On(), context, busy, held);

    private static FolderNote? Note(Place place, FilesContext context, OplHeld held = default, string inner = "") =>
        FolderPane.Of(Folder(place, inner), On(), context, new FolderKnown { Opl = held }).Note;

    // ---- The rows ----

    [Fact]
    public void OplsPartitionComesFirstThenTheOneItLeftLast()
    {
        var rows = PlacesPane.Rows(On(), Read(Done), false).Where(row => row.Place?.Kind == PlaceKind.Partition).ToList();

        Assert.Equal(["+OPL2", "+OPL", "__common", "+APPS2", "+OPL0"], rows.Select(row => row.Name));
        Assert.Equal("OPL's old partition, kept as a backup · 128 MB", rows[1].Detail);
        Assert.Contains("OPL used this partition until 4 Jan 2027. It's a backup: Switch OPL back to +OPL… goes back to it, without the saves made since.", rows[1].Tip, StringComparison.Ordinal);
        Assert.Equal("An older backup · 256 MB", rows[4].Detail);
        Assert.Contains("An older backup. You can remove it.", rows[4].Tip, StringComparison.Ordinal);
    }

    // While it isn't known which partition OPL uses, one it left may be OPL's own.
    [Theory]
    [InlineData("opl_setting=unread\n")]
    [InlineData("opl_setting=lost\n")]
    [InlineData("opl_setting=what\n")]
    public void NoneIsCalledABackupWhileOplsPartitionIsntKnown(string setting)
    {
        var context = Read(Done, more: setting);
        Assert.DoesNotContain("backup", Row("+OPL", context).Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("backup", Row("+OPL0", context).Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(OfRow("+OPL", context), item => item.Command is FileCommand.SwitchOpl or FileCommand.FinishOpl);
        Assert.NotEqual(FolderNoteLink.FinishOpl, Note(Opl, context)?.Link ?? FolderNoteLink.None);

        // Nor the copy of a cut move, nor the one OPL was on before something else changed that.
        foreach (var move in new[] { "ended|move|+OPL|+OPL2|1024|2027-01-04|cancelled|0|0|2|5c1e9a02", "elsewhere|move|+OPL|+OPL2|1024|2027-01-04|done|0|0|0|5c1e9a02" })
        {
            Assert.Equal(FileCommand.SwitchOpl, OfRow("+OPL2", Read(Left, move, "opl_whole=+OPL2\n", "+OPL", opl: "+OPL"))[0].Command);
            var unknown = Read(Left, move, "opl_whole=+OPL2\n", "+OPL", setting, "+OPL");
            Assert.DoesNotContain(OfRow("+OPL2", unknown), item => item.Command == FileCommand.SwitchOpl);
            Assert.DoesNotContain("OPL", Row("+OPL2", unknown).Detail, StringComparison.Ordinal);
        }
    }

    // A date OPL_MOVE's record doesn't have isn't made up, and the newest one gone from the disk leaves its place to the next.
    [Fact]
    public void OfTheOnesLeftOnTheDiskTheNewestIsTheOneToSwitchBackTo()
    {
        var context = Read(Done, lefts: "opl_left=+OPL|2027-01-04\nopl_left=+OPL0|\n");
        var places = On(Disk(Part("+OPL0", megabytes: 256), Part("+OPL2", removes: false)));

        var row = Row("+OPL0", context, places);

        Assert.Equal("OPL's old partition, kept as a backup · 256 MB", row.Detail);
        Assert.Contains("OPL used this partition before. It's a backup: Switch OPL back to +OPL0…", row.Tip, StringComparison.Ordinal);
        Assert.Equal("Switch OPL _back to +OPL0…", OfRow("+OPL0", context, places)[0].Label);
    }

    // ---- The menus ----

    [Fact]
    public void EachPartitionHasWhatCanBeDoneWithIt()
    {
        var context = Read(Done);

        var own = OfRow("+OPL2", context);
        Assert.Equal([(FileCommand.ChangeOplSize, "Change OPL's partition _size…"), (FileCommand.RemovePartition, "Remove _partition…")], own.Select(item => (item.Command, item.Label)));
        Assert.Equal((true, "Loadout shows the sizes that fit, and what it copies, before anything is changed."), (own[0].IsEnabled, own[0].Tip));

        var left = OfRow("+OPL", context);
        Assert.Equal([(FileCommand.SwitchOpl, "Switch OPL _back to +OPL…"), (FileCommand.RemovePartition, "Remove _partition…")], left.Select(item => (item.Command, item.Label)));
        Assert.Equal((true, "OPL then uses what is in +OPL. Loadout first says what isn't in it."), (left[0].IsEnabled, left[0].Tip));

        Assert.Equal([FileCommand.RemovePartition], OfRow("+OPL0", context).Select(item => item.Command));
        Assert.Equal([FileCommand.RemovePartition], OfRow("+APPS2", context).Select(item => item.Command));
        Assert.Equal(
            [FileCommand.MakePartition, FileCommand.ChangeOplSize, FileCommand.RemovePartition],
            PlaceMenu.Items(On(), context, null, busy: false).Select(item => item.Command));
    }

    // After a switch back the one left has the saves made since the move: neither "old" nor a backup, and the switch to it isn't one back.
    [Fact]
    public void AfterASwitchBackTheOtherOneIsNoBackup()
    {
        var context = Read(Menu((BayFile, ["+OPL", "+OPL2"])), "ended|switch|+OPL2|+OPL|0|2027-01-05|done|0|0|0|5c1e9a03", "opl_left=+OPL2|2027-01-05\nopl_left=+OPL0|2026-11-02\n", "+OPL", opl: "+OPL");

        var row = Row("+OPL2", context);
        Assert.Equal("_Switch OPL to +OPL2…", OfRow("+OPL2", context)[0].Label);
        Assert.Equal("OPL used this one before · 1 GB", row.Detail);
        Assert.Contains("OPL used this partition until 5 Jan 2027. Switch OPL to +OPL2… goes back to it, without the saves made since.", row.Tip, StringComparison.Ordinal);
        Assert.Equal("OPL used this partition before. It uses +OPL now.", Note(New, context)!.Text);
        Assert.Equal("An older backup · 256 MB", Row("+OPL0", context).Detail);
    }

    // The same where something other than Loadout put OPL back: the way to it stays after the message about it got its OK.
    [Fact]
    public void WhereOplIsBackOnItsOldOneTheOtherHasTheWayToIt()
    {
        var context = Read(Left, "elsewhere|move|+OPL|+OPL2|1024|2027-01-04|done|0|0|0|5c1e9a02", "opl_whole=+OPL2\n", "+OPL", opl: "+OPL");

        Assert.Equal(["+OPL", "+OPL2", "__common"], PlacesPane.Rows(On(), context, false).Where(each => each.Place?.Kind == PlaceKind.Partition).Take(3).Select(each => each.Name));
        Assert.Equal("OPL used this one before · 1 GB", Row("+OPL2", context).Detail);
        Assert.Contains("OPL used this partition before. Switch OPL to +OPL2… goes back to it", Row("+OPL2", context).Tip, StringComparison.Ordinal);
        Assert.Equal((FileCommand.SwitchOpl, "_Switch OPL to +OPL2…", true), (OfRow("+OPL2", context)[0].Command, OfRow("+OPL2", context)[0].Label, OfRow("+OPL2", context)[0].IsEnabled));
        Assert.Equal("OPL used this partition before. It uses +OPL now.", Note(New, context)!.Text);
    }

    // What Finish does stays there after "Leave it": in the menu beside HARD DISK, OPL's own and that of the partition it starts from.
    [Fact]
    public void WhatAChangeLeftToDoIsInTheMenus()
    {
        var context = Read(Left, bay: "+OPL");

        foreach (var items in new[] { PlaceMenu.Items(On(), context, null, busy: false), OfRow("+OPL2", context), OfRow("+OPL", context) })
        {
            var finish = Assert.Single(items, item => item.Command == FileCommand.FinishOpl);
            Assert.Equal(("_Finish the change of OPL's partition", true), (finish.Label, finish.IsEnabled));
            Assert.Contains("+OPL2", finish.Tip, StringComparison.Ordinal);
            Assert.Equal(FileCommand.RemovePartition, items[^1].Command);
        }

        // Nothing starts from the older one.
        Assert.DoesNotContain(OfRow("+OPL0", context), item => item.Command == FileCommand.FinishOpl);
        Assert.DoesNotContain(OfRow("+APPS2", context), item => item.Command == FileCommand.FinishOpl);
        Assert.DoesNotContain(OfRow("+OPL2", Read(Done)), item => item.Command == FileCommand.FinishOpl);
    }

    // The run would refuse it: a change that isn't settled may still end the other way, and a shared disk's menus aren't Loadout's to change.
    [Fact]
    public void WhileAChangeIsntOverOrOnASharedDiskNothingIsLeftToDo()
    {
        var cut = Read(Left, Moved.Replace("ended|", "switched|", StringComparison.Ordinal), bay: "+OPL");
        Assert.DoesNotContain(OfRow("+OPL2", cut), item => item.Command == FileCommand.FinishOpl);
        Assert.NotEqual(FolderNoteLink.FinishOpl, Note(New, cut)!.Link);

        var shared = On(Hard with { ApaJail = true });
        Assert.DoesNotContain(OfRow("+OPL2", Read(Left, bay: "+OPL"), shared), item => item.Command == FileCommand.FinishOpl);
    }

    // Only Loadout Bay runs from the old one: with a menu that passes the new one by, a restart would never end, and nothing is offered.
    [Theory]
    [InlineData(null, true)]
    [InlineData(OplStart.Proven, true)]
    [InlineData(OplStart.NotWorking, false)]
    public void ARestartAloneIsOfferedWhereItLasts(OplStart? start, bool offered)
    {
        var context = Read(Done, bay: "+OPL", start: start);

        Assert.Equal(offered, OfRow("+OPL2", context).Any(item => item.Command == FileCommand.FinishOpl));
        Assert.Equal(offered ? "Loadout Bay still runs from the old partition." : "", Note(New, context) is { Link: FolderNoteLink.FinishOpl } note ? note.Text : string.Empty);
    }

    // ---- Off, with why ----

    public static TheoryData<string, OplHeld, bool, string?, string?, string?> Offs => new()
    {
        { "", new(true, false, false), false, FilesTexts.OplWaitForInstall, FilesTexts.OplWaitForInstall, FilesTexts.OplWaitForInstall },
        { "", new(false, true, false), false, FilesTexts.OplSaveSetupFirst, FilesTexts.OplSaveSetupFirst, FilesTexts.OplSaveSetupFirst },

        // Finish is the answer itself.
        { "", new(false, false, true), false, "First answer the message above.", "First answer the message above.", null },

        // No answer to a file cut there.
        { "", new(false, false, true, Finds: true), false, "First answer the message above.", "First answer the message above.", "First answer the message above." },
        { "", default, true, FilesTexts.OplWaitForJob, FilesTexts.OplWaitForJob, FilesTexts.OplWaitForJob },
        { "gone", default, false, "x", null, "x" },
        { "", default, false, null, null, null },
    };

    [Theory]
    [MemberData(nameof(Offs))]
    public void EachIsOffWithWhy(string what, OplHeld held, bool busy, string? size, string? back, string? finish)
    {
        var context = Read(Left, bay: "+OPL");
        if (what == "gone")
        {
            // OPL's partition isn't on the disk any more: its size can't be changed, and going back is the way out.
            var places = On(Disk(Part("+OPL"), Part("__common")));
            Assert.Equal(FilesTexts.OplPartitionGone("+OPL2"), PlaceMenu.Items(places, context, null, busy: false)[1].Reason);
            Assert.True(OfRow("+OPL", context, places)[0].IsEnabled);
            return;
        }

        string? Why(string row, FileCommand command)
        {
            var item = Assert.Single(OfRow(row, context, held: held, busy: busy), each => each.Command == command);
            Assert.Equal((item.IsEnabled, item.IsEnabled), (item.Reason is null, item.Tip is not null));
            return item.Reason;
        }

        Assert.Equal((size, back, finish), (Why("+OPL2", FileCommand.ChangeOplSize), Why("+OPL", FileCommand.SwitchOpl), Why("+OPL2", FileCommand.FinishOpl)));
    }

    // A Loadout Bay too old for it is no reason against another size where this Loadout has its own to start: an update has no room in a full partition. What else
    // keeps it off still does, and a Loadout that brings none says to update it first.
    [Theory]
    [InlineData(true, "", null)]
    [InlineData(false, "", FilesTexts.OplNeedsNewerBay)]
    [InlineData(true, "unsaved", FilesTexts.OplSaveSetupFirst)]
    [InlineData(true, "shared", FilesTexts.OplSharedDisk)]
    [InlineData(true, "newer", "Loadout couldn't read the hard disk's list of games. Connect again to try once more.")]
    public void AnOlderLoadoutBayIsNoReasonWhereANewOneCanBeStarted(bool brings, string what, string? why)
    {
        var context = Read(Left);
        var old = context.Setup with
        {
            BayVersion = what == "newer" ? "0.12.0" : "0.12.0-dev.335",
            Info = context.Setup.Info with { OplMove = null, OplPartition = "+OPL2", OplLeft = [], ApaJail = what == "shared" },
        };
        var disk = what == "shared" ? Hard with { ApaJail = true } : Hard;
        var held = new OplHeld(false, what == "unsaved", false, BringsBay: brings);

        var item = OplPane.ChangeSize("Change size…", On(disk), context with { Setup = old }, held, busy: false);

        Assert.Equal((why is null, why), (item.IsEnabled, item.Reason));
        Assert.Equal(why is null ? FilesTexts.ChangeOplSizeStartsBayTip : null, item.Tip);
        Assert.Equal(brings && what != "newer", OplPane.StartsBay(context with { Setup = old }, held));

        // One that can do it itself is asked at once.
        Assert.Equal(FilesTexts.ChangeOplSizeTip, OplPane.ChangeSize("Change size…", On(), context, held with { Unsaved = false }, busy: false).Tip);
    }

    [Fact]
    public void WithoutAReadOfThePlacesTheyWait() =>
        Assert.Equal([CardTexts.WaitForPage, CardTexts.WaitForPage, CardTexts.WaitForPage], PlaceMenu.Items(null, Read(Done), null, busy: false).Select(item => item.Reason));

    // ---- The notes ----

    [Fact]
    public void TheTopOfEachSaysWhatIsLeftToDo()
    {
        var context = Read(Left, bay: "+OPL");

        var own = Note(New, context)!;
        Assert.Equal(("The start-up menu still starts programs from the old partition.", FolderNoteLink.FinishOpl, "Finish"), (own.Text, own.Link, own.LinkText));
        Assert.NotNull(own.LinkTip);
        var left = Note(Opl, context)!;
        Assert.Equal(("The start-up menu still starts programs from this partition.", FolderNoteLink.FinishOpl, "Start them from +OPL2"), (left.Text, left.Link, left.LinkText));
        var older = Note(Older, context)!;
        Assert.Equal(("A backup: OPL uses +OPL2 now, and doesn't see what changes here.", FolderNoteLink.None), (older.Text, older.Link));
        Assert.Equal("A backup: OPL uses +OPL2 now, and doesn't see what changes here.", Note(Opl, Read(Done))!.Text);
        Assert.Equal(FolderNoteLink.InstalledGames, Note(New, Read(Done))!.Link);
        Assert.Null(Note(Opl, context, inner: "APPS"));
    }

    // The Start-up menu tab's button does what Finish does, with that message on another tab.
    [Fact]
    public void TheStartupMenuTabsButtonWaitsForAFileCutThereToo()
    {
        Assert.Equal("First answer the message on the Files tab.", OplWays.MenusOff(busy: false, installs: false, unsaved: false, finds: true));
        Assert.Equal(FilesTexts.OplWaitForJob, OplWays.MenusOff(busy: true, installs: false, unsaved: false, finds: true));
        Assert.Null(OplWays.MenusOff(busy: false, installs: false, unsaved: false, finds: false));
    }

    // The message at the tab's top has the button: one Finish is enough. Its own "why not" goes along.
    [Fact]
    public void WhileTheMessageAboveHasFinishTheNotesDont()
    {
        var context = Read(Left, bay: "+OPL");

        Assert.Equal(FolderNoteLink.InstalledGames, Note(New, context, new OplHeld(false, false, true, Finishes: true))!.Link);
        Assert.Equal("A backup: OPL uses +OPL2 now, and doesn't see what changes here.", Note(Opl, context, new OplHeld(false, false, true, Finishes: true))!.Text);
        Assert.Equal((FolderNoteLink.FinishOpl, FilesTexts.OplSaveSetupFirst), (Note(New, context, new OplHeld(false, true, false))!.Link, Note(New, context, new OplHeld(false, true, false))!.LinkOff));
    }

    // ---- The link beside how it ended ----

    [Theory]
    [InlineData(OplNext.TryAgain, null, false, "Try again…")]
    [InlineData(OplNext.TryAgain, "+OPL2", false, "Try again…")]
    [InlineData(OplNext.ChooseSize, null, false, "Choose another size…")]
    [InlineData(OplNext.Finish, null, false, "Finish")]
    [InlineData(OplNext.None, "+OPL", true, "Switch OPL back to +OPL…")]
    [InlineData(OplNext.None, "+OPL2", false, "Switch OPL to +OPL2…")]
    [InlineData(OplNext.None, null, false, null)]
    public void TheNewsHaveOneWayOn(OplNext next, string? to, bool back, string? label) =>
        Assert.Equal(label, new FilesResult(FilesTexts.OplChanged) { Next = next, SwitchTo = to, SwitchesBack = back }.NextLabel);

    // ---- Nothing is written into what may be OPL's old partition ----

    [Theory]
    [InlineData("opl_setting=unread\n", true)]
    [InlineData("opl_setting=lost\n", true)]
    [InlineData("", false)]
    public void WhileItIsntKnownWhichPartitionOplUsesNothingIsWrittenIntoIt(string setting, bool waits)
    {
        var context = Read(Done, more: setting, opl: "+OPL", lefts: string.Empty, move: "none");
        var pane = FolderPane.Of(Folder(Opl, string.Empty, File("a.txt"), Dir("ART")), On(), context, new FolderKnown());
        var actions = pane.Select(["a.txt"], busy: false);

        foreach (var command in new[] { FileCommand.Rename, FileCommand.NewFolder, FileCommand.AddFiles, FileCommand.AddFolder, FileCommand.Delete })
        {
            var button = actions.Buttons.Concat(actions.AddMenu).First(each => each.Command == command);
            Assert.Equal((command, waits), (command, !button.IsEnabled));
            Assert.Equal(waits, button.Reason is not null);
        }

        // Nor is it called OPL's own.
        Assert.Equal(waits ? "OPL may use another partition, so nothing is changed here." : "OPL's own files. Games aren't here: they're on Installed Games.", pane.Note!.Text);
        Assert.Equal(!waits, pane.Note.LinkText.Length > 0);
        Assert.True(actions.Buttons.First(each => each.Command == FileCommand.CopyToPc).IsEnabled);
        Assert.True(FolderPane.Of(Folder(Media, string.Empty, File("a.txt")), On(), context, new FolderKnown()).Select(["a.txt"], busy: false).Buttons.First(each => each.Command == FileCommand.Rename).IsEnabled);
    }
}
