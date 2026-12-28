using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// What "Restore" puts back: the items at <paramref name="Items"/> (<see cref="PcCopyItem.Ps2Path"/>) of the copies one job kept,
/// <paramref name="Batch"/> (<see cref="FileCopy.Batch"/>). Another item of those was copied and then not touched on the PS2: its
/// copy stays on this PC, and isn't put back.
/// </summary>
public sealed record FilesRestore(string Batch, IReadOnlyList<string> Items)
{
    /// <summary>
    /// True for Put it back after a delete that was stopped or cut short: what is still on the PS2 is as it was, so its question stands on
    /// leaving that as it is (<see cref="CopyToPs2Plan.AfterCut"/>).
    /// </summary>
    public bool AfterCut { get; init; }
}

/// <summary>
/// The files in <paramref name="Partition"/> a remove's copy couldn't read, so that nothing was removed: the next question looks at them
/// again and names those that fail again (<see cref="FilesRunner.PlanRemovePartitionAsync"/>). It holds for that PS2 and partition, and
/// for each file only while it is listed with the same size and date.
/// </summary>
public sealed record RemovalAgain(Place Partition)
{
    internal string? ConsoleKey { get; init; }

    internal IReadOnlyList<DeleteEntry> Files { get; init; } = [];
}

/// <summary>
/// The files in <paramref name="Place"/> a delete's copy couldn't read, so that nothing was deleted: the next question looks at them again
/// and names those that fail again, which alone may go without a copy (<see cref="FilesRunner.PlanDeleteAsync"/>). It holds for that PS2 and
/// place, and for each file only while it is listed with the same size and date.
/// </summary>
public sealed record DeleteAgain(Place Place)
{
    internal PlaceMark Mark { get; init; } = PlaceMark.None;

    internal string? ConsoleKey { get; init; }

    internal IReadOnlyList<DeleteEntry> Files { get; init; } = [];
}

/// <summary>What the news of a change of OPL's partition offer next, as a link (<see cref="FilesTexts.OplNextLabel"/>).</summary>
public enum OplNext
{
    None,

    /// <summary>The same question again, on what the PS2 has now.</summary>
    TryAgain,

    /// <summary>The question again, for the picker of its sizes.</summary>
    ChooseSize,

    /// <summary>What is left after the switch: Loadout Bay's restart and the start-up menus (<see cref="FilesRunner.FinishOplAsync"/>).</summary>
    Finish,
}

/// <summary>How a job of the Files tab ended: its news, and what the tab offers or does next.</summary>
public sealed record FilesResult(CardNews News)
{
    /// <summary>What "Show on this PC" opens: the file or folder copied where it was one item, else the folder they went to; null for none.</summary>
    public string? ShowOnPc { get; init; }

    /// <summary>What "Restore" puts back (<see cref="FilesRunner.PlanRestoreAsync"/>); null for nothing.</summary>
    public FilesRestore? Restore { get; init; }

    /// <summary>True for a delete that deleted nothing, as the PS2 couldn't give all of it for its copy.</summary>
    public bool CouldntCopy { get; init; }

    /// <summary>For a delete whose copy met files that can't be read, so that nothing was deleted: what its next question must know; null for none.</summary>
    public DeleteAgain? AgainDelete { get; init; }

    /// <summary>
    /// For a delete on a memory card, and a Restore of it, the folder as the PS2 lists it right after: a card has no mark, so only this tells a Restore that it is
    /// that card again. Null for any other place, and where it couldn't be read.
    /// </summary>
    internal FolderRead? CardAfter { get; init; }

    /// <summary>For an add that was answered with "Add to Install", so that nothing was copied: the games' files on this PC, which Install gets once the job is over; empty for none.</summary>
    public IReadOnlyList<string> ToInstall { get; init; } = [];

    /// <summary>The name in the folder shown that is selected after the job, as <see cref="Loadout.Bay.BayBrowseEntry.Name"/> has it; null for the one that was.</summary>
    public string? Select { get; init; }

    /// <summary>
    /// For a rename or a new folder Loadout Bay asks a reason of that the question hadn't told, so that nothing was changed: that
    /// question with the name typed, which the tab shows in place of the news; null for none.
    /// </summary>
    public NamePlan? Again { get; init; }

    /// <summary>
    /// The same for a Restore of a previous version: the file asks first since the question, or the <c>.bak</c> picked isn't the
    /// version Loadout took it for. Nothing was changed; the tab shows its question, with that version picked. Null for none.
    /// </summary>
    public VersionsPlan? AgainVersion { get; init; }

    /// <summary>True when what the tab shows may not be what is on the PS2 any more, so it reads the folder and the places again.</summary>
    public bool ReadAgain { get; init; }

    /// <summary>The place the tab selects and opens after the job: a new partition; null for the one shown, or the next where that is gone.</summary>
    public Place? Opens { get; init; }

