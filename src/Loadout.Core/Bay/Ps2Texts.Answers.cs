namespace Loadout.Bay;

/// <summary>What Loadout says where another PS2 answers than the one meant: one text for every page, with the names of both where it knows them.</summary>
public static partial class Ps2Texts
{
    /// <summary>
    /// What the PS2 with a console key is called: null for one that Loadout doesn't know, and while it knows only one. The window sets it as it starts, as a job
    /// that finds another PS2 there is told only the keys of the two.
    /// </summary>
    public static Func<string, string?> NameFor { get; set; } = _ => null;

    /// <summary>
    /// "Bedroom answers at 192.168.1.50 now, not Living room", by the console keys of the one that answers and the one that was meant; "Another PS2 answers at
    /// 192.168.1.50 now" where neither has a name.
    /// </summary>
    public static string AnswersAt(string host, string? key = null, string? meant = null) => Answers(host, NameOf(key), NameOf(meant));

    /// <summary>The same as a Connect says it, where nobody is asked and nothing is searched, as Loadout connects by itself; <paramref name="meant"/> is the name of the one picked.</summary>
    public static string AnotherAtItsAddress(string? meant, string host, string? key) => AnotherAnswers(meant, host, key) + " Connect looks for " + (meant ?? "yours") + ".";

    /// <summary>What a search for the PS2 picked says first, where another one has its address.</summary>
    public static string AnotherAnswers(string? meant, string host, string? key) => Answers(host, NameOf(key), meant) + ".";

    /// <summary>
    /// The line under it where the page's list is of the PS2 with the key <paramref name="meant"/>, and the one that answers got nothing: "The list is Living
    /// room's, so nothing on Bedroom was changed.".
    /// </summary>
    internal static string NothingChanged(string? key, string? meant)
    {
        var (there, list) = (NameOf(key), NameOf(meant));
        return "The list is " + (list is null ? "another PS2's" : Of(list)) + ", so nothing on " + (list is null || there is null ? "this one" : there)
            + " was changed. Connect again to see what's on it.";
    }

    /// <summary>
    /// Whether <paramref name="text"/> says who answers at <paramref name="host"/> (<see cref="AnswersAt"/>), or that it can't be told: once the address is
    /// another one, it says nothing of the PS2 Loadout goes to.
    /// </summary>
    public static bool SaysWhoAnswers(string text, string host)
    {
        ArgumentNullException.ThrowIfNull(text);
        return host.Trim() is { Length: > 0 } at
            && (text.Contains(" answers at " + at + " now", StringComparison.Ordinal) || text.Contains("can't tell whether the PS2 at " + at + " is", StringComparison.Ordinal));
    }

    /// <summary>
    /// Under GAMES ON, while the address set isn't the one the list was read at: "This is the list of Living room. Connect reads the PS2 at 192.168.1.51.".
    /// </summary>
    public static string ListOf(string? name, string readAt, string host) => "This is the list of " + (name ?? "the PS2 at " + readAt) + ". Connect reads the PS2 at " + host + ".";

    private static string? NameOf(string? key) => string.IsNullOrEmpty(key) ? null : NameFor(key);

    private static string Answers(string host, string? there, string? meant) =>
        (there ?? "Another PS2") + " answers at " + host + " now" + (meant is null ? string.Empty : ", not " + meant);
}
