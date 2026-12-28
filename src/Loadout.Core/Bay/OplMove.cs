using System.Globalization;

namespace Loadout.Bay;

/// <summary>
/// What Loadout's record of the last change of OPL's partition and OPL's own setting, <c>conf_hdd.cfg</c>, say together
/// (<c>ps2/src/oplrec.c</c>, <c>oplrec_judge</c>).
/// </summary>
public enum OplMoveNow
{
    /// <summary>No change was ever made.</summary>
    None,

    /// <summary>A change was cut short before OPL was switched: OPL uses the partition it used.</summary>
    Stopped,

    /// <summary>A change was cut short after OPL was switched: OPL uses the other partition, whole.</summary>
    Switched,

    /// <summary>The last change ended, and OPL uses the partition it says.</summary>
    Ended,

    /// <summary>OPL uses another partition than the record says: something else changed its setting.</summary>
    Elsewhere,

    /// <summary>
    /// Which partition OPL uses, or the record, can't be read for sure: nothing may be settled or removed. Where OPL's setting itself
    /// was read, a new change is offered all the same, and Loadout Bay's answer decides (<see cref="Files.OplMovePlans.Off"/>).
    /// </summary>
    Unread,

    /// <summary>What Loadout Bay said isn't known to this Loadout, whole or in part, as a later one adds to it: nothing may be done by it.</summary>
    Unknown,
}

/// <summary>How a change of OPL's partition ended, as its record says.</summary>
public enum OplMoveEnd
{
    None,

    /// <summary>It is under way; or it was cut short; or, after its end, whether OPL was switched isn't known.</summary>
    Moving,

    Done,

    Cancelled,

    Failed,

    /// <summary>One this Loadout doesn't know, of a later Loadout Bay: never none, and never one of the others.</summary>
    Unknown,
}

/// <summary>What stopped a change of OPL's partition (<c>ps2/src/oplmove.h</c>, <c>enum oplmove_why</c>).</summary>
public enum OplMoveWhy
{
    None,

    /// <summary>The old partition, or the new one read back, gave an error.</summary>
    Read,

    /// <summary>The new partition gave an error.</summary>
    Write,

    /// <summary>The copy isn't the same as what was copied.</summary>
    Differs,

    /// <summary>A memory card's copy lies in more pieces than OPL opens.</summary>
    Pieces,

    /// <summary>A file of 4 GB or more, or something else that can't be copied.</summary>
    CantCopy,

    /// <summary>The new partition is too small for what is in the old one.</summary>
    Room,

    /// <summary>The new partition wasn't made.</summary>
    Make,

    /// <summary>OPL's setting couldn't be read or changed.</summary>
    Setting,

    /// <summary>Loadout's record of the change couldn't be written.</summary>
    Record,

    /// <summary>
    /// The hard disk refused a write beside OPL's setting, which may not last there: it stands above every other reason, and comes
    /// with <see cref="OplMoveEnd.Done"/> and <see cref="OplMoveEnd.Cancelled"/> too (<see cref="OplMoveDoubt.MayNotLast"/>).
    /// </summary>
    Refused,

    /// <summary>
    /// A settle can't tell whether the hard disk refused a write or the power went at the wrong moment: OPL's setting is whole now
    /// (<see cref="OplMoveDoubt.CantTell"/>).
    /// </summary>
    RefusedOrCut,

    /// <summary>A reason this Loadout doesn't know: something is wrong, and no more is known.</summary>
    Other,
}

/// <summary>
/// What is in doubt after a change of OPL's partition, however it ended: anything but <see cref="None"/> is told first, also when
/// the change is done, and once for each job's id.
/// </summary>
public enum OplMoveDoubt
{
    None,

    /// <summary>The hard disk refused a write beside OPL's setting for certain: the setting may not last there.</summary>
    MayNotLast,

    /// <summary>It refused a write, or the power went at the wrong moment: OPL's setting is whole now.</summary>
    CantTell,

    /// <summary>Something is wrong that this Loadout doesn't know.</summary>
    Unknown,
}

/// <summary>What became of a move's new partition, as the record says of a move that didn't end in its switch.</summary>
public enum OplNewPartition
{
    /// <summary>It couldn't be removed, or that isn't known: it may be there.</summary>
    MayBeThere,

    /// <summary>The move left none behind.</summary>
    Gone,

    /// <summary>It was kept, whole as it was copied, as OPL may have used it since, and is among those OPL left (since 0.12.0-dev.346).</summary>
    Kept,
}

/// <summary>A move's new partition as it stands now (<see cref="OplMoveRecord.NewNow"/>).</summary>
public enum OplNewNow
{
    /// <summary>There is none to tell of: a switch, a move that is done or isn't settled, or none.</summary>
    None,

