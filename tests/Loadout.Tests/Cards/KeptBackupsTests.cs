using Loadout.Core;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.Cards;

/// <summary>
/// A backup the user keeps for good (fix round 7b's group E): never deleted by the trim, beside the newest 5 and the oldest,
/// pushing none out; its mark through moves, renames and an older database; stopping deletes nothing; Delete backups… takes it
/// and says so; and Keep a backup…'s question, its menu item's reasons and its news.
/// </summary>
public sealed class KeptBackupsTests : IDisposable
{
    private const string Kh2Folder = "BASLUS-21005KH2S00";
    private const string Kh2 = "KINGDOM HEARTS II";

    private static readonly DateTimeOffset Start = new(new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Local));

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-kept-").FullName;
    private readonly StillClock _clock = new(Start);
    private string _saves;

    public KeptBackupsTests() => _saves = Path.Combine(_root, "PS2 Saves");

    private string Data => Path.Combine(_root, "data");

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void AKeptBackupIsNeverTrimmedAndStandsBesideTheNewestFive()
    {
        var backups = Backups();
        Make(backups, 1, 3);
        Assert.True(backups.Keep(Of(backups, 2), keep: true));
        Assert.True(backups.Keep(Of(backups, 3), keep: true));

        // Twelve later: the first, the two kept, and the newest 5 of the others, none pushed out by those kept.
        Make(backups, 4, 12);
        Assert.Equal([12, 11, 10, 9, 8, 3, 2, 1], Seeds(backups));
        Assert.Equal([3, 2], Kept(backups));

        // The newest itself kept: it isn't one of the 5 either.
        Assert.True(backups.Keep(Of(backups, 12), keep: true));
        Make(backups, 13, 13);
        Assert.Equal([13, 12, 11, 10, 9, 8, 3, 2, 1], Seeds(backups));
        Make(backups, 14, 20);
        Assert.Equal([20, 19, 18, 17, 16, 12, 3, 2, 1], Seeds(backups));
        Assert.Equal([12, 3, 2], Kept(backups));
        Assert.Equal(9, Directory.GetFiles(_saves, "*.psu", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void WhateverIsBackedUpKeptOrLetGoNoKeptBackupIsEverDeleted()
    {
        // Against a model: the first; those kept; and of the others there, the newest 5 once a backup is made.
        var random = new Random(11);
        var kept = new SortedSet<int>();
        var others = new SortedSet<int>();
        var most = 0;
        for (var step = 1; step <= 160; step++)
        {
            var backups = Backups();
            var seeds = Seeds(backups);
            switch (seeds.Count == 0 ? 0 : random.Next(4))
            {
                case 2 when others.Count > 0:
                    var keep = others.ElementAt(random.Next(others.Count));
                    Assert.True(backups.Keep(Of(backups, keep), keep: true));
                    kept.Add(keep);
                    others.Remove(keep);
                    break;
                case 3 when kept.Count > 0:
                    var stop = kept.ElementAt(random.Next(kept.Count));
                    Assert.True(backups.Keep(Of(backups, stop), keep: false));
                    kept.Remove(stop);
                    others.Add(stop);
                    break;
                default:
                    Make(backups, step, step);
                    if (step > 1)
                    {
                        others.Add(step);
                        others.ExceptWith([.. others.Reverse().Skip(5)]);
                    }

                    break;
            }

            Assert.Equal([.. kept.Concat(others).OrderDescending(), 1], Seeds(Backups()));
            Assert.Equal(kept.Reverse(), Kept(Backups()));
            most = Math.Max(most, kept.Count);
        }

        Assert.True(most >= 3);
    }

    [Fact]
    public void StoppingDeletesNothingAndTheNextTrimTakesItAsAnyOther()
    {
        var backups = Backups();
        Make(backups, 1, 2);
        backups.Keep(Of(backups, 2), keep: true);
        Make(backups, 3, 9);
        Assert.Equal([9, 8, 7, 6, 5, 2, 1], Seeds(backups));

        Assert.True(backups.Keep(Of(backups, 2), keep: false));
        Assert.Equal([9, 8, 7, 6, 5, 2, 1], Seeds(backups));
        Assert.Empty(Kept(backups));

        Make(backups, 10, 10);
        Assert.Equal([10, 9, 8, 7, 6, 1], Seeds(backups));
    }

    [Fact]
    public async Task TheMarkStaysThroughMovesOfTheFolderByLoadoutAndByTheUser()
    {
        var backups = Backups();
        Make(backups, 1, 3);
        backups.Keep(Of(backups, 2), keep: true);

        // Moved by Settings, a file of its name in the way: " (2)".
        var there = Path.Combine(_root, "Moved", "Kingdom Hearts II", Path.GetFileName(Of(backups, 2).File));
        Directory.CreateDirectory(Path.GetDirectoryName(there)!);
        File.WriteAllText(there, "in the way");
        await backups.MoveAsync(Path.Combine(_root, "Moved"), null, CancellationToken.None);
        _saves = Path.Combine(_root, "Moved");
        File.Delete(there);
        Assert.Equal([2], Kept(Backups()));
        Assert.EndsWith(" (2).psu", Of(Backups(), 2).File, StringComparison.Ordinal);

        // The whole folder moved outside Loadout, as with Documents: its records follow.
        Directory.Move(_saves, Path.Combine(_root, "Elsewhere"));
        _saves = Path.Combine(_root, "Elsewhere");
        Assert.Equal([2], Kept(Backups()));
        Make(Backups(), 4, 12);
        Assert.Equal([12, 11, 10, 9, 8, 2, 1], Seeds(Backups()));
        Assert.Equal([2], Kept(Backups()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeptBackupTheUserRenamesIsFollowedWithItsMarkAndItsCard(bool backedUpFirst)
    {
        var backups = Backups();
        Make(backups, 1, 3);
        backups.Keep(Of(backups, 2), keep: true);
        var file = Of(backups, 2).File;
        var renamed = Path.Combine(Path.GetDirectoryName(file)!, "my 100% save.psu");
        File.Move(file, renamed);

        // Beside it, before it by name, another file of its size that isn't a backup of Loadout's.
        var other = Path.Combine(Path.GetDirectoryName(file)!, "a save from a friend.psu");
        File.WriteAllBytes(other, SaveExport.PsuOf(Save(98)));
        Assert.Equal(new FileInfo(renamed).Length, new FileInfo(other).Length);

        // Whichever comes first, a new backup or the list, finds it.
        if (backedUpFirst)
        {
            Make(Backups(), 4, 9);
        }

        var saves = Backups().AllSaves();
        Assert.Equal(1, Assert.Single(saves, save => save.Source.Is(Card1)).Kept);
        Assert.Equal(other, Assert.Single(saves, save => save.Source.Kind == CardSourceKind.Unknown).Newest.File);
        Assert.Equal(renamed, Of(Backups(), 2).File);
        Assert.Equal([2], Kept(Backups()));
        Make(Backups(), 10, 16);
        Assert.True(File.Exists(renamed));

        // One the user deleted is gone, with its record; another file of its name or size isn't taken for it.
        File.Delete(renamed);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file)!, "another.psu"), SaveExport.PsuOf(Save(99)));
        Assert.Empty(Kept(Backups()));
        Assert.DoesNotContain(2, Seeds(Backups()));
    }

    [Fact]
    public void ADatabaseOfAnOlderLoadoutReadsWithNothingKeptAndCanKeep()
    {
        // As dev.207 made it: save_backups without the column.
        Directory.CreateDirectory(Data);
        var file = Path.Combine(_saves, "Kingdom Hearts II", "old.psu");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var save = Save(1);
        File.WriteAllBytes(file, SaveExport.PsuOf(save));
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE save_backups (
                    file TEXT NOT NULL PRIMARY KEY COLLATE NOCASE, folder TEXT NOT NULL, title TEXT NOT NULL, disc_id TEXT NULL, content_hash TEXT NOT NULL,
                    saved INTEGER NOT NULL, made INTEGER NOT NULL, source_kind TEXT NOT NULL, source_key TEXT NOT NULL, source_name TEXT NOT NULL,
                    source_stem TEXT NOT NULL, source_sentence TEXT NOT NULL, bytes INTEGER NOT NULL, kb INTEGER NOT NULL, file_size INTEGER NOT NULL, is_first INTEGER NOT NULL);
                INSERT INTO save_backups VALUES ($file, $folder, $title, 'SLUS-21005', $hash, $saved, $made, 'Ps2Slot', 'c0ffee|1', 'Memory card 1', 'Memory card 1', 'memory card 1', $bytes, 5, $size, 0);
                """;
            command.Parameters.AddWithValue("$file", file);
            command.Parameters.AddWithValue("$folder", Kh2Folder);
            command.Parameters.AddWithValue("$title", Kh2);
            command.Parameters.AddWithValue("$hash", save.ContentHash);
            command.Parameters.AddWithValue("$saved", save.Modified.Ticks);
            command.Parameters.AddWithValue("$made", Start.UtcTicks);
            command.Parameters.AddWithValue("$bytes", save.Bytes);
            command.Parameters.AddWithValue("$size", new FileInfo(file).Length);
            command.ExecuteNonQuery();
        }

        var record = Assert.Single(Backups().Of(Kh2Folder, Card1));
        Assert.Equal((file, false, true), (record.File, record.Kept, record.Usable));
        Assert.True(Backups().Keep(record, keep: true));
        Make(Backups(), 2, 9);
        Assert.True(File.Exists(file));
        Assert.Equal([1], Kept(Backups()));
    }

    [Fact]
    public void ABackupThatMayBeIncompleteIsNeverKeptAndOneNotedSinceStays()
    {
        var backups = Backups();
        Make(backups, 1, 1);
        backups.MarkIncomplete(Save(2));
        Make(backups, 2, 2);
        Assert.False(backups.Keep(Of(backups, 2), keep: true));
        Assert.Empty(Kept(backups));

        // One kept before its save was found to be incomplete isn't deleted for that, and can be let go.
        Make(backups, 3, 3);
        Assert.True(backups.Keep(Of(backups, 3), keep: true));
        backups.MarkIncomplete(Save(3));
        Make(backups, 4, 12);
        Assert.Equal([3], Kept(backups));
        Assert.True(backups.Keep(Of(backups, 3), keep: false));

        // One that is gone can't be.
        var gone = Of(backups, 12);
        File.Delete(gone.File);
        Assert.False(backups.Keep(gone, keep: true));
    }

    [Fact]
    public void ABackupAnotherLoadoutKeepsMeanwhileIsntTrimmed()
    {
        var backups = Backups();
        Make(backups, 1, 6);
        var two = Of(backups, 2);
        backups.BeforeRecord = _ => Backups().Keep(two, keep: true);

        // The seventh would push the second out: the records as read before it don't have the mark yet.
        Make(backups, 7, 7);

        Assert.True(File.Exists(two.File));
        Assert.Equal([2], Kept(Backups()));
    }

    [Fact]
    public void DeleteBackupsTakesTheKeptOnesTooAndSaysSoFirst()
    {
        var backups = Backups();
        Make(backups, 1, 4);
        backups.Keep(Of(backups, 2), keep: true);
        var save = Assert.Single(backups.AllSaves());
        Assert.Equal((4, 1, null), (save.Count, save.Kept, save.KeepOff));

        var question = CardActions.QuestionFor(new DeleteBackupsChoice([save]), _ => true);
        Assert.Equal("1 of them is kept for good. Its 4 backups on this PC are deleted for good. The save on its card stays as it is.", question.Body);
        backups.Keep(Of(backups, 3), keep: true);
        Assert.StartsWith("2 of them are kept for good. ", CardActions.QuestionFor(new DeleteBackupsChoice([.. backups.AllSaves()]), _ => true).Body, StringComparison.Ordinal);
        Assert.StartsWith("It is kept for good. Its backup", CardTexts.DeleteBackupsQuestion([Kh2], 1, [], kept: 1).Body, StringComparison.Ordinal);
        Assert.StartsWith("Its 4 backups", CardTexts.DeleteBackupsQuestion([Kh2], 4, []).Body, StringComparison.Ordinal);

        backups.Delete([save]);
        Assert.Empty(backups.AllSaves());
        Assert.Empty(Directory.GetFiles(_saves, "*.psu", SearchOption.AllDirectories));
    }

    [Fact]
    public void KeepABackupAsksWithRestoresPickerAndEachBackupsState()
    {
        var backups = Backups();
        backups.MarkIncomplete(Save(3));
        Make(backups, 1, 5);
        backups.Keep(Of(backups, 4), keep: true);

        var plan = CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2);

        Assert.Null(plan.Refusal);
        var question = plan.Question;
        Assert.Equal(
            ("Keep a backup of KINGDOM HEARTS II for good?", "Loadout deletes the older backups of a save by itself and keeps the newest 5 and the oldest. One you keep stays until you delete it."),
            (question.Title, question.Body));
        Assert.Equal((CardQuestionKind.Question, false, false, "_Keep it", "Cancel"), (question.Kind, question.Destructive, question.CancelIsDefault, question.Confirm, question.Cancel));
        var times = Enumerable.Range(1, 5).Reverse().Select(seed => "Saved " + CardTexts.When(Save(seed).Modified) + " · 6 KB").ToList();
        Assert.Equal(
            [times[0], times[1] + " · kept for good", times[2] + " · may be incomplete", times[3], times[4] + " · the oldest, always kept"],
            question.Picker!.Options);
        Assert.Equal(("Backup", 0), (question.Picker.Label, question.Picker.Selected));

        // Each can be picked: Confirm follows it, off with why where it can't be kept.
        Assert.All(question.Picker.Enabled, Assert.True);
        Assert.Equal(
            [
                (true, "_Keep it", string.Empty), (true, "_Stop keeping it", "Nothing is deleted now: it's one of the save's other backups again."), (false, "_Keep it", "This backup may be incomplete."),
                (true, "_Keep it", string.Empty), (false, "_Keep it", "The oldest backup is always kept."),
            ],
            Enumerable.Range(0, 5).Select(at => question.Show!(at, false)).Select(view => (view.CanConfirm, view.Confirm, view.Note)));
        Assert.Equal(new KeepBackupChoice(plan.Backups[0], Kh2, Keep: true), plan.Choice(0, false));
        Assert.Equal(new KeepBackupChoice(plan.Backups[1], Kh2, Keep: false), plan.Choice(1, false));
        Assert.Null(plan.Choice(2, false));
        Assert.Null(plan.Choice(4, false));

        // The default is the newest not kept yet; with every other one kept, one kept now.
        backups.Keep(Of(backups, 5), keep: true);
        Assert.Equal(3, CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2).Question.Picker!.Selected);
        backups.Keep(Of(backups, 2), keep: true);
        var all = CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2).Question;
        Assert.Equal((0, "_Stop keeping it"), (all.Picker!.Selected, all.Confirm));

        // One whose file changed since can't be kept.
        SaveBackupsTests.Flip(Of(backups, 5).File);
        backups.Keep(Of(backups, 5), keep: false);
        Assert.Equal((false, CardTexts.BackupChanged), CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2).Question.Show!(0, false) is var view ? (view.CanConfirm, view.Note) : default);
    }

    [Fact]
    public void ItIsOffWithWhyWhenNoneCanBeKept()
    {
        var backups = Backups();
        Make(backups, 1, 1);

        // The only backup is the oldest, always kept.
        Assert.Equal("The oldest backup is always kept.", backups.AllSaves()[0].KeepOff);
        var plan = CardActions.PlanKeep(backups, Kh2Folder, Card1, Kh2);
        Assert.Equal(("The oldest backup is always kept.", "Keep a backup of KINGDOM HEARTS II for good", string.Empty), (plan.Refusal, plan.Question.Title, plan.Question.Confirm));
        Assert.Null(plan.Choice(0, false));
        backups.MarkIncomplete(Save(2));
        Make(backups, 2, 2);
        Assert.Equal("The oldest backup is always kept.", backups.AllSaves()[0].KeepOff);
        Make(backups, 3, 3);
        Assert.Null(backups.AllSaves()[0].KeepOff);

        // The oldest deleted outside Loadout: the one left isn't always kept, so it can be.
        File.Delete(Of(backups, 1).File);
        File.Delete(Of(backups, 2).File);
        Assert.Null(Assert.Single(backups.AllSaves()).KeepOff);

        // Only a part that may be incomplete.
        File.Delete(Of(backups, 3).File);
        backups.MarkIncomplete(Save(4));
        Make(backups, 4, 4);
        Assert.Equal("This backup may be incomplete.", backups.AllSaves()[0].KeepOff);

        // From a card Loadout doesn't know, whose backups it never deletes by itself; and none left.
        File.WriteAllBytes(Path.Combine(_saves, "stray.psu"), SaveExport.PsuOf(Save(50)));
        Assert.Equal(CardTexts.KeepUnknownCard, backups.AllSaves().Single(save => save.Source.Kind == CardSourceKind.Unknown).KeepOff);
        Assert.Equal(CardTexts.BackupChanged, CardActions.PlanKeep(backups, "NOTHING", Card1, Kh2).Refusal);
    }

    [Fact]
    public async Task TheJobMarksItAndSaysSo()
    {
        var backups = Backups();
        Make(backups, 1, 3);
        var two = Of(backups, 2);
        var saved = CardTexts.When(two.Saved);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "A backup of KINGDOM HEARTS II is kept for good", "The one saved " + saved + " stays until you delete it."), await RunAsync(backups, new KeepBackupChoice(two, Kh2, Keep: true)));
        Assert.Equal([2], Kept(backups));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "A backup of KINGDOM HEARTS II isn't kept for good any more", "The one saved " + saved + " is one of its other backups again. Nothing was deleted."),
            await RunAsync(backups, new KeepBackupChoice(two, Kh2, Keep: false)));
        Assert.Empty(Kept(backups));
        Assert.Equal(3, Seeds(backups).Count);

        File.Delete(two.File);
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was changed", "This backup was changed or deleted since Loadout made it."), await RunAsync(backups, new KeepBackupChoice(two, Kh2, Keep: true)));
        Assert.False(CardBay.Needs(new KeepBackupChoice(two, Kh2, Keep: true)));
    }

    private string Database => Path.Combine(Data, "loadout.sqlite");

    private static string? Titles(DiscId disc) => disc.Canonical == "SLUS-21005" ? "Kingdom Hearts II" : null;

    // The store and the backups opened anew each time, as Loadout opens them on each run.
    private SaveBackups Backups()
    {
        var store = new SaveBackupStore(Database);
        return new SaveBackups(store, new CardJobs(store, Data), () => _saves, Titles, _clock);
    }

    private Task<CardNews> RunAsync(SaveBackups backups, CardChoice choice)
    {
        var store = new SaveBackupStore(Database);
        return new CardJobRunner(backups, new CardJobs(store, Data), new OperationLog(), _clock) { TitleOf = Titles }.RunAsync(
            choice, _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
    }

    // A save of KINGDOM HEARTS II that holds its seed, saved that many hours after the first.
    private static SaveContent Save(int seed)
    {
        var save = SaveBackupsTests.Kh2Save(seed, Start.UtcDateTime.AddHours(seed));
        var data = (byte[])save.Files[1].Data.Clone();
        BitConverter.TryWriteBytes(data, seed);
        return save with { Files = [save.Files[0], save.Files[1] with { Data = data }] };
    }

    // Backs up the saves of these seeds, each an hour after the one before.
    private void Make(SaveBackups backups, int from, int to)
    {
        for (var seed = from; seed <= to; seed++)
        {
            _clock.Now = Start.AddHours(seed);
            Assert.False(backups.BackUp(Save(seed), Card1, null).Same);
        }
    }

    private static int SeedOf(SaveBackups backups, SaveBackupRecord record) => BitConverter.ToInt32(backups.Read(record).Files[1].Data);

    private static SaveBackupRecord Of(SaveBackups backups, int seed) => backups.Of(Kh2Folder, Card1).First(record => record.ContentHash == Save(seed).ContentHash);

    // The backups there, newest first, the first last, by their seeds; and those kept.
    private static List<int> Seeds(SaveBackups backups) => [.. backups.Of(Kh2Folder, Card1).Select(record => SeedOf(backups, record))];

    private static List<int> Kept(SaveBackups backups) => [.. backups.Of(Kh2Folder, Card1).Where(record => record.Kept).Select(record => SeedOf(backups, record))];
}
