namespace Loadout.Bay;

/// <summary>
/// The words of several PS2s. A name is null wherever there is only one PS2, which needs none: the pages then say what they said before there
/// were names.
/// </summary>
public static partial class Ps2Texts
{
    /// <summary>The headline of a page that isn't connected, in grey: nothing went wrong.</summary>
    public const string NotConnected = "Not connected";

    /// <summary>The question about a PS2 that answers and that Loadout hasn't met, while it knows another.</summary>
    public const string AddTitle = "This is another PS2";

    public const string AddIt = "_Add it";

    public const string NotNow = "_Not now";

    /// <summary>The label of the box for a PS2's name.</summary>
    public const string NameLabel = "Name";

    /// <summary>What a pick of a PS2 that is off says of it, under <see cref="IsntConnected"/>, on every page it cleared.</summary>
    public const string StartIt = "Start Loadout Bay on it, then press Connect.";

    /// <summary>The unsaved changes' buttons, before Loadout goes to another PS2; the third, <see cref="Stay"/>, is the default.</summary>
    public const string SaveChanges = "_Save changes";

    public const string DropThem = "_Don't save";

    public const string Stay = "S_tay";

    public static string AddBody(string host) => "Loadout hasn't met the PS2 at " + host + ". Give it a name to keep both.";

    /// <summary>
    /// The line under the box: what the first one is called, as nobody was asked; <paramref name="only"/> is its name, null where there are two or
    /// more already.
    /// </summary>
    public static string AddNote(string? only) => only is null ? "You can rename it in Settings." : "The other one is " + only + ". You can rename both in Settings.";

    /// <summary>The news after Not now.</summary>
    public static string NotAdded(string host) => "The PS2 at " + host + " wasn't added.";

    /// <summary>The question where only another PS2 than the one picked answers, though Loadout knows it: "Bedroom answers, not Living room".</summary>
    public static string OtherTitle(string there, string? picked) => there + " answers, not " + (picked ?? "yours");

    public static string UseOther(string there) => "_Use " + Label(there);

    /// <summary>Why the PS2 picked isn't connected, once the network was searched for it; also that question's body.</summary>
    public static string NotOnNetwork(string? picked) => (picked ?? "Your PS2") + " isn't on your network. Is it on, with Loadout Bay running?";

    /// <summary>The question of which one, where several others answer.</summary>
    public static string SeveralTitle(string? picked) => "Other PS2s answer, not " + (picked ?? "yours");

    /// <summary>In a sentence, one a copy or a backup on this PC names that Loadout never connected to, as from another PC's folder.</summary>
    public const string Another = "another PS2";

    /// <summary>A PS2 found on the network that Loadout never connected to.</summary>
    public const string NotMet = "A PS2 Loadout hasn't met";

    /// <summary>A line of a list of found PS2s: "Living room · 192.168.1.50".</summary>
    public static string Row(string? name, string host) => (name ?? NotMet) + " · " + host;

    /// <summary>
    /// Settings' line once Find the PS2 found one alone, from two PS2s on: "Found Bedroom at 192.168.1.51, not Living room.", as a Connect goes there next.
    /// <paramref name="name"/> is null for one that isn't met; <paramref name="already"/>: that is the address in Settings.
    /// </summary>
    public static string Found(string? name, string host, string? picked, bool already) =>
        picked is not null && name != picked ? "Found " + (name ?? "another PS2") + " at " + host + ", not " + picked + "."
        : name is null ? "Found a PS2 at " + host + " that Loadout hasn't met."
        : already ? name + " is at " + host + ", the address already set."
        : "Found " + name + " at " + host + ".";

    /// <summary>The headline of a page cleared for a PS2 that isn't connected yet: "Bedroom isn't connected".</summary>
    public static string IsntConnected(string name) => name + " isn't connected";

    public static string Connecting(string name) => "Connecting to " + name;

    public static string Connected(string? name) => "Connected to " + (name ?? "the PS2");

    public static string CantReach(string? name) => "Couldn't reach " + (name ?? "the PS2");

    /// <summary>The line of a Connect as Loadout starts, where the PS2 is off (<see cref="BaySearch.NoAnswerAtStart"/> without a name).</summary>
    public static string NoAnswerAtStart(string name, string host) => name + " didn't answer at " + host + ". Turn it on, start Loadout Bay, then Connect.";

    /// <summary>The question before Loadout goes to another PS2 while PS2 Setup has changes for this one.</summary>
    public static string UnsavedTitle(string name) => "Your changes are for " + name + " and aren't saved";

    public static string UnsavedBody(string to) => "They are on PS2 Setup. Loadout goes to " + to + " next, where they don't belong.";

    /// <summary>The news where the answer was to stay.</summary>
    public static string Stayed(string name) => "Loadout stayed with " + name + ", for the changes on PS2 Setup that aren't saved.";

    /// <summary>The same where something began there meanwhile.</summary>
    public static string StayedAtWork(string name) => "Loadout stayed with " + name + ", as it was at work there. Connect again.";

    /// <summary>What a page says of a job pressed while Loadout goes to another PS2: it would go to the one before.</summary>
    public static (string Headline, string Detail) GoesToAnother => ("Loadout is going to another PS2", "This page shows that one once Loadout is there.");

    /// <summary>Why another PS2 can't be picked now, its second line in the lists: an install on the one picked runs or waits.</summary>
    public static string OnceInstalled(string? name) => "Once the install on " + (name ?? "the PS2") + " is done";

    /// <summary>The same for a disc that Back up discs waits for while it is cleaned, and then installs.</summary>
    public const string OnceDiscInstalled = "Once the game on Back up discs is installed";

    /// <summary>The same while a question or a file picker is open, which the window can't go round.</summary>
    public const string OnceAnswered = "Once the question on screen is answered";

    /// <summary>The same for any other job, by what it does: "Once Loadout is done removing games from the PS2".</summary>
    public static string OnceDone(string doing) => "Once Loadout is done " + doing;

    /// <summary>"Living room's".</summary>
    public static string Of(string name) => name + (name.EndsWith('s') ? "'" : "'s");

    /// <summary>A name on a button or a menu, where a single underscore would be an access key.</summary>
    public static string Label(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Replace("_", "__", StringComparison.Ordinal);
    }
}
