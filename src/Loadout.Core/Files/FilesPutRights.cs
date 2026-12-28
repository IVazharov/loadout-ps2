using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;

namespace Loadout.Files;

/// <summary>
/// The Files tab's changes that were cut short, looked for after each Connect of the three pages that connect, once the page let go of
/// Loadout Bay: on a connection of its own, in Loadout Bay's background turn, so that anything a person starts, on any page, makes it
/// give way after one short read; it looks again from the start once Loadout Bay is free. It only reads the PS2
/// (<see cref="FilesPutRight.FindAsync"/>), and <see cref="Cancel"/> stops it, every change waiting for the next Connect. What it finds
/// is kept by PS2 in <see cref="Finds"/>, logged, for the Files tab. Use it on one thread, the window's.
/// </summary>
/// <param name="turn">Loadout Bay's one owner.</param>
/// <param name="connect">Connects to Loadout Bay at an address.</param>
/// <param name="records">The changes under way.</param>
/// <param name="copies">The copies on this PC.</param>
/// <param name="log">The log, which gets each find's news once.</param>
public sealed class FilesPutRights(
    BayTurn turn, Func<string, CancellationToken, Task<LoadoutBayClient>> connect, FilesRecords records, PcCopies copies, OperationLog log) : IDisposable
{
    /// <summary>What a page's Cancel says while only the look runs.</summary>
    public const string CancelTip = "Stops checking files after a change that didn't finish. The next Connect checks them.";

    private readonly Dictionary<string, List<FilesFind>> _finds = new(StringComparer.OrdinalIgnoreCase);

    // The last change of each memory card file that nothing told of and that the log has, or whose question got a No.
    private readonly Dictionary<(string ConsoleKey, string Path), long> _logged = [];
    private readonly Dictionary<(string ConsoleKey, string Path), long> _declined = [];
    private string? _consoleKey;
    private CancellationTokenSource? _run;
    private bool _disposed;

    /// <summary>
    /// What was found on the PS2 connected to last and isn't answered, the oldest change first. News of a change that closed as it was
    /// told stay until <see cref="Answered"/>; the others are as the last look found them. None after a Connect to a PS2 the page couldn't
    /// tell, as another one's would be: those stay for <see cref="FindsOf"/>.
    /// </summary>
    public IReadOnlyList<FilesFind> Finds => FindsOf(_consoleKey);

    /// <summary>
    /// The one rule of whose finds are shown: those of the PS2 a page shows, by its own read's console key (the Files tab's
    /// <see cref="PlacesRead.ConsoleKey"/>), whichever PS2 another page connected to since; none for a PS2 without a key.
    /// </summary>
    public IReadOnlyList<FilesFind> FindsOf(string? consoleKey) =>
        !string.IsNullOrEmpty(consoleKey) && _finds.TryGetValue(consoleKey, out var finds) ? finds : [];

    /// <summary>Whether a change to a file in one of these places of the PS2 shown, by its key, was cut short and waits for its answer.</summary>
    public bool WaitIn(string? consoleKey, Func<Place, bool> there) =>
        FindsOf(consoleKey).Any(find => find.News.Kind != CardNewsKind.Ok && Place.Of(find.Record.Ps2Path) is { } at && there(at.Place));

    /// <summary>
    /// Whether a change to a file in one of these places is recorded whose look is still under way: what a person starts makes that give way, so what it will
    /// find isn't known yet.
    /// </summary>
    public bool LooksIn(string? consoleKey, Func<Place, bool> there)
    {
        try
        {
            return IsLooking && string.Equals(consoleKey, _consoleKey, StringComparison.OrdinalIgnoreCase)
                && records.OpenFor(consoleKey, PlaceMark.None).Any(record => Place.Of(record.Ps2Path) is { } at && there(at.Place));
        }
        catch (PcCopyException)
        {
            return false;
        }
    }

    /// <summary>Raised once <see cref="Finds"/> is new: after a look, an answer, or a check.</summary>
    public event EventHandler? Found;

    /// <summary>Raised before <see cref="Found"/> where a look made them new: only then do the pages say again that some wait (<see cref="FindsLine{T}"/>).</summary>
    public event EventHandler? Looked;

    /// <summary>What it reads now, for a page's status while the page has nothing of its own to say there; null while it reads nothing.</summary>
    public CardNews? Line { get; private set; }

    /// <summary>Raised when <see cref="Line"/> or <see cref="IsLooking"/> changed.</summary>
    public event EventHandler? LineChanged;

    /// <summary>True from a Connect's look until its end, also while it waits for Loadout Bay: <see cref="Cancel"/> stops it.</summary>
    public bool IsLooking => _run is not null;

    /// <summary>True while a change is recorded, on whichever PS2: only then does Installed Games' Connect ask which PS2 it is.</summary>
    public bool AnyOpen => records.AnyOpen();

    /// <summary>
    /// After a Connect to the PS2 at <paramref name="host"/> whose console key is <paramref name="consoleKey"/>, null where the page
    /// couldn't tell. Without an open change of that PS2 it doesn't connect. A look still under way for an earlier Connect ends. A lost
    /// connection, any other failure and a Cancel are only logged. It ends once it has looked, or won't.
    /// </summary>
    public async Task LookAsync(string host, string? consoleKey)
    {
        ArgumentNullException.ThrowIfNull(host);
        _run?.Cancel();
        if (_disposed)
        {
            return;
        }

        if (string.IsNullOrEmpty(consoleKey))
        {
            var shown = Finds.Count > 0;
            _consoleKey = null;
            if (shown)
            {
                Found?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        _consoleKey = consoleKey;
        if (!records.AnyOpenOn(consoleKey))
        {
            Keep(consoleKey, []);
            return;
        }

        using var run = new CancellationTokenSource();
        _run = run;
        LineChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            // A card that seemed another one than as the connection began, as one may at the first look after the PS2 came on, is looked at once
            // more on a new connection; what the first look told is closed by then, and kept.
            for (var again = false; ;)
            {
                var skipped = new List<(FilesRecord Record, string Why, bool CardSwapped)>();
                if (await OnceAsync(host, consoleKey, run, skipped).ConfigureAwait(true) is not { } found)
                {
                    continue;
                }

                if (!again && skipped.Exists(each => each.CardSwapped))
                {
                    again = true;
                    if (found.Where(find => find.Closes).ToList() is { Count: > 0 } told)
                    {
                        Keep(consoleKey, told);
                    }

                    continue;
                }

                foreach (var (record, why, _) in skipped)
                {
                    log.Add("Loadout couldn't check a change to " + Place.Named(record.Ps2Path) + " that didn't finish: " + why + " The next Connect checks it.");
                }

                Keep(consoleKey, found);
                break;
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            if (_run == run && !_disposed)
            {
                NotLooked("It was cancelled.");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            NotLooked(ex.Message);
        }
        finally
        {
            if (_run == run)
            {
                _run = null;
                Say(null);
            }
        }
    }

    /// <summary>Stops the look under way, or its wait for Loadout Bay. Nothing while none is.</summary>
    public void Cancel() => _run?.Cancel();

    /// <summary>Closing Loadout: stops the look without a word, and no Connect begins one after it.</summary>
    public void Dispose()
    {
        _disposed = true;
        _run?.Cancel();
    }

    /// <summary>A find is answered: its Restore ended well, it was left, or its news, told once, were read. It is no find any more.</summary>
    public void Answered(FilesFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        Drop(find);
    }

    /// <summary>A partition of a PS2 is gone with all that was in it: no change there is a find any more, whatever was told of it.</summary>
    public void Gone(string? consoleKey, Place partition)
    {
        ArgumentNullException.ThrowIfNull(partition);
        if (!string.IsNullOrEmpty(consoleKey) && _finds.TryGetValue(consoleKey, out var finds) && finds.RemoveAll(find => Place.Of(find.Record.Ps2Path)?.Place == partition) > 0)
        {
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>What <see cref="FilesRunner.CheckFindAsync"/> made of a find takes its place; nothing where that is answered already.</summary>
    public void Replace(FilesFind was, FilesFind now)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        foreach (var finds in _finds.Values)
        {
            if (finds.FindIndex(each => each.Record.Id == was.Record.Id) is >= 0 and var at)
            {
                finds[at] = now;
                Found?.Invoke(this, EventArgs.Empty);
                return;
            }
        }
    }

    /// <summary>
    /// The question of a find got a No. One of a memory card nothing tells of isn't asked again in this session, about this change or an
    /// older one of the same file; its record stays, and a card that tells is still found. Any other find stays as it is.
    /// </summary>
    public void Declined(FilesFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        if (find.Unsure && find.Record.ConsoleKey is { } key)
        {
            _declined[(key, find.Record.Ps2Path)] = find.Record.Id;
            Drop(find);
        }
    }

    // One look, in one turn; null when it gave way to somebody who asked for Loadout Bay.
    private async Task<IReadOnlyList<FilesFind>?> OnceAsync(
        string host, string consoleKey, CancellationTokenSource run, List<(FilesRecord Record, string Why, bool CardSwapped)> skipped)
    {
        using var held = await turn.TakeInBackgroundAsync(BayUse.FilesLook, run.Token).ConfigureAwait(true);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(run.Token, held.Wanted);
        var looking = true;
        var progress = new Progress<CardNews>(news =>
        {
            // A line still on its way as the look ends comes too late.
            if (looking && _run == run && !stop.IsCancellationRequested)
            {
                Say(news);
            }
        });
        try
        {
            using var bay = await connect(host, stop.Token).ConfigureAwait(true);
            var info = await bay.GetConsoleInfoAsync(stop.Token).ConfigureAwait(true);

            return info.ConsoleKey != consoleKey ? throw new LoadoutBayException("Another PS2 answered.") : await Task.Run(() => FilesPutRight.FindAsync(bay, info, records, copies, stop.Token, progress, skipped)).ConfigureAwait(true);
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

    // The finds of a look in place of the last one's, but for those told once, whose records are closed.
    private void Keep(string consoleKey, IReadOnlyList<FilesFind> found)
    {
        var before = _finds.GetValueOrDefault(consoleKey, []);
        var now = before.Where(find => find.Closes && !found.Any(each => each.Record.Id == find.Record.Id)).ToList();
        foreach (var find in found)
        {
            var file = (consoleKey, find.Record.Ps2Path);
            if (find.Unsure && _declined.TryGetValue(file, out var declined) && find.Record.Id <= declined)
            {
                continue;
            }

            // It stays for the Files tab until it is answered: no page may have shown it yet. Only the log has it once.
            now.Add(find);
            if (find.Unsure && _logged.TryGetValue(file, out var last) && find.Record.Id <= last)
            {
                continue;
            }

            log.Add(find.News.Headline + ". " + find.News.Detail);
            if (find.Unsure)
            {
                _logged[file] = find.Record.Id;
            }
        }

        _finds[consoleKey] = now;
        if (before.Count + now.Count > 0)
        {
            Looked?.Invoke(this, EventArgs.Empty);
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Drop(FilesFind find)
    {
        if (_finds.Values.Sum(finds => finds.RemoveAll(each => each.Record.Id == find.Record.Id)) > 0)
        {
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    private void NotLooked(string why) =>
        log.Add("Loadout didn't check the PS2's files for a change that was cut short: " + why + " The next Connect checks them.");

    private void Say(CardNews? line)
    {
        Line = line;
        LineChanged?.Invoke(this, EventArgs.Empty);
    }
}
