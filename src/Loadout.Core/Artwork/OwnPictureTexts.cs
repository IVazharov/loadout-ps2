using System.Globalization;
using Loadout.Cards;

namespace Loadout.Artwork;

/// <summary>Why a picture just chosen, or taken away, isn't so on the PS2 or the drive yet.</summary>
public enum PictureMiss
{
    NoAnswer,
    OtherPs2,

    /// <summary>It can't be told whether it is the PS2 the list is of.</summary>
    MaybeOtherPs2,

    /// <summary>OPL uses another partition than as the games were read (<see cref="Loadout.Files.FilesTexts.OplElsewhereOnGames"/>).</summary>
    OplElsewhere,
    Cancelled,

    /// <summary>The drive was pulled out.</summary>
    Gone,
    NoRoom,

    /// <summary>The one that is there couldn't be copied to this PC first.</summary>
    NotCopiedFirst,

    /// <summary>Anything else, which has a message of its own.</summary>
    Else,
}

/// <summary>Why a file isn't a picture that can be used.</summary>
public enum PictureProblem
{
    None,
    NotAPicture,

    /// <summary>It is there, and Windows can't open it now: another program has it, or it is only online.</summary>
    CantOpen,
    Gone,
    TooLarge,
}

/// <summary>The words about a person's own pictures: the button on the Artwork page, its window and what came of it.</summary>
public static class OwnPictureTexts
{
    public const string Change = "Change _picture…";

    public const string ChangeTip = "Use a picture of your own for this game's cover, disc, background or screenshots.";

    public const string ChangeTipOff = "Select one game to give it a picture of your own.";

    public const string UseItAs = "USE IT AS";

    public const string Choose = "_Choose a picture…";

    public const string OrDrop = "or drop one here";

    public const string TakeAway = "Take my picture _away";

    /// <summary>The same for a screen reader, which would say the access key's sign.</summary>
    public const string TakeAwayName = "Take my picture away";

    public const string TakeAwayTip = "Goes back to the picture Loadout had.";

    public const string UseIt = "_Use it";

    public const string NothingChosen = "Choose a picture";

    public const string Small = "This picture is small, so it looks blurred on the TV.";

    public const string OneAtATime = "Drop one picture at a time.";

    public const string OnAGame = "Drop the picture on a game.";

    public const string NotAPicture = "That isn't a picture";

    public const string ToInstall = "Games go to the Install page.";

    public static string Title(string game) => "Picture for " + game;

