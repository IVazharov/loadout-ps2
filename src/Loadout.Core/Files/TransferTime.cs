using System.Collections.Concurrent;
using System.Globalization;

namespace Loadout.Files;

/// <summary>Which way a copy goes, and what is on the PS2's end of it.</summary>
public enum TransferWay
{
    /// <summary>From the USB stick to this PC.</summary>
    FromStick,

    /// <summary>From this PC to the USB stick.</summary>
    ToStick,

    /// <summary>From a partition of the hard disk to this PC.</summary>
    FromHardDisk,

    /// <summary>From this PC to a partition of the hard disk.</summary>
    ToHardDisk,

    /// <summary>From a memory card to this PC.</summary>
    FromCard,

    /// <summary>From this PC to a memory card.</summary>
    ToCard,

    /// <summary>From one partition of the hard disk to another, by Loadout Bay itself, each file compared after it.</summary>
    InsideHardDisk,
}

/// <summary>
/// How long copies between this PC and the PS2 take: by the table below until this session has measured a way's speed
/// (<see cref="Learn"/>). One for each PS2 connected to, as another's stick and network have speeds of their own.
/// </summary>
public sealed class TransferTime
{
    // The bytes a second each way moves through Loadout Bay, and the seconds each file adds to that: one line to change for
    // each. The stick's and the hard disk's speeds were measured on a real PS2, with 64 MB each way; a card's
    // too, and a card's file is written twice, at 45,000 bytes a second. The seconds a file are estimates: a
    // 4 KB file took 0.81 s on the stick and 1.0 s on the hard disk, 0.5 to 0.7 s of it for a connection of its own;
    // 200 files of 20 bytes took 2.4 s each to a card in PCSX2 at the PS2's speed.
    private static readonly Dictionary<TransferWay, (double BytesASecond, double SecondsAFile)> Table = new()
    {
        [TransferWay.FromStick] = (485_000, 0.25),
        [TransferWay.ToStick] = (389_000, 0.25),
        [TransferWay.FromHardDisk] = (2_850_000, 0.4),
        [TransferWay.ToHardDisk] = (2_680_000, 0.4),
        [TransferWay.FromCard] = (70_000, 1.5),
        [TransferWay.ToCard] = (22_000, 2.4),
        // Copied, then compared: by the two ways above, one after the other. Loadout Bay's own copy isn't measured on a PS2 yet. In
        // PCSX2 its copy and its compare stood to each other as these two do, but that disk is a file on a PC, about
        // seven times as fast, so its figures aren't taken. The seconds a file are an estimate, far under the ways above, as no file
        // takes a connection or an answer of its own here: to be measured too.
        [TransferWay.InsideHardDisk] = (1_380_000, 0.05),
    };

    // A memory card looks through the whole folder for each file, so the more it has, the longer each takes. The 200 files above took 2.4 s each; 1,000 into
    // one folder, in PCSX2 at a multiple of the PS2's speed, took 0.6 s each at first and 8 s each after 750. So up to 200 files 2.4 s
    // each, and past that these two: what a file itself takes, and what each one there already adds to the next, halved for the mean of them all.
    private const double SecondsACardsFile = 0.9;
    private const double SecondsEachThereAdds = 0.015;

    // The files and folders a second Loadout Bay deletes, measured in PCSX2: 2,000 files of the stick in 231 s. A
    // memory card holds too few for a time to tell.
    private const double StickDeletesASecond = 8;
    private const double PartitionDeletesASecond = 150;

    // How far from the table's a measured speed may be, either way: past it the copy met a stall, or a buffer took it.
    private const double MostTimesTheTable = 4;

    // What Learn takes for a speed: less says more about a start than about the way.
    private const long LearnFromBytes = 1L << 20;
    private static readonly TimeSpan LearnFrom = TimeSpan.FromSeconds(5);

    // The bytes a second measured in this session, by way; jobs and questions read it from threads of their own.
    private readonly ConcurrentDictionary<TransferWay, double> _measured = new();

