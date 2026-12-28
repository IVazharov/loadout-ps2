using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Files.PutRightRig;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Make partition…, Remove partition… and Repair… from a press to what is read again, and the ways into the tab from others.</summary>
public sealed partial class FilesJobsTests
{
    private const string Media = "hdd0:+MEDIA";

    private static readonly Place MediaPlace = new(PlaceKind.Partition, "+MEDIA");

    private bool IsOnDisk(string name) => _rig.Bay.Partitions!.Exists(partition => partition.Name == name);

    // A Free HDBoot menu, in the read and on the PS2, whose items start these.
    private SetupSnapshot Starting(params string[] items) =>
        _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText(items)))) is var setup
            ? setup with { Host = _rig.Setup.Host, Info = setup.Info with { ConsoleKey = _rig.Setup.Info.ConsoleKey, OplPartition = _rig.Setup.Info.OplPartition } } : null!;

    private async Task GoneByAsync() => await Until(() => _files.Places.Count > 0 && _files.ShowsFolder && Quiet);

    // ---- Make partition… ----

    [Fact]
    public Task ANewPartitionOpensAndTheOtherPagesHearOfIt() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _page.Answers = question => new FileAnswer(0, 0, "+LOADOUT27");
        await _jobs.MakePartitionAsync();
        var question = Assert.Single(_page.Asked);
        Assert.Equal(("Make a partition", "+FILES"), (question.Title, question.Text!.Initial));
        Assert.Equal((CardNewsKind.Ok, "+LOADOUT27 is on the hard disk"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.True(IsOnDisk("+LOADOUT27"));
        Assert.Equal((1, 0, 0), (_page.DiskReads, _page.SetupReads, _page.CardReads));
        await GoneByAsync();
        Assert.Equal("+LOADOUT27", _files.ShownRow!.Name);
        Assert.Empty(_said);
    });

    // The sizes are those that fit now, not those of the read the tab opened with.
    [Fact]
    public Task TheSizesAreThoseThatFitAsItIsAsked() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _page.Answers = _ => null;
        await _jobs.MakePartitionAsync();
        var before = _page.Asked[0].Picker!.Options.Count;
        var room = (int)(_rig.Bay.Disk!.TotalSectors / Fakes.FakePartition.SectorsPerMegabyte) - _rig.Bay.Partitions!.Sum(each => each.Megabytes);
        _rig.Bay.Partitions!.Add(new("PP.HDL.Game", (room - 1024) / 128 * 128, Fakes.FakePartitionKind.Game));
        await _jobs.MakePartitionAsync();
        Assert.True(_page.Asked[1].Picker!.Options.Count < before, "The sizes are from before.");
        Assert.Equal((0, 0), (_page.DiskReads, _rig.Bay.PartitionsMade.Count));
        Assert.Null(_page.Result);
    });

    [Fact]
    public Task WithoutRoomByNowNothingIsAsked() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _rig.Bay.PartitionsOnApaJail = true;
        await _jobs.MakePartitionAsync();
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Warn, "No partition was made", 1), (_page.Result!.News.Kind, _page.Result.News.Headline, _page.DiskReads));
        Assert.StartsWith("This hard disk is shared", _page.Result.News.Detail, StringComparison.Ordinal);
    });

    // What a person asks for next goes before the new partition: another tab's Show in Files, or a place clicked while the places are read. The footer
    // says of no file that it is gone where nobody looked.
    [Theory]
    [InlineData("file", true)]
    [InlineData("file", false)]
    [InlineData("place", false)]
    [InlineData("card", false)]
    [InlineData("folder", false)]
    public Task WhatIsAskedForAfterAMakeOpensInPlaceOfIt(string what, bool hidden) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _page.Answers = _ =>
        {
            if (hidden)
            {
                _files.Show(false);
            }

            return new FileAnswer(0, 0, "+LOADOUT27");
        };
        await _jobs.MakePartitionAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        if (hidden)
        {
            _files.Show(true);
        }

        switch (what)
        {
            case "file":
                Assert.True(_files.ShowFile(Disk + "song.mp3"));
                break;
            case "folder":
                _files.Open("APPS");
                break;
            default:
                _files.Open(_files.Places.Single(row => row.Name == (what == "card" ? "Memory card 2" : "+OPL")));
                break;
        }

        await Until(() => (_files.ShowsFolder || what == "card") && Quiet && _files.Places.Any(row => row.Name == "+LOADOUT27"));
        await Task.Delay(50);
        Assert.Equal(what switch { "card" => "Memory card 2", "folder" => "USB stick in the PS2", _ => "+OPL" }, _files.ShownRow!.Name);
        Assert.Equal(what == "file" ? ["song.mp3"] : [], _files.Selected);
        Assert.Equal(what == "folder", Names is ["BOOT.ELF"]);
        Assert.DoesNotContain("any more", _files.Footer, StringComparison.Ordinal);
    });

    // Asked for in the partition that has just gone: its card says that, not the next partition's folder of a file it never had.
    [Fact]
    public Task AFileAskedForInAPartitionThatWentShowsThatItIsGone() => RunAsync(async () =>
    {
        await OpenAsync("+MEDIA");
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.True(_files.ShowFile(Media + "/song.mp3"));
        await Until(() => !_files.ShowsFolder && Quiet && _files.Places.All(row => row.Name != "+MEDIA"));
        Assert.Null(_files.ShownRow);
        Assert.Contains("+MEDIA", _files.Pane.Card!.Headline, StringComparison.Ordinal);

        // Nor is it said of another PS2's folder that opens later.
        AnotherPs2();
        _files.ShowRead(OfAnother());
        await GoneByAsync();
        Assert.Equal(("USB stick in the PS2", "4 items"), (_files.ShownRow!.Name, _files.Footer));
    });

    // Nor in the partition that is made next.
    [Fact]
    public Task AFileAskedForInAPartitionThatWentIsNotMissedInTheNextOne() => RunAsync(async () =>
    {
        await OpenAsync("+MEDIA");
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.True(_files.ShowFile(Media + "/song.mp3"));
        await Until(() => !_files.ShowsFolder && Quiet && _files.Places.All(row => row.Name != "+MEDIA"));
        _page.Answers = _ => new FileAnswer(0, 0, "+LOADOUT27");
        await _jobs.MakePartitionAsync();
        await Until(() => _files.ShowsFolder && Quiet);
        Assert.Equal("+LOADOUT27", _files.ShownRow!.Name);
        Assert.DoesNotContain("any more", _files.Footer, StringComparison.Ordinal);
    });

    // Nor of the same folder on another PS2, which a Connect finds before the tab has read the one asked for.
    [Fact]
    public Task AFileAskedForOnOnePs2IsNotMissedOnAnother() => RunAsync(async () =>
    {
        _files.ShowRead(Context());
        Assert.True(_files.ShowFile(Stick + "gone.cfg"));
        AnotherPs2();
        _files.ShowRead(OfAnother());
        _files.Show(true);
        await GoneByAsync();
        Assert.Equal(("USB stick in the PS2", "4 items"), (_files.ShownRow!.Name, _files.Footer));
    });

    // What a job left for a read that then failed isn't for the PS2 a Connect finds after it: neither what a look found, nor its new partition.
    [Fact]
    public Task WhatAJobLeftIsNotForAnotherPs2() => RunAsync(async () =>
    {
        Damage();
        await OpenStickAsync();
        _files.DiskChanged(new Place(PlaceKind.Partition, "+LOADOUT27"), null, new BayPartitionCheck(BayPartitionListState.Broken, false, 3, 2, "x"));
        AnotherPs2();
        _files.ShowRead(OfAnother());
        await GoneByAsync();
        Assert.Equal((true, "USB stick in the PS2"), (_files.CanCheckList, _files.ShownRow!.Name));

        // For the same one it is, though the page read it again meanwhile.
        _files.DiskChanged(new Place(PlaceKind.Partition, "+OPL"), null, new BayPartitionCheck(BayPartitionListState.Broken, false, 3, 2, "x"));
        _files.ShowRead(OfAnother());
        await Until(() => Quiet);
        Assert.False(_files.CanCheckList);
    });

    private FilesContext OfAnother()
    {
        var context = Context();
        return context with { Setup = context.Setup with { Info = context.Setup.Info with { ConsoleKey = BayConsoleInfo.Parse(_rig.Bay.ConsoleInfo).ConsoleKey } } };
    }

    // ---- Remove partition… ----

    [Fact]
    public Task APartitionRemovedLeavesTheNextOneShown() => RunAsync(async () =>
    {
        _rig.Bay.Partitions!.Add(new("+ZED", 1024));
        _rig.Bay.PathFolders.Add("hdd0:+ZED");
        _rig.Bay.PlaceSpaces["hdd0:+ZED"] = new(1L << 30, 1L << 29, 8192, true, 0);
        _rig.Set(Media + "/song.mp3", Made(50, 5));
        await OpenAsync("+MEDIA");
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal("Remove +MEDIA and its 1 file?", Assert.Single(_page.Asked).Title);
        Assert.Equal((CardNewsKind.Ok, "+MEDIA is removed", 1), (_page.Result!.News.Kind, _page.Result.News.Headline, _page.DiskReads));
        Assert.True(File.Exists(Path.Combine(_page.Result.ShowOnPc!, "song.mp3")));
        Assert.False(IsOnDisk("+MEDIA"));
        await GoneByAsync();
        Assert.Equal("+ZED", _files.ShownRow!.Name);
        Assert.Empty(_said);

        // The last of them: the one before.
        await _jobs.RemovePartitionAsync(new Place(PlaceKind.Partition, "+ZED"));
        await GoneByAsync();
        Assert.Equal("+OPL", _files.ShownRow!.Name);
    });

    // By a row's own menu, another place shown: that stays, with its folder and what is selected in it.
    [Fact]
    public Task AnotherPlaceStaysShownAsAPartitionGoes() => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", inner: "APPS");
        _files.Select(["BOOT.ELF"]);
        await _jobs.RemovePartitionAsync(MediaPlace);
        await GoneByAsync();
        Assert.Equal(("USB stick in the PS2", "BOOT.ELF"), (_files.ShownRow!.Name, Assert.Single(_files.Selected)));
        Assert.DoesNotContain(_files.Places, row => row.Name == "+MEDIA");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ANoOrACancelRemovesNothing(bool asked) => RunAsync(async () =>
    {
        await OpenAsync("+MEDIA");
        _page.Answers = _ => null;
        _page.Began = () =>
        {
            if (!asked)
            {
                _page.Stop!.Cancel();
            }
        };
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal((asked ? 1 : 0, 0, 0), (_page.Asked.Count, _rig.Bay.PartitionsRemoved.Count, _page.DiskReads));
        Assert.True(IsOnDisk("+MEDIA"));
        Assert.Equal("+MEDIA", _files.ShownRow!.Name);
    });

    // Its files that can't be read end the first remove; the next question names them.
    [Fact]
    public Task WhatCouldntBeCopiedIsNamedByTheNextQuestion() => RunAsync(async () =>
    {
        _rig.Set(Media + "/song.mp3", Made(50, 5));
        _rig.Set(Media + "/note.txt", Made(20, 6));
        _rig.Bay.PathReadStatus = path => path == Media + "/song.mp3" ? BayWire.StatusIo : 0;
        await OpenAsync("+MEDIA");
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal("+MEDIA is still on the hard disk", _page.Result!.News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        await GoneByAsync();
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(2, _page.Asked.Count);
        Assert.Contains(_page.Asked[1].Items, line => line == "song.mp3 can't be read to its end");
        Assert.Equal("+MEDIA is removed", _page.Result!.News.Headline);
        Assert.False(IsOnDisk("+MEDIA"));
    });

    // A menu item that starts from it: the page reads its setup again, which then has the places read by it.
    [Theory]
    [InlineData("hdd0:+MEDIA:pfs:/w.elf", 1)]
    [InlineData("mc0:/BOOT/BOOT.ELF", 0)]
    public Task ThePageReadsAgainWhereALauncherStartsFromIt(string starts, int times) => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", Context(Starting("w|" + starts)));
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(times, _page.Asked[0].Items.Count(line => line.StartsWith("Free HDBoot's menu item w starts", StringComparison.Ordinal)));
        Assert.Equal((CardNewsKind.Ok, times, times), (_page.Result!.News.Kind, _page.SetupReads, _page.AppReads));
    });

    // Loadout Bay names what a launcher starts also where no menu item does.
    [Fact]
    public Task OneALauncherStartsWithoutAnItemMakesTheReadOldToo() => RunAsync(async () =>
    {
        var setup = Starting("w|mc0:/BOOT/BOOT.ELF");
        await OpenAsync("USB stick in the PS2", Context(setup with { Info = setup.Info with { LaunchPaths = ["hdd0:+MEDIA/w.elf"] } }));
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal((CardNewsKind.Ok, 1), (_page.Result!.News.Kind, _page.SetupReads));
    });

    // What was cut short in it went with it, and what was told of it once: the bar says no more of either. One elsewhere stays, as all do where it is still there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AChangeCutShortGoesWithItsPartition(bool goes) => RunAsync(async () =>
    {
        CutReplace(Media + "/");
        _rig.Set(Media + "/Old/a.txt", Made(20, 3));
        _rig.Cut(FilesChange.Delete, Media + "/Old", null, null, copy: false, files: 2);
        CutReplace(Disk);
        await OpenStickAsync();
        await _putRights.LookAsync("ps2", _rig.Key);
        Assert.Equal(3, _putRights.Finds.Count);
        Assert.Contains("+MEDIA", _files.Bar!.News.Headline + _files.Bar.News.Detail, StringComparison.Ordinal);
        if (!goes)
        {
            _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        }

        var heard = 0;
        _putRights.Found += (_, _) => heard++;
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(goes, _page.Result!.News.Kind == CardNewsKind.Ok);
        Assert.Equal(goes ? 1 : 3, _putRights.Finds.Count);

        // Every page with a line of it is told, not only the tab, which reads the places again anyway.
        Assert.Equal(goes ? 1 : 0, heard);
        await GoneByAsync();
        Assert.Equal(goes ? "+OPL" : "+MEDIA", Place.Of(_files.Bar!.Find.Record.Ps2Path)!.Value.Place.Name);
        Assert.Equal(goes ? 1 : 3, _putRights.FindsOf(_rig.Key).Count);
    });

    [Fact]
    public Task AFailedRemoveLeavesItShown() => RunAsync(async () =>
    {
        await OpenAsync("+MEDIA");
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal((true, 1), (IsOnDisk("+MEDIA"), _page.DiskReads));
        await GoneByAsync();
        Assert.Equal("+MEDIA", _files.ShownRow!.Name);
    });

    // The page's read may still have a way that is gone, and it may go while the question stands: the PS2 is asked each time, as for a delete.
    [Theory]
    [InlineData(null, true)]
    [InlineData("before", true)]
    [InlineData("while", true)]
    [InlineData(null, false)]
    [InlineData("before", false)]
    [InlineData("while", false)]
    public Task TheLastWayIsJudgedByThePs2AsItIsNow(string? gone, bool item) => RunAsync(async () =>
    {
        const string Own = "Bay|hdd0:+MEDIA:pfs:/BAY.ELF";
        const string Apps = "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
        const string Other = "Other|mc0:/BOOT/BOOT.ELF";
        _rig.Set(Media + "/BAY.ELF", Made(40, 1));
        var info = _rig.Setup.Info;
        var setup = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText(item ? Own : Other, Apps))) with { Apps = [BayInApps()], Host = _rig.Setup.Host };
        setup = _rig.Bay.Holding(setup with { Info = setup.Info with { BayPath = "hdd0:+MEDIA/BAY.ELF" } });
        setup = setup with { Info = setup.Info with { ConsoleKey = info.ConsoleKey, OplPartition = info.OplPartition } };
        await OpenAsync("USB stick in the PS2", Context(setup));
        void Goes() => _rig.Bay.WithFile(FreeHdBootCnf, FileOf(FreeHdBootCnf, MenuText(Own)).Content!);
        if (gone == "before")
        {
            Goes();
        }

        _page.Answers = _ =>
        {
            if (gone == "while")
            {
                Goes();
            }

            return FileAnswer.Yes;
        };
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(gone == "before" ? 0 : 1, _page.Asked.Count);
        Assert.Equal(gone is not null, IsOnDisk("+MEDIA"));
        if (gone is not null)
        {
            Assert.Contains("Loadout Bay could no longer be started: keep +MEDIA", _page.Result!.News.Detail, StringComparison.Ordinal);

            // The page's read knew better ways: it reads again, or the menu went on offering this.
            Assert.Equal((1, 1), (_page.SetupReads, _page.DiskReads));
        }
    });

    // Loadout Bay keeps it by now, for a reason the tab's list doesn't have: the places are read again, and the menu says so.
    [Fact]
    public Task APartitionLoadoutBayKeepsByNowIsNotOfferedAgain() => RunAsync(async () =>
    {
        await OpenStickAsync();
        FileCommandState Remove() => Assert.Single(_files.MenuOf(_files.Places.Single(row => row.Name == "+MEDIA")));
        Assert.True(Remove().IsEnabled);
        _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "Another program needs this partition.");
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Warn, "Nothing was removed", 0), (_page.Result!.News.Kind, _page.Result.News.Headline, _page.SetupReads));
        await GoneByAsync();
        Assert.Equal((false, true), (Remove().IsEnabled, _page.Result.News.Detail.StartsWith(Remove().Reason!, StringComparison.Ordinal)));
    });

    // OPL reads its settings from another partition since the page's read, so this one may go, and with it the file the tab shows, changed and not saved.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ARemoveSaysThatOplsUnsavedChangesGo(bool unsaved) => RunAsync(async () =>
    {
        const string Settings = Media + "/conf_opl.cfg";
        _rig.Set(Settings, Latin1("hdd_mode=1\r\n"));
        _rig.Set(OplSettings, Latin1("hdd_mode=2\r\n"));
        var setup = Snapshot(LaunchersInfo("1").Replace("opl_partition=+OPL", "opl_partition=+MEDIA", StringComparison.Ordinal) + "console_id=0123456789ABCDEF\n", FileOf(Settings, "hdd_mode=1\r\n"), FileOf(OplSettings, "hdd_mode=2\r\n"));
        await OpenAsync("USB stick in the PS2", Context(setup));
        _page.Unsaved = unsaved ? new UnsavedSetup(Changed(setup), []) : UnsavedSetup.None;
        _page.Answers = _ => null;
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(unsaved, Assert.Single(_page.Asked).Body.Contains("Your unsaved changes on the OPL's settings tab go too.", StringComparison.Ordinal));
        Assert.True(IsOnDisk("+MEDIA"));
    });

    // The pages told are told whose disk it was.
    [Fact]
    public Task TheOtherPagesHearWhichPs2sDiskChanged() => RunAsync(async () =>
    {
        await OpenStickAsync();
        await _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(ListedPs2.WithoutOpl(_rig.Setup.Host, _rig.Setup.Info.ConsoleKey), _page.DiskOf);
        Assert.NotNull(_page.DiskOf!.ConsoleKey);
    });

    // ---- Which PS2 ----

    [Theory]
    [InlineData(FilesJobKind.MakePartition)]
    [InlineData(FilesJobKind.RemovePartition)]
    [InlineData(FilesJobKind.Repair)]
    public Task AnotherPs2sHardDiskIsLeftAlone(FilesJobKind kind) => RunAsync(async () =>
    {
        await OpenStickAsync();
        AnotherPs2();
        await PressDisk(kind);
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Warn, "Nothing was changed. Connect again to see what's there."), (_page.Result!.News.Kind, _page.Result.News.Detail));
    });

    // The same after the question, and where either has no ID, by which nobody can tell.
    [Theory]
    [InlineData(FilesJobKind.MakePartition, true)]
    [InlineData(FilesJobKind.RemovePartition, true)]
    [InlineData(FilesJobKind.Repair, true)]
    [InlineData(FilesJobKind.MakePartition, false)]
    [InlineData(FilesJobKind.RemovePartition, false)]
    [InlineData(FilesJobKind.Repair, false)]
    public Task AfterTheQuestionToo(FilesJobKind kind, bool told) => RunAsync(async () =>
    {
        if (kind == FilesJobKind.Repair)
        {
            Damage();
        }

        await OpenStickAsync();
        _page.Answers = question =>
        {
            if (told)
            {
                AnotherPs2();
            }
            else
            {
                _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("console_id=", "was_id=", StringComparison.Ordinal);
            }

            return new FileAnswer(0, 0, question.Text?.Initial ?? string.Empty);
        };
        await PressDisk(kind);
        Assert.Single(_page.Asked);
        Assert.Equal(CardNewsKind.Warn, _page.Result!.News.Kind);
        Assert.Contains(told ? "Another PS2" : "This may be another PS2", _page.Result.News.Headline, StringComparison.Ordinal);
        Assert.Equal((0, 0), (_rig.Bay.PartitionsMade.Count, _rig.Bay.PartitionsRemoved.Count));
        Assert.DoesNotContain(BayWire.PathFlagConfirmed, _rig.Bay.PartitionRepairs);
        Assert.True(IsOnDisk("+MEDIA"));
    });

    private Task PressDisk(FilesJobKind kind) => kind switch
    {
        FilesJobKind.MakePartition => _jobs.MakePartitionAsync(),
        FilesJobKind.RemovePartition => _jobs.RemovePartitionAsync(MediaPlace),
        _ => _jobs.RepairListAsync(),
    };

    // ---- Repair… ----

    private void Damage(BayPartitionListState state = BayPartitionListState.Repairable) => (_rig.Bay.PartListStatus, _rig.Bay.PartitionListState) = (BayWire.StatusIo, state);

    private PlaceRow DiskRow => _files.Places.Single(row => row.Kind == PlaceRowKind.DiskList);

    // Also from the damaged list's own card, where no folder is shown.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ARepairedListShowsItsPartitionsAgain(bool fromItsCard) => RunAsync(async () =>
    {
        Damage();
        await OpenStickAsync();
        if (fromItsCard)
        {
            _files.Open(DiskRow);
            await Until(() => Quiet && !_files.ShowsFolder);
        }

        Assert.False(_files.CanRepair);
        _page.Answers = _ =>
        {
            _rig.Bay.PartListStatus = 0;
            return FileAnswer.Yes;
        };
        await _jobs.RepairListAsync();
        Assert.Equal("Repair the hard disk's list of games?", Assert.Single(_page.Asked).Title);
        Assert.Equal((CardNewsKind.Ok, "The hard disk's list of games is repaired"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.Equal((1, 1), (_page.SetupReads, _page.DiskReads));
        await GoneByAsync();
        Assert.Contains(_files.Places, row => row.Name == "+MEDIA");

        // The one before the repair, that the list couldn't be read, is all the tab said of it by itself.
        Assert.Single(_said);
    });

    // What a repair can't make whole has none, and the row knows it from then on without another look.
    [Fact]
    public Task AListNobodyCanRepairIsNeverAskedAbout() => RunAsync(async () =>
    {
        Damage(BayPartitionListState.Broken);
        await OpenStickAsync();
        await _jobs.RepairListAsync();
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Error, "Loadout can't use the hard disk's list of games"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        await GoneByAsync();
        Assert.Equal(("Its list is damaged", false, false), (DiskRow.Detail, _files.CanCheckList, _files.CanRepair));
        Assert.Equal([0u], _rig.Bay.PartitionRepairs);
        Assert.Single(_said);
    });

    // Beside the news of the look alone, and never of a list beyond repair.
    [Theory]
    [InlineData(BayPartitionListState.Repairable, true)]
    [InlineData(BayPartitionListState.Broken, false)]
    public Task ARepairIsOfferedBesideAListItCanMend(BayPartitionListState state, bool offered) => RunAsync(async () =>
    {
        Damage(state);
        await OpenStickAsync();
        _files.CheckList();
        await Until(() => _files.Look is null && Quiet && _said.Count > 1);
        Assert.Equal((offered, offered), (_files.CanRepair, _files.OffersRepair(_said[^1])));
        Assert.False(_files.OffersRepair(_said[0]));
    });

    [Fact]
    public Task AListThatIsAnotherByTheYesIsAskedAboutAgain() => RunAsync(async () =>
    {
        Damage();
        await OpenStickAsync();
        _page.Answers = _ =>
        {
            _rig.Bay.PartitionRepairKind = BayPartitionRepairKind.Gap;
            return _page.Asked.Count == 1 ? FileAnswer.Yes : null;
        };
        await _jobs.RepairListAsync();
        Assert.Equal(2, _page.Asked.Count);
        Assert.NotEqual(_page.Asked[0].Note, _page.Asked[1].Note);
        Assert.Null(_page.Result);
        Assert.DoesNotContain(BayWire.PathFlagConfirmed, _rig.Bay.PartitionRepairs);
    });

    // ---- Closing, and Cancel ----

    [Theory]
    [InlineData(FilesJobKind.MakePartition, "Loadout is making +FILES. Close it once that is done.")]
    [InlineData(FilesJobKind.RemovePartition, "Loadout is removing +MEDIA. Close it once that is done.")]
    [InlineData(FilesJobKind.Repair, "Loadout is repairing the hard disk's list of games. Close it once that is done.")]
    public Task TheStepItselfKeepsTheWindowOpen(FilesJobKind kind, string waits) => RunAsync(async () =>
    {
        if (kind == FilesJobKind.Repair)
        {
            Damage();
        }

        await OpenStickAsync();
        _page.Answers = question => new FileAnswer(0, 0, question.Text?.Initial ?? string.Empty);
        var told = new List<(bool CanStop, string? Waits)>();
        _page.Shown = () => told.Add((_page.Lines[^1].CanStop, _jobs.ClosingWaits));
        await PressDisk(kind);
        Assert.Equal((false, waits), told[^1]);
    });

    // ---- Show in Files ----

    [Fact]
    public Task AFileAnotherTabNamesIsSelectedInItsFolder() => RunAsync(async () =>
    {
        await OpenStickAsync();
        Assert.True(_files.ShowFile("hdd0:+OPL/song.mp3"));
        await Until(() => _files.ShowsFolder && Quiet);
        Assert.Equal(("+OPL", "song.mp3"), (_files.ShownRow!.Name, Assert.Single(_files.Selected)));
        Assert.True(_files.ShowFile(Stick + "APPS/BOOT.ELF"));
        await Until(() => _files.ShowsFolder && Names is ["BOOT.ELF"]);
        Assert.Equal(["BOOT.ELF"], _files.Selected);
        Assert.StartsWith("1 of 1", _files.Footer, StringComparison.Ordinal);

        // One that went since: its folder, and the footer says so until something else is opened.
        Assert.True(_files.ShowFile(Stick + "APPS/gone.cfg"));
        await Until(() => _files.ShowsFolder && _files.Footer.Length > 0);
        Assert.Equal("gone.cfg isn't there any more. This is APPS on the USB stick.", _files.Footer);
        Assert.Empty(_files.Selected);
    });

    // The stick's names have no case: a launcher's settings may write one in another than the stick does. The hard disk's have one.
    [Theory]
    [InlineData(Stick + "APPS/boot.elf", "BOOT.ELF")]
    [InlineData(Disk + "SONG.MP3", null)]
    public Task AFileInAnotherCaseIsThereOnTheStickAlone(string path, string? selected) => RunAsync(async () =>
    {
        await OpenStickAsync();
        Assert.True(_files.ShowFile(path));
        await Until(() => _files.ShowsFolder && Quiet && !Names.Contains("a.txt"));
        await Until(() => selected is null == _files.Footer.Contains("any more", StringComparison.Ordinal));
        Assert.Equal(selected is null ? [] : [selected], _files.Selected);
        if (selected is not null)
        {
            Assert.Equal(path[..^8] + selected, _files.SelectedPath);
        }
    });

    // Before the tab was ever shown, it opens there at once.
    [Fact]
    public Task TheTabOpensOnAFileAskedForBeforeItReadAnything() => RunAsync(async () =>
    {
        Assert.False(_files.ShowFile(Disk + "song.mp3"));
        _files.ShowRead(Context());
        Assert.True(_files.ShowFile(Disk + "song.mp3"));
        _files.Show(true);
        await Until(() => _files.ShowsFolder && Quiet);
        Assert.Equal(("+OPL", "song.mp3"), (_files.ShownRow!.Name, Assert.Single(_files.Selected)));
    });

    [Fact]
    public Task WhileAJobRunsNoOtherTabMovesIt() => RunAsync(async () =>
    {
        await OpenStickAsync();
        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                goes.Wait(Limit);
            }
        };
        _files.Select(["a.txt"]);
        var job = _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.False(_files.ShowFile(Disk + "song.mp3"));
        Assert.Equal(CardTexts.WaitForPage, _files.Footer);
        goes.Set();
        await job;
        Assert.Equal("USB stick in the PS2", _files.ShownRow!.Name);
    });

    // The menu another tab shows may change while this one is hidden.
    [Fact]
    public Task TheMenusReasonIsAskedForAgainAsTheTabIsShown() => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", inner: "APPS");
        _files.Select(["BOOT.ELF"]);
        FileCommandState Add() => _files.Actions.RowMenu.Single(item => item.Command == FileCommand.AddToMenu);
        Assert.True(Add().IsEnabled);
        _files.Show(false);
        _files.MenuOff = path => path + " is off.";
        _files.Show(true);
        Assert.Equal("mass0:/APPS/BOOT.ELF is off.", Add().Reason);
    });
}
