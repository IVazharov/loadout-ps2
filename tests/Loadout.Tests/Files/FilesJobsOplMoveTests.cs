using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// Another size for OPL's partition, the switch back, Finish and the watch over a change found running, from a press on the Files tab to their end
/// (FilesJobs.OplMove.cs). The PS2 does the first two by itself: Cancel takes the new partition away, and closing Loadout never does.
/// </summary>
public sealed class FilesJobsOplMoveTests : IDisposable
{
    private const string Stops = "Stopping. Loadout ends the step it is at first";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly OplLookRig _rig = new();
    private readonly FilesPutRights _putRights;
    private readonly FilesBrowser _files;
    private readonly FilesJobs _jobs;
    private readonly Page _page;
    private readonly List<Exception> _unexpected = [];
    private readonly List<(string? Key, FilesResult Result)> _ran = [];

    public FilesJobsOplMoveTests()
    {
        var rig = Opl.Rig;
        _putRights = new FilesPutRights(rig.Turn, (_, ct) => rig.ConnectAsync(ct), rig.Records, rig.Copies, rig.Log);
        _files = new FilesBrowser(rig.Turn, (_, ct) => rig.ConnectAsync(ct), rig.Copies, _putRights, rig.Log, "0.12.0", clock: rig.Clock);
        _page = new Page(this);
        _jobs = JobsNow();
    }

    // With what the rig brings by now.
    private FilesJobs JobsNow() => new(
        _page, _files, Opl.Rig.Turn, (_, ct) => Opl.Rig.ConnectAsync(ct), Opl.Rig.Copies, Opl.Rig.Records, _putRights, files => Opl.Rig.Recycle(files), _ => true, Opl.Rig.Log, _unexpected.Add, Opl.Rig.Clock)
    {
        Opl = Opl.Runner.Opl,
        OplChanged = (key, result) =>
        {
            _ran.Add((key, result));
            _rig.Look.Ran(key, result);
        },
    };

    public void Dispose()
    {
        Assert.Empty(_unexpected);
        _files.Dispose();
        _rig.Dispose();
    }

    private OplRunRig Opl => _rig.Opl;

    private FakeLoadoutBay Bay => _rig.Bay;

    private bool IsThere(string partition) => Bay.Partitions!.Exists(each => each.Name == partition);

    // A Cancel, and not the settle of an older change.
    private int Cancels => Bay.OplCancels.Count(cancel => !cancel.Settles);

    private static async Task Until(Func<bool> there)
    {
        for (var i = 0; !there(); i++)
        {
            Assert.True(i < 4000, "It never came.");
            await Task.Delay(5);
        }
    }

    // On the window's thread, with the tab showing a read of the PS2 or none.
    private async Task OnTheTabAsync(Func<Task> test, bool read = true)
    {
        if (read)
        {
            await Opl.ReadAsync();
            Opl.Setup = _rig.Look.Judged(Opl.Setup!);
        }

        using var window = new OneThread();
        await window.Run(async () =>
        {
            _files.Show(true);
            if (read)
            {
                _files.ShowRead(Opl.Context);
                await Until(() => _files.ShowsFolder && Opl.Rig.Turn.Holder is null);
            }

            Opl.Clear();
            await test();
        }).WaitAsync(Limit);
    }

    private PlaceRow Row(string partition) => _files.Places.Single(each => each.Name == partition);

    private async Task OpenAsync(string partition)
    {
        _files.Open(Row(partition));
        await Until(() => _files.ShowsFolder && _files.ShownRow?.Name == partition && Opl.Rig.Turn.Holder is null);
    }

