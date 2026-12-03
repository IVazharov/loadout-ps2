namespace Loadout.Core;

/// <summary>
/// Recent operation results, newest first. Each entry is one line.
/// </summary>
public sealed class OperationLog
{
    public const int Capacity = 200;

    private readonly List<string> _lines = new();

    public event Action<string>? Added;

    public IReadOnlyList<string> Recent
    {
        get
        {
            lock (_lines)
            {
                return _lines.ToArray();
            }
        }
    }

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
        var line = UserFacingText.Describe(message);
        lock (_lines)
        {
            if (once && _lines.Count > 0 && string.Equals(_lines[0], line, StringComparison.Ordinal))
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
