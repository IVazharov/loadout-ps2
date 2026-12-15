using System.Globalization;
using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// Appendix B's texts of the backups the card jobs don't make themselves: Give memory cards…'s and an install's of the cards
/// they replace, and the automatic backups with their Settings rows.
/// </summary>
public static partial class CardTexts
{
    /// <summary>The line Give memory cards…'s question adds when it replaces cards, what is kept first (the UX review's UX-037).</summary>
    public const string GiveCardsReplaceLine = "The saves on the cards it replaces are backed up to this PC first (PS2 Setup's Memory cards lists them).";

    /// <summary>
    /// The body of an install's question before it replaces cards with empty ones: what is kept, then what the games get
    /// (the UX review's UX-037).
    /// </summary>
    public static string ReplaceWithEmptyBody(int cards) => GiveCardsReplaceLine + (cards == 1 ? " Then the game gets an empty card." : " Then each game gets an empty card.");

    /// <summary>Settings' row of the saves folder.</summary>
    public const string SavesBackupsRow = "Saves backups";

    /// <summary>The note under Settings' "Saves backups".</summary>
    public const string SavesBackupsNote = "Where Loadout keeps backups of memory card saves: the newest 5 and the first of each save, those you keep for good, and whole cards until you delete them.";

    /// <summary>The AutomationProperties name of "Saves backups"' Change….</summary>
    public const string ChangeSavesFolderName = "Change the saves backups folder";

    /// <summary>The title of the folder dialog "Saves backups"' Change… opens.</summary>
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
    /// "Before Give memory cards… replaces it."; an install's, "Before the install replaces it." (Task 10b's words).
    /// </summary>
    public static CardNews ReplacedCardBusy(string card, bool install) =>
        new(CardNewsKind.Busy, "Backing up " + card, install ? "Before the install replaces it." : "Before Give memory cards… replaces it.");

    /// <summary>
    /// The automatic backups' question, asked once per PS2 (Kind Question; "_Back up at each Connect" the default, Esc "_Don't
    /// back up"), naming the saves folder.
    /// </summary>
    public static CardQuestion AutoBackupQuestion(string folderShown) => new(
        "Back up this PS2's saves at each Connect?",
        "Each time Loadout connects to this PS2, it copies the saves that are new or changed since their last backup to this PC, from its memory cards and OPL's game cards on its hard disk. It only reads them. The newest 5 backups of each save, its first, and those you keep for good, are kept in "
            + folderShown + ". The first time can take a few minutes; Loadout works as usual meanwhile. Settings can change this later.",
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: false,
        "_Back up at each Connect",
        "_Don't back up");

    /// <summary>
    /// The automatic backup's busy line: "Backing up the PS2's saves · 3 of 12" / "New and changed saves, from memory card 1.
    /// Loadout only reads the cards.", the rail's "Backing up saves · 3 of 12".
    /// </summary>
    public static CardNews AutoBackupBusy(string card, int done, int of) =>
        new(CardNewsKind.Busy, "Backing up the PS2's saves · " + Of(done, of), "New and changed saves, from " + card + ". Loadout only reads the cards.")
        {
            RailLine = "Backing up saves · " + Of(done, of),
        };

    /// <summary>
    /// The automatic backup done: Ok "The PS2's saves are backed up" / "3 new or changed, today at 14:05. Backups on this PC has
    /// them."; with none copied, "Nothing new or changed since 20 Nov 2026." by its last run (one, and no last run, for the UX
    /// review). With saves known to be incomplete backed up apart (<paramref name="keptApart"/>, the review of task 18's fix
    /// round 7a's I1), it never says all are backed up: Info "1 save may be incomplete, so it's kept apart" / "The others are
    /// backed up. Nothing new or changed since 20 Nov 2026." ("The others are backed up." only when there are others; wording
    /// for the UX review).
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
    /// counts with the others, then "The others are." when others are (a card's sentence for the UX review), and last, once,
    /// the saves known to be incomplete backed up apart, "1 save may be incomplete, so it's kept apart." (I1).
    /// </summary>
    public static CardNews AutoBackupNotAll(IReadOnlyList<(string Title, string Card, string Message)> failed, IReadOnlyList<string> cardsNotRead, int saves, bool othersDone, int keptApart = 0)
    {
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(cardsNotRead);
        var news = NotBackedUp(failed, cardsNotRead, saves, othersDone);
        return keptApart > 0 ? news with { Detail = news.Detail + " " + KeptApartCount(keptApart) + "." } : news;
    }

    /// <summary>
    /// The review of task 18's fix round 7a's I1: saves known to be incomplete, backed up marked so, apart from their whole
    /// backups, as the automatic backup counts them: "1 save may be incomplete, so it's kept apart", "2 saves may be
    /// incomplete, so they're kept apart" (wording for the UX review).
    /// </summary>
    public static string KeptApartCount(int count) =>
        Saves(count) + (count == 1 ? " may be incomplete, so it's kept apart" : " may be incomplete, so they're kept apart");

