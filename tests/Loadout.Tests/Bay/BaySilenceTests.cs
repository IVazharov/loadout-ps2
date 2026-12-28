using Loadout.Fakes;
using Loadout.Files;

namespace Loadout.Bay;

/// <summary>
/// Loadout Bay hangs up on a Loadout it hears nothing of for 30 seconds. A connection says something by itself whenever this PC is busy with
/// something else for 10, whatever that is and whoever waits for it.
/// </summary>
public sealed class BaySilenceTests
{
    private const string App = "hdd0:+OPL/APPS/X";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan Silence = BayWaits.Silence;

    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: LoadoutBayClient.DeleteStepsBayVersion) { Clock = new FakeClock(), HangsUpWhenIdle = true };
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", App]);
        for (var i = 0; i < 5; i++)
        {
            bay.PathFiles[App + "/" + i] = [1, 2, 3];
        }

        return bay;
    }

    private static async Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay)
    {
        var client = await TestConnections.ConnectAsync(bay);
        client.Clock = bay.Clock!;
        return client;
    }

    private static int Hellos(FakeLoadoutBay bay) => bay.Commands.Count(command => command == BayWire.CommandHello);

    private static bool Heard(FakeLoadoutBay bay, int hellos) => SpinWait.SpinUntil(() => Hellos(bay) >= hellos, Limit);

    [Fact(Timeout = 60_000)]
    public async Task AConnectionNobodyUsesSaysSomethingEvery10Seconds()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        for (var hellos = 2; hellos < 8; hellos++)
        {
            bay.Clock!.Advance(Silence - TimeSpan.FromMilliseconds(1));
            Assert.Equal(hellos - 1, Hellos(bay));
            bay.Clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.True(Heard(bay, hellos));

            // The next silence counts from its answer, which the client may read a moment later.
            Assert.True(SpinWait.SpinUntil(() => client.IsIdle, Limit));
        }

        Assert.Equal(5, (await client.ListPathAsync(App)).Count);
    }

    [Fact(Timeout = 60_000)]
    public async Task ACommandUnderWayIsNoSilence()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        bay.BeforePathRequest = (_, _) =>
        {
            bay.Clock!.Advance(Silence);
            Thread.Sleep(100);
        };

        Assert.Equal(5, (await client.ListPathAsync(App)).Count);

        Assert.Equal([BayWire.CommandHello, BayWire.CommandPathList], bay.Commands);
    }

    // Any other command ends a count or a delete of a folder that goes on in the next request, and begins it anew.
    [Theory(Timeout = 60_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingComesBetweenTheStepsOfAFolder(bool deletes)
    {
        using var bay = Bay();
        bay.DeletePlacesAReply = 2;
        using var client = await ConnectAsync(bay);
        var steps = 0;
        void Step()
        {
            steps++;
            bay.Clock!.Advance(Silence);
            Thread.Sleep(50);
        }

        if (deletes)
        {
            await client.DeletePathAsync(App, confirmed: false, BayWaits.Reply, new Hears<BayDeleteProgress>(_ => Step()));
            Assert.DoesNotContain(App, bay.PathFolders);
        }
        else
        {
            Assert.Equal(5, (await client.CountTreeAsync(App, new Hears<BayTreeCount>(_ => Step()))).Files);
        }

        Assert.True(steps > 2);
        Assert.Equal(1, Hellos(bay));

        // After it, as ever.
        bay.Clock!.Advance(Silence);
        Assert.True(Heard(bay, 2));
    }

    [Fact(Timeout = 60_000)]
    public async Task AClosedConnectionSaysNothing()
    {
        using var bay = Bay();
        var client = await ConnectAsync(bay);
        client.Dispose();

        bay.Clock!.Advance(Silence);
        await Task.Delay(50);

        Assert.Equal(1, Hellos(bay));
    }

    // The command after it waits for its answer, and gets its own.
    [Fact(Timeout = 60_000)]
    public async Task ACommandWaitsForAHelloUnderWay()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        using var answers = new ManualResetEventSlim();
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello)
            {
                answers.Wait(Limit);
            }
        };
        bay.Clock!.Advance(Silence);
        Assert.True(Heard(bay, 2));

        var list = client.ListPathAsync(App);
        await Task.Delay(50);
        Assert.False(list.IsCompleted);
        Assert.Equal(2, bay.Commands.Count);
        answers.Set();

        Assert.Equal(5, (await list).Count);
        Assert.Single(await client.ListPathAsync("hdd0:+OPL/APPS"));
    }

    [Fact(Timeout = 60_000)]
    public async Task AConnectionFoundLostIsToldToWhoeverWaitsAndToTheNextCommand()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        using var works = new ManualResetEventSlim();
        bay.HangUpOn = (BayWire.CommandHello, 2);
        var work = client.StayWhileAsync(Task.Run(() => works.Wait(Limit)), CancellationToken.None);

        bay.Clock!.Advance(Silence);

        var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => work);
        Assert.Equal("The connection to Loadout Bay was lost.", lost.Message);
        lost = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync(App));
        Assert.Equal("The connection to Loadout Bay was lost.", lost.Message);
        works.Set();
    }

    // The silence after an answer may be over before the one who read it is done with the connection: what comes due then is lost, and nothing else came.
    [Fact(Timeout = 60_000)]
    public async Task ASilenceOverAsSoonAsItBeganIsBrokenToo()
    {
        using var bay = Bay();
        using var client = await TestConnections.ConnectAsync(bay);
        var clock = new HastyClock();
        client.Clock = clock;
        clock.IsHasty = true;

        await client.ListPathAsync(App);

        Assert.True(Heard(bay, 2));
    }

    // One whose next wait is over as it begins, where it is hasty.
    private sealed class HastyClock : TimeProvider
    {
        public bool IsHasty { get; set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Timer(this, () => callback(state));

        private sealed class Timer(HastyClock clock, Action callback) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (clock.IsHasty && dueTime != Timeout.InfiniteTimeSpan)
                {
                    clock.IsHasty = false;
                    callback();
                }

                return true;
            }

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    // Found lost between two steps of a job on this PC: what the job does as it ends has no step running beside it, and what cleans up still runs.
    [Fact(Timeout = 60_000)]
    public async Task NoStepOnThisPcBeginsOnceTheConnectionIsFoundLost()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        using var works = new ManualResetEventSlim();
        bay.HangUpOn = (BayWire.CommandHello, 2);
        var work = client.StayWhileAsync(Task.Run(() => works.Wait(Limit)), CancellationToken.None);
        bay.Clock!.Advance(Silence);
        await Assert.ThrowsAsync<LoadoutBayException>(() => work);
        works.Set();
        var here = new PcWork(client);
        using var began = new ManualResetEventSlim();

        var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => here.DoAsync(() =>
        {
            began.Set();
            return true;
        }));

        Assert.Equal("The connection to Loadout Bay was lost.", lost.Message);
        Assert.False(began.Wait(TimeSpan.FromMilliseconds(300)));
        await here.ToTheEndAsync(began.Set);
        Assert.True(began.IsSet);
    }

    // One under way by then is waited for, as the job's end reads and clears what it works on. The loss is told, whatever came of the step.
    [Theory(Timeout = 60_000)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AStepOnThisPcUnderWayAsTheConnectionIsLostIsWaitedFor(bool runsByItself, bool fails)
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        using var goes = new ManualResetEventSlim();
        bay.HangUpOn = (BayWire.CommandHello, 2);
        var ended = false;
        bool Step()
        {
            goes.Wait(Limit);
            ended = true;
            return fails ? throw new IOException("The drive is gone.") : true;
        }

        var here = new PcWork(client);
        var step = runsByItself ? here.DoAsync(() => Task.Run(Step)) : here.DoAsync(Step);
        bay.Clock!.Advance(Silence);
        Assert.True(Heard(bay, 2));

        await Task.WhenAny(step, Task.Delay(300));
        Assert.False(step.IsCompleted);
        goes.Set();
        Assert.Equal("The connection to Loadout Bay was lost.", (await Assert.ThrowsAsync<LoadoutBayException>(() => step)).Message);
        Assert.True(ended);
    }

    // At once, on the thread that tells it.
    private sealed class Hears<T>(Action<T> told) : IProgress<T>
    {
        public void Report(T value) => told(value);
    }
}
