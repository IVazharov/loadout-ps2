using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Export… and saves dragged out (fix round 7b's group D): the file is a backup's .psu byte for byte, under the name a backup
/// gets; it is written beside its place and moved there last, so a failed export leaves an older file whole and nothing of its
/// own; it is never a backup; what is left out is named; and which saves a drag takes, whose files go again.
/// </summary>
public sealed class SaveExportTests : IDisposable
{
    private const string Kh2Folder = "BASLUS-21005KH2S00";
    private const string FfxFolder = "BASLUS-20312FFX001";
    private const string Kh2 = "KINGDOM HEARTS II";
    private const string Ffx = "FINAL FANTASY X";

    private static readonly DateTimeOffset Now = new(new DateTime(2026, 11, 28, 9, 30, 0, DateTimeKind.Local));

    private static readonly DateTime Nov27 = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local).ToUniversalTime();

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");

    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-export-").FullName;
    private readonly StillClock _clock = new(Now);
    private readonly SaveBackupStore _store;
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;
    private readonly List<CardNews> _busy = [];
    private Action<string>? _afterExport;

    public SaveExportTests()
    {
        _store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => SavesFolder, Titles, _clock);
        Directory.CreateDirectory(Out);
    }

    private string SavesFolder => Path.Combine(_root, "PS2 Saves");

    private string Out => Path.Combine(_root, "My saves");

    private string Drags => Path.Combine(_root, "loadout-drag");

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task OneSaveIsExportedToTheFileChosenExactlyAsItsBackupsPsu()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        var file = Path.Combine(Out, "my kh2.psu");

        var news = await ExportAsync(Card(Card1, CardKind.Ps2Slot, kh2), new ExportPlace(file, IsFolder: false));

        Assert.Equal((CardNewsKind.Ok, "KINGDOM HEARTS II exported to my kh2.psu", string.Empty), (news.Kind, news.Headline, news.Detail));
        Assert.Equal((CardNewsLinkKind.ShowInFolder, "Show in folder", file), (news.Link!.Kind, news.Link.Label, news.Link.File));
        Assert.Equal([file], news.Link.Files);
        var backup = _backups.BackUp(kh2, Card1, null).File;
        Assert.Equal(File.ReadAllBytes(backup), File.ReadAllBytes(file));

        // The name the Save As dialog offers is the backup's.
        Assert.Equal(Path.GetFileName(backup), SaveExport.StemOf(Kh2Folder, kh2.Modified, _clock.LocalTimeZone) + SaveExport.Extension);
        Assert.Equal([file], Directory.GetFiles(Out));

        // It tells what it does as Back up does, in its own words.
        Assert.Equal(("Exporting 1 save", "From memory card 1 to my kh2.psu.", "Exporting saves · 1 of 1"), (_busy[0].Headline, _busy[0].Detail, _busy[0].RailLine));
        Assert.All(_busy, line => Assert.Null(line.NoStop));
    }

    [Fact]
    public async Task SeveralGetEachItsOwnFreeNameInTheFolderAndReplaceNothing()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        var taken = Path.Combine(Out, "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu");
        File.WriteAllText(taken, "mine");

        var news = await ExportAsync(Card(Mcd001, CardKind.Pcsx2File, kh2, Save(FfxFolder, Ffx)), new ExportPlace(Out, IsFolder: true));

        Assert.Equal((CardNewsKind.Ok, "2 saves exported to My saves", string.Empty), (news.Kind, news.Headline, news.Detail));
        Assert.Equal("mine", File.ReadAllText(taken));
        string[] files = [Path.Combine(Out, "BASLUS-21005KH2S00 · 2026-11-27 14.05 (2).psu"), Path.Combine(Out, "BASLUS-20312FFX001 · 2026-11-27 14.05.psu")];
        Assert.Equal(files, news.Link!.Files);
        Assert.Equal([.. files.Append(taken).Order(StringComparer.Ordinal)], Directory.GetFiles(Out).Order(StringComparer.Ordinal));
        Assert.Equal(kh2.ContentHash, SaveFileReader.ReadFile(files[0]).Save!.ContentHash);
        Assert.Equal(["Exporting saves · 1 of 2", "Exporting saves · 2 of 2"], _busy.Select(line => line.RailLine).Distinct());
    }

    [Fact]
    public async Task AnExportIsNeverABackup()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        await ExportAsync(Card(Card1, CardKind.Ps2Slot, kh2), new ExportPlace(Out, IsFolder: true));

        Assert.Empty(_store.Backups());
        Assert.Empty(_backups.AllSaves());
        Assert.False(_backups.HoldsWhole(kh2.ContentHash));
        Assert.False(Directory.Exists(SavesFolder));
        Assert.False(_backups.BackUpUnlessKept(kh2, Card1, null).Same);

        // In the saves folder, where the next listing would take it for a backup, none is written.
        foreach (var place in new[]
                 {
                     new ExportPlace(SavesFolder, IsFolder: true), new ExportPlace(Path.Combine(SavesFolder, "Kingdom Hearts II"), IsFolder: true),
                     new ExportPlace(Path.Combine(SavesFolder, "x.psu"), IsFolder: false), new ExportPlace(SavesFolder.ToUpperInvariant() + @"\", IsFolder: true),
                 })
        {
            var news = await ExportAsync(Card(Card1, CardKind.Ps2Slot, kh2), place);
            Assert.Equal((CardNewsKind.Error, "Nothing was exported", "Loadout keeps its own backups in that folder. Choose another one."), (news.Kind, news.Headline, news.Detail));
        }

        Assert.Single(Directory.GetFiles(SavesFolder, "*", SearchOption.AllDirectories));
        Assert.Single(_backups.AllSaves());
    }

    [Theory]
    [InlineData("a junction to it")]
    [InlineData("a junction to a game's folder in it")]
    [InlineData("its path with the prefix for long ones")]
    [InlineData("the folder it is a junction to")]
    public async Task NothingIsExportedIntoTheSavesFolderWhateverPathLeadsThere(string alias)
    {
        var kh2 = Save(Kh2Folder, Kh2);
        var backup = _backups.BackUp(kh2, Card1, null).File;
        var bytes = File.ReadAllBytes(backup);
        var place = Path.Combine(_root, "Another path");
        switch (alias)
        {
            case "a junction to it":
                Junction(place, SavesFolder);
                break;
            case "a junction to a game's folder in it":
                Junction(place, Path.GetDirectoryName(backup)!);
                break;
            case "its path with the prefix for long ones":
                place = @"\\?\" + SavesFolder;
                break;
            default:
                Directory.Move(SavesFolder, place);
                Junction(SavesFolder, place);
                break;
        }

        var written = new List<string>();
        _afterExport = written.Add;
        var card = Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2, seed: 2), Save(FfxFolder, Ffx));
        var one = card with { Read = card.Read with { Saves = [card.Read.Saves[0]] } };
        foreach (var news in new[]
                 {
                     await ExportAsync(card, new ExportPlace(place, IsFolder: true)),
                     await ExportAsync(one, new ExportPlace(Path.Combine(place, "x.psu"), IsFolder: false)),
                     await ExportAsync(one, new ExportPlace(Path.Combine(place, Path.GetRelativePath(alias.Contains("game", StringComparison.Ordinal) ? Path.GetDirectoryName(backup)! : SavesFolder, backup)), IsFolder: false)),
                 })
        {
            Assert.Equal((CardNewsKind.Error, "Nothing was exported", "Loadout keeps its own backups in that folder. Choose another one."), (news.Kind, news.Headline, news.Detail));
            Assert.Null(news.Link);
        }

        // Nothing of them is left, and the backup there is as it was.
        Assert.Equal(3, written.Count);
        Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(Directory.GetFiles(SavesFolder, "*", SearchOption.AllDirectories))));
        Assert.Equal(1, _backups.Totals().Backups);
    }

    [Fact]
    public async Task ABackupBeingWrittenMeanwhileDoesntStopAnExport()
    {
        // The automatic backup may write the same save to the saves folder at the same moment, under a name of its own.
        Directory.CreateDirectory(SavesFolder);
        string[] writing = [Path.Combine(SavesFolder, "kh2.psu" + BackupFiles.Partial), Path.Combine(SavesFolder, "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu" + BackupFiles.Partial)];
        foreach (var file in writing)
        {
            File.WriteAllText(file, "half a backup");
        }

        var card = Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2));
        Assert.Equal(CardNewsKind.Ok, (await ExportAsync(card, new ExportPlace(Path.Combine(Out, "kh2.psu"), IsFolder: false))).Kind);
        Assert.Equal(CardNewsKind.Ok, (await ExportAsync(card, new ExportPlace(Out, IsFolder: true))).Kind);

        Assert.Equal(2, Directory.GetFiles(Out, "*.psu").Length);
        Assert.All(writing, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public async Task SaveAsReplacesNoFileMadeThereSinceTheNameWasChosen()
    {
        const string Why = "Loadout couldn't write KINGDOM HEARTS II to kh2.psu: A file with that name was made there meanwhile. Nothing was exported.";
        var card = Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2));
        var file = Path.Combine(Out, "kh2.psu");

        // Made after the dialog closed, while the job waits for its turn.
        var place = new ExportPlace(file, IsFolder: false);
        File.WriteAllText(file, "another program's");
        var news = await ExportAsync(card, place);
        Assert.Equal((CardNewsKind.Error, "Exporting stopped", Why), (news.Kind, news.Headline, news.Detail));
        Assert.Null(news.Link);
        Assert.Equal("another program's", File.ReadAllText(file));
        Assert.Equal([file], Directory.GetFiles(Out));

        // Made while the save is written beside it.
        File.Delete(file);
        place = new ExportPlace(file, IsFolder: false);
        _afterExport = _ => File.WriteAllText(file, "another program's");
        Assert.Equal(Why, (await ExportAsync(card, place)).Detail);
        Assert.Equal("another program's", File.ReadAllText(file));
        Assert.Equal([file], Directory.GetFiles(Out));

        // Chosen again, with the file there and its replacing agreed to.
        _afterExport = null;
        Assert.Equal(CardNewsKind.Ok, (await ExportAsync(card, new ExportPlace(file, IsFolder: false))).Kind);
        Assert.Equal([file], Directory.GetFiles(Out));
        Assert.Equal(Kh2Folder, SaveFileReader.ReadFile(file).Save!.Folder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatDoesntReadBackLeavesTheOlderOneWholeAndNothingOfItsOwn(bool folder)
    {
        var file = Path.Combine(Out, "kh2.psu");
        File.WriteAllText(file, "the older one");
        var written = new List<string>();
        _afterExport = partial =>
        {
            written.Add(partial);

            // The older file is whole until the new one has read back, and the new one is beside it, not in its place.
            Assert.Equal("the older one", File.ReadAllText(file));
            Assert.Equal(Out, Path.GetDirectoryName(partial));
            SaveBackupsTests.Flip(partial);
        };

        var news = await ExportAsync(Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2)), folder ? new ExportPlace(Out, IsFolder: true) : new ExportPlace(file, IsFolder: false));

        Assert.Single(written);
        Assert.Equal((CardNewsKind.Error, "Exporting stopped"), (news.Kind, news.Headline));
        Assert.Equal(
            "Loadout couldn't write KINGDOM HEARTS II to " + (folder ? "My saves" : "kh2.psu") + ": The copy on this PC didn't read back as Loadout wrote it. Nothing was exported.",
            news.Detail);
        Assert.Null(news.Link);
        Assert.Equal([file], Directory.GetFiles(Out));
        Assert.Equal("the older one", File.ReadAllText(file));
    }

    [Fact]
    public async Task AnOlderFileIsReplacedOnceTheNewOneIsWhole()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        var file = Path.Combine(Out, "kh2.psu");
        File.WriteAllText(file, "the older one");

        await ExportAsync(Card(Card1, CardKind.Ps2Slot, kh2), new ExportPlace(file, IsFolder: false));

        Assert.Equal(kh2.ContentHash, SaveFileReader.ReadFile(file).Save!.ContentHash);
        Assert.Equal([file], Directory.GetFiles(Out));
    }

    [Fact]
    public async Task AFileAnotherProgramHoldsOrAFolderThatIsGoneStopsItWithWhyAndLeavesNothing()
    {
        var file = Path.Combine(Out, "kh2.psu");
        File.WriteAllText(file, "the older one");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var held = await ExportAsync(Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2)), new ExportPlace(file, IsFolder: false));
            Assert.Equal((CardNewsKind.Error, "Exporting stopped"), (held.Kind, held.Headline));
            Assert.Equal(
                "Loadout couldn't write KINGDOM HEARTS II to kh2.psu: Windows doesn't let Loadout change kh2.psu: it may be read-only or open in another program. Nothing was exported.",
                held.Detail);
            Assert.Equal([file], Directory.GetFiles(Out));
        }

        Assert.Equal("the older one", File.ReadAllText(file));

        // Its folder gone since, as a drive taken out: said, and not made again; no message names the file beside it.
        var gone = await ExportAsync(Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2)), new ExportPlace(Path.Combine(_root, "Gone", "kh2.psu"), IsFolder: false));
        Assert.Equal("Loadout couldn't write KINGDOM HEARTS II to kh2.psu: Gone isn't there any more. Nothing was exported.", gone.Detail);
        Assert.DoesNotContain(BackupFiles.Partial, gone.Detail, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_root, "Gone")));
        var folder = await ExportAsync(Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2)), new ExportPlace(Path.Combine(_root, "Gone"), IsFolder: true));
        Assert.Equal("Exporting stopped", folder.Headline);
        Assert.False(Directory.Exists(Path.Combine(_root, "Gone")));
    }

    [Fact]
    public async Task AChangeWindowsRefusesInAFolderSaysItsPermissionsMayNotAllowIt()
    {
        // 10c's re-review, Minor 8: a new file Windows doesn't let Loadout make is the folder's refusal, likelier its rights
        // than a read-only file or another program.
        _afterExport = _ => throw new UnauthorizedAccessException("Access to the path is denied.");
        var card = Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2));

        var folder = await ExportAsync(card, new ExportPlace(Out, IsFolder: true));
        Assert.Equal(
            "Loadout couldn't write KINGDOM HEARTS II to My saves: Windows doesn't let Loadout change My saves: its permissions may not allow it. Nothing was exported.",
            folder.Detail);

        // Save As to a new file: the folder it goes in.
        var file = await ExportAsync(card, new ExportPlace(Path.Combine(Out, "kh2.psu"), IsFolder: false));
        Assert.Equal(
            "Loadout couldn't write KINGDOM HEARTS II to kh2.psu: Windows doesn't let Loadout change My saves: its permissions may not allow it. Nothing was exported.",
            file.Detail);
        Assert.Empty(Directory.GetFiles(Out));
    }

    [Fact]
    public async Task TheSavesWrittenBeforeAFailureStayAndAreSaid()
    {
        var written = 0;
        _afterExport = partial =>
        {
            if (++written == 2)
            {
                SaveBackupsTests.Flip(partial);
            }
        };

        var news = await ExportAsync(Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save("MYSAVE", "Homebrew")), new ExportPlace(Out, IsFolder: true));

        Assert.Equal(
            "Loadout couldn't write FINAL FANTASY X to My saves: The copy on this PC didn't read back as Loadout wrote it. 1 of 3 saves was exported: KINGDOM HEARTS II.",
            news.Detail);
        Assert.Equal(Assert.Single(Directory.GetFiles(Out)), Assert.Single(news.Link!.Files));
    }

    [Fact]
    public async Task ASaveKnownIncompleteIsExportedAndSaidAndOneThatDoesntReadIsLeftOutAndNamed()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        _backups.MarkIncomplete(kh2);
        var news = await ExportAsync(Card(Mcd001, CardKind.Pcsx2File, kh2, Save(FfxFolder, Ffx)), new ExportPlace(Out, IsFolder: true));
        Assert.Equal((CardNewsKind.Ok, "2 saves exported to My saves", "1 of them may be incomplete."), (news.Kind, news.Headline, news.Detail));
        news = await ExportAsync(Card(Mcd001, CardKind.Pcsx2File, kh2), new ExportPlace(Path.Combine(Out, "kh2.psu"), IsFolder: false));
        Assert.Equal(("KINGDOM HEARTS II exported to kh2.psu", "It may be incomplete."), (news.Headline, news.Detail));

        var card = Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2, seed: 3), Save(FfxFolder, Ffx), Save("DATA", "Homebrew") with { Folders = [Save("X", "Y")] });
        ((MemCard)card.Card).Problems[FfxFolder] = "Loadout Bay couldn't read it.";
        news = await ExportAsync(card, new ExportPlace(Out, IsFolder: true));
        Assert.Equal((CardNewsKind.Warn, "2 saves couldn't be exported"), (news.Kind, news.Headline));
        Assert.Equal(
            "Homebrew on memory card 1: it holds a folder Loadout doesn't copy. FINAL FANTASY X on memory card 1: Loadout Bay couldn't read it. The others are.",
            news.Detail);
        Assert.Single(news.Link!.Files);

        // None read: nothing is written, and no link.
        news = await ExportAsync(card with { Read = card.Read with { Saves = [card.Read.Saves[1]] } }, new ExportPlace(Path.Combine(Out, "ffx.psu"), IsFolder: false));
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be exported", "FINAL FANTASY X on memory card 1: Loadout Bay couldn't read it."), (news.Kind, news.Headline, news.Detail));
        Assert.Null(news.Link);
        Assert.False(File.Exists(Path.Combine(Out, "ffx.psu")));
    }

    [Fact]
    public async Task CancelStopsBetweenSavesAndKeepsThoseDone()
    {
        using var cancel = new CancellationTokenSource();
        _afterExport = _ => cancel.Cancel();

        var news = await ExportAsync(Card(Card1, CardKind.Ps2Slot, Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx)), new ExportPlace(Out, IsFolder: true), cancel.Token);

        Assert.Equal((CardNewsKind.Warn, "Exporting stopped", "1 of 2 saves was exported: KINGDOM HEARTS II."), (news.Kind, news.Headline, news.Detail));
        Assert.Single(Directory.GetFiles(Out));
        Assert.Equal("Stops after the save being exported; the saves before it stay where you put them.", CardTexts.CancelTipFor(CardCancelKind.Export));

        // Closing Loadout stops it without asking, as Back up: the card is only read.
        Assert.Null(CardTexts.StopQuestion("memory card 1", CardCancelKind.Export));
    }

    [Fact]
    public async Task FromBackupsOnThisPcTheNewestWholeBackupOfEachIsExported()
    {
        _backups.BackUp(Save(Kh2Folder, Kh2, seed: 1, saved: Nov27.AddDays(-7)), Card1, null);
        _clock.Now = Now.AddMinutes(1);
        var newest = Save(Kh2Folder, Kh2, seed: 2);
        _backups.BackUp(newest, Card1, null);
        _clock.Now = Now.AddMinutes(2);
        var part = Save(Kh2Folder, Kh2, seed: 3, saved: Nov27.AddDays(1));
        _backups.MarkIncomplete(part);
        _backups.BackUp(part, Card1, null);
        var saves = _backups.AllSaves();

        var news = await RunAsync(new ExportChoice(null, [], new ExportPlace(Path.Combine(Out, "kh2.psu"), IsFolder: false)) { BackedUp = saves });

        Assert.Equal(("KINGDOM HEARTS II exported to kh2.psu", string.Empty), (news.Headline, news.Detail));
        Assert.Equal(newest.ContentHash, SaveFileReader.ReadFile(Path.Combine(Out, "kh2.psu")).Save!.ContentHash);
        Assert.Equal("From Backups on this PC to kh2.psu.", _busy[0].Detail);

        // One whose file changed since is left out, named.
        SaveBackupsTests.Flip(saves[0].Newest.File);
        news = await RunAsync(new ExportChoice(null, [], new ExportPlace(Out, IsFolder: true)) { BackedUp = saves });
        Assert.Equal("KINGDOM HEARTS II: This backup was changed or deleted since Loadout made it.", news.Detail);
    }

    [Fact]
    public void ItHoldsLoadoutBaysTurnOnlyForACardOfThePs2()
    {
        var place = new ExportPlace(Out, IsFolder: true);
        var ps2 = Card(Card1, CardKind.Ps2Slot);
        var pcsx2 = Card(Mcd001, CardKind.Pcsx2File);
        Assert.True(CardBay.Needs(new ExportChoice(ps2, [], place)));
        Assert.True(CardBay.AtPress(CardCommand.Export, ps2));
        Assert.False(CardBay.Needs(new ExportChoice(pcsx2, [], place)));
        Assert.False(CardBay.AtPress(CardCommand.Export, pcsx2));
        Assert.False(CardBay.Needs(new ExportChoice(null, [], place)));
        Assert.Equal("X:\\", new ExportPlace("X:\\", IsFolder: true).Name);
    }

    [Fact]
    public void OnlySavesWhoseBytesAreOnThisPcAreDraggedOut()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        var read = Card(Mcd001, CardKind.Pcsx2File, kh2, Save(FfxFolder, Ffx), Save("DATA", "Homebrew") with { Folders = [Save("X", "Y")] }).Read;
        var rows = SaveList.OfCard(read with { Saves = [read.Saves[0], read.Saves[1] with { Problem = "a file in it is damaged" }, read.Saves[2]] }, CardKind.Pcsx2File, Titles);

        // A save that can't be read whole, or that holds a folder, is left out; with none left, no drag starts.
        foreach (var kind in new[] { CardItemKind.Pcsx2, CardItemKind.OplOnDrive, CardItemKind.WholeCard })
        {
            Assert.True(SaveDrag.CanDrag(kind));
            Assert.Equal([Kh2Folder], SaveDrag.Rows(kind, rows).Select(row => row.Folder));
            Assert.Empty(SaveDrag.Rows(kind, [rows[1], rows[2]]));
            Assert.Empty(SaveDrag.Rows(kind, []));
        }

        // The PS2's cards would have to be read over the network as the drag starts: never.
        foreach (var kind in new[] { CardItemKind.MemoryCard, CardItemKind.OplOnHdd, CardItemKind.ThePs2 })
        {
            Assert.False(SaveDrag.CanDrag(kind));
            Assert.Empty(SaveDrag.Rows(kind, rows));
        }

        // Backups on this PC: not a save whose only backup may be incomplete.
        _backups.BackUp(kh2, Card1, null);
        var part = Save(FfxFolder, Ffx);
        _backups.MarkIncomplete(part);
        _backups.BackUp(part, Card1, null);
        Assert.Equal([Kh2Folder], SaveDrag.Rows(CardItemKind.Backups, SaveList.OfBackups(_backups.AllSaves())).Select(row => row.Folder));
    }

    [Fact]
    public async Task ADragsFilesAreTheExportsInAFolderOfItsOwnAndGoWithIt()
    {
        var kh2 = Save(Kh2Folder, Kh2);
        var part = Save(FfxFolder, Ffx);
        _backups.MarkIncomplete(part);
        var card = Card(Mcd001, CardKind.Pcsx2File, kh2, part, Save("MYSAVE", "Homebrew"));
        ((MemCard)card.Card).Problems["MYSAVE"] = "It changed meanwhile.";
        var rows = SaveList.OfCard(card.Read, CardKind.Pcsx2File, Titles);
        var drag = new SaveDrag(Drags, _backups, _clock);

        // The one that reads whole and isn't known to be incomplete, under Export's name.
        var files = await drag.WriteAsync(card.Card, SaveDrag.Rows(CardItemKind.Pcsx2, rows), CancellationToken.None);
        Assert.Equal("BASLUS-21005KH2S00 · 2026-11-27 14.05.psu", Path.GetFileName(Assert.Single(files)));
        Assert.Equal(Drags, Path.GetDirectoryName(Path.GetDirectoryName(files[0])));
        Assert.Equal(File.ReadAllBytes(_backups.BackUp(kh2, Mcd001, null).File), File.ReadAllBytes(files[0]));

        // Dropped nowhere, its folder goes at once; dropped, it stays for File Explorer, then goes.
        await drag.Ended(files, dropped: false);
        Assert.Empty(Directory.GetDirectories(Drags));
        files = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        await drag.Ended(files, dropped: true);
        Directory.SetCreationTimeUtc(Path.GetDirectoryName(files[0])!, _clock.Now.UtcDateTime);
        drag.Clean();
        Assert.True(File.Exists(files[0]));
        _clock.Now += SaveDrag.Keep;
        drag.Clean();
        Assert.Empty(Directory.GetDirectories(Drags));

        // Backups on this PC: the newest of each, two of one name apart.
        _backups.BackUp(kh2, Card1, null);
        files = await drag.WriteAsync(null, SaveList.OfBackups(_backups.AllSaves()), CancellationToken.None);
        Assert.Equal(["BASLUS-21005KH2S00 · 2026-11-27 14.05 (2).psu", "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ADropCopiedOnItsOwnThreadKeepsItsFilesUntilThatCopyEndsThenNoLonger()
    {
        // Tester I's I1: File Explorer copies on its own thread (Windows' asynchronous drop) and may ask "Replace or Skip Files"
        // for as long as the user takes: no clean-up, nor the next drag's, takes the files meanwhile, and they go as it ends.
        var card = Card(Mcd001, CardKind.Pcsx2File, Save(Kh2Folder, Kh2));
        var rows = SaveList.OfCard(card.Read, CardKind.Pcsx2File, Titles);
        var drag = new SaveDrag(Drags, _backups, _clock);
        var files = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        var folder = Path.GetDirectoryName(files[0])!;
        var drop = new AsyncDrop();
        drop.Start();
        var gone = drag.Ended(files, dropped: true, drop);
        Directory.SetCreationTimeUtc(folder, _clock.Now.UtcDateTime);

        _clock.Now += SaveDrag.Keep + TimeSpan.FromHours(1);
        drag.Clean();
        var next = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        Assert.True(File.Exists(files[0]));
        Assert.False(gone.IsCompleted);
        await drag.Ended(next, dropped: false);

        drop.End();
        await gone.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(Directory.Exists(folder));

        // Tester K's K1: File Explorer says it by the effect it performed, set on its own thread once its copy ended, done,
        // skipped or not; never by EndOperation. Its files go then, at once.
        files = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        drop = new AsyncDrop();
        drop.Start();
        drop.SetData("Logical Performed DropEffect");
        gone = drag.Ended(files, dropped: true, drop);
        Assert.True(File.Exists(files[0]));
        drop.SetData(AsyncDrop.PerformedDropEffect);
        await gone.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(Directory.Exists(Path.GetDirectoryName(files[0])));
    }

    [Fact]
    public async Task FilesStillHeldAMomentAfterTheTargetSaidItsCopyEndedGoOnceLetGo()
    {
        // Tester K's K1: the files go once the target said its copy ended, also when a program (File Explorer closing its
        // handles, or a scanner) still holds one a moment then.
        var card = Card(Mcd001, CardKind.Pcsx2File, Save(Kh2Folder, Kh2));
        var rows = SaveList.OfCard(card.Read, CardKind.Pcsx2File, Titles);
        var drag = new SaveDrag(Drags, _backups, _clock);
        var files = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        var drop = new AsyncDrop();
        drop.Start();
        var gone = drag.Ended(files, dropped: true, drop);
        var held = new FileStream(files[0], FileMode.Open, FileAccess.Read, FileShare.Read);
        drop.SetData(AsyncDrop.PerformedDropEffect);
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        Assert.True(File.Exists(files[0]));

        await held.DisposeAsync();
        await gone.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(Directory.Exists(Path.GetDirectoryName(files[0])));
    }

    [Fact]
    public async Task ACopyTheTargetStartsAfterTheDragWasOverKeepsItsFilesUntilItEnds()
    {
        // Minor 4 of round 10b's review: a target may start its copy on its own thread after Windows' drag returned, from its
        // copy's thread. The ten minutes' clean-up doesn't take the files of a copy under way, and they go as it ends.
        var card = Card(Mcd001, CardKind.Pcsx2File, Save(Kh2Folder, Kh2));
        var rows = SaveList.OfCard(card.Read, CardKind.Pcsx2File, Titles);
        var drag = new SaveDrag(Drags, _backups, _clock);
        var files = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        var folder = Path.GetDirectoryName(files[0])!;
        Directory.SetCreationTimeUtc(folder, _clock.Now.UtcDateTime);
        var drop = new AsyncDrop();
        var gone = drag.Ended(files, dropped: true, drop);

        drop.Start();
        _clock.Now += SaveDrag.Keep + TimeSpan.FromHours(1);
        drag.Clean();
        Assert.True(File.Exists(files[0]));
        Assert.False(gone.IsCompleted);

        drop.SetData(AsyncDrop.PerformedDropEffect);
        await gone.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(Directory.Exists(folder));

        // One that never started is a target that copied as the drop was made: its files go once the ten minutes are over.
        files = await drag.WriteAsync(card.Card, rows, CancellationToken.None);
        folder = Path.GetDirectoryName(files[0])!;
        Directory.SetCreationTimeUtc(folder, _clock.Now.UtcDateTime);
        gone = drag.Ended(files, dropped: true, new AsyncDrop());
        drag.Clean();
        Assert.True(File.Exists(files[0]));
        _clock.Now += SaveDrag.Keep;
        drag.Clean();
        Assert.False(Directory.Exists(folder));
        Assert.False(gone.IsCompleted);
    }

    [Fact]
    public void ACleanUpLeavesAFolderWhoseFileAnotherProgramHoldsOpen()
    {
        // Minor 5 of round 10b's review: a Loadout started again doesn't know the drops File Explorer still copies; a folder
        // whose file another program has open waits for the next time, also when that program lets it be deleted.
        var folder = Path.Combine(Drags, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu");
        File.WriteAllText(file, "a save");
        var free = Path.Combine(Drags, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(free);
        File.WriteAllText(Path.Combine(free, "kh2.psu"), "a save");
        foreach (var old in new[] { folder, free })
        {
            Directory.SetCreationTimeUtc(old, Now.UtcDateTime.AddDays(-2));
        }

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            new SaveDrag(Drags, _backups, _clock).Clean();
            Assert.Equal("a save", File.ReadAllText(file));
            Assert.False(Directory.Exists(free));
        }

        new SaveDrag(Drags, _backups, _clock).Clean();
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void OnlyADragsFoldersAreCleanedAway()
    {
        // A folder the user, or another program, made beside them stays, however old.
        var drag = Path.Combine(Drags, Guid.NewGuid().ToString("N"));
        string[] others = [Path.Combine(Drags, "my saves"), Path.Combine(Drags, Guid.NewGuid().ToString("D")), Path.Combine(Drags, Guid.NewGuid().ToString("N") + " (2)")];
        foreach (var folder in others.Append(drag))
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "kh2.psu"), "a save");
            Directory.SetCreationTimeUtc(folder, Now.UtcDateTime.AddDays(-2));
        }

        new SaveDrag(Drags, _backups, _clock).Clean();

        Assert.Equal(others.Order(StringComparer.Ordinal), Directory.GetDirectories(Drags).Order(StringComparer.Ordinal));
        Assert.All(others, folder => Assert.True(File.Exists(Path.Combine(folder, "kh2.psu"))));
    }

    [Fact]
    public async Task ADragLetGoBeforeItsFilesAreReadyOrWithNothingLeftLeavesNothing()
    {
        var card = Card(Mcd001, CardKind.Pcsx2File, Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx));
        var drag = new SaveDrag(Drags, _backups, _clock);
        using var letGo = new CancellationTokenSource();
        var reads = 0;
        ((MemCard)card.Card).AfterRead = () =>
        {
            // The first save's file is there as the second is read.
            if (++reads == 2)
            {
                Assert.Single(Directory.GetFiles(Drags, "*.psu", SearchOption.AllDirectories));
                letGo.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => drag.WriteAsync(card.Card, SaveList.OfCard(card.Read, CardKind.Pcsx2File, Titles), letGo.Token));
        Assert.False(Directory.Exists(Drags) && Directory.EnumerateFileSystemEntries(Drags).Any());

        ((MemCard)card.Card).Problems[Kh2Folder] = "It changed meanwhile.";
        ((MemCard)card.Card).Problems[FfxFolder] = "It changed meanwhile.";
        Assert.Empty(await drag.WriteAsync(card.Card, SaveList.OfCard(card.Read, CardKind.Pcsx2File, Titles), CancellationToken.None));
        Assert.False(Directory.Exists(Drags) && Directory.EnumerateFileSystemEntries(Drags).Any());
    }

    // Makes a folder that is another's under a second path, as Windows does without an administrator.
    private static void Junction(string link, string folder)
    {
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + folder + "\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        Assert.True(made.WaitForExit(30_000));
        Assert.Equal(0, made.ExitCode);
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    private static string? Titles(DiscId disc) => disc.Canonical == "SLUS-21005" ? "Kingdom Hearts II" : null;

    private static SaveContent Save(string folder, string title, int seed = 0, DateTime? saved = null)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("data.bin", 3000));
        var data = (byte[])save.Files[1].Data.Clone();
        data[0] = (byte)seed;
        var at = saved ?? Nov27;
        return save with { Modified = at, Files = [save.Files[0] with { Modified = at }, save.Files[1] with { Data = data, Modified = at }] };
    }

    private static CardTarget Card(CardSource source, CardKind kind, params SaveContent[] saves)
    {
        var rows = saves.Select(save => new SaveRow(
            save.Folder,
            IconSys.Parse(save.Files[0].Data),
            CardRoom.SaveKb(save),
            save.Modified,
            [.. save.Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified))],
            save.Folders.Count > 0 ? CardTexts.HoldsFolder : null)
        {
            HoldsFolder = save.Folders.Count > 0,
            ContentHash = kind == CardKind.Ps2Slot ? null : save.ContentHash,
        }).ToList();
        return new CardTarget(new MemCard(source, kind, saves), new CardRead(CardState.Ready, 3_000, 8_000, rows, null, null, null), source.Name, null, []);
    }

    private Task<CardNews> ExportAsync(CardTarget from, ExportPlace to, CancellationToken ct = default) => RunAsync(new ExportChoice(from, from.Read.Saves, to), ct);

    private Task<CardNews> RunAsync(ExportChoice choice, CancellationToken ct = default)
    {
        _busy.Clear();
        return new CardJobRunner(_backups, _jobs, new OperationLog(), _clock) { TitleOf = Titles, AfterExport = _afterExport }.RunAsync(
            choice,
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_busy.Add),
            ct);
    }

    /// <summary>A card in memory, only ever read.</summary>
    private sealed class MemCard(CardSource source, CardKind kind, IReadOnlyList<SaveContent> saves) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public Dictionary<string, string> Problems { get; } = new(StringComparer.Ordinal);

        public Action? AfterRead { get; set; }

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
        {
            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                var problem = Problems.GetValueOrDefault(folder);
                AfterRead?.Invoke();
                await eachSave(new SaveRead(folder, problem is null ? saves.First(save => save.Folder == folder) : null, problem));
            }
        }

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new InvalidOperationException("An export changes no card.");

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new InvalidOperationException("An export changes no card.");
    }
}
