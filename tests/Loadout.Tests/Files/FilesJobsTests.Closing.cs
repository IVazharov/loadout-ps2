using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>Closing Loadout while a partition is removed, made, or the hard disk's list repaired: what the question says is so as long as it stands.</summary>
public sealed partial class FilesJobsTests
{
    private const string NothingRemoved = "Nothing is removed yet.";

    // The close box, as the window has it: the question's text, or, at a step nothing stops, the message that closing waits for it.
    private (string? Waits, string? Asks) PressClose()
    {
        _jobs.Hold();
        var waits = _jobs.ClosingWaits;
        return (waits, waits is null ? _jobs.ClosingAlone?.Body : null);
    }

    // On the window's thread while Loadout Bay waits with its answer.
    private static void On(SynchronizationContext window, Action work)
    {
        using var done = new ManualResetEventSlim();
        window.Post(
            _ =>
            {
                work();
                done.Set();
            },
            null);
        done.Wait(Limit);
    }

    // The close box as the job takes its first command of a kind after the yes, or says a line.
    private Task<(string? Waits, string? Asks)> ClosesAt(string at)
    {
        var (window, said, yes, checks) = (SynchronizationContext.Current!, new TaskCompletionSource<(string?, string?)>(), false, false);
        var answers = _page.Answers;
        _page.Answers = question =>
        {
            yes = true;
            return answers(question);
        };
        _page.Shown = () =>
        {
            checks |= _page.Lines[^1].News == FilesTexts.CheckingBeforeRemove("+MEDIA");
            if (at == "checks" && checks && !said.Task.IsCompleted)
            {
                said.SetResult(PressClose());
            }
        };

        // The job goes on beside the window, which on a busy PC has a line only once the step after it is over. So each command waits for the window, which
        // then has every line said before it, and what is pressed at one is pressed before the job goes on.
        _rig.Bay.BeforeCommand = command =>
        {
            if (yes && !said.Task.IsCompleted)
            {
                On(window, () =>
                {
                    if (!said.Task.IsCompleted && at switch
                    {
                        "connects" => true,
                        "copies" => command == BayWire.CommandPathRead,
                        "looks" => checks && command == BayWire.CommandPathBrowse,
                        "last" => command == BayWire.CommandPartRemove,
                        "after" => command == BayWire.CommandPartList && !_rig.Bay.PartitionsRemoved.IsEmpty,
                        _ => false,
                    })
                    {
                        said.SetResult(PressClose());
                    }
                });
            }
        };
        return said.Task;
    }

