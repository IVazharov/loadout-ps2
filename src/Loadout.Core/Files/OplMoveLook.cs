using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;
using Loadout.Updates;

namespace Loadout.Files;

/// <summary>What the button of an <see cref="OplFinding"/> does.</summary>
public enum OplFindingAct
{
    /// <summary>It only tells something: OK takes it away.</summary>
    None,

    /// <summary>The question of the change that didn't come about: the move's, or the switch's to <see cref="OplFinding.To"/>.</summary>
    TryAgain,

    /// <summary>What is left after the switch, without a question (<see cref="FilesRunner.FinishOplAsync"/>); beside it "Leave it".</summary>
    Finish,

    /// <summary>The question of the switch to <see cref="OplFinding.To"/> (<see cref="FilesRunner.PlanSwitchOplAsync"/>).</summary>
    SwitchTo,

    /// <summary>A change that runs on the PS2 is shown to its end (<see cref="FilesRunner.WatchOplAsync"/>).</summary>
    Watch,

    /// <summary>OPL's setting is lost: the question which partition has OPL's files (<see cref="OplChoices"/>).</summary>
    Choose,

    /// <summary>The questions of the removal of the partition OPL left, <see cref="OplFinding.To"/> (<see cref="OldOplRemoval"/>); beside it, and first, "Keep it".</summary>
    RemoveOld,

    /// <summary>A partition was removed as the connection was lost: the copies of its files on this PC, <see cref="OplFinding.Folder"/>, in File Explorer.</summary>
    ShowOnPc,
}

/// <summary>What a Connect found of OPL's partition: its news, and what its button does.</summary>
public sealed record OplFinding(CardNews News, OplFindingAct Act)
{
    /// <summary>The same news on a page without that button, which has the way to it.</summary>
    public CardNews NewsElsewhere => FilesTexts.OplOnAnotherPage(News);

    /// <summary>The partition the button switches OPL to, or removes; null for a move, and where it does neither.</summary>
    public string? To { get; init; }

    /// <summary>The folder on this PC that the button shows; null for any other.</summary>
    public string? Folder { get; init; }

    /// <summary>Whether it is about a change of OPL's partition that is to be made or ended first: until its answer there is no question about another. An offer, and what only tells, isn't.</summary>
    public bool ComesFirst => Act is not (OplFindingAct.RemoveOld or OplFindingAct.ShowOnPc) && !IsRemoval;

    /// <summary>What Finish changes, for its tooltip; null for any other.</summary>
    public string? Tip { get; init; }

    /// <summary>The button's label; null where there is none.</summary>
    public string? Label => FilesTexts.OplFindingLabel(this);

    /// <summary>The label of the button that takes it away (<see cref="OplMoveLook.Leave"/>); null for a lost setting, which only the choice ends.</summary>
    public string? LeaveLabel => Act switch
    {
        OplFindingAct.Choose => null,
        OplFindingAct.Finish => FilesTexts.LeaveIt,
        OplFindingAct.RemoveOld => FilesTexts.KeepOldOpl,
        _ => FilesTexts.Ok,
    };

    /// <summary>A change of OPL's partition runs, so the PS2 tells a page nothing else: another Loadout's, or one whose connection was lost.</summary>
    public static OplFinding Running { get; } = new(FilesTexts.OplChangesNow, OplFindingAct.Watch);

    /// <summary>Whether a reason is that such a change runs: beside it a page has the way to its progress (<see cref="FilesTexts.OplWatchLink"/>).</summary>
    public static bool LeadsToIt(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.Contains(LoadoutBayClient.ChangesOpl, StringComparison.Ordinal);
    }

    // The change it is about, and whether it tells how that ended: once, until its answer or the end of this run of Loadout.
    internal string? Id { get; init; }

    internal bool TellsTheEnd { get; init; }

    // For Finish, the partition OPL left that something still starts from, null for several: with that one gone nothing is left to do.
    internal string? OnlyFrom { get; init; }

    // For Finish, whether only Loadout Bay's restart from the partition OPL uses is left, and no menu.
    internal bool OnlyRestarts { get; init; }

    // Whether it tells of a partition removed while the connection was lost.
    internal bool IsRemoval { get; init; }

    // For the old partition's removal, what "Keep it" is kept by (OplNotes.OldKey).
    internal string? Old { get; init; }

    // The partition OPL used as it was found; null for what isn't about a change.
    internal string? Uses { get; init; }

    // The change that never began, for news of that; null for any other.
    internal OplAskedFor? Asked { get; init; }

    // Whether its news tell of a partition by its name, "+OPL2" being none of "+OPL"'s.
    internal bool Names(string partition) => Regex.IsMatch(News.Headline + ' ' + News.Detail, Regex.Escape(partition) + @"(?![\w+-])");

    // Whether what a page's own read says bears it out: all there is to go by until the next look, or where that can't be made.
    internal bool IsStillSo(BayConsoleInfo info) =>
        Act == OplFindingAct.Watch ? false
        : IsRemoval ? true
        : Act == OplFindingAct.Choose ? info.OplSetting == OplSetting.Lost
        : Asked is { } asked ? asked.NeverBegan(info)
        : Id is not null ? info.OplSetting == OplSetting.Named && info.OplMove?.Id == Id && info.OplPartition == Uses
        : info.OplSetting == OplSetting.Unread || News == FilesTexts.ChangeWaits(info);

    /// <summary>The line the button shows while it is off; null when it is on. The order is <see cref="OplMovePlans.Off"/>'s.</summary>
    public string? Off(bool installing, bool busy, bool unsaved) =>
        Act == OplFindingAct.None ? null
        : busy ? FilesTexts.OplWaitForJob
        : installing ? FilesTexts.OplWaitForInstall
        : unsaved && Act == OplFindingAct.Choose ? FilesTexts.OplUndoSetupFirst
        : unsaved && Act != OplFindingAct.Watch ? FilesTexts.OplSaveSetupFirst
        : null;
}

