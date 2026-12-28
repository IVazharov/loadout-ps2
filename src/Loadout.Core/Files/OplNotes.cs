using System.Text.Json;
using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// A change of OPL's partition that was made, by its record's id: its day by this PC's date, null while none is known, and whether it was a
/// switch without a copy, from which partition to which.
/// </summary>
internal sealed record OplJobNoted(string Id, bool IsSwitch, string From, string To, DateOnly? Day);

/// <summary>
/// A partition Loadout removed where the connection was lost before that could be read: its name, the news of its removal, the folder of its copies
/// on this PC, null for none, and whether it is known to be gone.
/// </summary>
internal sealed record OplGoneNoted(string Partition, string Headline, string Detail, string? Folder, bool IsGone);

/// <summary>What this PC keeps of a PS2's OPL partition, for what the next Connect says.</summary>
internal sealed record OplNotes
{
    public static OplNotes None { get; } = new();

    /// <summary>The partition OPL used when that could be read last; null where it never could.</summary>
    public string? Uses { get; init; }

    /// <summary>The id of the last change whose end was told.</summary>
    public string? Told { get; init; }

    /// <summary>The partition OPL was told to be on, against the record of that id: "id|+OPL".</summary>
    public string? ToldElsewhere { get; init; }

    /// <summary>The id of the change whose Finish got "Leave it".</summary>
    public string? LeftAlone { get; init; }

    /// <summary>How many times in a row Loadout Bay couldn't tell which partition OPL uses, each in a run of its own, and the last of those runs.</summary>
    public int Unread { get; init; }

    public string? UnreadRun { get; init; }

    /// <summary>The changes that were made, the newest first, up to <see cref="JobsMax"/>.</summary>
    public IReadOnlyList<OplJobNoted> Jobs { get; init; } = [];

    /// <summary>The partitions OPL left whose removal was offered and got "Keep it", by <see cref="OldKey"/>. One that is gone from the disk is forgotten.</summary>
    public IReadOnlyList<string> KeptOld { get; init; } = [];

    /// <summary>A partition as <see cref="KeptOld"/> has it: its name, and its place on the disk where that is told.</summary>
    public static string OldKey(BayConsoleInfo info, string partition) => partition + "|" + info.OplAt.FirstOrDefault(at => at.Name == partition)?.FirstSector;

    /// <summary>Without the "Keep it" of each partition <paramref name="gone"/> tells to be gone, as one made anew there is another.</summary>
    public OplNotes WithoutOld(Func<string, bool> gone)
    {
        IReadOnlyList<string> kept = [.. KeptOld.Where(key => !gone(key.Split('|')[0]))];
        return kept.Count == KeptOld.Count ? this : this with { KeptOld = kept };
    }

    /// <summary>The removal the next Connect tells of; null for none, and once it did.</summary>
    public OplGoneNoted? Gone { get; init; }

    /// <summary>What is known of the start from OPL's partition (<see cref="OplStarts"/>).</summary>
    public OplStartSeen? Start { get; init; }

    public const int JobsMax = 16;

    /// <summary>With a change that was made: once by its id, with the first day known of it.</summary>
    public OplNotes With(OplJobNoted job)
    {
        var known = Jobs.FirstOrDefault(each => each.Id == job.Id);
        return known is not null && (known.Day is not null || job.Day is null) ? this
            : this with { Jobs = [.. Jobs.Where(each => each.Id != job.Id).Prepend(job).Take(JobsMax)] };
    }
}

/// <summary>
/// The notes by console key: in the window's store, and in the memory where that can't be read or written, as they only say what was told
/// already. Any thread.
/// </summary>
internal sealed class OplNoteBook(UiStateStore? store)
{
    private const string Prefix = "opl.";
    private readonly Dictionary<string, OplNotes> _notes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>Tells the hold on OPL's partition, from Loadout's start on, which one each PS2's OPL used last.</summary>
    public void Remember()
    {
        foreach (var (key, value) in Try(() => store?.All(Prefix)) ?? new Dictionary<string, string>())
        {
            if (Read(value)?.Uses is { Length: > 0 } uses && key.Length > Prefix.Length)
            {
                OplHold.Note(key[Prefix.Length..], uses);
            }
        }
    }

    public OplNotes Of(string consoleKey)
    {
        lock (_gate)
        {
            return _notes.TryGetValue(consoleKey, out var notes) ? notes
                : _notes[consoleKey] = Try(() => store?.Get(Prefix + consoleKey)) is { } kept ? Read(kept) ?? OplNotes.None : OplNotes.None;
        }
    }

    /// <summary>Changes them, and keeps them where they are others now.</summary>
    public OplNotes Change(string consoleKey, Func<OplNotes, OplNotes> change)
    {
        lock (_gate)
        {
            var before = Of(consoleKey);
            var now = change(before);
            _notes[consoleKey] = now;
            var (was, kept) = (Written(before), Written(now));
            if (was != kept)
            {
                Try(() =>
                {
                    store?.Set(Prefix + consoleKey, kept);
                    return string.Empty;
                });
            }

            if (now.Uses is { Length: > 0 } uses)
            {
                OplHold.Note(consoleKey, uses);
            }

            return now;
        }
    }

    // A read's number counts only in the Loadout that made it.
    private static string Written(OplNotes notes) => JsonSerializer.Serialize(notes with { Start = notes.Start is { } start ? start with { Read = null } : null });

    private static OplNotes? Read(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<OplNotes>(value);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static T? Try<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            return null;
        }
    }
}