    // The same as the first item of a delete goes: the job waits once that is done, however late the window has its line.
    private Task AsksAsTheFirstGoes()
    {
        var (window, asks) = (SynchronizationContext.Current!, new TaskCompletionSource());
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPathDelete && !asks.Task.IsCompleted)
            {
                On(window, () =>
                {
                    _jobs.Hold();
                    asks.SetResult();
                });
            }
        };
        return asks.Task;
    }

    // A person thinks for a minute, and nothing goes: Loadout Bay, which ends a silent connection after 30 seconds, hears of Loadout.
    private async Task AMinuteAsync()
    {
        int Hellos() => _rig.Bay.Commands.Count(command => command == BayWire.CommandHello);
        await Task.Delay(300);
        Assert.True(IsOnDisk("+MEDIA"), "It went under the question.");
        var hellos = Hellos();
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(50);
            _rig.Rig.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        await Until(() => Hellos() > hellos);
    }

    private void MediaIsThere()
    {
        if (!IsOnDisk("+MEDIA"))
        {
            _rig.Bay.Partitions!.Add(new("+MEDIA", 1024));
        }

        _rig.Bay.PlaceSpaces[Media] = new(1L << 30, 1L << 29, 8192, true, 0);
        _rig.Bay.PathFolders.Add(Media);
        _rig.Set(Media + "/song.mp3", Made(50, 5));
        _rig.Set(Media + "/note.txt", Made(20, 6));
    }

    [Theory]
    [InlineData("connects", true, false)]
    [InlineData("copies", true, false)]
    [InlineData("copies", true, true)]
    [InlineData("checks", true, false)]
    [InlineData("looks", true, false)]
    [InlineData("looks", true, true)]
    [InlineData("connects", false, true)]
    [InlineData("looks", false, false)]
    [InlineData("looks", false, true)]
    public Task ARemoveWaitsWhileClosingAsks(string at, bool copy, bool closes) => RunAsync(async () =>
    {
        MediaIsThere();
        await OpenStickAsync();
        _page.Answers = _ => new FileAnswer(0, copy ? 0 : 1, string.Empty);
        var closing = ClosesAt(at);
        var job = _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal((null, NothingRemoved), await closing);
        await AMinuteAsync();
        Assert.Equal((true, false, 0), (IsOnDisk("+MEDIA"), job.IsCompleted, _rig.Bay.PartitionsRemoved.Count));
        if (closes)
        {
            await _jobs.StopAsync();
        }
        else
        {
            _jobs.GoOn();
        }

        await job;
        Assert.Equal((closes, closes ? CardNewsKind.Warn : CardNewsKind.Ok), (IsOnDisk("+MEDIA"), _page.Result!.News.Kind));
        Assert.Equal(copy && !closes, Directory.Exists(_rig.Rig.Kept) && Directory.GetFiles(_rig.Rig.Kept, "song.mp3", SearchOption.AllDirectories).Length > 0);
    });

    // The question may stand for hours: whatever changed meanwhile is seen, on the PS2 as on this PC.
    [Theory]
    [InlineData("checks", false)]
    [InlineData("looks", false)]
    [InlineData("checks", true)]
    [InlineData("looks", true)]
    public Task WhatChangesWhileClosingAsksStopsTheRemove(string at, bool onPc) => RunAsync(async () =>
    {
        MediaIsThere();
        await OpenStickAsync();
        var closing = ClosesAt(at);
        var job = _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal((null, NothingRemoved), await closing);
        await AMinuteAsync();
        if (onPc)
        {
            File.WriteAllBytes(Directory.GetFiles(_rig.Rig.Kept, "song.mp3", SearchOption.AllDirectories).Single(), Made(50, 9));
        }
        else
        {
            _rig.Set(Media + "/new.txt", Made(5, 9));
        }

        _jobs.GoOn();
        await job;
        Assert.Equal((true, 0), (IsOnDisk("+MEDIA"), _rig.Bay.PartitionsRemoved.Count));
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    // The same of the disk's list, which is asked about again where it is another by then.
    [Fact]
    public Task AListThatChangesWhileClosingAsksIsAskedAboutAgain() => RunAsync(async () =>
    {
        Damage();
        await OpenStickAsync();
        _page.Answers = _ => _page.Asked.Count == 1 ? FileAnswer.Yes : null;
        var (window, closing) = (SynchronizationContext.Current!, new TaskCompletionSource<(string?, string?)>());
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair && _page.Asked.Count == 1 && !closing.Task.IsCompleted)
            {
                On(window, () => closing.SetResult(PressClose()));
            }
        };
        var job = _jobs.RepairListAsync();
        Assert.Equal((null, "Nothing is repaired yet."), await closing.Task);
        await AMinuteAsync();
        _rig.Bay.PartitionRepairKind = BayPartitionRepairKind.Gap;
        _jobs.GoOn();
        await job;
        Assert.Equal(2, _page.Asked.Count);
        Assert.DoesNotContain(BayWire.PathFlagConfirmed, _rig.Bay.PartitionRepairs);
    });

    [Theory]
    [InlineData(FilesJobKind.MakePartition)]
    [InlineData(FilesJobKind.Repair)]
    public Task ClosingAnywayLeavesTheDiskAsItIs(FilesJobKind kind) => RunAsync(async () =>
    {
        if (kind == FilesJobKind.Repair)
        {
            Damage();
        }

        await OpenStickAsync();
        _page.Answers = question => new FileAnswer(0, 0, question.Text?.Initial ?? string.Empty);
        var closing = ClosesAt("connects");
        var job = PressDisk(kind);
        Assert.Null((await closing).Waits);
        await AMinuteAsync();
        await _jobs.StopAsync();
        await job;
        Assert.Equal((false, 0), (IsOnDisk("+FILES"), _rig.Bay.PartitionsMade.Count));
        Assert.DoesNotContain(BayWire.PathFlagConfirmed, _rig.Bay.PartitionRepairs);
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    // Once it goes closing waits for it, to its news.
    [Theory]
    [InlineData("last")]
    [InlineData("after")]
    public Task ARemoveThatGoesIsWaitedFor(string at) => RunAsync(async () =>
    {
        MediaIsThere();
        await OpenStickAsync();
        var closing = ClosesAt(at);
        var job = _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal(("Loadout is removing +MEDIA. Close it once that is done.", null), await closing);
        _jobs.GoOn();
        await job;
        Assert.Equal((false, CardNewsKind.Ok, null), (IsOnDisk("+MEDIA"), _page.Result!.News.Kind, _jobs.ClosingWaits));
    });

    // The window is busy as the step begins and hasn't its line yet: closing knows of it all the same.
    [Theory]
    [InlineData(FilesJobKind.MakePartition, "Loadout is making +FILES. Close it once that is done.")]
    [InlineData(FilesJobKind.RemovePartition, "Loadout is removing +MEDIA. Close it once that is done.")]
    [InlineData(FilesJobKind.Repair, "Loadout is repairing the hard disk's list of games. Close it once that is done.")]
    public Task AStepTheWindowHasNoLineOfYetIsWaitedFor(FilesJobKind kind, string waits) => RunAsync(async () =>
    {
        MediaIsThere();
        if (kind == FilesJobKind.Repair)
        {
            Damage();
        }

        await OpenStickAsync();
        using var goes = new ManualResetEventSlim();
        var (window, yes, said) = (SynchronizationContext.Current!, false, new List<(string? Waits, string? Asks)>());
        _page.Answers = question =>
        {
            // What is next on the window's thread takes until the step is asked for.
            yes = true;
            window.Post(
                _ =>
                {
                    goes.Wait(Limit);
                    said.Add(PressClose());
                    _jobs.GoOn();
                },
                null);
            return new FileAnswer(0, 0, question.Text?.Initial ?? string.Empty);
        };
        _rig.Bay.BeforeCommand = command =>
        {
            if (yes && (command is BayWire.CommandPartMake or BayWire.CommandPartRemove || (command == BayWire.CommandPartRepair && _rig.Bay.Commands.Count(each => each == command) == 3)))
            {
                goes.Set();
                Thread.Sleep(50);
            }
        };
        await PressDisk(kind);
        Assert.Equal((waits, null), Assert.Single(said));
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    // Closed at each command of a job in turn: where it says that nothing is changed, nothing is, however long the question stands.
    [Theory]
    [InlineData(FilesJobKind.RemovePartition, 0, NothingRemoved)]
    [InlineData(FilesJobKind.RemovePartition, 1, NothingRemoved)]
    [InlineData(FilesJobKind.MakePartition, 0, "The partition isn't made yet.")]
    [InlineData(FilesJobKind.Repair, 0, "Nothing is repaired yet.")]
    public Task WhatClosingSaysIsSoAtEveryMoment(FilesJobKind kind, int choice, string nothing) => RunAsync(async () =>
    {
        var window = SynchronizationContext.Current!;
        var said = new List<(int At, uint Command, string? Waits, string? Asks, bool Before, bool After)>();
        MediaIsThere();
        await OpenStickAsync();
        for (var at = 0; ; at++)
        {
            MediaIsThere();
            _rig.Bay.Partitions!.RemoveAll(partition => partition.Name == "+FILES");
            if (kind == FilesJobKind.Repair)
            {
                Damage();
            }

            _rig.Bay.PartitionRepairs.Clear();
            bool Changed() => kind switch
            {
                FilesJobKind.MakePartition => IsOnDisk("+FILES"),
                FilesJobKind.RemovePartition => !IsOnDisk("+MEDIA"),
                _ => _rig.Bay.PartitionRepairs.Contains(BayWire.PathFlagConfirmed),
            };
            _page.Answers = question => new FileAnswer(0, choice, question.Text?.Initial ?? string.Empty);
            var (count, ends, runs) = (0, Task.CompletedTask, true);
            _rig.Bay.BeforeCommand = command =>
            {
                if (count++ == at)
                {
                    On(window, () =>
                    {
                        if (runs)
                        {
                            ends = StandsAsync(command);
                        }
                    });
                }
            };
            await PressDisk(kind);
            runs = false;
            _rig.Bay.BeforeCommand = null;
            await ends;
            Assert.True(_page.Result!.News.Kind == CardNewsKind.Ok, at + ": " + _page.Result.News);
            await Until(() => Quiet && _files.Look is null);
            if (count <= at || said.Count <= at)
            {
                break;
            }

            async Task StandsAsync(uint command)
            {
                var (waits, asks) = PressClose();
                var before = Changed();
                await Task.Delay(30);
                said.Add((at, command, waits, asks, before, Changed()));
                _jobs.GoOn();
            }
        }

        Assert.All(said, now => Assert.True(now.Waits is not null ? now.Asks is null : now.Asks is null || (now.Asks == nothing && !now.Before && !now.After), now.ToString()));
        Assert.Contains(said, now => now.Waits is not null);
        Assert.True(said.Count(now => now.Asks is not null) > 3, "Hardly ever asked.");
    });

    // The same of a name: a rename and a new folder wait with their one step, on each kind of place. A memory card's file is read whole first, for which
    // closing asks too.
    [Theory]
    [InlineData(FilesJobKind.Rename, "USB stick in the PS2", Stick, "a.txt")]
    [InlineData(FilesJobKind.Rename, "+OPL", Disk, "song.mp3")]
    [InlineData(FilesJobKind.Rename, "Memory card 1", Card, "NOTE.TXT")]
    [InlineData(FilesJobKind.NewFolder, "USB stick in the PS2", Stick, null)]
    [InlineData(FilesJobKind.NewFolder, "+OPL", Disk, null)]
    [InlineData(FilesJobKind.NewFolder, "Memory card 1", Card, null)]
    public Task WhatClosingSaysOfANameIsSoAtEveryMoment(FilesJobKind kind, string place, string root, string? file) => RunAsync(async () =>
    {
        var (window, nothing) = (SynchronizationContext.Current!, kind == FilesJobKind.Rename ? "Nothing is renamed yet." : "The folder isn't made yet.");
        var said = new List<(int At, uint Command, string? Waits, string? Asks, bool Before, bool After)>();
        await OpenAsync(place);
        for (var at = 0; ; at++)
        {
            var name = "N" + at;
            bool Changed() => file is not null ? _rig.Get(root + name) is not null : root == Card ? _rig.TheCard.Names(string.Empty).Contains(name) : _rig.Bay.PathFolders.Contains(root + name);
            if (file is not null)
            {
                _files.Select([file]);
            }

            var (count, ends, yes) = (0, Task.CompletedTask, false);
            _page.Answers = _ =>
            {
                yes = true;
                return Typed(name);
            };
            _rig.Bay.BeforeCommand = command =>
            {
                if (yes && count++ == at)
                {
                    On(window, () => ends = StandsAsync(command));
                }
            };
            await (kind == FilesJobKind.Rename ? _jobs.RenameAsync() : _jobs.NewFolderAsync());
            _rig.Bay.BeforeCommand = null;
            await ends;
            Assert.True(_page.Result!.News.Kind == CardNewsKind.Ok && Changed(), at + ": " + _page.Result.News);
            await ReadAgainAsync();
            if (count <= at || said.Count <= at)
            {
                break;
            }

            file = file is null ? null : name;

            async Task StandsAsync(uint command)
            {
                var (waits, asks) = PressClose();
                var before = Changed();
                await Task.Delay(30);
                said.Add((at, command, waits, asks, before, Changed()));
                _jobs.GoOn();
            }
        }

        Assert.All(said, now => Assert.True(now.Waits is not null ? now.Asks is null : now.Asks is null || (now.Asks == nothing && !now.Before && !now.After), now.ToString()));
        Assert.Contains(said, now => now.Waits is not null);
        Assert.True(said.Count(now => now.Asks is not null) > 2, "Hardly ever asked.");
    });

    // Whatever changed while the question stood is seen, and "Close anyway" leaves the name: the file on the card was read whole by then.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task ARenameOnACardWaitsWhileClosingAsks(bool closes, bool changes) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        _page.Answers = _ => Typed("Z.TXT");
        var (window, closing) = (SynchronizationContext.Current!, new TaskCompletionSource<(string? Waits, string? Asks)>());
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPathRead && !closing.Task.IsCompleted)
            {
                On(window, () => closing.TrySetResult(PressClose()));
            }
        };
        var job = _jobs.RenameAsync();
        Assert.Equal((null, "Nothing is renamed yet."), await closing.Task);
        var hellos = _rig.Bay.Commands.Count(command => command == BayWire.CommandHello);
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(50);
            _rig.Rig.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        await Until(() => _rig.Bay.Commands.Count(command => command == BayWire.CommandHello) > hellos);
        Assert.Equal((false, 0), (job.IsCompleted, _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathRename)));
        if (changes)
        {
            _rig.TheCard.Put("NOTE.TXT", Made(99, 8), _rig.Bay.PathClock);
        }

        if (closes)
        {
            await _jobs.StopAsync();
        }
        else
        {
            _jobs.GoOn();
        }

        await job;
        Assert.Equal(!closes && !changes, _page.Result!.News.Kind == CardNewsKind.Ok);
        Assert.Equal(!closes && !changes, _rig.Get(Card + "Z.TXT") is not null);
        Assert.Equal(closes || changes, _rig.Get(Card + "NOTE.TXT") is not null);
    });
}