    /// <summary>A kind's name in USE IT AS, and at the start of a sentence.</summary>
    public static string Name(OplArtKind kind) => kind switch
    {
        OplArtKind.Cover => "Cover",
        OplArtKind.Icon => "Disc",
        OplArtKind.Background => "Background",
        OplArtKind.Screenshot1 => "First screenshot",
        OplArtKind.Screenshot2 => "Second screenshot",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Where OPL shows a kind.</summary>
    public static string Where(OplArtKind kind) => kind switch
    {
        OplArtKind.Cover => "The case in OPL's game list.",
        OplArtKind.Icon => "The disc beside the case.",
        OplArtKind.Background => "Behind" + TheInfoPage,
        _ => "On" + TheInfoPage,
    };

    /// <summary>What SHOW offers for a picture that is wider or higher than the artwork.</summary>
    public static string Show(PictureShow show, PictureShape shape) => show switch
    {
        PictureShow.Start => shape == PictureShape.Higher ? "Top" : "Left",
        PictureShow.Middle => "Middle",
        PictureShow.End => shape == PictureShape.Higher ? "Bottom" : "Right",
        _ => "All of it",
    };

    /// <summary>After a send, where OPL's own settings keep its artwork hidden.</summary>
    public const string CoverArtOff = "OPL shows no artwork yet: turn on Cover Art in its Display Settings.";

    /// <summary>Where the pictures of these kinds just sent, or with <paramref name="drive"/> copied, are to be seen; <paramref name="one"/> for a single one.</summary>
    public static string See(IReadOnlyCollection<OplArtKind> kinds, bool drive, bool one = false)
    {
        var them = one ? "it" : "them";
        return kinds.Count > 0 && !kinds.Any(IsInTheList) ? "See " + them + " on" + TheInfoPage
            : drive ? "OPL and NHDDL show " + them + " beside the game" + (one ? "." : "s.") : "Open the game list in OPL to see " + them + ".";
    }

    // OPL's list has the covers and the discs; Square on a game opens the page with its background and screenshots.
    private const string TheInfoPage = " the game's info page (Square) in OPL.";

    private static bool IsInTheList(OplArtKind kind) => kind is OplArtKind.Cover or OplArtKind.Icon;

    /// <summary>
    /// What stands under NOW for a game without a picture of the kind on this PC, while Loadout looks on the PS2 or drive (<paramref name="where"/>), and
    /// where it couldn't.
    /// </summary>
    public static string Looking(string where) => "Looking on " + where + "…";

    /// <summary>The same where it couldn't look: the PS2 is off, or busy.</summary>
    public static string NotLooked(string where) => "Couldn't look on " + where;

    /// <summary>What stands under NOW.</summary>
    /// <param name="where">The PS2 or drive, for one just found there.</param>
    public static string Now(CachedArtwork? artwork, string? where = null) => artwork is null ? "None yet" : artwork.IsOwn ? "Yours" : where is null ? "Downloaded" : "On " + where;

    /// <summary>NOW's picture for a screen reader: "Now: downloaded cover".</summary>
    public static string NowSpoken(CachedArtwork? artwork, OplArtKind kind, string? where = null) =>
        "Now: " + (artwork is null ? "no " + Lower(kind) + " yet" : artwork.IsOwn ? "your " + Lower(kind) : where is null ? "downloaded " + Lower(kind) : where + "'s " + Lower(kind));

    /// <summary>The same for a kind this PC has none of, while Loadout looks for it on <paramref name="where"/>, or where it couldn't.</summary>
    public static string NowSpoken(OplArtKind kind, string where, bool looks) => "Now: " + (looks ? "looking" : "couldn't look") + " for the " + Lower(kind) + " on " + where;

    /// <summary>NEW's picture for a screen reader: "New: My photo.jpg, middle shown".</summary>
    public static string NewSpoken(string? file, PictureShow show, PictureShape shape) =>
        "New: " + (file is null ? "none chosen yet" : file + (shape == PictureShape.Same ? string.Empty : ", " + Show(show, shape).ToLowerInvariant() + " shown"));

    public static string Problem(PictureProblem problem) => problem switch
    {
        PictureProblem.NotAPicture => "Windows can't read this as a picture. Save it as PNG or JPG first.",
        PictureProblem.CantOpen => "This picture can't be opened now. Try again, or copy it to another folder.",
        PictureProblem.Gone => "The picture isn't there any more. Choose it again.",
        PictureProblem.TooLarge => "This picture is too large for Loadout. Make it smaller first.",
        _ => string.Empty,
    };

    /// <summary>The reason told for a file the PS2's or Windows' own words are about, which the Logs page alone has.</summary>
    public const string NotWritten = "It couldn't be written there.";

    /// <summary>
    /// Why an own picture wasn't sent: the one that is on <paramref name="there"/>, and nowhere on this PC, couldn't be copied here before it goes. With
    /// <paramref name="why"/>, for the Logs page, or for a person where it is something they can do something about.
    /// </summary>
    public static string NotKeptFirst(string there, string why = "") => ("The picture " + there + " has couldn't be copied to this PC first, so it stays. " + why).TrimEnd();

    /// <summary>What the Logs page alone has of a miss: the PS2's or Windows' own <paramref name="words"/>.</summary>
    public static string ForLogs(OplArtKind kind, bool tookAway, bool copies, string words) =>
        "Your " + Lower(kind) + " wasn't " + (tookAway ? "taken away" : copies ? "copied" : "sent") + " there. " + words;

    /// <summary>The picture couldn't be kept on this PC, in <paramref name="folder"/>: the window stays open and says so.</summary>
    public static (string Headline, string Detail) NotKept(Exception why, string folder)
    {
        ArgumentNullException.ThrowIfNull(why);
        return ("Your picture wasn't kept", IsFull(why) ? NoRoomIn(folder) : why.Message);
    }

    /// <summary>"There's no room on C:.", for a folder on this PC.</summary>
    public static string NoRoomIn(string folder) => "There's no room on " + (Path.GetPathRoot(folder) is { Length: > 1 } root ? root.TrimEnd('\\') : "this PC") + ".";

    /// <summary>It couldn't be deleted on this PC.</summary>
    public static (string Headline, string Detail) NotTakenAway(Exception why)
    {
        ArgumentNullException.ThrowIfNull(why);
        return ("Your picture is still there", why.Message);
    }

    /// <summary>While one picture goes to the PS2, or to the drive, or is taken away there.</summary>
    public static string Working(OplArtKind kind, bool takesAway, string? drive) =>
        (takesAway ? "Taking your " + Lower(kind) + " away from " : (drive is null ? "Sending your " : "Copying your ") + Lower(kind) + " to ") + (drive ?? "the PS2");

    /// <summary>The picture is on the PS2, or with <paramref name="drive"/> on that drive.</summary>
    public static (string Headline, string Detail) Sent(OplArtKind kind, string game, string? drive) => drive is null
        ? (Name(kind) + " sent for " + game, IsInTheList(kind) ? "Open the game list in OPL to see it." : "See it on" + TheInfoPage)
        : (Name(kind) + " copied for " + game, "It's on " + drive + ".");

    // The Artwork page has no Connect: its games are Installed Games'.
    private const string Moved = "OPL switched to another partition since the games were read", OnGames = "Connect again on Installed Games.";

    /// <summary>
    /// The picture isn't on the PS2 (or the drive, by its name, with <paramref name="send"/> the button that copies there) yet: that first, then why, and
    /// that it is kept on this PC. <paramref name="message"/> is a reason in plain words, never a driver's; for <see cref="PictureMiss.OtherPs2"/> which PS2
    /// answers (<see cref="Bay.Ps2Texts.AnswersAt"/>).
    /// </summary>
    public static (string Headline, string Detail) Missed(OplArtKind kind, PictureMiss miss, string? drive, string send, string host, long bytes, string message)
    {
        var there = drive ?? "the PS2";
        const string Kept = " It's kept on this PC. ";
        return ("Your " + Lower(kind) + " isn't on " + there + " yet", miss switch
        {
            PictureMiss.NoAnswer => "The PS2 didn't answer." + Kept + send + " tries again.",
            PictureMiss.OtherPs2 => message + ", so it wasn't sent." + Kept + OnGames,
            PictureMiss.MaybeOtherPs2 => "Loadout can't tell whether the PS2 at " + host + " is the one this list is of, so it wasn't sent." + Kept + OnGames,
            PictureMiss.OplElsewhere => Moved + ", so it wasn't sent." + Kept + OnGames,
            PictureMiss.Cancelled => "You cancelled it." + Kept + send + " tries again.",
            PictureMiss.Gone => there + " isn't there any more." + Kept + send + " tries again once the drive is back.",
            PictureMiss.NoRoom => (drive is null ? "OPL's partition has" : "The drive has") + " no room for it (" + Kb(bytes) + ")." + Kept.TrimEnd(),
            PictureMiss.NotCopiedFirst => message + " Yours is kept on this PC. " + send + " tries again.",
            _ => message + Kept + send + " tries again.",
        });
    }

    /// <summary>
    /// The own picture is gone, here and on the PS2 or drive; <paramref name="downloaded"/> is true where the one beneath shows again, downloaded or found
    /// there. Where there is none, <paramref name="stillOn"/> names the PS2 or drive that has one all the same, which Loadout couldn't look at before.
    /// </summary>
    public static (string Headline, string Detail) TakenAway(OplArtKind kind, string game, bool downloaded, string? stillOn = null) => (
        "Your " + Lower(kind) + " is gone",
        downloaded ? game + " has the one Loadout had before."
            : stillOn is not null ? Capital(stillOn) + " has its own " + Lower(kind) + " still."
            : game + " has no " + Lower(kind) + " now. Download artwork looks for one.");

    /// <summary>
    /// Why nothing goes to a drive now, <paramref name="why"/> being "it is being ejected" or "its games are…", as a sentence: with <paramref name="drive"/>
    /// it begins with that name.
    /// </summary>
    public static string Held(string why, string? drive) =>
        (drive is null ? Capital(why) : why.StartsWith("its ", StringComparison.Ordinal) ? drive + "'s" + why[3..] : drive + why[2..]) + ".";

    /// <summary>The own picture is gone on this PC, and the PS2 (or the drive) has it still.</summary>
    public static (string Headline, string Detail) TakenAwayHereOnly(OplArtKind kind, bool downloaded, PictureMiss miss, string? drive, string send, string host, long bytes, string message)
    {
        var there = drive ?? "the PS2";
        var then = send + (downloaded ? " puts the one Loadout had there" : " takes it away there");
        return ("Your " + Lower(kind) + " is gone from this PC", miss switch
        {
            PictureMiss.NoAnswer => "The PS2 didn't answer. " + then + " once it's on.",
            PictureMiss.OtherPs2 => message + ", so nothing on it was changed. " + OnGames,
            PictureMiss.MaybeOtherPs2 => "Loadout can't tell whether the PS2 at " + host + " is the one this list is of, so nothing on it was changed. " + OnGames,
            PictureMiss.OplElsewhere => Moved + ", so nothing on the PS2 was changed. " + OnGames,
            PictureMiss.NoRoom => Capital(there) + " has it still: there is no room for the one Loadout had (" + Kb(bytes) + ").",
            PictureMiss.Gone => there + " isn't there any more. " + then + " once it's back.",
            PictureMiss.Cancelled => Capital(there) + " has it still. " + then + ".",
            _ => Capital(there) + " has it still. " + (message.Length > 0 ? message : then + "."),
        });
    }

    /// <summary>Before a send that replaces what is there: how many go, and what of them can't be had back.</summary>
    public static (string Title, string Body, string Confirm) Replace(int count, string? drive)
    {
        var one = count == 1;
        return (
            "Replace " + (one ? "1 picture" : count.ToString("N0", CultureInfo.InvariantCulture) + " pictures") + " on " + (drive ?? "the PS2") + "?",
            (one ? "It's replaced by the one on this PC. " : "They're replaced by the ones on this PC. ")
            + "Pictures put there by hand" + (drive is null ? ", as on the Files tab," : string.Empty) + " are lost. Your own pictures from here stay.",
            one ? "_Replace it" : "_Replace them");
    }

    /// <summary>True for a write that failed as the disk is full.</summary>
    public static bool IsFull(Exception why) => why is IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) };

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static string Lower(OplArtKind kind) => Name(kind).ToLowerInvariant();

    private static string Kb(long bytes) => CardTexts.Kb((int)((bytes + 1023) / 1024));
}
