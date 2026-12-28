using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.Cards;

/// <summary>What PS2 Setup's status does with a piece of the automatic backup's news (<see cref="AutoBackupSession.InPs2Setup"/>).</summary>
public enum AutoBackupInSetup
{
    /// <summary>The status shows it: it is the latest news.</summary>
    Show,

    /// <summary>The status stays as it is: the page's own run, a save cut short, or a warning or error of the page's own.</summary>
    Keep,

    /// <summary>The status goes back to the page's own (a save cut short) over the backup's earlier line.</summary>
    Base,

    /// <summary>
    /// The status keeps the news it shows (the Memory cards tab's that came by itself, or a warning of the page's own) and the
    /// backup's warning or error goes after it (<see cref="CardTexts.AfterKeptNews"/>), so it never shows only in the rail and
    /// the log.
    /// </summary>
    Append,
}

/// <summary>
/// The automatic backups of the PS2's saves in one run of Loadout,
/// which the App calls at each of its three Connects (Installed Games', the Apps page's and PS2 Setup's). The PS2 is noted
/// first, by its console key and address (<see cref="SaveBackupStore.Seen"/>), before its answer is looked at, and at once
/// when the page's read gave its console's setup. A PS2 not asked yet is asked once (<see cref="CardTexts.AutoBackupQuestion"/>),
/// after its cards are read, when it holds a save (<see cref="AutoBackup.ShouldAsk"/>); "Don't back up" and Esc are a no,
/// after which nothing is read. With a yes, the run (<see cref="AutoBackup.RunAsync"/>) when Loadout Bay was started again
/// or a card changed (<see cref="AutoBackup.ShouldRun"/>).
/// <para>
/// Everything it reads takes Loadout Bay's background turn (<see cref="BayTurn.TakeInBackgroundAsync"/>, as
/// <see cref="BayUse.AutoBackup"/>), and gives way to anything else that asks for it: <see cref="BayBackgroundTurn.Wanted"/> is
/// only polled, between two requests. A run that gave way goes on by itself once the turn is free again in this session,
/// reading the PS2 afresh, the saves it went through not read again, and only from the same PS2; otherwise the next Connect
/// copies the rest. The question is asked with no turn held, and waits while another window is open. Nothing is read or
/// asked while Loadout Bay installs: it waits until the install is over, and a leg whose turn came as an install began gives
/// way at once. One Connect's work runs at a time for each address: a Connect to the same address while it runs is covered
/// by it, one to another address has its own.
/// </para>
/// <para>
/// Its awaits keep the caller's context (<c>ConfigureAwait(true)</c>), so in the App the question, whether Loadout Bay
/// installs, <see cref="News"/>, <see cref="Noted"/> and <see cref="EndedWithoutNews"/> all come on the UI thread, while the
/// cards are read and the saves kept on the thread pool. It logs what it tells and how the PS2 answered, and nothing it logs or
/// tells holds the console's key or ID.
/// </para>
/// </summary>
public sealed class AutoBackupSession : IDisposable
{
    private readonly BayTurn _turn;
    private readonly SaveBackupStore _store;
    private readonly SaveBackups _backups;
    private readonly CardJobs _jobs;
    private readonly Func<DiscId, string?> _titleOf;
    private readonly TimeProvider _clock;
    private readonly Func<CardQuestion, bool> _ask;
    private readonly Func<bool> _canAsk;
    private readonly Func<bool> _installing;
    private readonly OperationLog _log;

    // Each address's Connect work under way, which Cancel and closing Loadout stop.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Flow> _flows = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    // Counts the legs of runs, so a busy line reported after its leg ended is dropped.
    private int _leg;