    /// <summary>
    /// The review of task 18's fix round 7a's I1: saves known to be incomplete that Back up backed up marked so, apart from
    /// their whole backups, named: "KINGDOM HEARTS II may be incomplete, so it's kept apart.", "… and … may be incomplete, so
    /// they're kept apart."; of the only save backed up, "It may be incomplete, so it's kept apart." (wording for the UX review).
    /// </summary>
    public static string KeptApart(IReadOnlyList<string> titles, bool alone)
    {
        ArgumentNullException.ThrowIfNull(titles);
        return alone ? "It may be incomplete, so it's kept apart."
            : Join(titles) + (titles.Count == 1 ? " may be incomplete, so it's kept apart." : " may be incomplete, so they're kept apart.");
    }

    /// <summary>
    /// The automatic backup that gave way to a page: "Backing up the PS2's saves waits" / "Loadout Bay is installing games; …",
    /// naming what took Loadout Bay (<paramref name="to"/>, null when it isn't known), as news that only says it waits, with no
    /// success mark (the UX review's UX-055 and UX-070).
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
            BayUse.Setup or BayUse.CardJob or BayUse.CardContents or BayUse.PutRight => "PS2 Setup is using Loadout Bay",
            _ => "Another page is using Loadout Bay",
        } + "; the saves are backed up when it's done.");

    /// <summary>
    /// The automatic backup stopped before it was through, by PS2 Setup's Cancel or otherwise: Warn "Backing up the PS2's
    /// saves stopped" / "The saves not backed up yet are copied at the next Connect." (for the UX review).
    /// </summary>
    public static CardNews AutoBackupStopped() =>
        new(CardNewsKind.Warn, "Backing up the PS2's saves stopped", "The saves not backed up yet are copied at the next Connect.");

    /// <summary>
    /// The automatic backup's warning or error after the news PS2 Setup's status keeps (the fix 6 review's M2): that news'
    /// detail, then "Automatic backup: the PS2's saves weren't all backed up." (for the UX review); the rail and the log keep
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
    /// next Connect backs up the rest.", <paramref name="why"/> Loadout Bay's message or <see cref="AnotherPs2At"/> (for the
    /// UX review).
    /// </summary>
    public static CardNews AutoBackupCut(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new(CardNewsKind.Warn, "The PS2's saves weren't all backed up", Bare(why) + ". The next Connect backs up the rest.");
    }

    /// <summary>Why a run that went on stopped: "Another PS2 answers at 192.168.77.2 now" (for the UX review).</summary>
    public static string AnotherPs2At(string host) => "Another PS2 answers at " + host + " now";

    /// <summary>
    /// The log's line when the automatic backup couldn't read the PS2 before it copied anything: "The automatic backup of the
    /// PS2's saves didn't run: &lt;message&gt;. The next Connect tries again." (for the UX review).
    /// </summary>
    public static string AutoBackupDidntRun(string message) =>
        "The automatic backup of the PS2's saves didn't run: " + Bare(message ?? string.Empty) + ". The next Connect tries again.";

    /// <summary>PS2 Setup's Cancel's tooltip while it stops the automatic backup (for the UX review).</summary>
    public const string AutoBackupCancelTip = "Stops backing up the PS2's saves; those not backed up yet are copied at the next Connect.";

    /// <summary>The log's line for the answer "_Back up at each Connect" (for the UX review).</summary>
    public const string AutoBackupOn = "Loadout backs up this PS2's saves at each Connect.";

    /// <summary>The log's line for the answer "_Don't back up", or Esc (for the UX review).</summary>
    public const string AutoBackupOff = "Loadout doesn't back up this PS2's saves at Connect; Settings can change that.";

    /// <summary>The note under Settings' "Saves backups" while they move: "Moving the saves backups to the new folder… 40%" (for the UX review).</summary>
    public static string MovingBackups(int percent) =>
        "Moving the saves backups to the new folder… " + Math.Clamp(percent, 0, 100).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The message when the saves backups can't move to the folder chosen, as it is in the saves folder or holds it (Kind
    /// Error, OK alone): "The saves backups can't move there" / "&lt;reason&gt;. Choose another folder." (for the UX review).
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
    /// The message when the saves backups couldn't all be moved (Kind Error, OK alone): "Not all saves backups were moved" /
    /// "&lt;message&gt;. Loadout still keeps them in &lt;folder&gt;; choose the new folder again to move the rest." (for the UX
    /// review).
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
    /// &lt;folder&gt;. …" (that and one save's form for the UX review).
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
    public static string AutoBackupFor(string? host) => host is null ? "Loadout asks the first time it connects to a PS2." : "For the PS2 at " + host + ".";
}