    Gone,

    /// <summary>It is there, unfinished, and OPL doesn't use it.</summary>
    There,

    /// <summary>It is there, whole, and OPL may have used it.</summary>
    Kept,

    /// <summary>The hard disk waits with a change, so that it may still go, or still appear, whatever the list says.</summary>
    Waits,
}

/// <summary>Whether OPL's own setting, <c>conf_hdd.cfg</c>, names its partition.</summary>
public enum OplSetting
{
    Named,

    /// <summary>It can be read and holds no setting, or is gone though something tells of one: the user can choose OPL's partition again.</summary>
    Lost,

    /// <summary>It can't be read, and may be whole: nothing may be written in its place.</summary>
    Unread,

    /// <summary>What Loadout Bay said of it isn't known to this Loadout: nothing may be written in its place.</summary>
    Unknown,
}

/// <summary>What the job in Loadout Bay does now.</summary>
public enum OplMoveStep
{
    None,
    List,
    Make,
    Copy,
    Compare,
    Switch,

    /// <summary>OPL is switched, and Loadout Bay starts again from its new partition: this connection ends.</summary>
    Restart,
}

/// <summary>How the running Loadout Bay was started (CONSOLE_INFO's <c>bay_start=</c>).</summary>
public enum BayStart
{
    Unknown,

    /// <summary>By Loadout, or by a job a PC watched: its greeting has the tag.</summary>
    Tag,

    /// <summary>By another Loadout Bay, with no PC.</summary>
    Restarted,

    /// <summary>From OPL's Apps tab.</summary>
    Opl,

    /// <summary>By a launcher, from the PS2's start-up menu.</summary>
    Launcher,
}

/// <summary>
/// The last change of OPL's partition, as CONSOLE_INFO's <c>opl_move=</c> tells it: where OPL stands, whether it was a switch
/// with no copy, the partition OPL used and the one it goes to, that one's size as asked (0 for a switch), the PC's date (null
/// for none), how it ended, why and with which status, what became of the new partition of a move that didn't end in its switch,
/// and the job's id. All empty for <see cref="OplMoveNow.None"/>, <see cref="OplMoveNow.Unread"/> and <see cref="OplMoveNow.Unknown"/>.
/// </summary>
public sealed record OplMoveRecord(
    OplMoveNow Now,
    bool IsSwitch,
    string From,
    string To,
    int Megabytes,
    DateOnly? Date,
    OplMoveEnd End,
    OplMoveWhy Why,
    int Status,
    OplNewPartition NewOne,
    string Id)
{
    /// <summary>What is in doubt, whatever <see cref="End"/> says.</summary>
    public OplMoveDoubt Doubt => DoubtOf(Why);

    /// <summary>
    /// Whether nothing of it has to be told before the next change, whose record takes this one's place: it is over, OPL's setting
    /// isn't in doubt, and its new partition is OPL's now or gone.
    /// </summary>
    public bool EndedClean =>
        Now == OplMoveNow.Ended && Doubt == OplMoveDoubt.None && (IsSwitch || End == OplMoveEnd.Done || NewOne == OplNewPartition.Gone);

    /// <summary>
    /// What to say of the move's new partition now. The record alone doesn't tell: what it calls there may still go or appear while
    /// the hard disk waits with a change (<see cref="BayConsoleInfo.DiskChangeHeld"/>, <paramref name="held"/>), and else the list
    /// decides, <paramref name="disk"/>, null where it wasn't read.
    /// </summary>
    public OplNewNow NewNow(bool held, BayPartitions? disk)
    {
        if (IsSwitch || End is not (OplMoveEnd.Cancelled or OplMoveEnd.Failed))
        {
            return OplNewNow.None;
        }

        var listed = disk?.Partitions.Any(partition => partition.Name == To);
        return NewOne == OplNewPartition.Gone ? OplNewNow.Gone
            : NewOne == OplNewPartition.MayBeThere && held ? OplNewNow.Waits
            : listed == false ? OplNewNow.Gone
            : NewOne == OplNewPartition.Kept ? OplNewNow.Kept
            : OplNewNow.There;
    }

    /// <summary>
    /// Reads the line's value. One this Loadout doesn't know, whole or in part, is <see cref="OplMoveNow.Unknown"/>, so that
    /// nothing is done by a record understood by half; only a reason, a status or a date it can't read is left out.
    /// </summary>
    public static OplMoveRecord Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var fields = value.Split('|');
        OplMoveNow? now = fields[0] switch
        {
            "none" => OplMoveNow.None,
            "unread" => OplMoveNow.Unread,
            "stopped" => OplMoveNow.Stopped,
            "switched" => OplMoveNow.Switched,
            "ended" => OplMoveNow.Ended,
            "elsewhere" => OplMoveNow.Elsewhere,
            _ => null,
        };
        if (now is OplMoveNow.None or OplMoveNow.Unread)
        {
            return Bare(now.Value);
        }

        bool? isSwitch = fields.ElementAtOrDefault(1) switch { "move" => false, "switch" => true, _ => null };
        OplMoveEnd? end = fields.ElementAtOrDefault(6) switch
        {
            "moving" => OplMoveEnd.Moving,
            "done" => OplMoveEnd.Done,
            "cancelled" => OplMoveEnd.Cancelled,
            "failed" => OplMoveEnd.Failed,
            _ => null,
        };
        if (now is null || isSwitch is null || end is null || fields.Length < 11 || fields[2].Length == 0 || fields[3].Length == 0 || fields[10].Length == 0
            || !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out var megabytes))
        {
            return Bare(OplMoveNow.Unknown);
        }

        return new OplMoveRecord(
            now.Value, isSwitch.Value, fields[2], fields[3], megabytes, Day(fields[5]), end.Value,
            int.TryParse(fields[7], NumberStyles.None, CultureInfo.InvariantCulture, out var why) ? Reason(why) : OplMoveWhy.Other,
            int.TryParse(fields[8], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var status) ? status : 0,
            NewPartition(fields[9] switch { "1" => 1u, "2" => 2u, _ => 0u }), fields[10]);
    }

    internal static OplMoveEnd EndOf(uint number) => number <= (uint)OplMoveEnd.Failed ? (OplMoveEnd)number : OplMoveEnd.Unknown;

    internal static OplMoveWhy Reason(int number) => number is >= 0 and < (int)OplMoveWhy.Other ? (OplMoveWhy)number : OplMoveWhy.Other;

    // One this Loadout doesn't know isn't told as gone.
    internal static OplNewPartition NewPartition(uint number) => number switch
    {
        1 => OplNewPartition.Gone,
        2 => OplNewPartition.Kept,
        _ => OplNewPartition.MayBeThere,
    };

    internal static OplMoveDoubt DoubtOf(OplMoveWhy why) => why switch
    {
        OplMoveWhy.Refused => OplMoveDoubt.MayNotLast,
        OplMoveWhy.RefusedOrCut => OplMoveDoubt.CantTell,
        OplMoveWhy.Other => OplMoveDoubt.Unknown,
        _ => OplMoveDoubt.None,
    };

    internal static DateOnly? Day(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static OplMoveRecord Bare(OplMoveNow now) =>
        new(now, false, string.Empty, string.Empty, 0, null, OplMoveEnd.None, OplMoveWhy.None, 0, OplNewPartition.MayBeThere, string.Empty);
}

