using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Updates;

/// <summary>What Loadout says before it changes the Loadout Bay on the PS2 for the one it comes with, <c>ours</c>.</summary>
public static class BayUpdateTexts
{
    /// <summary>
    /// The question, by the Loadout Bay that answered: an older one, asked about while Loadout doesn't check for updates; a newer one, where No is
    /// the default; and one whose version can't be read, or that gave none (null).
    /// </summary>
    public static CardQuestion Question(BayHello? answered, string ours)
    {
        if (answered is not null && BayVersions.IsOlder(answered, ours))
        {
            return Asks("Update Loadout Bay on the PS2?", "This Loadout comes with a newer one, " + ours + ". It starts at once and takes the old one's place; the old one is kept.", "_Update");
        }

        if (answered is not null && BayVersions.IsNewer(answered, ours))
        {
            var theirs = AppVersion.TryParse(answered.Version, out _) ? answered.Version : "a newer one";
            return Asks(
                "Put an older Loadout Bay on the PS2?",
                "The PS2 has " + theirs + ", this Loadout comes with " + ours + ". It's better to update Loadout: Check for updates is in About.",
                "_Put " + ours + " on it") with { CancelIsDefault = true };
        }

        return Asks(
            "Change Loadout Bay on the PS2?",
            "The PS2 runs another version than the one this Loadout comes with, " + ours + ". That one starts at once and takes its place; the other is kept.",
            "_Change it");
    }

    /// <summary>In place of that question where Loadout connected by itself as it started: nobody pressed anything, so nothing is asked.</summary>
    public const string AnotherHeadline = "The PS2 has another version of Loadout Bay";

    public const string AnotherDetail = "Connect again to change it.";

    /// <summary>
    /// Why none is sent where the new one couldn't be saved, in the warning's detail; with a card no game uses, how to make the room, and
    /// <see cref="CardTexts.OpenMemoryCards"/> as its link. With <paramref name="bigger"/>, where the link makes OPL's partition bigger, that way first;
    /// <paramref name="running"/> is the version that stays.
    /// </summary>
    public static (string Detail, bool OpensCards) NoRoom(BayUpgradeRoom room, string running = "", bool bigger = false)
    {
        ArgumentNullException.ThrowIfNull(room);
        var opens = room.Cards is { Unused: > 0 };
        if (bigger)
        {
            return ("OPL's partition is too full: " + Mb(room.FreeBytes) + " is free, and it needs " + Mb(room.NeededBytes) + ". "
                + (opens ? "Make it bigger, or delete a card no game uses, then Connect again. " : string.Empty)
                + (AppVersion.TryParse(running, out _) ? "Loadout Bay " + running : "The one there") + StaysUntilThen, opens);
        }

        return ("It needs " + Mb(room.NeededBytes) + " in OPL's partition, which has " + Mb(room.FreeBytes) + " free. "
            + (opens ? "Delete a card no game uses" : "Free some room in it") + ", then Connect again. The one there" + StaysUntilThen, opens);
    }

    // True too while the new one runs from the PS2's memory, as it does once that made OPL's partition bigger.
    private const string StaysUntilThen = " works until then.";

    /// <summary>
    /// Why the new one wasn't saved where the start-up menu starts it from <paramref name="partition"/>, which OPL left, and what is left to do is at hand
    /// (<see cref="Loadout.Files.OplMoveLook.FinishesAsync"/>).
    /// </summary>
    public static string OldIsFull(string partition) =>
        "The old partition, " + BayWire.NameText(partition) + ", is full, and the start-up menu still starts programs from there. Finish, on PS2 Setup's Files tab, changes that.";

    private static CardQuestion Asks(string title, string body, string confirm) =>
        new(title, body, CardQuestionKind.Question, Destructive: false, CancelIsDefault: false, confirm, "_Not now");

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
}