    /// <param name="turn">Loadout Bay's one turn, which the App's pages take too.</param>
    /// <param name="store">The PS2s' answers and what their last run saw.</param>
    /// <param name="backups">Backups on this PC, where the saves are kept.</param>
    /// <param name="jobs">The card jobs' records, which the cards are made with.</param>
    /// <param name="titleOf">Loadout's title for a disc ID; called from the thread pool too, so it must be thread-safe.</param>
    /// <param name="clock">When the PS2 was seen and a run ran.</param>
    /// <param name="ask">Asks the question, true for "_Back up at each Connect"; "_Don't back up" and Esc are false.</param>
    /// <param name="canAsk">False while the question can't open, as another window is open: it waits until it can.</param>
    /// <param name="installing">True while Loadout Bay installs a game.</param>
    /// <param name="log">Where it logs what it tells.</param>
    public AutoBackupSession(
        BayTurn turn,
        SaveBackupStore store,
        SaveBackups backups,
        CardJobs jobs,
        Func<DiscId, string?> titleOf,
        TimeProvider clock,
        Func<CardQuestion, bool> ask,
        Func<bool> canAsk,
        Func<bool> installing,
        OperationLog log)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _titleOf = titleOf ?? throw new ArgumentNullException(nameof(titleOf));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ask = ask ?? throw new ArgumentNullException(nameof(ask));
        _canAsk = canAsk ?? throw new ArgumentNullException(nameof(canAsk));
        _installing = installing ?? throw new ArgumentNullException(nameof(installing));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>
    /// Each piece of news as it comes: a run's busy line ("Backing up the PS2's saves · 3 of 12", with the rail's line), then
    /// how it ended or that it waits (<see cref="CardTexts.AutoBackedUp"/>, <see cref="CardTexts.AutoBackupNotAll"/>,
    /// <see cref="CardTexts.AutoBackupGaveWay"/>, <see cref="CardTexts.AutoBackupStopped"/>, <see cref="CardTexts.AutoBackupCut"/>).
    /// <see cref="IsRunning"/> is already as the news leaves it.
    /// </summary>
    public event EventHandler<CardNews>? News;

    /// <summary>Raised after a PS2 was noted or answered, so Settings' "Automatic backups" shows it.</summary>
    public event EventHandler? Noted;

    /// <summary>
    /// G2: raised once a run's leg has ended (done, given way, stopped or cut short), after its news, as it may have kept
    /// saves on this PC: Backups on this PC is read again then, as after a card job. A Connect that runs nothing raises none.
    /// </summary>
    public event EventHandler? BackupsChanged;

    /// <summary>
    /// Raised when a run that waited to go on ends with nothing to tell, as its PS2's answer was turned off in Settings
    /// meanwhile: <see cref="IsRunning"/> is false then.
    /// </summary>
    public event EventHandler? EndedWithoutNews;

    private enum Next
    {
        Stop,
        Ask,
        GoOn,
    }