    /// <summary>The time a copy of <paramref name="files"/> files of <paramref name="bytes"/> in all takes.</summary>
    public TimeSpan Of(TransferWay way, long bytes, int files)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(files);
        return TimeSpan.FromSeconds((bytes / _measured.GetValueOrDefault(way, Table[way].BytesASecond)) + SecondsOf(way, files));
    }

    // What so many files add to their bytes; to a memory card as if all go into one folder.
    private static double SecondsOf(TransferWay way, int files) =>
        files * (way == TransferWay.ToCard ? Math.Max(Table[way].SecondsAFile, SecondsACardsFile + (SecondsEachThereAdds / 2 * files)) : Table[way].SecondsAFile);

    /// <summary>
    /// The time the rename of a file on a memory card takes: Loadout reads it whole, then Loadout Bay copies it on the card, which
    /// is half of what a copy from this PC takes, as that is written twice.
    /// </summary>
    public TimeSpan OfCardRename(long bytes) => Of(TransferWay.FromCard, bytes, 1) + (Of(TransferWay.ToCard, bytes, 1) / 2);

    // What the move of OPL's partition takes beside its files: the list, the new partition, the switch and Loadout Bay's restart, which
    // alone took 16 seconds in PCSX2 at the PS2's speed.
    private static readonly TimeSpan OplMoveBeside = TimeSpan.FromSeconds(30);

    /// <summary>The time a move of OPL's partition with so many bytes and files in it takes, from the yes on.</summary>
    public static TimeSpan OfOplMove(long bytes, long files) =>
        new TransferTime().Of(TransferWay.InsideHardDisk, bytes, (int)Math.Min(files, int.MaxValue)) + OplMoveBeside;

    /// <summary>The time a delete of so many files and folders of a place takes; none for a memory card, which holds few.</summary>
    public static TimeSpan ToDelete(PlaceKind place, long items)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(items);
        return place switch
        {
            PlaceKind.Stick => TimeSpan.FromSeconds(items / StickDeletesASecond),
            PlaceKind.Partition => TimeSpan.FromSeconds(items / PartitionDeletesASecond),
            _ => TimeSpan.Zero,
        };
    }

    /// <summary>
    /// Takes the speed of a copy that ran in this session, the last one measured each time, in the table's place: of
    /// <paramref name="files"/> files of <paramref name="bytes"/> bytes in all that <paramref name="took"/> so long, without
    /// the seconds the table has for each file, which <see cref="Of"/> adds again. From 1 MB and 5 seconds for the bytes on
    /// (less is left out), and never less than a quarter of the table's speed or more than four times it. To a memory card
    /// the time runs to the commit's answer, as Loadout Bay writes the file a second time there.
    /// </summary>
    public void Learn(TransferWay way, long bytes, int files, TimeSpan took)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(files);
        var bytesASecond = Table[way].BytesASecond;
        var left = took - TimeSpan.FromSeconds(SecondsOf(way, files));
        if (bytes >= LearnFromBytes && left >= LearnFrom)
        {
            _measured[way] = Math.Clamp(bytes / left.TotalSeconds, bytesASecond / MostTimesTheTable, bytesASecond * MostTimesTheTable);
        }
    }

    /// <summary>
    /// A time in words, as rough as it is long: "less than a minute", "about a minute", "about 3 minutes", in fives from 10
    /// to 55 ("about 25 minutes"), "about an hour" from 58 minutes on, then whole hours ("about 4 hours").
    /// </summary>
    public static string Words(TimeSpan time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        var minutes = time.TotalMinutes;
        if (minutes < 1)
        {
            return "less than a minute";
        }

        if (minutes >= 58)
        {
            return Nearest(minutes / 60) is var hours && hours <= 1 ? "about an hour" : About(hours, "hours");
        }

        return Nearest(minutes) is var whole && whole <= 1 ? "about a minute"
            : About(whole < 10 ? whole : Math.Min(55, Nearest(minutes / 5) * 5), "minutes");
    }

    private static double Nearest(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    private static string About(double count, string units) => "about " + count.ToString("N0", CultureInfo.InvariantCulture) + " " + units;
}