/// <summary>
/// A change of OPL's partition the PS2 was asked for as OPL used <paramref name="From"/> and <paramref name="Before"/> was its record of the last one: a move, or
/// the switch to <paramref name="To"/>.
/// </summary>
internal sealed record OplAskedFor(string From, string? To, OplMoveRecord Before)
{
    // The PS2 writes the record of a change before anything else of it, so with the old one there nothing of it was done. One that can't be read proves nothing.
    public bool NeverBegan(BayConsoleInfo info) =>
        info.OplSetting == OplSetting.Named && info.OplPartition == From && info.OplMove == Before && Before.Now is not (OplMoveNow.Unread or OplMoveNow.Unknown);

    public OplFinding Finding => new(FilesTexts.OplNeverBegan(To is null ? FilesTexts.OplMoveStill : FilesTexts.OplStill(BayWire.NameText(From))), OplFindingAct.TryAgain) { To = To, Asked = this };
}

/// <summary>
/// The last change of OPL's partition, looked at after each Connect of the three pages that connect, once the page let go of Loadout Bay: in
/// Loadout Bay's background turn, after the looks for card and file changes cut short and before the automatic backup. A change that was cut
/// short is cleared up on the PS2 by itself; nothing else is written. What it finds is kept by PS2, logged, for the pages: how a change
/// ended, once, until it is answered or Loadout closes, unless this Loadout told it as it ran; what is left to do; that OPL is on another partition than Loadout left it on; that its
/// setting is lost or can't be read. A PS2 whose OPL never moved, and has its setting, is asked nothing, nor one where nothing is new since the
/// last look. Use it on one thread, the window's, but for <see cref="Judged"/>.
/// </summary>
/// <param name="turn">Loadout Bay's one owner.</param>
/// <param name="connect">Connects to Loadout Bay at an address.</param>
/// <param name="read">Reads the PS2 as PS2 Setup does, on a connection to the address given.</param>
/// <param name="store">Where what was told is kept between runs of Loadout; null for this run only.</param>
/// <param name="log">The log, which gets each finding's news.</param>
/// <param name="clock">What gives the date of a change that has none; the system's when null.</param>
public sealed class OplMoveLook : IDisposable
{
    // A settle that finds something new each time is another Loadout's business.
    private const int SettlesMost = 3;

    private readonly BayTurn _turn;
    private readonly Func<string, CancellationToken, Task<LoadoutBayClient>> _connect;
    private readonly Func<LoadoutBayClient, string, CancellationToken, Task<SetupSnapshot>> _read;
    private readonly OperationLog _log;
    private readonly TimeProvider _clock;
    private readonly OplNoteBook _book;
    private readonly Dictionary<string, List<OplFinding>> _found = new(StringComparer.OrdinalIgnoreCase);

    // The changes this Loadout found cut short, whoever cleared them up.
    private readonly ConcurrentDictionary<string, bool> _cut = new(StringComparer.Ordinal);

    // The changes that were cleared up since a page read the PS2, and whether that was told (Settled).
    private readonly ConcurrentDictionary<string, bool> _cleared = new(StringComparer.Ordinal);

    // How each PS2 stood as the last look at it ended (Seen); those whose next Connect is the pages' own read after Settled; and those whose lost
    // setting, which Loadout can't write there, got its OK.
    private readonly Dictionary<string, string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _readAgain = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lostLeft = new(StringComparer.OrdinalIgnoreCase);

    // What this run of Loadout asked a PS2 for, where the connection was lost before it told how that ended: until a look finds that it began, or that it never did
    // got its OK.
    private readonly Dictionary<string, OplAskedFor> _asked = new(StringComparer.OrdinalIgnoreCase);

    // The removals a Connect told of that got no OK yet: this run of Loadout says it until then, another one doesn't any more.
    private readonly Dictionary<string, OplFinding> _gone = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _run;
    private bool _disposed;

