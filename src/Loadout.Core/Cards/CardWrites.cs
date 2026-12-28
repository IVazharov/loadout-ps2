namespace Loadout.Cards;

/// <summary>
/// Where on this PC a card job writes, by what was chosen: the drives there must stay in while it runs, and it doesn't begin on one that
/// is being erased or ejected. A card or a backup it only reads is none of them.
/// </summary>
public static class CardWrites
{
    /// <summary>The files and folders <paramref name="choice"/>'s job writes; <paramref name="savesFolder"/> among them only where it keeps or deletes a backup.</summary>
    public static IReadOnlyList<string> Of(CardChoice choice, string savesFolder)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(savesFolder);
        var places = new List<string>();
        if (InSavesFolder(choice))
        {
            places.Add(savesFolder);
        }

        if (choice is ExportChoice export)
        {
            places.Add(export.To.Path);
        }

        places.AddRange(Cards(choice).Select(card => FileOf(card.Card)).OfType<string>());
        return places;
    }

    /// <summary>
    /// The key (<see cref="CardSource.Key"/>) of the card a job writes where that is a file or folder of this PC: the tab's own reads of this
    /// PC's cards may have it open, so the job waits for them. Null for a card in the PS2, and for none.
    /// </summary>
    public static string? CardHere(ICard? card) => card is not null && FileOf(card) is not null ? card.Source.Key : null;

    // The cards it changes. OPL's on the PS2's hard disk that it deletes or puts back are on no drive of this PC.
    private static IEnumerable<CardTarget> Cards(CardChoice choice) => choice switch
    {
        CopyChoice { DeleteAfter: true, From.Card: { } from } move => [move.To, from],
        CopyChoice copy => [copy.To],
        AddChoice add => [add.To],
        DeleteChoice delete => [delete.On],
        RestoreChoice restore => [restore.Card],
        PutBackChoice back => [back.Card],
        FormatChoice format => [format.Card],
        _ => [],
    };

    // Whether it backs up what it deletes or replaces, or deletes backups. A kind that isn't named here is taken for one that does.
    private static bool InSavesFolder(CardChoice choice) => choice switch
    {
        ExportChoice or KeepBackupChoice or LeaveRecordChoice or PutCardBackChoice => false,
        CopyChoice copy => copy.DeleteAfter || Replaces(copy.To, copy.Saves.Select(save => save.Folder)),
        AddChoice add => Replaces(add.To, add.Saves.Select(save => save.Folder)),
        RestoreChoice restore => Replaces(restore.Card, [restore.Backup.Folder]),
        PutBackChoice back => Replaces(back.Card, back.Backups.Select(backup => backup.Folder)),
        DeleteCardChoice card => !card.Empty,
        AbandonChoice abandon => abandon.Backup == AbandonBackup.Kept,
        _ => true,
    };

    private static bool Replaces(CardTarget card, IEnumerable<string> folders) =>
        folders.Any(folder => card.Read.Saves.Any(there => string.Equals(there.Folder, folder, StringComparison.OrdinalIgnoreCase)));

    // The file or folder of this PC a card is; null for one in the PS2.
    private static string? FileOf(ICard card) => card.Itself switch
    {
        DriveCard drive => drive.FilePath,
        { Kind: CardKind.Pcsx2File or CardKind.Pcsx2Folder } pcsx2 => pcsx2.Source.Key,
        _ => null,
    };
}
