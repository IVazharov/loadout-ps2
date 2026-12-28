using System.Globalization;
using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// the design's texts of the backups the card jobs don't make themselves: Give memory cards…'s and an install's of the cards
/// they replace, and the automatic backups with their Settings rows.
/// </summary>
public static partial class CardTexts
{
    /// <summary>The line Give memory cards…'s question adds when it replaces cards, what is kept first.</summary>
    public const string GiveCardsReplaceLine = "The saves on the cards it replaces are backed up to this PC first (PS2 Setup's Memory cards lists them).";

    /// <summary>
    /// The body of an install's question before it replaces cards with empty ones: what is kept, then what the games get.
    /// </summary>
    public static string ReplaceWithEmptyBody(int cards) => GiveCardsReplaceLine + (cards == 1 ? " Then the game gets an empty card." : " Then each game gets an empty card.");

    /// <summary>Settings' row of the folder of the saves' backups, under the line that says what the rows are.</summary>
    public const string SavesBackupsRow = "Saves";

    /// <summary>What that folder keeps, and for how long: the row's tooltip, and its Change…'s.</summary>
    public const string SavesBackupsTip = "Loadout keeps the newest 5 backups of each save, its first, and those you keep for good. Whole cards stay until you delete them.";

    /// <summary>The AutomationProperties name of that row's Change….</summary>
    public const string ChangeSavesFolderName = "Change the saves backups folder";

    /// <summary>The title of the folder dialog it opens.</summary>
    public const string SavesFolderDialogTitle = "Choose where Loadout keeps saves";

    /// <summary>Settings' row of the automatic backups.</summary>
    public const string AutoBackupsRow = "Automatic backups";

    /// <summary>The CheckBox of Settings' "Automatic backups".</summary>
    public const string AutoBackupBox = "Back up the PS2's saves at each Connect";

    /// <summary>The InfoTip of Settings' "Automatic backups".</summary>
    public const string AutoBackupInfo =
        "Loadout backs up a save when it's new or has changed since its last backup, from the PS2's memory cards and OPL's game cards on its hard disk, and keeps the newest 5 backups of each, its first, and those you keep for good. It only reads the cards, and it waits while you install games or change the PS2.";

    /// <summary>
    /// The busy line while a card Give memory cards… replaces is backed up: "Backing up OPL's card for Kingdom Hearts II" /
    /// "Before Give memory cards… replaces it."; an install's, "Before the install replaces it.".
    /// </summary>
    public static CardNews ReplacedCardBusy(string card, bool install) =>
        new(CardNewsKind.Busy, "Backing up " + card, install ? "Before the install replaces it." : "Before Give memory cards… replaces it.");

    /// <summary>
    /// The automatic backups' question, asked once per PS2 (Kind Question; "_Back up at each Connect" the default, Esc "_Don't
    /// back up"). Where they are kept, and how many, is in Settings (<see cref="AutoBackupInfo"/>).
    /// </summary>
    public static CardQuestion AutoBackupQuestion() => new(
        "Back up this PS2's saves at each Connect?",
        "Loadout copies new and changed saves from this PS2 to this PC each time it connects. It only reads the PS2. The first time can take a few minutes. Settings can change this later.",
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: false,
        "_Back up at each Connect",
        "_Don't back up");

    /// <summary>
    /// The automatic backup's busy line: "Backing up the PS2's saves · 3 of 12" / "New and changed saves, from memory card 1.
    /// Loadout only reads the cards.", the rail's "Backing up 3 of 12".
    /// </summary>
    public static CardNews AutoBackupBusy(string card, int done, int of) =>
        new(CardNewsKind.Busy, "Backing up the PS2's saves · " + Of(done, of), "New and changed saves, from " + card + ". Loadout only reads the cards.")
        {
            RailLine = "Backing up " + Of(done, of),
        };