    public OplMoveLook(
        BayTurn turn, Func<string, CancellationToken, Task<LoadoutBayClient>> connect, Func<LoadoutBayClient, string, CancellationToken, Task<SetupSnapshot>> read,
        UiStateStore? store, OperationLog log, TimeProvider? clock = null)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _clock = clock ?? TimeProvider.System;
        _book = new OplNoteBook(store);
        _book.Remember();
    }

    /// <summary>Raised once what <see cref="FindingOf"/> tells is new: after a look or an answer.</summary>
    public event EventHandler? Found;

    /// <summary>Raised before <see cref="Found"/> where a look made it new.</summary>
    public event EventHandler? Looked;

    /// <summary>
    /// Raised once for each change that was cleared up, after <see cref="Found"/>, also where the look came to nothing afterwards: what the pages
    /// read of that PS2 before is old, its partitions, their free room and what may be done with them.
    /// </summary>
    public event EventHandler<ListedPs2>? Settled;

    /// <summary>What it does now, for a page's status while the page has nothing of its own to say there; null for nothing.</summary>
    public CardNews? Line { get; private set; }

    /// <summary>Raised when <see cref="Line"/> or <see cref="IsLooking"/> changed.</summary>
    public event EventHandler? LineChanged;

    /// <summary>True from a Connect's look until its end, also while it waits for Loadout Bay.</summary>
    public bool IsLooking => _run is not null;

    /// <summary>What the last look at the PS2 with this console key found first; null for nothing, and for a PS2 never looked at. An answer shows the next.</summary>
    public OplFinding? FindingOf(string? consoleKey) => _found.TryGetValue(consoleKey ?? string.Empty, out var found) && found.Count > 0 ? found[0] : null;

    /// <summary>What this PC keeps of the PS2 with this console key.</summary>
    internal OplNotes NotesOf(string consoleKey) => _book.Of(consoleKey);

    /// <summary>The partition OPL used by what this PC knows (<see cref="OplChoices.PlanAsync"/>); null for nothing.</summary>
    public string? LastOf(string? consoleKey) => string.IsNullOrEmpty(consoleKey) ? null : _book.Of(consoleKey).Uses;

    /// <summary>
    /// After a Connect to the PS2 at <paramref name="host"/> that told <paramref name="info"/>, null where the page couldn't read it. It connects
    /// only where that tells of something that needs a look. A look still under way for an earlier Connect ends. A lost connection and any
    /// other failure are only logged. It ends once it has looked, or won't.
    /// </summary>
    public async Task LookAsync(string host, BayConsoleInfo? info)
    {
        ArgumentNullException.ThrowIfNull(host);
        _run?.Cancel();
        if (_disposed || info is null)
        {
            return;
        }

        var key = info.ConsoleKey ?? string.Empty;
        if (!NeedsLook(info))
        {
            Keep(key, WithRemoved(key, info, WithNeverBegan(key, info, OfInfo(info))));
            return;
        }

        if (Seen(info) is { } seen && _seen.GetValueOrDefault(key) == seen && (FindingOf(key) is null || _readAgain.Remove(key)))
        {
            // Nothing is new. What still waits for its answer stands over the page's new status too.
            if (FindingOf(key) is not null)
            {
                Looked?.Invoke(this, EventArgs.Empty);
                Found?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        // The look may fail: which partition OPL uses is kept all the same, and what was found before may not be so any more.
        if (key.Length > 0)
        {
            _book.Change(key, notes => Known(notes, info));
        }

        if (_found.TryGetValue(key, out var old) && old.RemoveAll(each => !each.IsStillSo(info)) > 0)
        {
            Found?.Invoke(this, EventArgs.Empty);
        }

        using var run = new CancellationTokenSource();
        _run = run;
        LineChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            Look? look = null;
            while (look is null)
            {
                look = await OnceAsync(host, key, run).ConfigureAwait(true);
            }

            Keep(key, look.Info is { } found ? WithRemoved(key, found, WithNeverBegan(key, found, look)) : look);
            if (info.OplMove is { } cut && IsCut(cut) && look.Info is { } now && !IsCut(now.OplMove))
            {
                // Also where another Loadout was first.
                _cleared.TryAdd(cut.Id, false);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            // Another Connect's look is under way, or Loadout closes.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Add("Loadout couldn't look at the last change of OPL's partition: " + ex.Message + " The next Connect does.");
        }
        finally
        {
            if (_run == run)
            {
                _run = null;
                Say(null);
            }
        }

        if (_cleared.Keys.Where(id => _cleared.TryUpdate(id, true, false)).ToList().Count > 0 && !_disposed)
        {
            _readAgain.Add(key);
            Settled?.Invoke(this, ListedPs2.Of(host, info));
        }
    }

    /// <summary>
    /// The PS2 as it was read, with what its last start proves (<see cref="OplStarts"/>), which is kept with the PS2; the same where OPL never
    /// left a partition, and for a PS2 without a console key. Any thread.
    /// </summary>
    public SetupSnapshot Judged(SetupSnapshot read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.Info.ConsoleKey is not { Length: > 0 } key || (read.Info.OplLeft.Count == 0 && _book.Of(key).Start is null))
        {
            return read;
        }

        return Started(read, null).Read;
    }

    /// <summary>
    /// <see cref="Judged"/>, with what is known of the start itself; null for a PS2 without a console key. With <paramref name="run"/>, the person's
    /// yes to the question about that start comes first (<see cref="OplStarts.Answered"/>), for which <paramref name="read"/> is made after the
    /// answer and hasn't been judged yet. Any thread.
    /// </summary>
    internal (SetupSnapshot Read, OplStartSeen? Start) Started(SetupSnapshot read, string? run)
    {
        if (read.Info.ConsoleKey is not { Length: > 0 } key)
        {
            return (read, null);
        }

        var seen = _book.Change(key, notes => notes with
        {
            Start = OplStarts.Judge(read, run is not null && notes.Start is { } asked ? OplStarts.Answered(read, asked, run, byTheMenu: true) : notes.Start),
        }).Start;
        return (read with { ProvenLaunchers = OplStarts.Proven(seen) }, seen);
    }

    /// <summary>The question about the start <paramref name="run"/>, asked as <paramref name="read"/> was, got an answer that is no yes. Any thread.</summary>
    internal void NotStarted(SetupSnapshot read, string run)
    {
        if (read.Info.ConsoleKey is { Length: > 0 } key)
        {
            _book.Change(key, notes => notes.Start is { } asked ? notes with { Start = OplStarts.Answered(read, asked, run, byTheMenu: false) } : notes);
        }
    }

    /// <summary>What is known of how the PS2 with this console key starts, by the last read that was judged; null for nothing. Any thread.</summary>
    public OplStartSeen? StartOf(string? consoleKey) => string.IsNullOrEmpty(consoleKey) ? null : _book.Of(consoleKey).Start;

    /// <summary>
    /// Before Loadout updates Loadout Bay, in the caller's turn: how the one that runs was started, as the new one is started by Loadout. Only
    /// where OPL left a partition, which such a start lets go. A failure is only logged.
    /// </summary>
    public async Task JudgeBeforeUpdateAsync(string host, BayConsoleInfo? info, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (info is not { ConsoleKey.Length: > 0, Start: BayStart.Launcher, OplLeft.Count: > 0 })
        {
            return;
        }

        try
        {
            using var bay = await _connect(host, cancellationToken).ConfigureAwait(false);
            Judged(await _read(bay, host, cancellationToken).ConfigureAwait(false));
        }
        catch (LoadoutBayException ex)
        {
            _log.Add("Loadout couldn't read how Loadout Bay was started, before its update: " + ex.LogText);
        }
    }

    /// <summary>
    /// Whether Finish is at hand on the Files tab for what a menu starts from <paramref name="from"/>, a partition OPL left, in the caller's turn
    /// (<see cref="OplMenus.CanFinish"/>). A failure is only logged, and is no yes.
    /// </summary>
    public async Task<bool> FinishesAsync(string host, string from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrEmpty(from);
        try
        {
            using var bay = await _connect(host, cancellationToken).ConfigureAwait(false);
            return OplMenus.CanFinish(await _read(bay, host, cancellationToken).ConfigureAwait(false), from);
        }
        catch (LoadoutBayException ex)
        {
            _log.Add("Loadout couldn't read what the start-up menu starts: " + ex.LogText);
            return false;
        }
    }

    /// <summary>
    /// The finding shown first gets its answer: OK, or "Leave it", after which Finish isn't offered for that change again, or "Keep it", after which
    /// that partition's removal isn't. What to say then; null for nothing.
    /// </summary>
    public CardNews? Leave(string? consoleKey)
    {
        var key = consoleKey ?? string.Empty;
        if (FindingOf(consoleKey) is not { } finding)
        {
            return null;
        }

        _found[key].RemoveAt(0);
        if (finding.Asked is not null)
        {
            _asked.Remove(key);
        }

        if (finding.IsRemoval)
        {
            _gone.Remove(key);
        }

        if (finding.News == FilesTexts.OplSettingLostShared)
        {
            _lostLeft.Add(key);
        }

        var left = finding is { Act: OplFindingAct.Finish, Id: not null, Uses: { } uses } ? FilesTexts.OplMenuLeft(BayWire.NameText(uses), finding.OnlyRestarts) : null;
        if (left is not null && key.Length > 0)
        {
            _book.Change(key, notes => notes with { LeftAlone = finding.Id });
        }

        if (finding is { Act: OplFindingAct.RemoveOld, Old: { } old, To: { } kept })
        {
            left = FilesTexts.OldOplKept(BayWire.NameText(kept));
            if (key.Length > 0)
            {
                _book.Change(key, notes => notes with { KeptOld = [.. notes.KeptOld.Where(each => each != old), old] });
            }
        }

        Found?.Invoke(this, EventArgs.Empty);
        return left;
    }

    /// <summary>
    /// A run of this Loadout ended on that PS2: what was found before it isn't so any more, and the end it told isn't told by the next Connect.
    /// Of a partition removed only what names that one is over, and a setting that is lost still (<see cref="FilesResult.OplLost"/>) stays told.
    /// </summary>
    public void Ran(string? consoleKey, FilesResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var key = consoleKey ?? string.Empty;
        if (result.MayBeRemoved is { } left && key.Length > 0)
        {
            var news = FilesTexts.OldOplRemoved(result.ShowOnPc, string.Empty);
            Untold(key, new OplGoneNoted(left, news.Headline, news.Detail, result.ShowOnPc, IsGone: false));
        }

        if (result.Removed is { } gone)
        {
            if (key.Length > 0)
            {
                _book.Change(key, notes => notes.WithoutOld(name => name == gone));
            }

            if (_found.TryGetValue(key, out var told) && told.RemoveAll(finding => finding.To == gone || finding.Names(BayWire.NameText(gone)) || finding.OnlyFrom == gone) > 0)
            {
                Found?.Invoke(this, EventArgs.Empty);
            }
        }

        if (result.Answers != OplFindingAct.None)
        {
            _found.GetValueOrDefault(key)?.RemoveAll(finding => finding.Act == result.Answers);

            // Also where nothing was offered: what is known of the PS2's start is new, and with it whether the partition OPL left can go.
            Found?.Invoke(this, EventArgs.Empty);
        }

        if (result is { OplMoved: false, OplRan: null })
        {
            return;
        }

        _asked.Remove(key);
        if (result.OplAsked is { } asked)
        {
            _asked[key] = asked;
        }

        if (key.Length > 0)
        {
            _book.Change(key, notes =>
            {
                notes = result.OplUses is { } uses ? notes with { Uses = uses } : notes;
                return result.OplRan is not { } ran ? notes : (ran.Day is null ? notes : notes.With(ran)) with { Told = ran.Id };
            });
        }

        _seen.Remove(key);
        if (_found.TryGetValue(key, out var found) && found.RemoveAll(finding => !(result.OplLost && finding.Act == OplFindingAct.Choose)) > 0)
        {
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The end of <paramref name="result"/>, a run of this Loadout on that PS2, went from the screen as the connection was found lost right after it. What it
    /// removed is told by the next Connect, on whichever page, with where its copies are.
    /// </summary>
    public void NotSeen(string? consoleKey, FilesResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result is { Removed: { } gone, News.Kind: CardNewsKind.Ok } && consoleKey is { Length: > 0 } key)
        {
            Untold(key, new OplGoneNoted(gone, result.News.Headline, result.News.Detail, result.ShowOnPc, IsGone: true));
        }
    }

    private void Untold(string key, OplGoneNoted gone)
    {
        _gone.Remove(key);
        _seen.Remove(key);
        _book.Change(key, notes => notes with { Gone = gone });
    }

    /// <summary>Closing Loadout: a look ends without a word, and no Connect begins one after it. What the PS2 clears up it clears up by itself.</summary>
    public void Dispose()
    {
        _disposed = true;
        _run?.Cancel();
    }

    // ---- One look ----

    // What a look came to, and what of it is kept: with the PS2 as it stood then, null where the next Connect looks whatever it finds.
    private sealed record Look(IReadOnlyList<OplFinding> Findings, Func<OplNotes, OplNotes> Notes)
    {
        public BayConsoleInfo? Info { get; init; }

        // The disk's partitions, null where they weren't read.
        public BayPartitions? Disk { get; init; }

        // More is to be told once this got its answer.
        public bool More { get; init; }
    }

    private static bool IsCut(OplMoveRecord? record) => record?.Now is OplMoveNow.Stopped or OplMoveNow.Switched;

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    // The run of Loadout Bay, the last change, the partition OPL uses and where those it left lie: while they are the same, so is what a look finds,
    // but for the offer to remove one of these, which comes by the day. Null where that can't be told, or the change isn't cleared up.
    private string? Seen(BayConsoleInfo info) =>
        string.IsNullOrEmpty(info.ConsoleKey) || info.BayStarted is null || info.DiskChangeHeld || IsCut(info.OplMove) ? null
        : string.Join('|', info.BayStarted, info.Start, info.BayPath, info.OplMove?.Id, info.OplMove?.Now, info.OplSetting, info.OplPartition, info.ConfigUnparsed,
            string.Join(',', info.OplAt), info.OplLeft.Count > 0 ? Today : null);

    // Whether more than CONSOLE_INFO is needed: not where OPL never moved, nor where its setting is lost, whose message says it all.
    private static bool NeedsLook(BayConsoleInfo info) =>
        info.OplSetting != OplSetting.Lost && (info.OplMove?.Now is not (null or OplMoveNow.None) || info.OplSetting == OplSetting.Unread || info.OplLeft.Count > 0);

    private static Look OfInfo(BayConsoleInfo info) => new([.. Lost(info), .. Held(info)], notes => Known(notes, info));

    // On a disk shared with a PC Loadout Bay writes no setting, so there is no choice to offer.
    private static OplFinding[] Lost(BayConsoleInfo info) =>
        info.OplSetting != OplSetting.Lost ? []
        : [info.ApaJail ? new OplFinding(FilesTexts.OplSettingLostShared, OplFindingAct.None) : new OplFinding(FilesTexts.OplSettingLost, OplFindingAct.Choose)];

    private static OplFinding[] Held(BayConsoleInfo info) => FilesTexts.ChangeWaits(info) is { } waits ? [new OplFinding(waits, OplFindingAct.None)] : [];

    // The partition OPL uses, where that is told for sure: by a Loadout Bay that tells of its last change, as an older one takes a setting it can't
    // read for +OPL. Of a PS2 on which OPL never moved nothing is kept.
    private static OplNotes Known(OplNotes notes, BayConsoleInfo info) =>
        info.OplMove is null || OplHold.Unknown(info, tellsOfSetting: true) is not null ? notes
        : notes with
        {
            Unread = 0,
            UnreadRun = null,
            Uses = info.OplPartition.StartsWith('+') && (notes.Uses is not null || info.OplPartition != FilesTexts.OplFirstPartition || info.OplLeft.Count > 0) ? info.OplPartition : notes.Uses,
        };

    // One look, in one turn; null when it gave way to somebody who asked for Loadout Bay.
    private async Task<Look?> OnceAsync(string host, string key, CancellationTokenSource run)
    {
        using var held = await _turn.TakeInBackgroundAsync(BayUse.OplLook, run.Token).ConfigureAwait(true);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(run.Token, held.Wanted);
        var looking = true;
        var progress = new Progress<CardNews>(news =>
        {
            // A line still on its way as the look ends comes too late.
            if (looking && _run == run)
            {
                Say(news);
            }
        });

        // What still waits for its answer is told again: opening another page connects too, and mustn't take it away.
        var waits = _found.GetValueOrDefault(key, []).Where(finding => finding.TellsTheEnd).Select(finding => finding.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        try
        {
            using var bay = await _connect(host, stop.Token).ConfigureAwait(true);
            return await Task.Run(() => LookOnAsync(bay, host, key, waits, progress, stop.Token)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is OperationCanceledException or LoadoutBayException && held.Wanted.IsCancellationRequested && !run.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            looking = false;
            if (_run == run)
            {
                Say(null);
            }
        }
    }

    private async Task<Look> LookOnAsync(LoadoutBayClient bay, string host, string key, HashSet<string> waits, IProgress<CardNews> progress, CancellationToken stop)
    {
        var runs = new Look([OplFinding.Running], notes => notes);
        if (bay.Hello.ChangesOpl)
        {
            return runs;
        }

        if (BayVersions.IsOlder(bay.Hello, LoadoutBayClient.OplMoveBayVersion))
        {
            return new Look([], notes => notes);
        }

        BayConsoleInfo info;
        string? notCleared;
        try
        {
            info = await bay.GetConsoleInfoAsync(stop).ConfigureAwait(false);
            if ((info.ConsoleKey ?? string.Empty) != key)
            {
                throw new LoadoutBayException("Another PS2 answered.");
            }

            (info, notCleared) = await SettledAsync(bay, info, progress, stop).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.BusyWith == BayBusyWith.OplJob)
        {
            return runs;
        }

        return await FoundAsync(bay, host, key, info, waits, notCleared, stop).ConfigureAwait(false) with { Info = info };
    }

    // What there is to tell once nothing is left to clear up.
    private async Task<Look> FoundAsync(LoadoutBayClient bay, string host, string key, BayConsoleInfo info, HashSet<string> waits, string? notCleared, CancellationToken stop)
    {
        if (info.OplSetting == OplSetting.Lost)
        {
            return OfInfo(info);
        }

        var disk = await ListAsync(bay, stop).ConfigureAwait(false);
        if (OplHold.Unknown(info, tellsOfSetting: true) is { } unknown)
        {
            // On a disk where nothing names another partition OPL is where Loadout Bay says, and nothing of this is news.
            return unknown == FilesTexts.OplSettingUnread && OplHold.NamesAnother(info, disk) ? NotRead(key, info, disk) : OfInfo(info);
        }

        if (info.OplMove is not { Id.Length: > 0 } record)
        {
            return OfInfo(info);
        }

        // Before anything is said, as an update of Loadout Bay, or its restart by Finish, is another start.
        var setup = Judged(await _read(bay, host, stop).ConfigureAwait(false));
        var notes = key.Length > 0 ? _book.Of(key) : OplNotes.None;
        notes = waits.Contains(record.Id) ? notes with { Told = null, ToldElsewhere = null } : notes;
        return await ToldAsync(bay, setup with { Info = setup.Info with { OplMove = record } }, record, disk, notes, notCleared, stop).ConfigureAwait(false) with { Disk = disk };
    }

    // Clears up a change that was cut short, as nothing else may be written beside OPL's setting before, and tells how things are then. Another
    // Loadout may have done it by then: what is told goes by what the PS2 says after it. notCleared is why it couldn't.
    private async Task<(BayConsoleInfo Info, string? NotCleared)> SettledAsync(LoadoutBayClient bay, BayConsoleInfo info, IProgress<CardNews> progress, CancellationToken stop)
    {
        for (var tries = 0; info.OplMove is { Now: OplMoveNow.Stopped or OplMoveNow.Switched } cut && tries < SettlesMost; tries++)
        {
            stop.ThrowIfCancellationRequested();
            _cut[cut.Id] = true;
            progress.Report(FilesTexts.OplClearingUp);
            string? why = null;
            try
            {
                // Once it is asked for, the PS2 does all of it, so nobody's wish for Loadout Bay cuts the answer off.
                await bay.SettleOplMoveAsync(cut.Id, CancellationToken.None).ConfigureAwait(false);
                _log.Add("Loadout cleared up a change of OPL's partition that was cut short.");
            }
            catch (LoadoutBayException ex) when (ex.BusyWith != BayBusyWith.OplJob && ex.Status is BayWire.StatusStale or BayWire.StatusNotFound)
            {
            }
            catch (LoadoutBayException ex) when (ex.BusyWith != BayBusyWith.OplJob && ex.Status != 0)
            {
                _log.Add("Loadout couldn't clear up a change of OPL's partition that was cut short: " + ex.LogText);
                why = ex.Message;
            }

            if (why is null)
            {
                // Once for each change, so that the read it leads to never leads to the next.
                _cleared.TryAdd(cut.Id, false);
            }

            info = await bay.GetConsoleInfoAsync(CancellationToken.None).ConfigureAwait(false);
            if (why is not null)
            {
                return (info, why);
            }
        }

        return (info, null);
    }

    private static async Task<BayPartitions?> ListAsync(LoadoutBayClient bay, CancellationToken stop)
    {
        try
        {
            return await bay.ListPartitionsAsync(stop).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return null;
        }
    }

    // X13. In a row counts by Loadout Bay's own starts, as the text asks for one, and several pages connect to the same run.
    private Look NotRead(string key, BayConsoleInfo info, BayPartitions? disk)
    {
        var before = key.Length > 0 ? _book.Of(key) : OplNotes.None;
        var sameRun = before.Unread > 0 && info.BayStarted is not null && info.BayStarted == before.UnreadRun;
        var count = sameRun ? before.Unread : before.Unread + 1;

        // A note that OPL used +OPL may be older than the change that made the other one.
        var last = new[] { before.Uses, info.OplMove is { End: OplMoveEnd.Done } record ? record.To : null }.FirstOrDefault(name => name is not null && name != FilesTexts.OplFirstPartition);
        var shows = disk?.Partitions.Any(partition => partition.Name == info.OplPartition) != false;
        return new Look(
            [new OplFinding(FilesTexts.OplPartitionNotRead(count > 1, last, shows), OplFindingAct.None), .. Held(info)],
            notes => notes with { Unread = count, UnreadRun = info.BayStarted });
    }

    // What there is to say of a record whose OPL partition is known, and what is left to do.
    private async Task<Look> ToldAsync(
        LoadoutBayClient bay, SetupSnapshot setup, OplMoveRecord record, BayPartitions? disk, OplNotes notes, string? notCleared, CancellationToken stop)
    {
        var (info, held) = (setup.Info, setup.Info.DiskChangeHeld);
        var findings = new List<OplFinding>(Held(info));
        var untold = notes.Told != record.Id;
        var elsewhere = record.Id + "|" + info.OplPartition;
        bool Listed(string name) => disk?.Partitions.Any(partition => partition.Name == name) == true;
        void Tell(CardNews news, OplFindingAct act = OplFindingAct.None, string? to = null) => findings.Add(new OplFinding(news, act) { To = to, Id = record.Id, TellsTheEnd = true, Uses = info.OplPartition });

        if (record.Now == OplMoveNow.Stopped)
        {
            // It waits for a game that installs, or the PS2 couldn't: said at each Connect while it lasts.
            if (notCleared is not null)
            {
                Tell(FilesTexts.OplNotClearedUp(record.IsSwitch ? FilesTexts.OplStill(record.From) : FilesTexts.OplMoveStill, notCleared));
            }

            return new Look(findings, all => Known(all, info));
        }

        if (record.Now == OplMoveNow.Elsewhere)
        {
            if (notes.ToldElsewhere != elsewhere)
            {
                var whole = info.OplWhole is { } name && name != info.OplPartition && Listed(name) ? name : null;
                var isOld = info.OplPartition == record.From || info.OplLeft.Any(left => left.Name == info.OplPartition);
                Tell(FilesTexts.OplFellBack(info.OplPartition, whole, isOld), whole is null ? OplFindingAct.None : OplFindingAct.SwitchTo, whole);
            }

            return new Look(findings, all => Known(all, info) with { ToldElsewhere = elsewhere });
        }

        var done = record.End == OplMoveEnd.Done;
        var refused = done && untold && record.Doubt == OplMoveDoubt.MayNotLast;
        var menus = OplMenuPlan.None;
        var restarts = false;
        if (record.Now == OplMoveNow.Ended && notes.LeftAlone != record.Id && !refused && info.OplLeft.Count > 0)
        {
            menus = await FilesRunner.PlanWhatIsLeftAsync(bay, setup, info.OplPartition, null, stop).ConfigureAwait(false);

            // Where the menu passes the new partition by, it starts the old one's again each time: a restart alone would never end.
            restarts = _book.Of(info.ConsoleKey ?? string.Empty).Start?.Verdict != OplStart.NotWorking && OplMovePlans.RunsFromLeft(info, info.OplPartition)
                && await FilesRunner.HasBayAsync(bay, info, info.OplPartition, stop).ConfigureAwait(false);
        }

        var due = menus.Changes.Count > 0 || restarts;
        if (untold && !done)
        {
            NotDone(record, held, disk, Tell);
        }
        else if (untold && !due)
        {
            Tell(DoneNews(record, info, disk));
        }

        if (due)
        {
            // A menu may be of a partition OPL left before the last one, which can be gone.
            var starts = info.OplLeft.Select(left => left.Name).Where(name => StartFrom(setup, menus.Changes, name)).ToList();
            var from = !record.IsSwitch || !done ? null : starts is [var one] ? one : FilesTexts.OplOlderPartition;
            var doubt = untold && done ? record.Doubt : OplMoveDoubt.None;
            findings.Add(new OplFinding(FilesTexts.OplFinishLeft(info.OplPartition, from, menus.Changes, doubt), OplFindingAct.Finish)
            {
                Id = record.Id, Tip = FilesTexts.OplFinishTip(info.OplPartition, menus.Changes), TellsTheEnd = doubt != OplMoveDoubt.None, OnlyRestarts = menus.Changes.Count == 0,
                Uses = info.OplPartition, OnlyFrom = starts is [var only] ? only : starts.Count == 0 && info.OplLeft is [var left] ? left.Name : null,
            });
        }

        var proven = _book.Of(info.ConsoleKey ?? string.Empty).Start?.Verdict == OplStart.Proven;
        var today = Today;
        var job = new OplJobNoted(record.Id, record.IsSwitch, record.From, record.To, record.Date ?? (proven ? today : null));
        OplNotes Noted(OplNotes all) => done ? Known(all, info).With(job) : Known(all, info);
        var again = false;
        if (done && !due && !held && record.Doubt != OplMoveDoubt.MayNotLast && disk is not null)
        {
            try
            {
                if (await OldAsync(bay, setup, disk, Noted(notes), today, stop).ConfigureAwait(false) is { } old)
                {
                    findings.Add(old with { Id = record.Id, Uses = info.OplPartition });
                }
            }
            catch (LoadoutBayException ex)
            {
                // The offer can wait for the next Connect; the other news can't.
                _log.Add(ex.LogText);
                again = true;
            }
        }

        return new Look(
            findings,
            all => Noted(all).WithoutOld(name => disk is not null && !Listed(name)) with { Told = record.Now == OplMoveNow.Ended ? record.Id : all.Told }) { More = refused || again };
    }

    // The offer to remove the partition OPL left last, of those on the disk: a week after OPL left it, once the PS2 was seen to start without it, or
    // where only the person can tell that, who is asked once they want it gone; and where nothing else keeps it. Null for none, and where it was
    // offered and is to stay.
    private async Task<OplFinding?> OldAsync(LoadoutBayClient bay, SetupSnapshot setup, BayPartitions disk, OplNotes notes, DateOnly today, CancellationToken stop)
    {
        var info = setup.Info;
        var start = StartOf(info.ConsoleKey);
        if (info.OplLeft.FirstOrDefault(left => disk.Partitions.Any(partition => partition.Name == left.Name)) is not { } last || !OldOplRemoval.IsOld(last.Name, info)
            || notes.KeptOld.Contains(OplNotes.OldKey(info, last.Name)) || !OldOplRemoval.WeekPassed(OldOplRemoval.HowLeft(info, notes, last.Name).Day, today)
            || start is not { Verdict: OplStart.Proven or OplStart.Started })
        {
            return null;
        }

        var partition = disk.Partitions.First(each => each.Name == last.Name);
        return (await OldOplRemoval.JudgeAsync(bay, partition, setup, start, null, stop).ConfigureAwait(false)).Off is not null ? null
            : new OplFinding(FilesTexts.OldOplMayGo(BayWire.NameText(last.Name), partition.Megabytes), OplFindingAct.RemoveOld) { To = last.Name, Old = OplNotes.OldKey(info, last.Name) };
    }

    // Whether what Finish changes starts from a partition: the menus' files as they are, or without one the Loadout Bay that runs.
    private static bool StartFrom(SetupSnapshot setup, IReadOnlyList<OplMenuChange> menus, string partition) => menus.Count == 0
        ? setup.Info.BayPath?.StartsWith("hdd0:" + partition + "/", StringComparison.Ordinal) == true
        : menus.SelectMany(menu => menu.Files.Keys).Any(path => setup.Files.TryGetValue(path, out var file)
            && (file.Text.Contains("hdd0:" + partition + ":", StringComparison.OrdinalIgnoreCase) || file.Text.Contains("hdd0:" + partition + "/", StringComparison.OrdinalIgnoreCase)));

    // How a change ended that didn't switch OPL.
    private void NotDone(OplMoveRecord record, bool held, BayPartitions? disk, Action<CardNews, OplFindingAct, string?> tell)
    {
        if (record.End is not (OplMoveEnd.Cancelled or OplMoveEnd.Failed))
        {
            return;
        }

        var refused = record.Doubt == OplMoveDoubt.MayNotLast;
        var gone = record.IsSwitch && disk is not null && !disk.Partitions.Any(partition => partition.Name == record.To);
        var again = refused || gone ? OplFindingAct.None : OplFindingAct.TryAgain;
        if (record.End == OplMoveEnd.Failed)
        {
            var status = new OplMoveStatus(false, record.IsSwitch, OplMoveStep.None, false, 0, 0, 0, 0, record.End, record.Why, record.Status, record.NewOne, record.Id, string.Empty);
            var left = record.IsSwitch || record.NewNow(held, disk) == OplNewNow.Gone ? string.Empty : FilesTexts.OplNewPartitionNow(record, held, disk);
            tell(
                FilesTexts.OplFailed(record.IsSwitch ? FilesTexts.OplStill(record.From) : FilesTexts.OplMoveStill, status, record.Megabytes, made: false, left),
                again, record.IsSwitch ? record.To : null);
        }
        else if (record.IsSwitch)
        {
            tell(FilesTexts.OplSwitchCut(record.From, record.Doubt), again, record.To);
        }
        else if (record.NewNow(held, disk) == OplNewNow.Kept)
        {
            var news = FilesTexts.OplCutAtItsLastStep(record);
            tell(news with { Detail = FilesTexts.Text(news.Detail, FilesTexts.OplDoubtAfter(record.Doubt)) }, OplFindingAct.SwitchTo, record.To);
        }
        else
        {
            tell(FilesTexts.OplCutInTheCopy(record, _cut.ContainsKey(record.Id), held, disk), again, null);
        }
    }

    // The end of a change nobody saw. The partition OPL left is named only while it is there.
    private static CardNews DoneNews(OplMoveRecord record, BayConsoleInfo info, BayPartitions? disk)
    {
        var back = FilesTexts.OplNumber(record.To) < FilesTexts.OplNumber(record.From);
        var now = record.IsSwitch ? FilesTexts.OplUses(record.To, again: back) : FilesTexts.OplIsNow(record.Megabytes);
        if (record.Doubt == OplMoveDoubt.MayNotLast)
        {
            return FilesTexts.OplDoneRefused(now);
        }

        var detail = disk?.Partitions.FirstOrDefault(partition => partition.Name == record.From) is not { } old ? string.Empty
            : record.IsSwitch ? FilesTexts.OplSwitchedDetail(info.OplFreeBytes, record.From, back)
            : FilesTexts.OplMadeDetail(info.OplFreeBytes, record.From, old.Megabytes);
        return FilesTexts.OplDone(now, detail, string.Empty, record.Doubt, []);
    }

    // Said first, as somebody asked for it. Once the PS2 tells of another change, or of another partition, that is what there is to say.
    private Look WithNeverBegan(string key, BayConsoleInfo info, Look look)
    {
        if (!_asked.TryGetValue(key, out var asked) || info.OplMove is null)
        {
            return look;
        }

        if (asked.NeverBegan(info))
        {
            return look with { Findings = [asked.Finding, .. look.Findings] };
        }

        _asked.Remove(key);
        return look;
    }

    // Said first, as somebody pressed it. One that is there after all was told by its own news, and may be offered again.
    private Look WithRemoved(string key, BayConsoleInfo info, Look look)
    {
        if (key.Length > 0 && _book.Of(key).Gone is { } noted)
        {
            var isThere = !noted.IsGone && (look.Disk is { } disk ? disk.Partitions.Any(partition => partition.Name == noted.Partition) : info.OplLeft.Any(left => left.Name == noted.Partition));
            if (!isThere)
            {
                _gone[key] = new OplFinding(new CardNews(CardNewsKind.Ok, noted.Headline, noted.Detail), noted.Folder is null ? OplFindingAct.None : OplFindingAct.ShowOnPc) { Folder = noted.Folder, IsRemoval = true };
            }

            var known = look.Notes;
            look = look with { Notes = notes => known(notes) with { Gone = null } };
        }

        return _gone.TryGetValue(key, out var gone) ? look with { Findings = [gone, .. look.Findings] } : look;
    }

    private void Keep(string key, Look look)
    {
        var before = _found.GetValueOrDefault(key, []);
        if (!look.Findings.Any(finding => finding.News == FilesTexts.OplSettingLostShared))
        {
            _lostLeft.Remove(key);
        }

        _found[key] = [.. look.Findings.Where(finding => finding.News != FilesTexts.OplSettingLostShared || !_lostLeft.Contains(key))];
        if (key.Length > 0)
        {
            _book.Change(key, look.Notes);
        }

        // A start that couldn't be judged whole, and news that aren't of a change's end, are looked at again.
        _seen.Remove(key);
        _readAgain.Remove(key);
        if (look is { More: false, Info: { } info } && Seen(info) is { } seen && look.Findings.All(finding => finding.Id is not null) && _book.Of(key).Start?.HalfRead is null)
        {
            _seen[key] = seen;
        }

        foreach (var finding in look.Findings.Except(before))
        {
            _log.Add(finding.News.Headline + ". " + finding.News.Detail);
        }

        if (before.Count + look.Findings.Count > 0)
        {
            Looked?.Invoke(this, EventArgs.Empty);
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Say(CardNews? line)
    {
        Line = line;
        LineChanged?.Invoke(this, EventArgs.Empty);
    }
}
