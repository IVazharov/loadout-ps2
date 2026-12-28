using Loadout.Persistence;

namespace Loadout.Cards;

public class DeletedSavesTests
{
    // Until the card is read again its list is made of the read from before the delete, which has the save still.
    [Fact]
    public void ASaveJustDeletedIsLeftOutOfTheReadFromBefore()
    {
        var (deleted, before, after) = (new DeletedSaves(), new object(), new object());
        var rows = Rows("BASLUS-20001A", "BASLUS-20002B", "BASLUS-20003C");
        Assert.Same(rows, deleted.Left(before, rows));

        deleted.Took(before, ["BASLUS-20002B"]);
        Assert.Equal(["BASLUS-20001A", "BASLUS-20003C"], deleted.Left(before, rows).Select(row => row.Folder));
        deleted.Took(before, ["BASLUS-20001A"]);
        Assert.Equal(["BASLUS-20003C"], deleted.Left(before, rows).Select(row => row.Folder));

        // Another read says itself what is there, as where the game saved anew since; another card's is its own.
        Assert.Same(rows, deleted.Left(after, rows));

        // Put back before the card is read again: it is listed again.
        deleted.PutOn(after, ["BASLUS-20002B"]);
        Assert.Single(deleted.Left(before, rows));
        deleted.PutOn(before, ["BASLUS-20002B"]);
        Assert.Equal(["BASLUS-20002B", "BASLUS-20003C"], deleted.Left(before, rows).Select(row => row.Folder));

        // A card that wasn't read lists nothing.
        deleted.Took(null, ["BASLUS-20003C"]);
        deleted.PutOn(null, ["BASLUS-20003C"]);
    }

    // The same save of two cards has two rows on Backups on this PC: only the one deleted goes.
    [Fact]
    public void OfTwoCardsBackupsOfASaveOnlyTheOneDeletedGoes()
    {
        var deleted = new DeletedSaves();
        IReadOnlyList<BackedUpSave> saves = [Backed(CardSource.OfSlot("key", 0)), Backed(CardSource.OfSlot("key", 1))];
        var rows = SaveList.OfBackups(saves);
        deleted.Took(saves, [rows[0].Key]);
        Assert.Equal([rows[1].Key], deleted.Left(saves, rows).Select(row => row.Key));
    }

    private static BackedUpSave Backed(CardSource source) => new(
        "BASLUS-20001A",
        "One",
        source,
        new SaveBackupRecord(@"C:\PS2 Saves\One\1.psu", "BASLUS-20001A", "One", null, "hash", Saved, new DateTimeOffset(Saved, TimeSpan.Zero), source, 1024, 1, 2048, IsFirst: true, Usable: true),
        1);

    private static readonly DateTime Saved = new(2026, 12, 26, 3, 0, 0, DateTimeKind.Unspecified);

    private static IReadOnlyList<SaveListRow> Rows(params string[] folders) => SaveList.OfCard(
        new CardRead(CardState.Ready, 1000, 8000, [.. folders.Select(folder => new SaveRow(folder, null, 1, Saved, [], null))], null, null, null), CardKind.OplOnDrive, _ => null);
}
