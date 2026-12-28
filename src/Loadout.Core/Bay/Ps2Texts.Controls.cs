using System.Globalization;

namespace Loadout.Bay;

/// <summary>The words of the controls that pick, name and forget a PS2: GAMES ON, the foot of the rail and Settings, from two PS2s on.</summary>
public static partial class Ps2Texts
{
    /// <summary>The label of Settings' list.</summary>
    public const string YourPs2s = "Your PS2s";

    /// <summary>The keys of that list, for a screen reader.</summary>
    public const string ListHelp = "Space or Enter chooses the PS2 and connects to it, F2 renames it, Del forgets it.";

    public const string Rename = "Rename…";

    public const string RenameTip = "Give this PS2 another name. Only Loadout uses it.";

    public const string Forget = "Forget…";

    public const string ForgetTip = "Loadout no longer lists this PS2. Nothing on it changes.";

    /// <summary>The last line of the rail's menu, with its access key.</summary>
    public const string InSettings = "PS2s in _Settings…";

    /// <summary>In Forget's question where a change on that PS2 was cut short: what puts it right is a Connect to it.</summary>
    public const string OpenChange = "A change on it didn't finish. Connect to it first, so Loadout can put it right.";

    /// <summary>GAMES ON's second line of the PS2 picked: "PS2 at 192.168.1.50 · its hard disk".</summary>
    public static string PickedRow(string host) => "PS2 at " + host + " · its hard disk";

    /// <summary>The same of another one: "PS2, last connected 21 December".</summary>
    public static string OtherRow(DateTimeOffset last, DateTimeOffset now) => "PS2, last connected " + Day(last, now);

    /// <summary>Settings' line of each: "192.168.1.50 · connected today", or "… · last connected 21 December".</summary>
    public static string SettingsRow(string host, DateTimeOffset last, DateTimeOffset now) =>
        host + " · " + (Day(last, now) is Today ? "connected " + Today : "last connected " + Day(last, now));

    /// <summary>In both PS2s' rows, and at the foot of the rail, once a pick waits longer than a moment for the one before: "Going to Bedroom…".</summary>
    public static string GoingTo(string name) => "Going to " + name + "…";

    /// <summary>What stands there where a question on screen, or a job, ended a pick; <paramref name="name"/> is the PS2 still picked.</summary>
    public static string StillOn(string name) => "Still on " + name + ". To change, pick the other PS2 again.";

    /// <summary>The PS2 picked, for a screen reader: "Living room, PS2 at 192.168.1.50, chosen".</summary>
    public static string Chosen(string name, string host) => name + ", PS2 at " + host + ", chosen";

    /// <summary>The rail's link for a screen reader; its tooltip is <see cref="RailTip"/>.</summary>
    public static string RailName(string name) => "PS2: " + name + ", choose another";

    public static string RailTip(string host) => "At " + host + ". Choose another PS2.";

    public static string RenameTitle(string name) => "Rename " + name;

    public static string ForgetTitle(string name) => "Forget " + name + "?";

    /// <summary>Its body; <paramref name="openChange"/> where a change on it didn't finish.</summary>
    public static string ForgetBody(bool openChange) =>
        "Loadout no longer lists it. Backups of its saves, settings and files stay on this PC, and connecting to it brings it back."
        + (openChange ? " " + OpenChange : string.Empty);

    private const string Today = "today";

    // The year only where it isn't this one.
    private static string Day(DateTimeOffset last, DateTimeOffset now)
    {
        var (day, today) = (last.ToLocalTime().Date, now.ToLocalTime().Date);
        return day == today ? Today : day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }
}