    /// <summary>
    /// True while a run is under way, from its start until it is over, also while it waits to go on after giving way: PS2
    /// Setup's Cancel stops it then (<see cref="Cancel"/>).
    /// </summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _flows.Values.Any(flow => flow.Running);
            }
        }
    }

    /// <summary>Connects to Loadout Bay at an address; tests reach their fakes through it.</summary>
    internal Func<string, CancellationToken, Task<LoadoutBayClient>> ConnectTo { get; init; } = (host, ct) => LoadoutBayClient.ConnectAsync(host, BayWire.Port, ct);

    /// <summary>How often it looks again whether Loadout Bay still installs, or the question can open; shorter in tests.</summary>
    internal TimeSpan Poll { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// What PS2 Setup's status does with a piece of the automatic backup's news (the design's "PS2 Setup's status while it is
    /// the latest news"), and with the Memory cards tab's news that came by itself, as a drive's card put right as it was
    /// plugged in (<paramref name="statusIsBackups"/> then says the status shows that tab's earlier such line): nothing while
    /// the page runs something of its own (<paramref name="pageIdle"/> false), whose status
    /// stays; nothing over a save cut short (P12, <paramref name="cutShortShown"/>), whose Restore the status names, but the
    /// backup's own earlier line (<paramref name="statusIsBackups"/>) goes back to it; nothing over a warning or an error of the
    /// page's own (<paramref name="statusIsOwnWarning"/>), such as the OPL tab's changes a read dropped; nothing over the
    /// Memory cards tab's news that came by itself (<paramref name="statusIsCardNews"/>), such as a put-right's or a change
    /// made after all, whatever its kind, so it can be read; but the backup's warning or error
    /// (<paramref name="newsWarns"/>) goes after those two (<see cref="AutoBackupInSetup.Append"/>);
    /// else it shows.
    /// </summary>
    public static AutoBackupInSetup InPs2Setup(bool pageIdle, bool cutShortShown, bool statusIsOwnWarning, bool statusIsBackups, bool statusIsCardNews = false, bool newsWarns = false) =>
        !pageIdle ? AutoBackupInSetup.Keep
        : cutShortShown ? statusIsBackups ? AutoBackupInSetup.Base : AutoBackupInSetup.Keep
        : statusIsOwnWarning || statusIsCardNews ? newsWarns ? AutoBackupInSetup.Append : AutoBackupInSetup.Keep
        : AutoBackupInSetup.Show;

    /// <summary>
    /// A Connect to the PS2 at <paramref name="host"/>: with <paramref name="info"/>, as the page's read found it (the Apps
    /// page's and PS2 Setup's), which notes the PS2 at once, else read here (Installed Games'). A PS2 that gives no console key
    /// gets nothing. It notes the PS2, then asks or runs as its answer says, and ends when this Connect's work is over: at once
    /// while earlier work for the same address runs, which covers it, and once Loadout is closing. <paramref name="games"/> are
    /// the installed games, which name OPL's cards in the backups. Loadout Bay's failures and the store's are logged, and told
    /// when a run was under way. With <paramref name="asks"/> false, as after the Connect as Loadout starts, a PS2 not asked about yet waits
    /// for a Connect that asks, also one made while this one's work runs. <paramref name="consoleKey"/> is the PS2 the page connected to, where
    /// the setup is still to be read: another one that has the address by then is left alone.
    /// </summary>
    public async Task ConnectedAsync(string host, BayConsoleInfo? info, IReadOnlyList<CardGame> games, bool asks = true, string? consoleKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(games);
        host = host.Trim();
        if (info is not null && string.IsNullOrEmpty(info.ConsoleKey))
        {
            // A PS2 Loadout can't tell again gets no question and no automatic backups.
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
        }

        if (info is not null && !Note(info.ConsoleKey!, host))
        {
            return;
        }

        var flow = new Flow(host, info, games) { Asks = asks };
        flow.Key ??= string.IsNullOrEmpty(consoleKey) ? null : consoleKey;
        lock (_gate)
        {
            if (_disposed || !_flows.TryAdd(host, flow))
            {
                if (asks && _flows.TryGetValue(host, out var running))
                {
                    running.Asks = true;
                }

                flow.Dispose();
                return;
            }
        }

        try
        {
            await GoAsync(flow).ConfigureAwait(true);
        }
        finally
        {
            bool closing;
            lock (_gate)
            {
                _flows.Remove(host);
                closing = _disposed;
            }

            flow.Dispose();

            // A run that ended with no word of its own (Cancel, or anything else that cut it) says it stopped; closing
            // Loadout says nothing.
            if (flow.Running)
            {
                if (closing)
                {
                    flow.Running = false;
                }
                else
                {
                    Tell(CardTexts.AutoBackupStopped(), flow, runs: false);
                }
            }
        }
    }

    /// <summary>
    /// PS2 Setup's Cancel: stops the run under way, or its wait to go on, at once. Nothing more is recorded, and the next Connect
    /// copies the rest; the news says so (<see cref="CardTexts.AutoBackupStopped"/>). Nothing while no run is under way.
    /// </summary>
    public void Cancel()
    {
        List<Flow> running;
        lock (_gate)
        {
            running = [.. _flows.Values.Where(flow => flow.Running)];
        }

        running.ForEach(flow => flow.Cancel());
    }

    /// <summary>
    /// Loadout goes to another PS2: whatever runs, waits for its turn or is still to ask for this one stops, and goes on at its next Connect.
    /// It has let go of this one once <see cref="IsWorking"/> is false.
    /// </summary>
    public void Leave()
    {
        List<Flow> all;
        lock (_gate)
        {
            all = [.. _flows.Values];
        }

        all.ForEach(flow => flow.Cancel());
    }

    /// <summary>True from a Connect until its work here is over, whether it runs, waits or asks.</summary>
    public bool IsWorking
    {
        get
        {
            lock (_gate)
            {
                return _flows.Count > 0;
            }
        }
    }

    /// <summary>Closing Loadout: stops whatever runs or waits, without asking and without a word; no Connect starts anything after it.</summary>
    public void Dispose()
    {
        List<Flow> all;
        lock (_gate)
        {
            _disposed = true;
            all = [.. _flows.Values];
        }

        all.ForEach(flow => flow.Cancel());
    }

    private static bool HoldsSave(CardRead card) => card.State == CardState.Ready && card.Saves.Count > 0;

    // Notes the PS2 met at the address (SaveBackupStore.Seen), before its answer is looked at, and tells Settings; false,
    // logged, when the store fails.
    private bool Note(string key, string host)
    {
        try
        {
            _store.Seen(key, host, _clock.GetUtcNow());
        }
        catch (SqliteException ex)
        {
            _log.Add(CardTexts.AutoBackupDidntRun(ex.Message));
            return false;
        }

        Noted?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // One Connect's legs, each in Loadout Bay's background turn, until its work is over; the question between two legs, with
    // no turn held.
    private async Task GoAsync(Flow flow)
    {
        var stop = flow.Token;
        try
        {
            while (true)
            {
                // Never while Loadout Bay installs, once the PS2 is noted: it waits until the install is over.
                if (flow.Noted)
                {
                    while (_installing())
                    {
                        await Task.Delay(Poll, stop).ConfigureAwait(true);
                    }
                }

                Next next;
                using (var turn = await _turn.TakeInBackgroundAsync(BayUse.AutoBackup, stop).ConfigureAwait(true))
                {
                    next = await LegAsync(flow, turn.Wanted, stop).ConfigureAwait(true);
                }

                if (next == Next.Stop || (next == Next.Ask && !await AskAsync(flow, stop).ConfigureAwait(true)))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Cancel, or closing Loadout: ConnectedAsync tells the first.
        }
        catch (Exception ex) when (ex is LoadoutBayException or SqliteException)
        {
            if (flow.Running)
            {
                Tell(CardTexts.AutoBackupCut(ex.Message), flow, runs: false);
            }
            else
            {
                _log.Add(CardTexts.AutoBackupDidntRun(LoadoutBayException.LogTextOf(ex)));
            }
        }
    }

    // One leg in the background turn: the PS2 read and noted, then what its answer asks for. Wanted is only polled, between
    // two requests; once it is cancelled the leg stops there, its connection closed before the turn goes back, and the next
    // leg reads the PS2 afresh. An install that began as the turn came makes the leg give way before anything is read.
    private async Task<Next> LegAsync(Flow flow, CancellationToken wanted, CancellationToken stop)
    {
        if (flow.Noted && _installing())
        {
            return Next.GoOn;
        }

        BayConsoleInfo info;
        Ps2CardsRead read;
        using (var bay = await ConnectTo(flow.Host, stop).ConfigureAwait(true))
        {
            var given = flow.Given;
            flow.Given = null;
            given ??= await BayLibrary.ConsoleInfoAsync(bay, stop).ConfigureAwait(true);
            if (given is not { ConsoleKey: { Length: > 0 } key } found || (flow.Key is { } known && known != key))
            {
                return Away(flow, Ps2Texts.AnswersAt(flow.Host, given?.ConsoleKey, flow.Key));
            }

            info = found;
            flow.Key = key;
            if (!flow.Noted)
            {
                if (!Note(key, flow.Host))
                {
                    return Next.Stop;
                }

                flow.Noted = true;
                if (_installing())
                {
                    return Next.GoOn;
                }
            }

            // A card change cut short is put right here (CardPutRight), only with an open record for this key, before
            // anything is read for the backups.
            if (Ps2CardReader.TooOld(bay.Hello))
            {
                // Its cards can't be read with it: the Memory cards tab says so.
                return Away(flow, Ps2Texts.AnswersAt(flow.Host));
            }

            // While it isn't known which partition OPL uses, the cards at hand may be those of the one it left: a copy of them would stand for
            // the saves of today. The page of the Connect says why, so only the log does here.
            if (await bay.WhyOplWaitsAsync(cancellationToken: stop).ConfigureAwait(true) is { } waits)
            {
                _log.Add(CardTexts.AutoBackupDidntRun(waits));
                return Quiet(flow);
            }

            var answer = _store.Answer(key);
            if (answer?.AutoBackup is null)
            {
                if (!flow.Asks)
                {
                    return Next.Stop;
                }

                return await AskingAsync(bay, info, answer, wanted, stop).ConfigureAwait(true);
            }

            if (answer.AutoBackup != true)
            {
                // "Don't back up": nothing is read, and a run that waited to go on ends without a word.
                return Quiet(flow);
            }

            if (flow.Run is null)
            {
                var signs = await Ps2CardReader.SignsAsync(bay, stop).ConfigureAwait(true);
                if (!AutoBackup.ShouldRun(answer, info, signs))
                {
                    return Next.Stop;
                }

                flow.Run = new AutoBackupRun(key, info.BayStarted, signs.Card1, signs.Card2);
            }

            if (wanted.IsCancellationRequested)
            {
                return Next.GoOn;
            }

            // The cards afresh at each leg, so a change made while the run waited is seen.
            read = await Ps2CardReader.ReadAsync(bay, info, null, stop).ConfigureAwait(true);
        }

        if (wanted.IsCancellationRequested)
        {
            return Next.GoOn;
        }

        // The connection is closed: each card opens its own, in this turn. A busy line reported once its leg is over is dropped.
        var leg = Interlocked.Increment(ref _leg);
        var progress = new Progress<CardNews>(news =>
        {
            if (Volatile.Read(ref _leg) == leg)
            {
                Tell(news, flow, runs: true);
            }
        });
        flow.Running = true;
        AutoBackupEnd end;
        try
        {
            end = await AutoBackup.RunAsync(flow.Run, Cards(flow, info, read), _backups, _store, _titleOf, _clock, progress, wanted, stop).ConfigureAwait(true);
        }
        catch (OtherPs2Exception ex)
        {
            // By the time a card's turn came another PS2 had the address: what is kept is the first one's alone.
            return Away(flow, ex.Headline);
        }
        finally
        {
            Interlocked.Increment(ref _leg);
        }

        switch (end.State)
        {
            case AutoBackupState.Done:
                Tell(end.News!, flow, runs: false);
                return Next.Stop;
            case AutoBackupState.GaveWay:
                // Named by the page first in line for the turn it gave way to.
                Tell(CardTexts.AutoBackupGaveWay(_turn.Asking), flow, runs: true);
                return Next.GoOn;
            default:
                // Cancelled: ConnectedAsync says so.
                return Next.Stop;
        }
    }

    // A PS2 not asked yet: its memory cards read, and OPL's cards on its hard disk only while they hold no save, until the
    // first that holds one; then whether to ask.
    private async Task<Next> AskingAsync(LoadoutBayClient bay, BayConsoleInfo info, ConsoleAnswer? answer, CancellationToken wanted, CancellationToken stop)
    {
        var read = await Ps2CardReader.ReadAsync(bay, info, null, stop).ConfigureAwait(true);
        var oplHoldsSave = false;
        if (!read.Cards.Any(HoldsSave) && Ps2CardReader.VmcFolderOf(info) is { } vmc)
        {
            foreach (var (name, _, _) in read.OplCards)
            {
                if (wanted.IsCancellationRequested)
                {
                    return Next.GoOn;
                }

                if (HoldsSave(await Ps2CardReader.ReadOplCardAsync(bay, vmc, name, stop).ConfigureAwait(true)))
                {
                    oplHoldsSave = true;
                    break;
                }
            }
        }

        return AutoBackup.ShouldAsk(answer, info, read, oplHoldsSave, _installing()) ? Next.Ask : Next.Stop;
    }

    // The question, with no turn held, once no other window is open: true for a yes, so the next leg runs. Not when an
    // install began meanwhile (a later Connect asks), and an answer that came meanwhile, from Settings, stands. Esc is
    // "Don't back up".
    private async Task<bool> AskAsync(Flow flow, CancellationToken stop)
    {
        while (!_canAsk())
        {
            await Task.Delay(Poll, stop).ConfigureAwait(true);
        }

        var key = flow.Key!;
        if (_store.Answer(key)?.AutoBackup is { } given)
        {
            return given;
        }

        if (_installing())
        {
            return false;
        }

        var yes = _ask(CardTexts.AutoBackupQuestion());
        _store.SetAnswer(key, yes);
        _log.Add(yes ? CardTexts.AutoBackupOn : CardTexts.AutoBackupOff);
        Noted?.Invoke(this, EventArgs.Empty);
        return yes;
    }

    // The PS2 at the address can't be told, or isn't the one a run went on with, as answers says: nothing for it, and a run under way stops
    // there, unrecorded.
    private Next Away(Flow flow, string answers)
    {
        if (flow.Running)
        {
            Tell(CardTexts.AutoBackupCut(answers), flow, runs: false);
        }

        return Next.Stop;
    }

    // A run that waited to go on, whose PS2 is now set not to be backed up: it ends without a word.
    private Next Quiet(Flow flow)
    {
        if (flow.Running)
        {
            flow.Running = false;
            EndedWithoutNews?.Invoke(this, EventArgs.Empty);
        }

        return Next.Stop;
    }

    // The cards a run goes through: the two slots' memory cards, each with the read the run lists it by, and OPL's cards on
    // the hard disk, which the run reads itself, named by the installed games.
    private List<(ICard Card, CardRead? Read)> Cards(Flow flow, BayConsoleInfo info, Ps2CardsRead read)
    {
        var key = flow.Key!;
        async Task<LoadoutBayClient> Connect(CancellationToken ct)
        {
            // Each time the PS2 the run is for, and no other that has its address by then. It only reads the cards, OPL's by the folder of its own read.
            var bay = await ConnectTo(flow.Host, ct).ConfigureAwait(false);
            try
            {
                await ListedPs2.WithoutOpl(flow.Host, key).CheckAsync(bay, flow.Host, ct).ConfigureAwait(false);
                return bay;
            }
            catch
            {
                bay.Dispose();
                throw;
            }
        }

        var cards = new List<(ICard Card, CardRead? Read)>();
        for (var slot = 0; slot < read.Cards.Count; slot++)
        {
            var card = read.Cards[slot];
            cards.Add((new RealCard(Connect, slot, CardSource.OfSlot(key, slot), _jobs, () => card), card));
        }

        if (Ps2CardReader.VmcFolderOf(info) is { } vmc)
        {
            var titles = CardNames.OplCards([.. read.OplCards.Select(card => card.Name)], flow.Games, _titleOf);
            foreach (var ((name, _, _), (title, _)) in read.OplCards.Zip(titles))
            {
                cards.Add((new OplHddCard(Connect, vmc, name, BayMemoryCards.SourceOf(key, name, title), _jobs, _backups), null));
            }
        }

        return cards;
    }

    // News to the App, and to the log but for a busy line; IsRunning first, as the news leaves it. A leg's end, whatever it
    // says, then has Backups on this PC read again (G2).
    private void Tell(CardNews news, Flow flow, bool runs)
    {
        flow.Running = runs;
        if (news.Kind != CardNewsKind.Busy)
        {
            _log.AddOnce(news.Detail.Length == 0 ? news.Headline + "." : news.Headline + ". " + news.Detail);
        }

        News?.Invoke(this, news);
        if (news.Kind != CardNewsKind.Busy)
        {
            BackupsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // One Connect's work: its address and what stops it, the console's setup the page read (for the first leg), the installed
    // games, the PS2's key, whether it was noted, the run once it began, and whether it is under way.
    private sealed class Flow(string host, BayConsoleInfo? given, IReadOnlyList<CardGame> games) : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private volatile bool _running;
        private volatile bool _asks;

        public string Host { get; } = host;

        public CancellationToken Token => _stop.Token;

        public BayConsoleInfo? Given { get; set; } = given;

        public IReadOnlyList<CardGame> Games { get; } = games;

        public string? Key { get; set; } = given?.ConsoleKey;

        public bool Noted { get; set; } = given is not null;

        public AutoBackupRun? Run { get; set; }

        // Whether it may ask about a PS2 without an answer: once any Connect it covers may.
        public bool Asks
        {
            get => _asks;
            set => _asks = value;
        }

        public bool Running
        {
            get => _running;
            set => _running = value;
        }

        // Outside the session's lock, as what was waiting may go on at once; work that ended meanwhile has nothing to stop.
        public void Cancel()
        {
            try
            {
                _stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose() => _stop.Dispose();
    }
}