/// <summary>A partition OPL used and left, and the PC's date then; null where that isn't known, which is never "long ago".</summary>
public sealed record OplLeft(string Name, DateOnly? Until);

/// <summary>Where a partition lies: its first 512-byte sector, and the one after its first piece.</summary>
public sealed record OplPlace(string Name, long FirstSector, long EndSector)
{
    /// <summary>Whether it ends past the first 128 GiB of the disk, where a launcher with an old disk driver can't read.</summary>
    public bool PastOld => EndSector > (long)BayDiskLimit.SonySectors;
}

/// <summary>
/// How the change of OPL's partition stands (<see cref="LoadoutBayClient.GetOplMoveStatusAsync"/>). Without a job since
/// Loadout Bay's start it tells the record's end. The files and bytes done are the step's own: copied while it copies, compared
/// while it compares. <see cref="Path"/> is the file or folder <see cref="Why"/> is about, in OPL's partition and in the wire
/// form, or empty.
/// </summary>
public sealed record OplMoveStatus(
    bool Running,
    bool IsSwitch,
    OplMoveStep Step,
    bool MayCancel,
    int FilesDone,
    int Files,
    long BytesDone,
    long Bytes,
    OplMoveEnd End,
    OplMoveWhy Why,
    int Status,
    OplNewPartition NewOne,
    string Id,
    string Path)
{
    /// <summary>What is in doubt, whatever <see cref="End"/> says.</summary>
    public OplMoveDoubt Doubt => OplMoveRecord.DoubtOf(Why);

    /// <summary>True for a job that is neither a move nor a switch, of a later Loadout Bay: <see cref="IsSwitch"/> is false then too.</summary>
    public bool JobUnknown { get; init; }

    /// <summary>Whether it tells of a job or an end this Loadout doesn't know, so that nothing may be concluded from it: it takes a newer Loadout.</summary>
    public bool NeedsNewerLoadout => JobUnknown || End == OplMoveEnd.Unknown;
}
