namespace Loadout.Core;

/// <summary>
/// Recent operation results, newest first. Each entry is one line, with the time it was made.
/// </summary>
/// <param name="clock">The clock the times are read from; this PC's where it is null.</param>
public sealed class OperationLog(TimeProvider? clock = null)
{
    public const int Capacity = 200;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly List<LoggedLine> _lines = new();

    public event Action<LoggedLine>? Added;

    public IReadOnlyList<LoggedLine> Entries
    {
        get
        {
            lock (_lines)
            {
                return _lines.ToArray();
            }
        }
    }

    /// <summary>The same, their texts alone.</summary>
    public IReadOnlyList<string> Recent => [.. Entries.Select(entry => entry.Text)];

    public void Add(string? message) => Insert(message, once: false);

    /// <summary>
    /// Adds the line unless the newest one is the same, so one event that two places report in turn (a save cut short
    /// found by one Connect, its status logged by the page that shows it) shows once.
    /// </summary>
    public void AddOnce(string? message) => Insert(message, once: true);

    // Adds the line, newest first; with once, not when the newest is the same, judged and added under one lock so two
    // threads reporting one event add it once.
    private void Insert(string? message, bool once)
    {
        var line = new LoggedLine(_clock.GetLocalNow(), UserFacingText.Describe(message));
        lock (_lines)
        {
            if (once && _lines.Count > 0 && string.Equals(_lines[0].Text, line.Text, StringComparison.Ordinal))
            {
                return;
            }

            _lines.Insert(0, line);
            if (_lines.Count > Capacity)
            {
                _lines.RemoveAt(_lines.Count - 1);
            }
        }

        Added?.Invoke(line);
    }
}
