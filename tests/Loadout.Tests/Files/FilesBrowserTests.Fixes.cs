using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>The tab's view.</summary>
public sealed partial class FilesBrowserTests
{
    private PlaceRow DiskRow => _files.Places.Single(row => row.Kind is PlaceRowKind.DiskList);

    // Something is shown, or is on its way: never an empty pane for good.
    private async Task ShowsSomethingAsync() => await Until(() => _files.Pane.Rows.Count > 0 || _files.Pane.Card is not null);

    // ---- A damaged list of the hard disk ----

    // The look reads the whole disk's list and holds Loadout Bay until it ends: nobody asked for it.
    [Fact]
    public Task ADamagedListIsNeverLookedAtUnasked() => RunAsync(async () =>
    {
        _rig.Bay.PartListStatus = BayWire.StatusIo;
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        await OpenedAsync();
        _files.Open("APPS");
        await Until(() => ShowsFolder("APPS") && RoomsAreRead);
        _files.Open(DiskRow);
        await Task.Delay(50);

        Assert.Empty(_rig.Bay.PartitionRepairs);
        Assert.Equal("Loadout can't read the hard disk's list of games", Assert.Single(_said).Headline);
        Assert.Equal("Loadout can't read the hard disk's list of games", _files.Pane.Card!.Headline);
        Assert.Equal(["Check it\u2026"], _files.Pane.Card.Buttons);
        Assert.Equal(("Can't be listed", "Not read"), (DiskRow.Name, DiskRow.Detail));
    });