    /// <summary>
    /// The automatic backup done: Ok "The PS2's saves are backed up" / "3 new or changed, today at 14:05. Backups on this PC has
    /// them."; with none copied, "Nothing new or changed since 20 Nov 2026." by its last run.
    /// With saves known to be incomplete backed up apart (<paramref name="keptApart"/>),
    /// it never says all are backed up: Info "1 save may be incomplete, so Restore… won't use its backup" / "The others are
    /// backed up. Nothing new or changed since 20 Nov 2026." ("The others are backed up." only when there are others).
    /// </summary>
    public static CardNews AutoBackedUp(int copied, DateTimeOffset at, DateTimeOffset? since, int keptApart = 0, bool others = true)
    {
        var detail = copied > 0
            ? Count(copied) + " new or changed, today at " + at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) + ". Backups on this PC has " + (copied == 1 ? "it." : "them.")
            : since is { } last ? "Nothing new or changed since " + Day(last) + "."
            : "Nothing new or changed.";
        return keptApart > 0
            ? new(CardNewsKind.Info, KeptApartCount(keptApart), (others ? "The others are backed up. " : string.Empty) + detail)
            : new(CardNewsKind.Ok, "The PS2's saves are backed up", detail);
    }

    /// <summary>
    /// The automatic backup's end when saves couldn't be backed up: Warn "4 saves couldn't be backed up" / each save that
    /// failed as <see cref="SavesNotBackedUp"/> tells it, then each card that couldn't be read once, "Loadout couldn't read
    /// memory card 1: &lt;message&gt;." (<see cref="CardNotRead"/>), whose saves it didn't reach <paramref name="saves"/>
    /// counts with the others, then "The others are." when others are, and last, once,
    /// the saves known to be incomplete backed up apart, "1 save may be incomplete, so Restore… won't use its backup." (I1).
    /// </summary>
    public static CardNews AutoBackupNotAll(IReadOnlyList<(string Title, string Card, string Message)> failed, IReadOnlyList<string> cardsNotRead, int saves, bool othersDone, int keptApart = 0)
    {
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(cardsNotRead);
        var news = NotBackedUp(failed, cardsNotRead, saves, othersDone);
        return keptApart > 0 ? news with { Detail = news.Detail + " " + KeptApartCount(keptApart) + "." } : news;
    }

    /// <summary>
    /// Saves known to be incomplete, backed up marked so, apart from their whole
    /// backups, as the automatic backup counts them: "1 save may be incomplete, so Restore… won't use its backup", "2 saves may be
    /// incomplete, so Restore… won't use their backups": what that means for the user, never "kept apart".
    /// </summary>
    public static string KeptApartCount(int count) =>
        Saves(count) + " may be incomplete, so Restore… won't use " + (count == 1 ? "its backup" : "their backups");

    /// <summary>
    /// Saves known to be incomplete that Back up backed up marked so, apart from
    /// their whole backups, named, with what can use such a backup and what never does: "KINGDOM HEARTS II may be incomplete, so
    /// Restore… and Copy to… won't use its backup, but Export… can.", "… and … may be incomplete, so … their backups …"; of the only
    /// save backed up, "It may be incomplete, so …".
    /// </summary>
    public static string KeptApart(IReadOnlyList<string> titles, bool alone)
    {
        ArgumentNullException.ThrowIfNull(titles);
        return (alone ? "It" : Join(titles)) + " may be incomplete, so Restore… and Copy to… won't use " + (alone || titles.Count == 1 ? "its backup" : "their backups") + ", but Export… can.";
    }

    /// <summary>
    /// The automatic backup that gave way to a page: "Backing up the PS2's saves waits" / "Loadout Bay is installing games; …",
    /// naming what took Loadout Bay (<paramref name="to"/>, null when it isn't known), as news that only says it waits, with no
    /// success mark.
    /// </summary>
    public static CardNews AutoBackupGaveWay(BayUse? to) => new(
        CardNewsKind.Info,
        "Backing up the PS2's saves waits",
        to switch
        {
            BayUse.Install => "Loadout Bay is installing games",
            BayUse.InstalledGames => "Installed Games is using Loadout Bay",
            BayUse.Apps => "The Apps page is using Loadout Bay",
            BayUse.Artwork => "Artwork is using Loadout Bay",
            BayUse.Setup or BayUse.CardJob or BayUse.CardContents or BayUse.PutRight or BayUse.Files or BayUse.FilesJob => "PS2 Setup is using Loadout Bay",
            BayUse.OplMove => "Loadout is changing OPL's partition",
            BayUse.OplRemoval => "Loadout is removing OPL's old partition",
            _ => "Another page is using Loadout Bay",
        } + "; the saves are backed up when it's done.");

    /// <summary>
    /// The automatic backup stopped before it was through, by PS2 Setup's Cancel or otherwise: Warn "Backing up the PS2's
    /// saves stopped" / "The saves not backed up yet are copied at the next Connect.".
    /// </summary>
    public static CardNews AutoBackupStopped() =>
        new(CardNewsKind.Warn, "Backing up the PS2's saves stopped", "The saves not backed up yet are copied at the next Connect.");

    /// <summary>
    /// The automatic backup's warning or error after the news PS2 Setup's status keeps: that news'
    /// detail, then "Automatic backup: the PS2's saves weren't all backed up."; the rail and the log keep
    /// the backup's detail.
    /// </summary>
    public static string AfterKeptNews(string keptDetail, string backupHeadline)
    {
        ArgumentNullException.ThrowIfNull(keptDetail);
        ArgumentNullException.ThrowIfNull(backupHeadline);
        var headline = backupHeadline.Length > 1 && char.IsUpper(backupHeadline[0]) && char.IsLower(backupHeadline[1])
            ? char.ToLowerInvariant(backupHeadline[0]) + backupHeadline[1..]
            : backupHeadline;
        var said = "Automatic backup: " + headline + ".";
        return string.IsNullOrWhiteSpace(keptDetail) ? said : keptDetail.TrimEnd() + " " + said;
    }

    /// <summary>
    /// The automatic backup cut short by the PS2 as it went on: Warn "The PS2's saves weren't all backed up" / "&lt;why&gt;. The
    /// next Connect backs up the rest.", <paramref name="why"/> Loadout Bay's message or <see cref="Bay.Ps2Texts.AnswersAt"/>.
    /// </summary>
    public static CardNews AutoBackupCut(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new(CardNewsKind.Warn, "The PS2's saves weren't all backed up", Bare(why) + ". The next Connect backs up the rest.");
    }

    /// <summary>
    /// The log's line when the automatic backup couldn't read the PS2 before it copied anything: "The automatic backup of the
    /// PS2's saves didn't run: &lt;message&gt;. The next Connect tries again.".
    /// </summary>
    public static string AutoBackupDidntRun(string message) =>
        "The automatic backup of the PS2's saves didn't run: " + Bare(message ?? string.Empty) + ". The next Connect tries again.";

    /// <summary>PS2 Setup's Cancel's tooltip while it stops the automatic backup.</summary>
    public const string AutoBackupCancelTip = "Stops backing up the PS2's saves; those not backed up yet are copied at the next Connect.";

    /// <summary>The log's line for the answer "_Back up at each Connect".</summary>
    public const string AutoBackupOn = "Loadout backs up this PS2's saves at each Connect.";

    /// <summary>The log's line for the answer "_Don't back up", or Esc.</summary>
    public const string AutoBackupOff = "Loadout doesn't back up this PS2's saves at Connect; Settings can change that.";

    /// <summary>The note under Settings' "Saves" while the backups move: "Moving the saves backups to the new folder… 40%".</summary>
    public static string MovingBackups(int percent) =>
        "Moving the saves backups to the new folder… " + Math.Clamp(percent, 0, 100).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The message when the saves backups can't move to the folder chosen, as it is in the saves folder or holds it (Kind
    /// Error, OK alone): "The saves backups can't move there" / "&lt;reason&gt;. Choose another folder.".
    /// </summary>
    public static CardQuestion MoveBackupsRefused(string reason) => new(
        "The saves backups can't move there",
        Bare(reason ?? string.Empty) + ". Choose another folder.",
        CardQuestionKind.Error,
        Destructive: false,
        CancelIsDefault: true,
        string.Empty,
        Ok);

    /// <summary>
    /// The message when a drive the saves backups are on, or would go to, is being prepared or ejected (Kind Warn, OK alone): "The saves
    /// backups can't move now" / "The drive is busy: it is being prepared for the PS2. Nothing was moved; …".
    /// </summary>
    public static CardQuestion MoveBackupsLater(string held) => new(
        "The saves backups can't move now",
        "The drive is busy: " + held + ". Nothing was moved; choose the folder again once that is over.",
        CardQuestionKind.Warn,
        Destructive: false,
        CancelIsDefault: true,
        string.Empty,
        Ok);

    /// <summary>
    /// A card job's news when the saves backups' drive, or the drive of a card it changes, is being prepared or ejected: "Nothing was
    /// changed" / "A drive it writes to is busy: it is being prepared for the PS2."
    /// </summary>
    public static CardNews NothingChangedDriveBusy(string held) => new(CardNewsKind.Warn, "Nothing was changed", "A drive it writes to is busy: " + held + ".");

    /// <summary>Why no backup can be kept while the saves folder's drive is being prepared or ejected: "The drive of the saves backups is busy: it is being prepared for the PS2."</summary>
    public static string SavesDriveBusy(string held) => "The drive of the saves backups is busy: " + held + ".";

    /// <summary>Why an install that was to replace memory cards doesn't begin then: their backups would go with the drive.</summary>
    public static string ReplaceDriveBusy(string held) =>
        "Loadout backs up a memory card on this PC before it replaces it, and the drive of those backups is busy: " + held + ". No game was copied, and no card was changed.";

    /// <summary>
    /// The message when the saves backups couldn't all be moved (Kind Error, OK alone): "Not all saves backups were moved" /
    /// "&lt;message&gt;. Loadout still keeps them in &lt;folder&gt;; choose the new folder again to move the rest.".
    /// </summary>
    public static CardQuestion MoveBackupsFailed(string message, string folder) => new(
        "Not all saves backups were moved",
        Bare(message ?? string.Empty) + ". Loadout still keeps them in " + folder + "; choose the new folder again to move the rest.",
        CardQuestionKind.Error,
        Destructive: false,
        CancelIsDefault: true,
        string.Empty,
        Ok);

    /// <summary>
    /// The question before the saves backups move to a new folder: "Move the saves backups?" / "34 saves (12.4 MB) are backed up
    /// in &lt;folder&gt;. …", the folder as Settings shows it; with whole cards alone, "Whole-card backups (8.0 MB) are kept in
    /// &lt;folder&gt;. …".
    /// </summary>
    public static CardQuestion MoveBackupsQuestion(int saves, long bytes, string folder) => new(
        "Move the saves backups?",
        (saves == 0 ? "Whole-card backups (" + Mb(bytes) + ") are kept in "
            : Saves(saves) + " (" + Mb(bytes) + (saves == 1 ? ") is backed up in " : ") are backed up in ")) + folder
            + ". Loadout moves them to the new folder, so Backups on this PC and Restore… keep working.",
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: false,
        "_Move them",
        Cancel);

    /// <summary>
    /// The note under Settings' "Automatic backups": "For the PS2 at 192.168.77.2.", or before Loadout has met one, "Loadout asks
    /// the first time it connects to a PS2.".
    /// </summary>
    public static string AutoBackupForNamed(string name) => "For " + name + ".";

    /// <summary>The same for one PS2 alone, by its address.</summary>
    public static string AutoBackupFor(string? host) => host is null ? "Loadout asks the first time it connects to a PS2." : "For the PS2 at " + host + ".";
}