    /// <summary>
    /// True when the hard disk's partitions or free room may be others now: the places are read again, and so are the games and the free
    /// room on Installed Games and Install.
    /// </summary>
    public bool DiskChanged { get; init; }

    /// <summary>
    /// True when PS2 Setup's read is old though the job changed nothing: a change it allows is refused by the PS2 as it is now. The page reads
    /// its setup again, or it would go on offering the change.
    /// </summary>
    public bool SetupOld { get; init; }

    /// <summary>
    /// For a repair of the hard disk's list that isn't what the question said any more, so that nothing was sent: the question as it is
    /// now, which the page shows in place of the news. Null for none.
    /// </summary>
    public RepairPlan? AgainRepair { get; init; }

    /// <summary>
    /// For a remove of a partition whose copy couldn't read some files, so that nothing was removed: what the next question about that
    /// partition is told. Null for none.
    /// </summary>
    public RemovalAgain? AgainRemove { get; init; }

    /// <summary>
    /// True when a copy to the PS2, or a Restore, came to its end with everything its question said it would send, also where that
    /// left something out and the news warn.
    /// </summary>
    public bool Sent { get; init; }

    /// <summary>
    /// True once OPL uses another partition, or when that isn't known: every page's read is old, those of OPL's cards, apps, artwork and
    /// settings too.
    /// </summary>
    public bool OplMoved { get; init; }

    /// <summary>What the news of a change of OPL's partition offer next.</summary>
    public OplNext Next { get; init; }

    /// <summary>The size asked for, where <see cref="Next"/>'s Try again is about a change of OPL's partition that never began; null for any other.</summary>
    public OplSizeAsked? SizeAsked { get; init; }

    /// <summary>True where another PS2 answered than the one the page read, or may have: nothing leads back to a list of that one's.</summary>
    public bool OtherPs2 { get; init; }

    /// <summary>
    /// True once the Loadout Bay this Loadout brings runs on the PS2 from memory (<see cref="FilesRunner.StartBayAsync"/>): the question about OPL's partition
    /// follows these news, which stay after a Cancel.
    /// </summary>
    public bool BayRuns { get; init; }

    /// <summary>The bytes that had no room in <see cref="Full"/>, 0 where that isn't known.</summary>
    public long Wanted { get; init; }

    /// <summary>The place that had no room for what was to go there; null for any other end.</summary>
    public Place? Full { get; init; }

    /// <summary>
    /// The partition OPL can be switched to where these news say that its own can't be used, "Switch OPL back to +OPL…", or that <see cref="Next"/>'s Try
    /// again is about; null for none.
    /// </summary>
    public string? SwitchTo { get; init; }

    /// <summary>Whether that switch goes back to an older partition, for its link.</summary>
    public bool SwitchesBack { get; init; }

    /// <summary>The label of the link to what the news of a change of OPL's partition offer next; null for none.</summary>
    public string? NextLabel => Next == OplNext.None && SwitchTo is { } to ? FilesTexts.SwitchOplLink(Loadout.Bay.BayWire.NameText(to), SwitchesBack) : FilesTexts.OplNextLabel(Next);

    /// <summary>
    /// The console key of the PS2 the job was done on, where that isn't told by the page's read: of a change found running
    /// (<see cref="FilesRunner.WatchOplAsync"/>). Null for the page's.
    /// </summary>
    internal string? ConsoleKey { get; init; }

    /// <summary>
    /// For Finish: nothing is left to do. For the removal of the partition OPL left: the person can't tell that the PS2 starts without it. What offers
    /// either goes (<see cref="OplMoveLook.Ran"/>).
    /// </summary>
    internal OplFindingAct Answers { get; init; }

    /// <summary>The change of OPL's partition whose end these news tell, for <see cref="OplMoveLook.Ran"/>, with a day only where OPL was switched; null for none.</summary>
    internal OplJobNoted? OplRan { get; init; }

    /// <summary>The change of OPL's partition the PS2 was asked for, where the connection was lost before it told how that ended, for <see cref="OplMoveLook.Ran"/>; null for none.</summary>
    internal OplAskedFor? OplAsked { get; init; }

    /// <summary>The partition OPL uses after it, where that is known; null for no change of it.</summary>
    internal string? OplUses { get; init; }

    /// <summary>For a choice of OPL's partition that failed: its setting is lost still, as far as is known.</summary>
    internal bool OplLost { get; init; }

    /// <summary>The partition it removed, by its name; null for none.</summary>
    internal string? Removed { get; init; }

    /// <summary>
    /// The partition OPL left that it was about to remove, by its name, where nobody can tell whether it is gone: the next Connect finds out
    /// (<see cref="OplMoveLook.Ran"/>). Null for any other end.
    /// </summary>
    internal string? MayBeRemoved { get; init; }
}