    // ---- No empty pane ----

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task ARowClickedAfterAReadOfThePlacesThatCameToNothingReadsThem(bool cancelled, bool disk) => RunAsync(async () =>
    {
        _files.Show(true);
        if (cancelled)
        {
            using (await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None))
            {
                _files.ShowRead(Context());
                _files.Cancel();
            }
        }
        else
        {
            _connectFails = new LoadoutBayException("The PS2 didn't answer.") { Unreachable = true };
            _files.ShowRead(Context());
            await Until(() => _files.Pane.Card is not null);
            _connectFails = null;
        }

        // Nothing reads: no row says so.
        Assert.Equal(["Connect again"], _files.Pane.Card!.Buttons);
        Assert.All(_files.Places, row => Assert.DoesNotContain(FilesTexts.Reading, row.Name + row.Detail, StringComparison.Ordinal));
        Assert.Equal((FilesTexts.RoomNotRead, FilesTexts.RoomNotRead), (_files.Places[0].Detail, DiskRow.Name));
        _files.Open(disk ? DiskRow : _files.Places[0]);
        await ShowsSomethingAsync();
        Assert.Equal(["APPS", "film.mkv"], Names);
        Assert.Contains(_files.Places, row => row.Name == "+OPL");
    });

    // ---- Rows from before ----

    [Fact]
    public Task ACancelledReadAfterAnotherTabsJobIsStillOwed() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Show(false);
        _rig.Put("mass0:/new.txt");
        _files.Touched();
        using (await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None))
        {
            _files.Show(true);
            _files.Cancel();
        }

        Assert.Equal(["APPS", "film.mkv"], Names);
        Assert.Contains("from before", _files.Footer, StringComparison.Ordinal);
        _files.Show(false);
        _files.Show(true);
        await Until(() => Names.Length == 3);
        Assert.Equal("3 items", _files.Footer);
    });

    [Fact]
    public Task AnotherStickPutInBetweenTwoClicksHasItsOwnRoom() => RunAsync(async () =>
    {
        await OpenedAsync();
        Assert.StartsWith("1 GB free", _files.Pane.Room, StringComparison.Ordinal);
        _rig.PutIn(CopyRig.AnotherStick);
        _rig.Bay.PlaceSpaces["mass0:/"] = _rig.Bay.PlaceSpaces["mass0:/"] with { Free = 1L << 31 };
        using var count = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPlaceSpace)
            {
                count.Wait(Limit);
            }
        };
        _files.Open("APPS");
        await Until(() => ShowsFolder("APPS"));

        // Never the last one's room beside this one's files.
        Assert.Equal((FilesTexts.Reading, FilesTexts.Reading), (_files.Places[0].Detail, _files.Pane.Room));
        count.Set();
        await Until(() => RoomsAreRead);
        Assert.Equal("2 GB free", _files.Places[0].Detail);
    });

    // Its files would stand among the first one's places, judged by what Loadout knows of that one.
    [Fact]
    public Task AnotherPs2AtTheAddressIsToldAndNoneOfItsFilesShow() => RunAsync(async () =>
    {
        await OpenedAsync();
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        _files.Open("APPS");
        await ShowsSomethingAsync();
        Assert.Empty(Names);
        Assert.Equal((Ps2Texts.AnswersAt(Context().Setup.Host), "Connect again"), (_files.Pane.Card!.Headline, Assert.Single(_files.Pane.Card.Buttons)));
        Assert.DoesNotContain(_files.Places, row => row.Name == "+OPL");

        // Clicks go on telling it, until the page reads that PS2.
        _files.Open(_files.Places[0]);
        await Until(() => _files.Pane.Card is not null);
        Assert.Equal(Ps2Texts.AnswersAt(Context().Setup.Host), _files.Pane.Card!.Headline);
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty));
    });

    // Without a folder shown only the rooms are read, and they tell it too.
    [Fact]
    public Task AnotherPs2IsToldByTheRoomsAsWell() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(Row("Memory card 2"));
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        _files.Touched();
        await Until(() => _files.Pane.Card!.Headline == Ps2Texts.AnswersAt(Context().Setup.Host));
        Assert.DoesNotContain(_files.Places, row => row.Name == "+OPL");
    });

    // ---- The look a person asks for ----

    private void Damage(BayPartitionListState state = BayPartitionListState.Repairable)
    {
        _rig.Bay.PartListStatus = BayWire.StatusIo;
        _rig.Bay.PartitionListState = state;
    }

    // F4 of the big test: nothing says that the partition shown is gone while the list of them can't be read.
    [Fact]
    public Task APartitionWhoseListCantBeReadIsntCalledGone() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(Row("+MEDIA"));
        await Until(() => Names is ["song.mp3"]);
        Damage();
        _files.ShowRead(Context());
        await Until(() => _files.Pane.Card is not null && RoomsAreRead);
        Assert.Equal(("Loadout can't read the hard disk's list of games", DiskRow.Key), (_files.Pane.Card!.Headline, _files.ShownRow?.Key));
        Assert.Equal(["Check it\u2026"], _files.Pane.Card.Buttons);

        // What the look finds stands there as well.
        _files.CheckList();
        await Until(() => _files.Pane.Card is { Buttons: ["Repair\u2026"] } && _rig.Turn.Holder is null);

        // Read again, the partition is there with its files.
        Damage(BayPartitionListState.Whole);
        _rig.Bay.PartListStatus = 0;
        _files.ShowRead(Context());
        await Until(() => Names is ["song.mp3"] && RoomsAreRead);
        Assert.Equal("+MEDIA", _files.ShownRow?.Name);
    });

    // The disk itself is out: not the partition alone.
    [Fact]
    public Task APartitionOfADiskThatIsOutIsntCalledGone() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(Row("+MEDIA"));
        await Until(() => Names is ["song.mp3"]);
        _rig.Bay.PartListStatus = BayWire.StatusNoDevice;
        _files.ShowRead(Context());
        await Until(() => _files.Pane.Card is not null && RoomsAreRead);
        Assert.Equal(FilesTexts.NoDiskCard.Headline, _files.Pane.Card!.Headline);
    });

    // Another page's Connect went well, and this tab still says that the connection was lost.
    [Fact]
    public Task ATabThatSaysTheConnectionWasLostReadsAgainOnceItIsBack() => RunAsync(async () =>
    {
        await OpenedAsync();
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        _files.Open("APPS");
        await Until(() => _files.Pane.Card?.Headline == "The connection to Loadout Bay was lost");
        _files.Show(false);
        _connectFails = null;
        var asked = _hosts.Count;
        _files.ConnectionIsBack();
        await Task.Delay(30);
        Assert.Equal(asked, _hosts.Count);
        _files.Show(true);
        await Until(() => ShowsFolder("APPS") && RoomsAreRead);

        // One that shows a folder has nothing to say of it, and reads nothing.
        asked = _hosts.Count;
        _files.ConnectionIsBack();
        await Task.Delay(30);
        Assert.Equal((asked, true), (_hosts.Count, ShowsFolder("APPS")));
    });

    // Installed Games found the list unreadable, and this tab still lists the partitions of its own read before that.
    [Fact]
    public Task AListAnotherPageCouldntReadIsReadHereAgain() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Show(false);
        Damage();
        _files.ListCantBeRead();
        _files.Show(true);
        await Until(() => _files.CanCheckList && RoomsAreRead);
        Assert.Equal("Not read", DiskRow.Detail);

        // Known here already: what is offered stays.
        var asked = _hosts.Count;
        _files.ListCantBeRead();
        await Task.Delay(30);
        Assert.Equal(asked, _hosts.Count);
    });

    // Loadout Bay looks until the event is set.
    private ManualResetEventSlim SlowLook()
    {
        var ends = new ManualResetEventSlim();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                ends.Wait(Limit);
            }
        };
        return ends;
    }

    [Fact]
    public Task TheLookHoldsLoadoutBayUntilItAnswersAndOnlyThenTheRowSaysMore() => RunAsync(async () =>
    {
        Damage();
        using var ends = SlowLook();
        await OpenedAsync();
        _files.Open(DiskRow);
        Assert.True(_files.CanCheckList);
        Assert.Null(_files.Look);
        _files.CheckList();
        Assert.False(_files.CanCheckList);
        await Until(() => _rig.Bay.Commands.Contains(BayWire.CommandPartRepair));
        await Until(() => _files.CancelTip == "Stops waiting for it. Loadout Bay finishes looking at the list first.");
        Assert.Equal((CardNewsKind.Busy, "Looking at the hard disk's list of games", true), (_files.Look!.Kind, _files.Look.Headline, _files.CanCancel));
        _files.CheckList();

        // Another page waits for it, as does a folder clicked, which says for what; the look isn't started again.
        var other = _rig.Turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None);
        _files.Open(_files.Places[0]);
        _clock.Advance(FilesBrowser.SaidAfter);
        _clock.Advance(FilesBrowser.CancelAfter);
        await Until(() => _files.Line == "Waiting for Loadout Bay. It is looking at the hard disk's list of games.");
        Assert.Equal((BayUse.Files, false, "Not read"), (_rig.Turn.Holder, other.IsCompleted, DiskRow.Detail));
        Assert.Equal(FilesTexts.CancelReadTip, _files.CancelTip);
        Assert.Single(_said);

        ends.Set();
        (await other).Dispose();
        await Until(() => ShowsFolder(string.Empty) && RoomsAreRead);
        Assert.Equal((0u, null, false), (Assert.Single(_rig.Bay.PartitionRepairs), _files.Look, _files.CanCheckList));
        Assert.Equal(["Loadout can't read the hard disk's list of games", "The hard disk's list of games needs a repair"], _said.Select(news => news.Headline));
        Assert.Equal("Its list needs a repair", DiskRow.Detail);
        _files.Open(DiskRow);
        Assert.Equal(["Repair\u2026"], _files.Pane.Card!.Buttons);
    });

    // Closing the connection wouldn't stop Loadout Bay: it would look on, and answer nobody.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ALookLeftAloneKeepsLoadoutBaysTurnAndItsAnswerCounts(bool connects) => RunAsync(async () =>
    {
        Damage();
        using var ends = SlowLook();
        await OpenedAsync();
        _files.CheckList();
        await Until(() => _rig.Bay.Commands.Contains(BayWire.CommandPartRepair));
        await Until(() => _files.CancelTip != FilesTexts.CancelReadTip);
        if (connects)
        {
            _files.PageReads();
        }
        else
        {
            _files.Cancel();
            Assert.Equal((CardNewsKind.Info, "Loadout Bay finishes looking at the list first", false), (_files.Look!.Kind, _files.Look.Headline, _files.CanCancel));
        }

        await Task.Delay(50);
        Assert.Equal(BayUse.Files, _rig.Turn.Holder);
        ends.Set();
        await Until(() => DiskRow.Detail == "Its list needs a repair");
        await Until(() => _files.Look is null && _rig.Turn.Holder is null);
        Assert.Equal(2, _said.Count);
    });

    [Fact]
    public Task ALookStillWaitingForItsTurnIsCancelled() => RunAsync(async () =>
    {
        Damage();
        await OpenedAsync();
        for (var time = 0; time < 2; time++)
        {
            using (await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None))
            {
                _files.CheckList();
                _clock.Advance(TimeSpan.FromSeconds(2));
                await Until(() => _files.Look!.Headline == BayTurn.Waiting);
                Assert.Equal(("An install is using it.", FilesTexts.CancelReadTip), (_files.Look!.Detail, _files.CancelTip));
                if (time == 0)
                {
                    _files.Cancel();
                }
                else
                {
                    _files.PageReads();
                }

                Assert.Null(_files.Look);
            }

            await Task.Delay(50);
            Assert.True(_files.CanCheckList);
        }

        Assert.Empty(_rig.Bay.PartitionRepairs);
        Assert.Single(_said);
    });

    // What isn't damage is said, and the look stays on offer where nothing came of it.
    [Theory]
    [InlineData("whole", "The hard disk's list of games is whole", false, "Connect again")]
    [InlineData("old", "Loadout couldn't look at the hard disk's list of games", true, "Check it\u2026")]
    [InlineData("lost", "The connection to Loadout Bay was lost", true, "Check it\u2026")]
    public Task ALookThatFindsNoDamageSaysWhatItCameTo(string way, string headline, bool again, string button) => RunAsync(async () =>
    {
        Damage(BayPartitionListState.Whole);
        _rig.Bay.KnowsPartRepair = way != "old";
        await OpenedAsync();
        _connectFails = way == "lost" ? new LoadoutBayException("Off.") { Unreachable = true } : null;
        _files.Open(DiskRow);
        _files.CheckList();
        await Until(() => _said.Count > 1);
        Assert.Equal((headline, again, "Not read"), (_said[1].Headline, _files.CanCheckList, DiskRow.Detail));
        Assert.Equal([button], _files.Pane.Card!.Buttons);
        Assert.Null(_files.Look);
    });

    [Fact]
    public Task TheLookStaysOnOfferWhereTheRoomsCouldntBeRead() => RunAsync(async () =>
    {
        Damage();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPlaceSpace)
            {
                throw new IOException("The PS2 went off.");
            }
        };
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => _files.Places.Count > 0 && _files.Places[0].Detail == FilesTexts.RoomNotRead && _rig.Turn.Holder is null);
        Assert.True(_files.CanCheckList);
    });

    // ---- What the page hears of Loadout Bay ----

    [Fact]
    public Task ThePageHearsWhichLoadoutBayAnsweredAndThatItWasLost() => RunAsync(async () =>
    {
        List<string?> heard = [];
        _files.Answered += (_, version) => heard.Add(version);
        await OpenedAsync();
        Assert.Equal([LoadoutBayClient.DeleteStepsBayVersion], heard.Distinct());
        heard.Clear();

        // Loadout Bay's own refusal is an answer.
        _rig.Bay.PathListStatus = _ => BayWire.StatusIo;
        _files.Open("APPS");
        await Until(() => _files.Pane.Card is not null);
        Assert.DoesNotContain(null, heard);
        heard.Clear();
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        _files.Open("APPS");
        await Until(() => _files.Pane.Card is not null);
        Assert.Equal([null], heard);
    });

    // An error nobody foresaw in the look for versions leaves no run behind that the next selection would stop.
    [Fact]
    public Task AnErrorInTheLookForVersionsIsToldAndTheNextFileIsLookedFor() => RunAsync(async () =>
    {
        _rig.Put("mass0:/other.txt");
        await OpenedAsync();
        _files.ReadVersions = (_, _, _, _, _) => throw new InvalidOperationException("Unforeseen.");
        _files.Select(["film.mkv"]);
        await Task.Delay(30);
        _clock.Advance(TimeSpan.FromMilliseconds(150));
        await Until(() => _unexpected.Count > 0);
        _unexpected.Clear();
        _files.ReadVersions = KnownVersions.Read;
        _files.Select(["other.txt"]);
        await Task.Delay(30);
        _clock.Advance(TimeSpan.FromMilliseconds(150));
        await Until(() => _files.Actions.LooksFor is null);
    });

    // ---- What no test told ----

    [Fact]
    public Task TheRoomsGoOnAfterAConnectWithoutAnAnswer() => RunAsync(async () =>
    {
        using var counts = new ManualResetEventSlim();
        HoldRooms(counts);
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty) && Asked("mass0:/") + Asked("hdd0:+OPL") > 0);
        _files.PageReads();
        counts.Set();
        await Task.Delay(50);
        Assert.Equal(FilesTexts.Reading, _files.Places[0].Detail);
        _files.PageReadEnded();
        await Until(() => RoomsAreRead);
        Assert.Equal("1 GB free", _files.Places[0].Detail);
    });

    [Fact]
    public Task CancelLeavesTheRooms() => RunAsync(async () =>
    {
        using var counts = new ManualResetEventSlim();
        HoldRooms(counts);
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty) && Asked("mass0:/") + Asked("hdd0:+OPL") > 0);
        _files.Open("APPS");
        _files.Cancel();
        counts.Set();
        await Until(() => RoomsAreRead);
        Assert.Equal("Reading the PS2's files was cancelled", _files.Pane.Card!.Headline);
    });

    [Fact]
    public Task ACardsRowClickedWhileAFolderIsReadStopsThatRead() => RunAsync(async () =>
    {
        await OpenedAsync();
        using var read = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse)
            {
                read.Wait(Limit);
            }
        };
        _files.Open("APPS");
        await Until(() => Listed("mass0:/APPS") == 1);
        _files.Open(Row("Memory card 2"));
        read.Set();
        await Task.Delay(100);
        Assert.Equal(("No PS2 memory card in slot 2", "Memory card 2"), (_files.Pane.Card!.Headline, _files.ShownRow!.Name));
        Assert.Empty(Names);
    });

    // The setup's look missed it; its room tells that it is in.
    [Fact]
    public Task TheCardOfAPortThatHasAStickAfterAllGivesWayToItsFiles() => RunAsync(async () =>
    {
        using var counts = new ManualResetEventSlim();
        HoldRooms(counts);
        _files.Show(true);
        _files.ShowRead(Context(stick: false));
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(["ART"], Names);
        _files.Open(_files.Places[0]);
        Assert.Equal("No USB stick is in the PS2", _files.Pane.Card!.Headline);
        counts.Set();
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(["APPS", "film.mkv"], Names);
        Assert.Equal("USB stick in the PS2", _files.ShownRow!.Name);
    });

    // The first folder of the stick, after its room was read: nothing but the read itself tells that another one came.
    [Fact]
    public Task AStickSwappedDuringTheReadOfAFolderHasItsRoomReadAgain() => RunAsync(async () =>
    {
        for (var i = 0; i < 600; i++)
        {
            _rig.Put("mass0:/MANY/f" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), 1);
        }

        await OpenedAsync(Context(stick: false));
        Assert.Equal("+OPL", _files.ShownRow!.Name);
        var pages = 0;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathBrowse && path.StartsWith("mass0:", StringComparison.Ordinal) && ++pages == 2)
            {
                _rig.PutIn(CopyRig.AnotherStick);
            }
        };
        var asked = Asked("mass0:/");
        _files.Open(_files.Places[0]);
        _files.Open("MANY");
        await Until(() => ShowsFolder("MANY") && _said.Count > 0);
        await Until(() => Asked("mass0:/") == asked + 1 && RoomsAreRead);
        Assert.Equal("The USB stick in the PS2 changed since Loadout read it", _said[0].Headline);
    });

    [Fact]
    public Task AfterAJobTheSlotsAreLookedAtAgainAndTheCardsRoomsRead() => RunAsync(async () =>
    {
        _rig.Bay.Cards[0] = new FakeCard();
        await OpenedAsync();
        Assert.Equal((1, 0, "No card"), (Asked("mc0:/"), Asked("mc1:/"), Row("Memory card 2").Detail));
        _rig.Bay.Cards[1] = new FakeCard();
        _files.Touched();
        await Until(() => Row("Memory card 2").Detail.EndsWith("free", StringComparison.Ordinal) && RoomsAreRead);
        Assert.Equal((2, 1), (Asked("mc0:/"), Asked("mc1:/")));
    });

    // A save copied to the card since is one by what the Memory cards tab read of it, without a read here.
    [Fact]
    public Task WhatTheMemoryCardsTabReadsJudgesTheFolderShown() => RunAsync(async () =>
    {
        _rig.Bay.Cards[0] = new FakeCard().WithFolder("BASLUS-1").WithFile("BASLUS-1/icon.sys", new byte[964]);
        await OpenedAsync(OnCard("OTHER"));
        _files.Open(Row("Memory card 1"));
        await Until(() => ShowsFolder(string.Empty));
        Assert.Null(_files.Pane.Note);
        var connections = _hosts.Count;
        _files.Knows(OnCard("BASLUS-1"));
        Assert.Equal(FolderNoteLink.MemoryCards, _files.Pane.Note?.Link);
        Assert.Equal(connections, _hosts.Count);
    });

    // Deep in a save the page's read of the card has nothing of, the save's top folder tells that it is one.
    [Fact]
    public Task AFolderInASaveIsJudgedByTheSavesTopFolder() => RunAsync(async () =>
    {
        _rig.Bay.Cards[0] = new FakeCard().WithFolder("BASLUS-1").WithFile("BASLUS-1/icon.sys", new byte[964]).WithFolder("BASLUS-1/SUB").WithFile("BASLUS-1/SUB/a", new byte[10]);
        await OpenedAsync(OnCard("OTHER"));
        _files.Open(Row("Memory card 1"));
        await Until(() => ShowsFolder(string.Empty));
        _files.Open("BASLUS-1/SUB");
        await Until(() => ShowsFolder("BASLUS-1/SUB"));
        Assert.Equal(FolderNoteLink.MemoryCards, _files.Pane.Note?.Link);
        _files.Select(["a"]);
        Assert.False(_files.Actions.Buttons.Single(button => button.Command == FileCommand.Delete).IsEnabled);
    });

    [Fact]
    public Task AFindMarksItsRowInTheFolderShown() => RunAsync(async () =>
    {
        var sent = PutRightRig.Made(7000, 2);
        var card = _rig.Bay.Cards[0] = new FakeCard();
        card.Put("b", sent[..3000], _rig.Bay.PathClock);
        card.Put("b.part", sent, _rig.Bay.PathClock);
        card.Put("c", sent[..3000], _rig.Bay.PathClock);
        card.Put("c.part", sent, _rig.Bay.PathClock);
        var key = Context().Setup.Info.ConsoleKey!;
        foreach (var name in "bc")
        {
            _rig.Records.Open(
                new FilesRecord(0, key, FilesChange.Write, "mc0:/" + name, null, null, null, sent.Length, PutRightRig.Hash(sent), null, null, _rig.Clock.GetUtcNow(), PlaceMark.None),
                withoutCopy: true);
        }

        await OpenedAsync();
        _files.Open(Row("Memory card 1"));
        await Until(() => ShowsFolder(string.Empty));
        var before = _files.Pane;
        await _putRights.LookAsync("ps2", key);
        Assert.Equal("1 of 2", _files.Bar?.Count);
        Assert.NotSame(before, _files.Pane);
        Assert.Equal(_putRights.Finds.Count(find => find is { Unsure: false }), _files.Pane.Rows.Count(row => row.State == FileRowState.DidntFinish));
    });

    [Fact]
    public Task ThePs2sOwnPartitionsOpenForTheOneShown() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Fold(true);
        _files.Open(Row("__system"));
        await Until(() => ShowsFolder(string.Empty) && Names is ["kept.bin"]);
        _files.Fold(false);
        Assert.Equal(PlaceRowKind.OwnPartitions, _files.ShownRow!.Kind);
        _files.Open(string.Empty);
        Assert.Equal("__system", _files.ShownRow!.Name);
        await Until(() => ShowsFolder(string.Empty));
    });

    [Fact]
    public Task RecordsThatCantBeReadCostOnlyTheirMarks() => RunAsync(async () =>
    {
        await OpenedAsync();
        _rig.BreakRecords();
        _files.Open("APPS");
        await ShowsSomethingAsync();
        Assert.Equal(["CFG", "BOOT.ELF"], Names);
        Assert.Contains(_rig.Log.Recent, line => line.Contains("Loadout couldn't read its records of the files on the PS2", StringComparison.Ordinal));
    });

    private int Asked(string place) => _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPlaceSpace && request.Path == place);

    private void HoldRooms(ManualResetEventSlim until) => _rig.Bay.BeforePathRequest = (command, _) =>
    {
        if (command == BayWire.CommandPlaceSpace)
        {
            until.Wait(Limit);
        }
    };

    // Memory card 1 as the Memory cards tab read it, with one save.
    private FilesContext OnCard(string save)
    {
        var context = Context();
        context = context with { Setup = context.Setup with { Card1 = true } };
        return context with { Card1 = PanesScene.Card1(context.Setup, (save, ["icon.sys", "data"])) };
    }
}
