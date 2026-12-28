using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// The busy lines of a copy between this PC and the PS2: how many files of how many are behind it, how many bytes, and how
/// long it still takes, which is told from <see cref="MeasuredAfter"/> on by the copy itself, and until then by
/// <see cref="TransferTime"/> for the whole. Of the bytes and files as the time counts them, so that many small files don't
/// make the end look near. To a memory card, which gets slower with each file, it goes by the speed of the last minutes
/// (<see cref="Lately"/>), not of all. A look at what is in the PS2 (<see cref="AsideAsync"/>) is in none of it. At most a line each
/// <see cref="Between"/>. <c>rail</c> is the rail's line where it isn't a copy's.
/// </summary>
internal sealed class CopyMeter(
    string headline, TransferTime time, TransferWay way, int files, long bytes, IProgress<CardNews> progress, TimeProvider clock, string? rail = null)
{
    /// <summary>How long a copy ran when its bar shows: a shorter one ends before it is seen.</summary>
    internal static readonly TimeSpan BarAfter = TimeSpan.FromSeconds(1);

    /// <summary>How long a copy ran when it tells the time left by its own speed.</summary>
    internal static readonly TimeSpan MeasuredAfter = TimeSpan.FromSeconds(4);

    internal static readonly TimeSpan Between = TimeSpan.FromMilliseconds(250);

    /// <summary>A copy to a memory card tells the time left by its speed in the last one to two of these, or longer (<see cref="LatelyFiles"/>).</summary>
    internal static readonly TimeSpan Lately = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How many more files are behind it then at least. Loadout Bay writes a file a second time on the card, in silence, so in the last minutes of
    /// a few large ones there may be nothing but that.
    /// </summary>
    private const int LatelyFiles = 10;

    private readonly long _started = clock.GetTimestamp();
    private int _files = files;
    private long _bytes = bytes;
    private TimeSpan _whole = time.Of(way, bytes, files);
    private TimeSpan _aside;
    private long _told;

    // Where the copy to a memory card was at the last two marks: how long it had run, what the table says of what was behind it, and the files of that.
    private (TimeSpan Elapsed, TimeSpan Behind, int Files) _before;
    private (TimeSpan Elapsed, TimeSpan Behind, int Files) _mark;

    /// <summary>How long the copy has run, without what was <see cref="AsideAsync"/>.</summary>
    public TimeSpan Elapsed => clock.GetElapsedTime(_started) - _aside;

    /// <summary>Does what isn't the copy's own work, whose time then counts neither in its speed nor in the time left.</summary>
    public async Task AsideAsync(Func<Task> work)
    {
        var began = clock.GetTimestamp();
        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            _aside += clock.GetElapsedTime(began);
        }
    }

    /// <summary>One more file to copy than it began with.</summary>
    public void OneMore(long size)
    {
        _files++;
        _bytes += size;
        _whole = time.Of(way, _bytes, _files);
    }

    /// <summary>The first line, before anything is measured.</summary>
    public void Begin() => Tell(0, 0, force: true);

    /// <summary>Tells how far the copy is: the files it is done with, copied or not, and the bytes behind it.</summary>
    public void Tell(int filesBehind, long bytesBehind, bool force = false)
    {
        var now = clock.GetTimestamp();
        if (!force && clock.GetElapsedTime(_told, now) < Between)
        {
            return;
        }

        _told = now;
        var elapsed = Elapsed;
        var behind = time.Of(way, bytesBehind, filesBehind);
        if (way == TransferWay.ToCard && elapsed - _mark.Elapsed >= Lately && filesBehind - _mark.Files >= LatelyFiles)
        {
            (_before, _mark) = (_mark, (elapsed, behind, filesBehind));
        }

        // How the copy's own time stands to the table's, from the mark before the last one on: from its start until there is one.
        var since = behind - _before.Behind;
        TimeSpan? left = elapsed >= MeasuredAfter && since > TimeSpan.Zero && _whole > TimeSpan.Zero
            ? (elapsed - _before.Elapsed) / since * (_whole > behind ? _whole - behind : TimeSpan.Zero) : null;
        progress.Report(new CardNews(CardNewsKind.Busy, headline, FilesTexts.Copying(filesBehind, _files, bytesBehind, _bytes, _whole, left))
        {
            Files = (filesBehind, _files),
            RailLine = rail ?? FilesTexts.CopyingRail(filesBehind, _files),
            Percent = elapsed < BarAfter ? null : _bytes > 0 ? 100.0 * bytesBehind / _bytes : _files > 0 ? 100.0 * filesBehind / _files : null,
        });
    }
}
