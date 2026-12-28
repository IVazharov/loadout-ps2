using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

// The ways to a bigger OPL partition from the messages about its missing room, and back.
public static partial class FilesTexts
{
    /// <summary>The one link of every message that something had no room in OPL's partition, where Loadout can make it bigger (<see cref="OplWays"/>).</summary>
    public const string MakeOplBigger = "Make OPL's partition bigger…";

    /// <summary>The same as a question's button.</summary>
    public const string MakeOplBiggerButton = "Make OPL's partition _bigger…";

    /// <summary>What makes room in OPL's partition without a bigger one: said where Loadout can't make it bigger, and beside the link.</summary>
    internal const string MakeRoomInIt = "To make room, delete memory cards no game uses, or apps.";

    // By what was read before it: another partition, the stick and a memory card have other ways.
    private static bool IsOpl(Place place, SetupSnapshot? setup) => place.Kind == PlaceKind.Partition && setup?.Info.OplPartition == place.Name;

    /// <summary>The link back to the page, or the tab of PS2 Setup's, such a message stood on: "Back to Apps".</summary>
    public static string BackTo(string page)
    {
        ArgumentException.ThrowIfNullOrEmpty(page);
        return "Back to " + page;
    }

    /// <summary>For who comes from such a message where what the Connect found of OPL's partition waits for an answer, in the bar right under the status.</summary>
    public static CardNews AnswerOplFirst { get; } = OplNotChanged(OplAnswerBelow);

    /// <summary>For who comes from a message about a partition that OPL has left since: how it is now. <paramref name="megabytes"/> is 0 where the size isn't known.</summary>
    internal static CardNews OplSince(string partition, int megabytes, long free) =>
        new(CardNewsKind.Info, megabytes > 0 ? OplIsNow(megabytes) : OplUses(BayWire.NameText(partition), again: false), FileSize.Text(free) + " is free.");

    /// <summary>In the question's note, for who comes from such a message: that what didn't fit there fits in every size offered.</summary>
    internal static string RoomForWhatDidnt(long wanted, bool one) =>
        wanted <= 0 ? string.Empty : (one ? "It has" : "Each size here has") + " room for the " + FileSize.Text(wanted) + " that didn't fit.";

    /// <summary>The news of <see cref="FilesRunner.StartBayAsync"/>: the question about OPL's partition follows.</summary>
    internal static CardNews NewBayRuns(string version) =>
        new(CardNewsKind.Ok, "Loadout Bay " + version + " runs on the PS2", "It isn't saved there: it runs until the PS2 is switched off.");
}
