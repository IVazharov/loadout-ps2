using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// The question about a start that looks like a start-up menu's (<see cref="OplStart.Started"/>), and why the partition OPL left stays
/// while no such start is known. It is asked only when somebody wants to remove that partition: nothing else depends on the answer.
/// </summary>
public static class OplStartQuestion
{
    // What its choices are, in their order: the first, chosen as it opens, takes nothing away.
    private static readonly string[] Choices = [FilesTexts.StartNotSure, FilesTexts.StartedAsThePs2Started, FilesTexts.StartedFromAProgram];

    /// <summary>
    /// The question about the start <paramref name="seen"/> waits for (<see cref="OplStartSeen.MenuRun"/>); null where it waits for none.
    /// Its note warns where the old copy was started before with the same menus, all of which were read.
    /// </summary>
    public static FileQuestion? Of(OplStartSeen seen)
    {
        ArgumentNullException.ThrowIfNull(seen);
        var warns = seen is { FromOld: not null, HalfRead: null };
        return seen.Verdict != OplStart.Started ? null
            : new FileQuestion(
                FilesTexts.AskHowStarted, FilesTexts.Text(FilesTexts.AskHowStartedBody, seen.Launchers is [var one] ? FilesTexts.AboutThisMenu(one) : string.Empty), CardQuestionKind.Question, false, "_Continue", "Cancel")
            {
                Choices = Choices,
                Note = warns ? FilesTexts.AlsoStartedFromOld : string.Empty,
                NoteWarns = warns,
            };
    }

    /// <summary>
    /// Whether an answer says that the PS2's own start did it, for <see cref="OplStarts.Answered"/>. Any other is a no, after which
    /// <see cref="FilesTexts.OldPartitionStays"/> says how to find out.
    /// </summary>
    public static bool IsYes(FileAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.Choice >= 0 && answer.Choice < Choices.Length && Choices[answer.Choice] == FilesTexts.StartedAsThePs2Started;
    }

    /// <summary>
    /// Why <paramref name="partition"/>, one OPL left, stays as long as no start tells that the PS2 does without it, with what to do about
    /// it. Null where one did, or where the question about one comes first (<see cref="Of"/>): what else keeps it is another matter.
    /// </summary>
    public static string? WhyItStays(SetupSnapshot setup, OplStartSeen? seen, string partition)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(partition);
        var now = BayWire.NameText(setup.Info.OplPartition);
        return seen switch
        {
            { Verdict: OplStart.Proven or OplStart.CantTell or OplStart.Started } => null,
            { Verdict: OplStart.NotWorking, FromOld: { } left } => FilesTexts.StartedFromOldAgain(left == partition ? null : BayWire.NameText(left), now, OplStarts.ByButton(setup)),
            _ when OplStarts.CanBeSeen(setup) => FilesTexts.StartFromTheMenuFirst(OplStarts.StickComesFirst(setup), OplStarts.ByButton(setup)),

            // With FunTuna's file there, which starts nothing from the hard disk, the PS2 needs no card put back.
            _ when !StartupMenus.AnyInSight(setup) => setup.Info.Launchers.Count > 0 ? FilesTexts.NoStartCanShow : FilesTexts.PutTheCardBack,
            _ when StartupMenus.Of(setup).Menus.Any(menu => StartupMenus.CanTakeBay(menu, setup)) => FilesTexts.StartFromAnItemFirst(now),
            _ when StartupMenus.Of(setup).Menus.FirstOrDefault(menu => StartupMenus.IsFullForBay(menu, setup)) is { } full => FilesTexts.NoPlaceForAnItem(full.Title, full.IsButtons),
            _ => FilesTexts.NoStartCanShow,
        };
    }
}
