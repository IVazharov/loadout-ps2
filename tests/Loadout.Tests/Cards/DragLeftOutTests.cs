using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// What a drag out of the list left out: the saves selected that gave no file, by the rows and the files the
/// real <see cref="SaveDrag"/> made, with why, and the words for it.
/// </summary>
public sealed class DragLeftOutTests : IDisposable
{
    private const string Kh2Folder = "BASLUS-21005KH2S00";
    private const string FfxFolder = "BASLUS-20312FFX001";
    private const string Homebrew = "MYSAVE";

    private static readonly DateTime Nov27 = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local).ToUniversalTime();

    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");
    private static readonly CardSource Mcd002 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd002.ps2", "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-leftout-").FullName;
    private readonly SaveBackups _backups;
    private readonly SaveDrag _drag;

    public DragLeftOutTests()
    {
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _backups = new SaveBackups(store, new CardJobs(store, Path.Combine(_root, "data")), () => Path.Combine(_root, "PS2 Saves"), _ => null, TimeProvider.System);
        _drag = new SaveDrag(Path.Combine(_root, "loadout-drag"), _backups, TimeProvider.System);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task ASaveKnownToBeIncompleteAndOneThatDoesntReadWholeAreNamedWithWhy()
    {
        var part = Save(FfxFolder, "FINAL FANTASY X");
        _backups.MarkIncomplete(part);
        var card = new MemCard(Save(Kh2Folder, "KINGDOM HEARTS II"), part, Save(Homebrew, "Homebrew"), Save("DATA", "Folders") with { Folders = [Save("X", "Y")] });
        card.Problems.Add(Homebrew);
        var rows = card.Rows();

        var leftOut = await LeftOutAsync(card, CardItemKind.Pcsx2, rows);

        // One read changed as its bytes were read, one listed with a folder inside, which the drag never took.
        Assert.Equal([("FINAL FANTASY X", true), ("Homebrew", false), ("Folders", false)], leftOut.OrderBy(save => save.Title == "Folders").ThenBy(save => save.Title));
        Assert.Empty(await LeftOutAsync(card, CardItemKind.Pcsx2, [rows.Single(row => row.Folder == Kh2Folder)]));
    }

    [Fact]
    public async Task OfBackupsTheOneThatMayBeIncompleteIsNamedAndTwoOfOneNameAreBothThere()
    {
        var kh2 = Save(Kh2Folder, "KINGDOM HEARTS II");
        var part = Save(FfxFolder, "FINAL FANTASY X");
        _backups.BackUp(kh2, Mcd001, null);
        _backups.BackUp(kh2, Mcd002, null);
        _backups.MarkIncomplete(part);
        _backups.BackUp(part, Mcd001, null);
        var rows = SaveList.OfBackups(_backups.AllSaves());
        Assert.Equal(3, rows.Count);

        Assert.Equal([("FINAL FANTASY X", true)], await LeftOutAsync(null, CardItemKind.Backups, rows));

        // The file of one of the two was changed since: one is left out, the other's file isn't taken for it.
        File.WriteAllBytes(rows.First(row => row.Folder == Kh2Folder).Backup!.Newest.File, [1, 2, 3]);
        Assert.Equal(["KINGDOM HEARTS II"], (await LeftOutAsync(null, CardItemKind.Backups, rows)).Where(save => !save.Incomplete).Select(save => save.Title));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OfTwoBackupsOfOneSaveTheOneThatMayBeIncompleteIsNamedWhicheverIsFirst(bool partFirst)
    {
        // A copy cut short from one card to the other: the same folder and saved time, so the same name.
        var whole = Save(Kh2Folder, "KINGDOM HEARTS II");
        var part = whole with { Files = [whole.Files[0]] };
        _backups.MarkIncomplete(part);
        _backups.BackUp(whole, Mcd001, null);
        _backups.BackUp(part, Mcd002, null);
        var rows = SaveList.OfBackups(_backups.AllSaves()).OrderBy(row => row.Backup!.Newest.Incomplete != partFirst).ToList();
        Assert.Equal([partFirst, !partFirst], rows.Select(row => row.Backup!.Newest.Incomplete));

        Assert.Equal([("KINGDOM HEARTS II", true)], await LeftOutAsync(null, CardItemKind.Backups, rows));
    }

    [Fact]
    public void ASaveSavedAgainSinceItWasListedIsStillFoundByItsFolder()
    {
        // PCSX2 saved it meanwhile, so its file has another time than its row; another folder's that begins alike isn't it.
        var rows = new MemCard(Save(Kh2Folder, "KINGDOM HEARTS II"), Save(Kh2Folder + "B", "Another")).Rows();

        Assert.Equal([("Another", false)], Of(rows, Kh2Folder + " \u00B7 2026-11-28 09.00.psu"));
        Assert.Equal([("KINGDOM HEARTS II", false)], Of(rows, Kh2Folder + "B \u00B7 2026-11-28 09.00.psu"));
        Assert.Equal([("KINGDOM HEARTS II", false)], Of(rows, Kh2Folder + "B.psu"));
        Assert.Equal(2, Of(rows).Count);
        Assert.Empty(Of(rows, Kh2Folder + ".psu", Kh2Folder + "B.psu"));
        rows = new MemCard(Save("MY", "Homebrew"), Save("MY SAVE", "Another")).Rows();
        Assert.Equal([("Homebrew", false)], Of(rows, "MY SAVE \u00B7 2026-11-28 09.00.psu"));

        static IReadOnlyList<(string Title, bool Incomplete)> Of(IReadOnlyList<SaveListRow> rows, params string[] names) =>
            DragLeftOut.Of(rows, rows, [.. names.Select(name => @"C:\Temp\" + name)], _ => false, TimeZoneInfo.Local);
    }

    [Fact]
    public void TheNewsNamesEachSave()
    {
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "1 save was left out", "FINAL FANTASY X may be incomplete. Export\u2026 saves it."),
            CardTexts.LeftOutOfDrag([("FINAL FANTASY X", true)]));
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "2 saves were left out", "Homebrew can't be read whole. FINAL FANTASY X may be incomplete. Export\u2026 saves it."),
            CardTexts.LeftOutOfDrag([("Homebrew", false), ("FINAL FANTASY X", true)]));
    }

    // The rows dragged as the tab drags them, and what that left out of all of them.
    private async Task<IReadOnlyList<(string Title, bool Incomplete)>> LeftOutAsync(ICard? card, CardItemKind kind, IReadOnlyList<SaveListRow> rows)
    {
        var taken = SaveDrag.Rows(kind, rows);
        var files = await _drag.WriteAsync(card, taken, CancellationToken.None);
        var leftOut = DragLeftOut.Of(rows, taken, files, _backups.IsIncomplete, TimeZoneInfo.Local);
        Assert.Equal(rows.Count, files.Count + leftOut.Count);
        await _drag.Ended(files, dropped: false);
        return leftOut;
    }

    private static SaveContent Save(string folder, string title)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("data.bin", 3000));
        return save with { Modified = Nov27, Files = [.. save.Files.Select(file => file with { Modified = Nov27 })] };
    }

    /// <summary>One of PCSX2's cards in memory, only ever read; a save named in <see cref="Problems"/> doesn't read any more.</summary>
    private sealed class MemCard(params SaveContent[] saves) : ICard
    {
        public CardSource Source => Mcd001;

        public CardKind Kind => CardKind.Pcsx2File;

        public HashSet<string> Problems { get; } = new(StringComparer.Ordinal);

        public IReadOnlyList<SaveListRow> Rows() => SaveList.OfCard(
            new CardRead(
                CardState.Ready,
                3_000,
                8_000,
                [
                    .. saves.Select(save => new SaveRow(
                        save.Folder,
                        IconSys.Parse(save.Files[0].Data),
                        CardRoom.SaveKb(save),
                        save.Modified,
                        [.. save.Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified))],
                        save.Folders.Count > 0 ? CardTexts.HoldsFolder : null)
                    {
                        HoldsFolder = save.Folders.Count > 0,
                        ContentHash = save.ContentHash,
                    }),
                ],
                null,
                null,
                null),
            Kind,
            _ => null);

        public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
        {
            foreach (var folder in folders)
            {
                await eachSave(Problems.Contains(folder) ? new SaveRead(folder, null, "It changed meanwhile.") : new SaveRead(folder, saves.First(save => save.Folder == folder), null));
            }
        }

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