    // On the window's thread while Loadout Bay waits with its answer.
    private static void On(SynchronizationContext window, Action work)
    {
        using var done = new ManualResetEventSlim();
        Exception? failed = null;
        window.Post(
            _ =>
            {
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    failed = ex;
                }

                done.Set();
            },
            null);
        Assert.True(done.Wait(Limit));
        Assert.Null(failed);
    }

    // Once, on the window's thread, as the PS2 is asked how far the job is while it is at that step.
    private void At(OplMoveStep step, Action work)
    {
        var window = SynchronizationContext.Current!;
        var (now, done) = (OplMoveStep.None, false);
        Bay.OplStepsPerStatus = 1;
        Bay.AfterOplStep = at => now = at;
        Bay.BeforeCommand = command =>
        {
            if (!done && now == step && command == BayWire.CommandOplStatus)
            {
                done = true;
                On(window, work);
            }
        };
    }

    // ---- To their ends ----

    [Fact]
    public Task AMoveAsksOnceAndEverythingIsReadAgain() => OnTheTabAsync(async () =>
    {
        Bay.OplStepsPerStatus = 1;

        await _jobs.ChangeOplSizeAsync();

        Assert.Equal("Change OPL's partition size?", Assert.Single(_page.Asked).Title);
        Assert.Equal((CardNewsKind.Ok, true, true), (_page.Result!.News.Kind, _page.Result.OplMoved, IsThere("+OPL2")));
        Assert.Equal((1, 1, 1), (_page.SetupReads, _page.AppReads, _page.DiskReads));
        var (key, result) = Assert.Single(_ran);
        Assert.Equal((_rig.Key, true), (key, result.OplMoved));
        Assert.False(_page.AskedWhileConnected);

        // The rail has how far it is, once, and Cancel is on until the switch.
        Assert.Contains(_page.Shown, shown => shown.Line.RailLine is { } rail && rail.StartsWith("OPL's partition · ", StringComparison.Ordinal) && rail.EndsWith('%'));
        Assert.DoesNotContain(_page.Shown, shown => shown.Line.RailLine!.Count(each => each == '%') > 1);
        Assert.Contains(_page.Shown, shown => shown.CanStop && shown.Line.Detail.StartsWith("Copying ", StringComparison.Ordinal));
        Assert.All(_page.Shown.Where(shown => shown.Line.Detail == FilesTexts.OplSwitchingNow || shown.Line.Detail == FilesTexts.OplRestarting), shown => Assert.False(shown.CanStop));
        Assert.Contains(_page.Shown, shown => shown.Line.Detail == FilesTexts.OplRestarting);
    });

    [Fact]
    public Task ANoChangesNothing() => OnTheTabAsync(async () =>
    {
        _page.Answers = _ => null;

        await _jobs.ChangeOplSizeAsync();

        Assert.Equal((1, null, 0, 0), (_page.Asked.Count, _page.Result, Bay.OplRequests.Count, _ran.Count));
        Assert.False(IsThere("+OPL2"));
    });

    // The question's setup is read again after the change, which would drop them.
    [Fact]
    public Task UnsavedChangesOfPs2SetupComeFirst() => OnTheTabAsync(async () =>
    {
        _page.Unsaved = new UnsavedSetup(null, [MenuSession.From(StartupMenus.Of(Opl.Setup!).Menus[0], Opl.Setup!).Remove(0)]);
        foreach (var press in new Func<Task>[] { () => _jobs.ChangeOplSizeAsync(), () => _jobs.SwitchOplAsync("+OPL2"), _jobs.FinishOplAsync })
        {
            await press();
            Assert.Equal(CardNewsKind.Warn, _page.Result!.News.Kind);
            Assert.Contains(FilesTexts.OplSaveSetupFirst, _page.Result.News.Detail, StringComparison.Ordinal);
        }

        Assert.Equal((0, 0, 0), (_page.Asked.Count, Bay.OplRequests.Count, _page.SetupReads));
    });

    // A double click: the second press finds the first one's job, whatever it is at.
    [Fact]
    public Task ASecondPressDoesNothing() => OnTheTabAsync(async () =>
    {
        var first = _jobs.ChangeOplSizeAsync();
        await Task.WhenAll(_jobs.ChangeOplSizeAsync(), _jobs.SwitchOplAsync("+OPL2"), _jobs.FinishOplAsync(), _jobs.WatchOplAsync(Host));
        await first;

        Assert.Single(_page.Asked);
        Assert.Single(Bay.OplRequests);
    });

    [Fact]
    public async Task TheSwitchBackAsksAndItsEndOffersTheNewOne()
    {
        await Opl.MovedAsync();
        await OnTheTabAsync(async () =>
        {
            await _jobs.SwitchOplAsync("+OPL");

            Assert.Equal("Switch OPL back to +OPL?", Assert.Single(_page.Asked).Title);
            Assert.Equal((CardNewsKind.Ok, true, "+OPL"), (_page.Result!.News.Kind, _page.Result.OplMoved, _page.Result.OplUses));
            Assert.True(IsThere("+OPL2"));
            Assert.Equal((1, 1), (_page.SetupReads, _ran.Count));

            // Cancel is on only until it is asked of the PS2.
            Assert.All(_page.Shown.SkipWhile(shown => shown.CanStop), shown => Assert.False(shown.CanStop));
            Assert.Contains(_page.Shown, shown => !shown.CanStop && shown.Line.Headline == "Switching OPL back to +OPL");
        });
    }

    // While OPL's setting can't be read the PS2 says +OPL, which it would use without one: the tab doesn't go there as if OPL had moved. Once it can be, it does.
    [Theory]
    [InlineData(OplSetting.Unread, "+OPL2")]
    [InlineData(OplSetting.Lost, "+OPL2")]
    [InlineData(OplSetting.Named, "+OPL")]
    public async Task TheTabStaysWhereItIsWhileOplsSettingCantBeRead(OplSetting setting, string shown)
    {
        await Opl.MovedAsync();
        await OnTheTabAsync(async () =>
        {
            await OpenAsync("+OPL2");
            var now = Opl.Setup! with { Info = Opl.Setup!.Info with { OplPartition = "+OPL", OplSetting = setting } };

            _files.ShowRead(Opl.Context with { Setup = now });
            await Until(() => _files.ShowsFolder && Opl.Rig.Turn.Holder is null);

            Assert.Equal(shown, _files.ShownRow!.Name);
        });
    }

    // The copy of a move that was cut at its last step never was OPL's old partition: its row and its note say what it is, and the switch to it asks.
    [Fact]
    public async Task TheWholeCopyOfACutMoveIsNamedAsThatAndCanBeSwitchedTo()
    {
        for (var cut = 1; !(Bay.WasCut && IsThere("+OPL2")); cut++)
        {
            Assert.True(cut < 400, "No cut left a whole copy.");
            Bay.Partitions!.RemoveAll(each => each.Name == "+OPL2");
            await _rig.MoveAloneAsync(cutAfter: cut);
            await _rig.ConnectAsync();
            if ((await _rig.InfoAsync()).OplPartition != "+OPL")
            {
                Assert.Fail("The move went to its end first.");
            }
        }

        await OnTheTabAsync(async () =>
        {
            var row = Row("+OPL2");
            Assert.Equal("A copy from the last change of OPL's partition · 1 GB", row.Detail);
            Assert.Contains("The change was cut short at its last step. This copy is ready: Switch OPL to +OPL2… goes on with it.", row.Tip, StringComparison.Ordinal);
            await OpenAsync("+OPL2");
            Assert.Equal("A copy from the last change: OPL uses +OPL, not this one.", _files.Pane.Note!.Text);
            Assert.Equal((FileCommand.SwitchOpl, "Switch OPL to +OPL2…", true), (_files.HeaderLink!.Command, _files.HeaderLink.Label, _files.HeaderLink.IsEnabled));

            await _jobs.SwitchOplAsync("+OPL2");

            Assert.Equal("Switch OPL to +OPL2?", Assert.Single(_page.Asked).Title);
            Assert.Equal((CardNewsKind.Ok, "+OPL2"), (_page.Result!.News.Kind, _page.Result.OplUses));
        });
    }

    // The header is one line at 960 px: a long name, which stands beside the link, would be cut there. The menu has room for it.
    [Fact]
    public async Task ALongNameIsInTheMenuAndNotInTheHeadersLink()
    {
        const string LongName = "+OPLFILESANDSAVES2019ABCDEFGHI";
        await _rig.MoveAloneAsync(to: LongName);
        await _rig.SwitchAloneAsync(LongName, "+OPL");
        await OnTheTabAsync(async () =>
        {
            await OpenAsync(LongName);
            Assert.Equal((FileCommand.SwitchOpl, "Switch OPL back to this one…", true), (_files.HeaderLink!.Command, _files.HeaderLink.Label, _files.HeaderLink.IsEnabled));
            Assert.Equal("Switch OPL _back to " + LongName + "…", _files.MenuOf(Row(LongName))[0].Label);
        });
    }

    // The tab showed OPL's files, so it shows OPL's new partition once the PS2 is read again, not the one OPL left. Any other place stays.
    [Theory]
    [InlineData("+OPL", "+OPL2")]
    [InlineData("__common", "__common")]
    public Task TheTabGoesWithOplToItsNewPartition(string shown, string after) => OnTheTabAsync(async () =>
    {
        await OpenAsync(shown);
        _page.Reads = async () =>
        {
            // As PS2 Setup does it: the Memory cards tab has the read first, and tells the Files tab of its cards.
            await Opl.ReadAsync();
            _files.Knows(Opl.Context);
            _files.ShowRead(Opl.Context);
        };

        await _jobs.ChangeOplSizeAsync();

        await Until(() => _files.ShowsFolder && Opl.Rig.Turn.Holder is null);
        Assert.Equal((after, "+OPL2"), (_files.ShownRow!.Name, Opl.Setup!.Info.OplPartition));
    });

    // A file of OPL's partition is in doubt until its message is answered: a move would copy it so, or leave its older copy behind.
    [Fact]
    public Task AFileChangeCutInOplsPartitionComesFirst() => OnTheTabAsync(async () =>
    {
        await OpenAsync("+OPL");
        Assert.Null(_files.HeaderLink!.Reason);
        const string path = "hdd0:+OPL/CFG/SLUS_200.62.cfg";
        Bay.WithFile(path + ".bak", [1, 2, 3]);
        Bay.WithFile(path + ".part", [4, 5]);
        Opl.Rig.Records.Open(new FilesRecord(0, _rig.Key, FilesChange.Replace, path, null, 3, null, 2, null, null, null, Opl.Rig.Clock.GetUtcNow(), PlaceMark.None), withoutCopy: true);
        await _putRights.LookAsync(Host, _rig.Key);
        Assert.NotEmpty(_putRights.FindsOf(_rig.Key));

        Assert.Equal((FileCommand.ChangeOplSize, FilesTexts.OplAnswerFirst), (_files.HeaderLink!.Command, _files.HeaderLink.Reason));
        Assert.Equal(FilesTexts.OplAnswerFirst, _files.DiskMenu.Single(item => item.Command == FileCommand.ChangeOplSize).Reason);

        // Nothing else is off for it.
        Assert.True(_files.DiskMenu.Single(item => item.Command == FileCommand.MakePartition).IsEnabled);
    });

    // A replace on the PS2 cut right before the new file got its name, found by a Connect's look, or not looked at yet.
    private async Task<FilesFind?> CutInAsync(string partition, bool looked = true)
    {
        var path = "hdd0:" + partition + "/CFG/SLUS_200.62.cfg";
        Bay.WithFile(path + ".bak", [1, 2, 3]);
        Bay.WithFile(path + ".part", [4, 5]);
        Opl.Rig.Records.Open(new FilesRecord(0, _rig.Key, FilesChange.Replace, path, null, 3, null, 2, null, null, null, Opl.Rig.Clock.GetUtcNow(), PlaceMark.None), withoutCopy: true);
        if (!looked)
        {
            return null;
        }

        await _putRights.LookAsync(Host, _rig.Key);
        return Assert.Single(_putRights.FindsOf(_rig.Key));
    }

    // By whichever way it is pressed (a message's "Make OPL's partition bigger…", the bar's Try again… and Finish, the news' links), a change
    // of OPL's partition waits for the answer about a file there. The answer is always there to give, and then it goes on.
    [Theory]
    [InlineData(FilesJobKind.MoveOpl)]
    [InlineData(FilesJobKind.SwitchOpl)]
    [InlineData(FilesJobKind.FinishOpl)]
    public async Task EveryWayToAChangeOfOplsPartitionWaitsForAFileCutThere(FilesJobKind kind)
    {
        if (kind != FilesJobKind.MoveOpl)
        {
            await _rig.MoveAloneAsync();
            await _rig.ConnectAsync();
        }

        await OnTheTabAsync(async () =>
        {
            Func<Task> press = kind switch
            {
                FilesJobKind.MoveOpl => () => _jobs.ChangeOplSizeAsync(),
                FilesJobKind.SwitchOpl => () => _jobs.SwitchOplAsync("+OPL"),
                _ => _jobs.FinishOplAsync,
            };
            Assert.False(_files.FindsInOpl);
            var find = await CutInAsync(Opl.Setup!.Info.OplPartition);
            Assert.True(_files.FindsInOpl);
            var asked = Bay.Commands.Count;

            await press();

            Assert.Equal((CardNewsKind.Warn, "First answer the message below."), (_page.Result!.News.Kind, _page.Result.News.Detail));
            Assert.Equal((0, asked), (_page.Asked.Count, Bay.Commands.Count));

            // "Leave it" needs neither room nor the PS2.
            await _jobs.AnswerAsync(find!, FindAction.Leave);
            Assert.False(_files.FindsInOpl);
            await press();
            Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        });
    }

    // In the partition OPL left, no change of OPL's partition leaves the file behind any more.
    [Fact]
    public async Task AFileCutInThePartitionOplLeftHoldsNothing()
    {
        await _rig.MoveAloneAsync();
        await OnTheTabAsync(async () =>
        {
            await CutInAsync("+OPL");

            Assert.False(_files.FindsInOpl);
            await _jobs.FinishOplAsync();
            Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        });
    }

    // Pressed in the seconds after a Connect, the press would make the look give way, and OPL would move without anybody knowing of the file.
    [Fact]
    public Task WhileTheConnectStillLooksAtAFileThereNothingBegins() => OnTheTabAsync(async () =>
    {
        await CutInAsync("+OPL", looked: false);
        Task look;
        using (await Opl.Rig.Turn.TakeAsync(BayUse.Artwork, CancellationToken.None))
        {
            look = _putRights.LookAsync(Host, _rig.Key);
            Assert.True(_putRights.IsLooking);

            await _jobs.ChangeOplSizeAsync();

            Assert.Equal("OPL's partition wasn't changed", _page.Result!.News.Headline);
            Assert.Equal("Loadout is still checking a file there after a change that didn't finish. Try again in a moment.", _page.Result.News.Detail);
            Assert.Empty(_page.Asked);
        }

        await look;
        Assert.True(_files.FindsInOpl);
    });

    [Fact]
    public async Task FinishDoesWhatIsLeftWithoutAQuestion()
    {
        await _rig.MoveAloneAsync();
        Assert.Equal(OplFindingAct.Finish, (await _rig.ConnectAsync())!.Act);
        await OnTheTabAsync(async () =>
        {
            await _jobs.FinishOplAsync();

            Assert.Empty(_page.Asked);
            Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
            Assert.Equal([OplRunRig.New + OplRunRig.BayPath, OplRunRig.Old + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
            Assert.Null(_rig.Look.FindingOf(_rig.Key));
        });
    }

    // Pressed after another Loadout did it, before this one read the PS2 again or after: it says that nothing is left, and the message that offered it goes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinishWithNothingLeftTakesItsMessageAway(bool readSince)
    {
        void Another()
        {
            Opl.PutMenu("Open PS2 Loader|hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF", "Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath);
            Bay.StartedBy(BayStart.Launcher, "+OPL2");
        }

        await _rig.MoveAloneAsync();
        await _rig.ConnectAsync();
        if (readSince)
        {
            Another();
        }

        await OnTheTabAsync(async () =>
        {
            if (!readSince)
            {
                Another();
            }

            Assert.Equal(OplFindingAct.Finish, _rig.Look.FindingOf(_rig.Key)?.Act);

            await _jobs.FinishOplAsync();

            Assert.Equal("Nothing is left to do", _page.Result!.News.Headline);
            Assert.Null(_rig.Look.FindingOf(_rig.Key));
            Assert.Equal((0, 1), (Bay.OplRequests.Count, _page.SetupReads));
        });
    }

    // ---- Cancel ----

    [Fact]
    public Task CancelInTheCopyTakesTheNewPartitionAway() => OnTheTabAsync(async () =>
    {
        At(OplMoveStep.Copy, () => _page.Stop!.Cancel());

        await _jobs.ChangeOplSizeAsync();

        Assert.Equal((1, false), (Cancels, IsThere("+OPL2")));
        Assert.Equal("OPL's partition wasn't changed", _page.Result!.News.Headline);

        // What the PS2 does then is said by the run itself, and Cancel stays off.
        Assert.Contains(_page.Shown, shown => shown.Line == FilesTexts.OplStopping);
        Assert.DoesNotContain(_page.Shown, shown => shown.Line.Detail.StartsWith(Stops, StringComparison.Ordinal));
        Assert.All(_page.Shown.SkipWhile(shown => shown.Line != FilesTexts.OplStopping), shown => Assert.False(shown.CanStop));
    });

    [Fact]
    public Task CancelsTooltipIsTheMovesOnceItRuns() => OnTheTabAsync(async () =>
    {
        var tips = new List<string>();
        _page.Answers = _ =>
        {
            tips.Add(_jobs.CancelTip);
            return FileAnswer.Yes;
        };
        At(OplMoveStep.Copy, () => tips.Add(_jobs.CancelTip));

        await _jobs.ChangeOplSizeAsync();

        Assert.Equal(2, tips.Count);
        Assert.NotEqual(FilesTexts.OplCancelTip, tips[0]);
        Assert.Equal("Stops and removes the new partition. OPL stays as it was.", tips[1]);
    });

    // ---- Closing Loadout ----

    // The close box: the PS2 goes on, and OPL ends on its new partition with nobody there.
    [Theory]
    [InlineData(OplMoveStep.Copy)]
    [InlineData(OplMoveStep.Compare)]
    public Task ClosingLeavesTheMoveToThePs2(OplMoveStep step) => OnTheTabAsync(async () =>
    {
        ClosingWords? asks = null;
        string? waits = "not asked";
        Task? over = null;
        At(step, () =>
        {
            _jobs.Hold();
            (asks, waits) = (_jobs.ClosingAlone, _jobs.ClosingWaits);
            over = _jobs.StopAsync();
        });

        await _jobs.ChangeOplSizeAsync();
        await over!;

        Assert.Null(waits);
        Assert.Equal(
            ("Close Loadout while OPL's partition changes?", "The PS2 goes on by itself. Leave it on, and connect again later: one step may be left for the start-up menu.", "_Close Loadout", "_Keep Loadout open"),
            (asks!.Title, asks.Body, asks.Close, asks.Stay));
        Assert.Equal((0, true, false), (Cancels, Bay.OplJobRuns, _page.Stop!.IsCancellationRequested));

        // Nothing is read again while it goes: the PS2 answers nothing else, and the window waits for this.
        Assert.Equal((0, 0), (_page.SetupReads, _page.DiskReads));
        Bay.AfterOplStep = null;
        Bay.StepOplJob(100_000);
        Assert.Equal(("+OPL2", true, true), ((await _rig.InfoAsync()).OplPartition, IsThere("+OPL2"), IsThere("+OPL")));
    });

    // Loadout's own save of a menu is seen to its end first, as a card's write is.
    [Fact]
    public Task WhileAMenuIsWrittenClosingWaits() => OnTheTabAsync(async () =>
    {
        var window = SynchronizationContext.Current!;
        var waits = new List<string?>();
        Opl.BeforePath = (command, path) =>
        {
            if (command == BayWire.CommandPathWrite && path.StartsWith(FreeHdBootCnf, StringComparison.Ordinal))
            {
                On(window, () => waits.Add(_jobs.ClosingWaits));
            }
        };

        await _jobs.ChangeOplSizeAsync();

        Assert.NotEmpty(waits);
        Assert.All(waits, wait => Assert.Equal(FilesTexts.CloseOnceDone("changing the PS2's start-up menu"), wait));
        Assert.Null(_jobs.ClosingWaits);
    });

    // Closing right after a Cancel would leave the change to the PS2, which hasn't heard of the Cancel yet: it waits until the PS2 has it. From then on the
    // question says what the PS2 does by itself, which isn't to go on.
    [Fact]
    public Task ClosingWaitsUntilThePs2HasTheCancel() => OnTheTabAsync(async () =>
    {
        var window = SynchronizationContext.Current!;
        var (now, done) = (OplMoveStep.None, false);
        string? waits = null;
        var then = new List<(string? Waits, ClosingWords? Asks)>();
        Bay.OplStepsPerStatus = 1;
        Bay.AfterOplStep = at => now = at;
        Bay.BeforeCommand = command =>
        {
            if (!done && now == OplMoveStep.Copy && command == BayWire.CommandOplStatus)
            {
                done = true;
                On(window, () => _page.Stop!.Cancel());
                On(window, () => waits = _jobs.ClosingWaits);
            }
            else if (Cancels > 0 && command == BayWire.CommandOplStatus)
            {
                On(window, () => then.Add((_jobs.ClosingWaits, _jobs.ClosingAlone)));
            }
        };

        await _jobs.ChangeOplSizeAsync();

        Assert.Equal((1, FilesTexts.CloseOnceDone("stopping the change of OPL's partition")), (Cancels, waits));
        Assert.Contains((null, FilesTexts.OplClosingStopped), then);
        Assert.DoesNotContain(then, each => each.Waits is null && each.Asks == FilesTexts.OplClosing);
    });

    // What closing says of each, alone and beside what else runs: which goes on by itself, which is stopping, and which waits for the next Connect. None is a danger.
    [Fact]
    public void ClosingLosesNothingOfAChangeThatWasAskedFor()
    {
        ClosingWords Of(FilesJobKind kind, CardNews? line = null) => FilesTexts.Closing(kind, line, begun: true, asked: true);

        Assert.All(new[] { FilesJobKind.MoveOpl, FilesJobKind.SwitchOpl, FilesJobKind.WatchOpl }, kind => Assert.Same(FilesTexts.OplClosing, Of(kind)));
        Assert.Equal(
            ("Close Loadout while the change is stopping?", "The PS2 removes the new partition by itself, and OPL stays where it is. Leave it on for a few minutes.", "_Close Loadout", "_Keep Loadout open", true),
            Parts(Of(FilesJobKind.MoveOpl, FilesTexts.OplStopping with { MayLeave = true })));
        Assert.Equal(
            ("Close Loadout before this is finished?", "Nothing is lost. What is left to do, Loadout offers again when you connect.", "_Close Loadout", "_Keep Loadout open", true), Parts(Of(FilesJobKind.FinishOpl)));
        Assert.StartsWith("Loadout is changing OPL's partition. The PS2 goes on by itself.", FilesTexts.ClosingWhile(FilesJobKind.MoveOpl, Of(FilesJobKind.MoveOpl)), StringComparison.Ordinal);
        Assert.Equal(
            "Loadout is finishing the change of OPL's partition. Nothing is lost. What is left to do, Loadout offers again when you connect.",
            FilesTexts.ClosingWhile(FilesJobKind.FinishOpl, Of(FilesJobKind.FinishOpl)));

        // Before the yes, and for any other job, closing is a stop.
        Assert.All(Enum.GetValues<FilesJobKind>().Where(kind => kind != FilesJobKind.WatchOpl), kind => Assert.False(FilesTexts.Closing(kind, null, begun: false).LosesNothing));

        static (string, string, string, string, bool) Parts(ClosingWords words) => (words.Title, words.Body, words.Close, words.Stay, words.LosesNothing);
    }

    // No menu is written under closing's question: it could end with Loadout gone in the middle of one.
    [Fact]
    public Task NoMenuIsWrittenWhileClosingAsks() => OnTheTabAsync(async () =>
    {
        At(OplMoveStep.Copy, _jobs.Hold);
        var job = _jobs.ChangeOplSizeAsync();
        await Until(() => !Bay.OplJobRuns && Bay.OplRequests.Count == 1 && _page.Shown.Any(shown => shown.Line.Detail == FilesTexts.OplRestarting));
        await Task.Delay(400);
        Assert.False(job.IsCompleted);
        Assert.DoesNotContain(Opl.Events, written => written.Contains(FreeHdBootCnf, StringComparison.Ordinal));
        Assert.Null(_jobs.ClosingWaits);

        _jobs.GoOn();
        await job;

        Assert.Contains(Opl.Events, written => written.Contains(FreeHdBootCnf, StringComparison.Ordinal));
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    // Said yes under it, the job is left, and the menu waits for the next Connect's Finish.
    [Fact]
    public Task ClosingAfterTheRestartLeavesTheMenuAsItIs() => OnTheTabAsync(async () =>
    {
        At(OplMoveStep.Copy, _jobs.Hold);
        var job = _jobs.ChangeOplSizeAsync();
        await Until(() => !Bay.OplJobRuns && Bay.OplRequests.Count == 1 && _page.Shown.Any(shown => shown.Line.Detail == FilesTexts.OplRestarting));

        await _jobs.StopAsync();
        await job;

        Assert.DoesNotContain(Opl.Events, written => written.Contains(FreeHdBootCnf, StringComparison.Ordinal));
        Assert.Equal((0, 0), (Cancels, _page.SetupReads));
    });

    // Before the yes there is nothing the PS2 goes on with: the words say so, and closing is a Cancel.
    [Fact]
    public Task BeforeTheYesClosingIsACancel() => OnTheTabAsync(async () =>
    {
        ClosingWords? asks = null;
        var leaves = true;
        var window = SynchronizationContext.Current!;
        var done = false;
        Bay.BeforeCommand = command =>
        {
            if (!done && command == BayWire.CommandPartList)
            {
                done = true;
                On(window, () =>
                {
                    (asks, leaves) = (_jobs.ClosingAlone, _jobs.Leave());
                    _ = _jobs.StopAsync();
                });
            }
        };

        await _jobs.ChangeOplSizeAsync();

        Assert.Equal(("Close Loadout without changing OPL's partition?", "Nothing is changed yet.", "_Close anyway", "_Keep Loadout open"), (asks!.Title, asks.Body, asks.Close, asks.Stay));
        Assert.False(leaves);
        Assert.True(_page.Stop!.IsCancellationRequested);
        Assert.Equal((0, 0), (_page.Asked.Count, Bay.OplRequests.Count));
    });

    // Another job's stop stays a Cancel.
    [Fact]
    public Task OnlyAChangeOfOplsPartitionIsLeft() => OnTheTabAsync(async () =>
    {
        Bay.PlaceSpaces["hdd0:+MEDIA"] = new(128L << 20, 4_000_000, 8192, true, 0);
        var leaves = false;
        _page.Began = () => leaves |= _jobs.Leave();

        await _jobs.RemovePartitionAsync(new Place(PlaceKind.Partition, "+MEDIA"));

        // To its end, after its yes.
        Assert.Equal((CardNewsKind.Ok, false), (_page.Result!.News.Kind, IsThere("+MEDIA")));
        Assert.False(leaves);
        Assert.False(_jobs.Leave());
    });

    // ---- One found running ----

    private async Task BegunElsewhereAsync()
    {
        using var bay = await Opl.Rig.ConnectAsync();
        await bay.MoveOplAsync("+OPL2", 1024, "+OPL", new DateOnly(2026, 12, 25), BayUpgrade.NewTag(), OplDisk.NoEarlier);
    }

    // The PS2 tells the page nothing else meanwhile, so there may be no read of it.
    [Fact]
    public async Task AChangeFoundRunningIsShownToItsEnd()
    {
        await BegunElsewhereAsync();
        await OnTheTabAsync(
            async () =>
            {
                Bay.OplStepsPerStatus = 1;

                await _jobs.WatchOplAsync(Host);

                Assert.Empty(_page.Asked);
                Assert.True(_page.Result!.OplMoved);
                Assert.Contains(_page.Shown, shown => shown.CanStop && shown.Line.Percent is not null);
                Assert.Equal((await _rig.InfoAsync()).ConsoleKey, Assert.Single(_ran).Key);
                Assert.Equal((1, "+OPL2"), (_page.SetupReads, _page.Result.OplUses));
            },
            read: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingLeavesItAndItsCancelStopsIt(bool cancels)
    {
        await BegunElsewhereAsync();
        await OnTheTabAsync(
            async () =>
            {
                string? tip = null;
                ClosingWords? asks = null;
                At(OplMoveStep.Copy, () =>
                {
                    (tip, asks) = (_jobs.CancelTip, _jobs.ClosingAlone);
                    if (cancels)
                    {
                        _page.Stop!.Cancel();
                    }
                    else
                    {
                        _ = _jobs.StopAsync();
                    }
                });

                await _jobs.WatchOplAsync(Host);

                Assert.Equal((FilesTexts.OplCancelTip, FilesTexts.OplClosing), (tip, asks));
                Assert.Equal((cancels ? 1 : 0, !cancels, !cancels), (Cancels, IsThere("+OPL2"), Bay.OplJobRuns));
            },
            read: false);
    }

    // ---- A new Loadout Bay from memory, where the PS2 has no room to keep it ----

    // A Loadout Bay 0.11 in OPL's full partition, as the PS2's menu started it: it tells nothing of itself. The one this Loadout brings can do all.
    private void IsOld()
    {
        void Knows(string version) => (Bay.KnowsPaths, Bay.KnowsOplMove) = (version != "0.11.2", version != "0.11.2");
        Bay.PutBay("+OPL", "0.11.2");
        Bay.StartedBy(BayStart.Launcher, "+OPL");
        Bay.Started = Knows;
        Knows(Bay.Version);
        Opl.Elf = FakeLoadoutBay.BayElf("0.12.0");
        Assert.Equal("0.11.2", Bay.Version);
    }

    [Fact]
    public async Task TheNewLoadoutBayStartsFromMemoryAndNothingIsSaved()
    {
        IsOld();
        var saved = Bay.PathFiles["hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"];
        await OnTheTabAsync(
            async () =>
            {
                await JobsNow().StartBayAsync(ListedPs2.WithoutOpl(Host, null));

                Assert.Equal((true, true, CardNewsKind.Ok), (_page.Result!.BayRuns, _page.Result.SetupOld, _page.Result.News.Kind));
                Assert.Empty(_page.Asked);
                Assert.Equal("0.12.0", Bay.Version);
                Assert.Equal(1, _page.SetupReads);
                Assert.Contains(_page.Shown, shown => shown.Line.Headline == "Starting the new Loadout Bay" && shown.Line.Detail == "It runs until the PS2 is switched off; then it's saved in the bigger partition.");
            },
            read: false);

        // The PS2's own is as it was, and starts again from its menu whatever comes next.
        Assert.Null(Bay.SavedElf);
        Assert.Same(saved, Bay.PathFiles["hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"]);
        Bay.PowerOff();
        Assert.Equal("0.11.2", Bay.Version);
    }

    // As after a Cancel of the question: it runs already.
    [Fact]
    public async Task OneThatRunsAlreadyIsNotStartedAgain()
    {
        Opl.Elf = FakeLoadoutBay.BayElf("0.12.0");
        await OnTheTabAsync(
            async () =>
            {
                await JobsNow().StartBayAsync(ListedPs2.WithoutOpl(Host, null));
                Assert.True(_page.Result!.BayRuns);
            },
            read: false);
        Assert.Empty(Bay.StartedElfs);
    }

    [Fact]
    public async Task ANewOneThatNeverAnswersIsSaidAndTheOldOneIsThere()
    {
        IsOld();
        Bay.NewCopyNeverStarts = true;
        Opl.RestartWait = TimeSpan.FromMilliseconds(300);
        await OnTheTabAsync(
            async () =>
            {
                await JobsNow().StartBayAsync(ListedPs2.WithoutOpl(Host, null));
                Assert.Equal((false, CardNewsKind.Warn, "OPL's partition wasn't changed"), (_page.Result!.BayRuns, _page.Result.News.Kind, _page.Result.News.Headline));
                Assert.Contains("The PS2 goes back to the Loadout Bay saved on it by itself within about 3 minutes", _page.Result.News.Detail, StringComparison.Ordinal);
            },
            read: false);
        Assert.Null(Bay.SavedElf);
    }

    // Another PS2 at the address by now gets nothing started on it.
    [Theory]
    [InlineData("0.12.0")]
    [InlineData("0.11.9")]
    public async Task NothingIsStartedOnAnotherPs2(string runs)
    {
        Bay.Version = runs;
        Opl.Elf = FakeLoadoutBay.BayElf("0.12.0");
        await OnTheTabAsync(
            async () =>
            {
                await JobsNow().StartBayAsync(ListedPs2.WithoutOpl(Host, "another"));
                Assert.Equal((false, true), (_page.Result!.BayRuns, _page.Result.OtherPs2));
            },
            read: false);
        Assert.Empty(Bay.StartedElfs);
    }

    // PS2 Setup's unsaved changes would be in the way of the change: said before anything is started.
    [Fact]
    public async Task UnsavedChangesAreSaidBeforeAnythingIsStarted()
    {
        await OnTheTabAsync(async () =>
        {
            Opl.Elf = FakeLoadoutBay.BayElf("0.12.1");
            _page.Unsaved = new UnsavedSetup(null, [MenuSession.From(StartupMenus.Of(Opl.Setup!).Menus[0], Opl.Setup!).Remove(0)]);
            await JobsNow().StartBayAsync(ListedPs2.Of(Host, Opl.Setup!.Info));
            Assert.Equal("First save or undo your changes in PS2 Setup.", _page.Result!.News.Detail);
        });
        Assert.Empty(Bay.StartedElfs);
    }

    // The whole way: the old one, the new one from memory, the move, whose restart starts the old one from the new partition, and the new one saved there.
    [Fact]
    public async Task AfterTheMoveItIsSavedInTheNewPartition()
    {
        IsOld();
        await OnTheTabAsync(async () => await JobsNow().StartBayAsync(ListedPs2.WithoutOpl(Host, null)), read: false);
        await OnTheTabAsync(async () =>
        {
            await JobsNow().ChangeOplSizeAsync(3_600_000, fromMessage: true);

            Assert.Equal("Make OPL's partition bigger?", Assert.Single(_page.Asked).Title);
            Assert.True(_page.Result!.News.Kind == CardNewsKind.Ok, _page.Result.News.ToString());
            Assert.Equal(Opl.Elf, Bay.SavedElf);
            Assert.Equal(("0.12.0", "+OPL2"), (Bay.Version, _page.Result.OplUses));
            Assert.Contains(_page.Shown, shown => shown.Line.Detail == "Saving Loadout Bay 0.12.0 in the new partition. The TV may go dark for a moment: leave the PS2 on.");
        });
    }

    private sealed class Page(FilesJobsOplMoveTests test) : IFilesPage
    {
        public List<FileQuestion> Asked { get; } = [];

        public Func<FileQuestion, FileAnswer?> Answers { get; set; } = _ => FileAnswer.Yes;

        public List<(CardNews Line, bool CanStop)> Shown { get; } = [];

        public Action? Began { get; set; }

        public CancellationTokenSource? Stop { get; private set; }

        public bool AskedWhileConnected { get; private set; }

        public FilesResult? Result { get; private set; }

        public int SetupReads { get; private set; }

        public int AppReads { get; private set; }

        public int DiskReads { get; private set; }

        public UnsavedSetup Unsaved { get; set; } = UnsavedSetup.None;

        public CancellationTokenSource? Begin()
        {
            test._files.Busy = true;
            return Stop = new CancellationTokenSource();
        }

        public void Shows(CardNews line, bool canStop)
        {
            Began?.Invoke();
            Shown.Add((line, canStop));
        }

        public FileAnswer? Ask(FileQuestion question)
        {
            AskedWhileConnected |= test.Opl.Rig.Turn.Holder is not (null or BayUse.Files);
            Asked.Add(question);
            return Answers(question);
        }

        public Func<Task> Reads { get; set; } = () => Task.CompletedTask;

        public async Task<bool> ReadSetupAsync()
        {
            SetupReads++;
            await Reads();
            return true;
        }

        public void CardsChanged()
        {
        }

        public void AppsChanged() => AppReads++;

        public void DiskChanged(ListedPs2 ps2) => DiskReads++;

        public void Install(IReadOnlyList<string> games)
        {
        }

        public void Ended(FilesResult? result, bool logged)
        {
            Result = result;
            test._files.Busy = false;
        }
    }
}
