using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>Keep a backup…'s plan (fix round 7b's group E): which of a save's backups stays for good.</summary>
public static partial class CardActions
{
    /// <summary>
    /// Why Keep a backup… is off for a save's backups, those of one card (<see cref="SaveBackups.Of"/>): they are from a card
    /// Loadout doesn't know, whose backups it never deletes by itself; or none but the oldest, always kept, or ones of a save
    /// known to be incomplete. Null while one can be kept for good, or is.
    /// </summary>
    public static string? KeepOff(IReadOnlyList<SaveBackupRecord> backups, CardSource source)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(source);
        return source.Kind == CardSourceKind.Unknown ? CardTexts.KeepUnknownCard
            : backups.Any(backup => KeepReason(backup) is null) ? null
            : backups.Any(backup => backup.IsFirst) ? CardTexts.KeepOldest
            : backups.Any(backup => backup.Incomplete) ? CardTexts.KeepIncomplete
            : CardTexts.BackupChanged;
    }

    /// <summary>
    /// Keep a backup…'s plan for the save of <paramref name="folder"/> backed up from <paramref name="source"/>, named
    /// <paramref name="title"/>: Restore…'s picker over its backups, newest first and its first last, each ending with its
    /// state (" · the oldest, always kept", " · kept for good", " · may be incomplete"); "_Keep it" for one that can be kept,
    /// "_Stop keeping it" for one kept now, and off, with why, for the oldest, for one that may be incomplete and for one whose
    /// file changed since. The default is the newest that can be kept, else one kept now. Refused (<see cref="KeepPlan.Refusal"/>)
    /// with <see cref="KeepOff"/>'s reason, or when it has no backup any more.
    /// </summary>
    public static KeepPlan PlanKeep(SaveBackups backups, string folder, CardSource source, string title)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(title);
        var list = backups.Versions(folder, source, keptFirst: true);
        if ((list.Count == 0 ? CardTexts.BackupChanged : KeepOff(list, source)) is { } refusal)
        {
            return new KeepPlan(CardTexts.Refused(CardTexts.KeepTitle(title).TrimEnd('?'), refusal), list, _ => null, refusal);
        }

        var reasons = list.Select(KeepReason).ToList();
        CardView Show(int option, bool box)
        {
            var index = Math.Clamp(option, 0, list.Count - 1);
            var stops = list[index] is { Kept: true, IsFirst: false };
            return new CardView(
                [],
                reasons[index] ?? (stops ? CardTexts.StopKeepingNote : string.Empty),
                false,
                reasons[index] is null,
                stops ? CardTexts.StopKeepingConfirm : CardTexts.KeepConfirm,
                null,
                null,
                CardQuestionKind.Question,
                false);
        }

        // The newest that isn't kept yet, as it is what is asked for; else one kept now.
        var first = Enumerable.Range(0, list.Count).FirstOrDefault(index => reasons[index] is null && !list[index].Kept, reasons.IndexOf(null));
        var shown = Show(first, false);
        var question = CardTexts.KeepQuestion(title) with
        {
            Confirm = shown.Confirm,
            Note = shown.Note,
            Picker = new CardPicker(CardTexts.BackupPicker, BackupOptions(list, (backup, _, alike) => CardTexts.KeepOption(backup, alike)), [.. list.Select(_ => true)], first),
            Show = Show,
        };
        return new KeepPlan(question, list, option => option >= 0 && option < list.Count && reasons[option] is null ? new KeepBackupChoice(list[option], title, !list[option].Kept) : null);
    }

    // Why a backup can't be kept for good, nor stopped: the oldest is always kept; one known to be incomplete never is, nor one
    // whose file changed since; null for one that can, and one kept now.
    private static string? KeepReason(SaveBackupRecord backup) =>
        backup.IsFirst ? CardTexts.KeepOldest
        : backup.Kept ? null
        : backup.Incomplete ? CardTexts.KeepIncomplete
        : !backup.Usable ? CardTexts.BackupChanged
        : null;
}
