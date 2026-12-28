using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Vmc;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>Where a test cuts the connection in a write of OPL's card on the PS2's hard disk.</summary>
public enum OplCut
{
    BeforeTheDelete,
    AfterTheDelete,
    DuringTheWrite,
    AfterTheCommit,
    BeforeTheReadBack,
    BeforeThePieces,
}

public sealed class OplHddCardTests : IDisposable
{
    internal const string Host = "127.0.0.1";

    internal const string VmcFolder = "hdd0:+OPL/VMC";

    internal const string CardName = "SLUS_210.05_0";

    internal const string CardFile = VmcFolder + "/" + CardName + ".bin";

    // When the write started, by this PC's clock.
    internal static readonly DateTimeOffset Started = new(new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local));

    private static readonly CardSource Source = SaveBackupsTests.OplCard;

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-opl-hdd-card-").FullName;

    public static TheoryData<OplCut> Cuts => [.. Enum.GetValues<OplCut>()];

    /// <summary>OPL's card as it is on the PS2's hard disk, without ECC: the three saves of the committed fixture.</summary>
    internal static byte[] Old => WithoutEcc(Saves);

    internal static IReadOnlyList<CardOp> AddKh2 => [new WriteSave(SaveBackupsTests.Kh2Save())];

    internal static byte[] New => McChange.Apply(Old, AddKh2).Image;

    private string Data => Path.Combine(_root, "data");

    private string JobFolder => Path.Combine(Data, "card-jobs");

    public void Dispose() => TempDirectory.Delete(_root);

    /// <summary>A Loadout Bay new enough for the Memory cards tab, with OPL's partition and, when given, the card in its VMC folder.</summary>
    internal static FakeLoadoutBay OplBay(byte[]? card)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.PathFolders.UnionWith(["hdd0:+OPL", VmcFolder]);
        if (card is not null)
        {
            bay.PathFiles[CardFile] = card;
        }

        return bay;
    }

    /// <summary>Closes the connection unanswered at the cut, in the write that comes next.</summary>
    internal static void CutAt(FakeLoadoutBay bay, OplCut cut)
    {
        int Next(uint command) => bay.Commands.Count(seen => seen == command) + 1;
        switch (cut)
        {
            case OplCut.BeforeTheDelete:
                bay.HangUpOn = (BayWire.CommandPathDelete, Next(BayWire.CommandPathDelete));
                break;
            case OplCut.AfterTheDelete:
                bay.HangUpOn = (BayWire.CommandPathDelete, Next(BayWire.CommandPathDelete));
                bay.HangUpAfterDoing = true;
                break;
            case OplCut.DuringTheWrite:
                bay.HangUpOn = (BayWire.CommandPathWrite, Next(BayWire.CommandPathWrite) + 1);
                break;
            case OplCut.AfterTheCommit:
                bay.HangUpOn = (BayWire.CommandPathCommit, Next(BayWire.CommandPathCommit));
                bay.HangUpAfterDoing = true;
                break;
            case OplCut.BeforeTheReadBack:
                var committed = false;
                bay.BeforeCommand = command =>
                {
                    if (command == BayWire.CommandPathCommit)
                    {
                        committed = true;
                    }
                    else if (committed && command == BayWire.CommandPathRead && bay.HangUpOn is null)
                    {
                        bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command));
                    }
                };
                break;
            case OplCut.BeforeThePieces:
                bay.HangUpOn = (BayWire.CommandFileRuns, Next(BayWire.CommandFileRuns));
                break;
        }
    }

    /// <summary>The connection answers again, as at the next Connect.</summary>
    internal static void Heal(FakeLoadoutBay bay)
    {
        bay.HangUpOn = null;
        bay.HangUpAfterDoing = false;
        bay.BeforeCommand = null;
    }

    /// <summary>What the card's file is after the cut.</summary>
    internal static byte[]? AfterCut(OplCut cut) => cut switch
    {
        OplCut.BeforeTheDelete => Old,
        OplCut.AfterTheDelete or OplCut.DuringTheWrite => null,
        _ => New,
    };

    internal static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // The commands of a run, each run of the same one once.
    private static List<uint> Steps(IEnumerable<uint> commands)
    {
        var steps = new List<uint>();
        foreach (var command in commands)
        {
            if (steps.Count == 0 || steps[^1] != command)
            {
                steps.Add(command);
            }
        }

        return steps;
    }

    [Fact]
    public async Task ItReadsAsOplsCardOnTheHardDisk()
    {
        using var bay = OplBay(Old);
        var card = Card(bay);

        var read = await card.ReadAsync(None);
        var whole = await card.ReadWholeAsPs2Async(null, None);
        var saves = new List<SaveRead>();
        await card.ReadSavesAsync([Save1, Save3], save =>
        {
            saves.Add(save);
            return Task.CompletedTask;
        }, None);

        Assert.Equal(CardKind.OplOnHdd, card.Kind);
        Assert.Equal((CardState.Ready, (string?)null), (read.State, read.ReadOnlyReason));
        Assert.Equal([Save1, Save2, Save3], read.Saves.Select(row => row.Folder));
        Assert.Equal(Old, whole.Image);
        Assert.Equal(3, whole.Saves);
        Assert.Equal([TheSaves[0].ContentHash, TheSaves[2].ContentHash], saves.Select(save => save.Save!.ContentHash));
    }

    [Fact]
    public async Task TheCardIsReadChangedBackedUpDeletedWrittenReadBackAndCountedThenItsRecordGoes()
    {
        using var bay = OplBay(Old);
        var from = bay.Commands.Count;
        var pathsFrom = bay.PathRequests.Count;
        (int Jobs, byte[]? Backup)? atDelete = null;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                var jobs = Jobs().OpenFor(Source);
                atDelete = (jobs.Count, jobs.Count == 1 ? File.ReadAllBytes(jobs[0].BackupFile!) : null);
            }
        };

        await Card(bay).ApplyAsync(AddKh2, null, None);

        Assert.Equal(
            [
                BayWire.CommandHello,
                BayWire.CommandPathList,
                BayWire.CommandPathRead,
                BayWire.CommandPathDelete,
                BayWire.CommandPathWrite,
                BayWire.CommandPathCommit,
                BayWire.CommandPathRead,
                BayWire.CommandFileRuns,
            ],
            Steps(bay.Commands.Skip(from)));

        // Its folder listed first, for the size the card must read at.
        Assert.Equal((BayWire.CommandPathList, VmcFolder), (bay.PathRequests[pathsFrom].Command, bay.PathRequests[pathsFrom].Path));
        Assert.All(
            bay.PathRequests.Skip(pathsFrom + 1),
            request => Assert.Equal(
                (CardFile, request.Command switch
                {
                    BayWire.CommandPathRead => 0u,
                    BayWire.CommandPathDelete => BayWire.PathFlagConfirmed | BayWire.PathFlagSteps,
                    _ => BayWire.PathFlagConfirmed,
                }),
                (request.Path, request.Flags)));

        // The record and the card as it was, raw, were there before anything changed; the card is the new one, and the
        // record and its backup are gone.
        Assert.Equal(1, atDelete!.Value.Jobs);
        Assert.Equal(Old, atDelete.Value.Backup);
        Assert.Equal(New, bay.PathFiles[CardFile]);
        Assert.Equal([CardFile], bay.PathFiles.Keys.Where(path => path.StartsWith(VmcFolder + "/", StringComparison.Ordinal)));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public async Task TheRecordKeepsBothHashesAndTheCardsBackup()
    {
        using var bay = OplBay(Old);
        CardJobRecord? seen = null;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                seen = Assert.Single(Jobs().OpenFor(Source));
            }
        };

        await Card(bay).ApplyAsync(AddKh2, null, None);

        Assert.NotNull(seen);
        Assert.Equal((CardJobKind.WriteOplHdd, CardName, Sha256(Old), Sha256(New), Started), (seen.Kind, seen.CardName, seen.OldHash, seen.NewHash, seen.Started));
    }

    [Theory]
    [MemberData(nameof(Cuts))]
    public async Task ACutAnywhereInTheWriteLeavesTheRecord(OplCut cut)
    {
        using var bay = OplBay(Old);
        CutAt(bay, cut);

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal(0, ex.Status);
        Assert.Equal(AfterCut(cut), bay.PathFiles.GetValueOrDefault(CardFile));
        var job = Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal((CardJobKind.WriteOplHdd, CardName, Sha256(Old), Sha256(New)), (job.Kind, job.CardName, job.OldHash, job.NewHash));
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));
        Assert.Single(Backups().WholeCards());
    }

    [Fact]
    public async Task AReadBackThatDoesntMatchPutsTheOldCardBack()
    {
        using var bay = OplBay(Old);
        var commits = 0;
        var changed = false;
        bay.BeforePathRequest = (command, path) =>
        {
            commits += command == BayWire.CommandPathCommit ? 1 : 0;
            if (command == BayWire.CommandPathRead && commits == 1 && !changed)
            {
                // A byte the disk gives back otherwise, at the write's read-back only.
                changed = true;
                bay.PathFiles[CardFile] = Changed(bay.PathFiles[CardFile], 100_000);
            }
        };

        var ex = await Assert.ThrowsAsync<CardWriteFailedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal(
            new CardNews(CardNewsKind.Error, "OPL's card for Kingdom Hearts II couldn't be written", "Loadout put it back as it was: it didn't read back as Loadout wrote it."),
            ex.News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(2, bay.PathRequests.Count(request => request.Command == BayWire.CommandPathDelete));

        // Only the copy put back gets as far as its pieces.
        Assert.Equal(1, bay.Commands.Count(command => command == BayWire.CommandFileRuns));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
    }

    [Fact]
    public async Task AWriteAnsweredNoRoomAfterTheDeletePutsTheOldCardBack()
    {
        using var bay = OplBay(Old);
        var refused = 0;
        bay.PathWriteStatus = path => path == CardFile && refused++ == 0 ? BayWire.StatusNoSpace : 0;

        var ex = await Assert.ThrowsAsync<CardWriteFailedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II couldn't be written"), (ex.News.Kind, ex.News.Headline));
        Assert.StartsWith("Loadout put it back as it was: ", ex.News.Detail, StringComparison.Ordinal);
        Assert.Equal(BayWire.StatusNoSpace, Assert.IsAssignableFrom<LoadoutBayException>(ex.InnerException).Status);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
    }

    [Fact]
    public async Task APutBackThatFailsLeavesTheRecord()
    {
        using var bay = OplBay(Old);
        bay.PathWriteStatus = path => path == CardFile ? BayWire.StatusIo : 0;

        var ex = await Assert.ThrowsAsync<CardWriteFailedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II isn't whole"), (ex.News.Kind, ex.News.Headline));
        Assert.StartsWith("Loadout couldn't put its backup back. ", ex.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". The backup is under WHOLE-CARD BACKUPS; Connect again to try once more.", ex.News.Detail, StringComparison.Ordinal);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        var job = Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));
    }

    [Fact]
    public async Task ElevenPiecesPutTheOldCardBackWithCallFoursError()
    {
        using var bay = OplBay(Old);
        var runs = (BayFolder.Vmc, CardName + ".bin");
        bay.FileRuns[runs] = BayWire.VmcMaxRuns;
        bay.BeforeCommand = command =>
        {
            // The copy put back lands in one piece.
            if (command == BayWire.CommandFileRuns && bay.Commands.Count(seen => seen == command) == 2)
            {
                bay.FileRuns[runs] = 2;
            }
        };

        var ex = await Assert.ThrowsAsync<CardWriteFailedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal(
            new CardNews(CardNewsKind.Error, "OPL's card for Kingdom Hearts II couldn't be written in one piece", "Loadout put it back as it was. The PS2's hard disk has no single free stretch big enough for it."),
            ex.News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public async Task ElevenPiecesOfThePutBackTooKeepItsBackupAsACardFromBeforeAChangeThatDidntFinish()
    {
        using var bay = OplBay(Old);
        bay.FileRuns[(BayFolder.Vmc, CardName + ".bin")] = 12;

        var ex = await Assert.ThrowsAsync<CardWriteFailedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal(
            new CardNews(CardNewsKind.Error, "OPL's card for Kingdom Hearts II couldn't be written in one piece", "Loadout put it back, but OPL won't use it in so many pieces either. Its backup is under WHOLE-CARD BACKUPS."),
            ex.News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        var kept = Assert.Single(Backups().WholeCards());
        Assert.Equal(WholeCardReason.CutChange, kept.Reason);
        Assert.True(Source.Is(kept.Source));
        Assert.Equal(McImage.WithEcc(Old), File.ReadAllBytes(kept.File));
    }

    [Fact]
    public async Task ADeleteTheGuardRefusesChangesNothingAndClosesTheRecord()
    {
        using var bay = OplBay(Old);
        bay.Guard = (path, _) => path == CardFile ? (BayWire.StatusAccessDenied, "Loadout Bay never changes this file.") : (0, string.Empty);

        await Assert.ThrowsAsync<BayGuardException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.DoesNotContain(bay.PathRequests, request => request.Command == BayWire.CommandPathWrite);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
    }

    [Fact]
    public async Task ACancelBeforeTheWriteChangesNothingAndThereIsNoCancelAfter()
    {
        using var bay = OplBay(Old);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Card(bay).ApplyAsync(AddKh2, null, cancel.Token));

        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));

        // Cancelled once the record is open, the write goes on to its end.
        using var later = new CancellationTokenSource();
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                later.Cancel();
            }
        };

        await Card(bay).ApplyAsync(AddKh2, null, later.Token);

        Assert.Equal(New, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ACardThatIsntThereOrIsntAsReadChangesNothing()
    {
        using var bay = OplBay(null);

        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        bay.PathFiles[CardFile] = New;
        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay).ApplyAsync(AddKh2, null, None));

        Assert.Equal(New, bay.PathFiles[CardFile]);
        Assert.DoesNotContain(bay.PathRequests, request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task WhileAChangeThatDidntFinishHasItsRecordTheCardIsOnlyRead()
    {
        using var bay = OplBay(Old);
        CutAt(bay, OplCut.AfterTheCommit);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay).ApplyAsync(AddKh2, null, None));
        Heal(bay);
        var from = bay.PathRequests.Count;

        var read = await Card(bay).ReadAsync(None);
        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay).ApplyAsync([new DeleteSave(Save1)], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay).FormatAsync(null, None));

        Assert.Equal(CardTexts.DriveNotPutRight, read.ReadOnlyReason);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Single(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task AFormatWritesAnEmptyCardOfTheSameSizeTheSameWay()
    {
        using var bay = OplBay(Old);
        var from = bay.Commands.Count;

        await Card(bay).FormatAsync(null, None);

        var card = McImage.Open(bay.PathFiles[CardFile]);
        Assert.Equal((Old.Length, 8, true), (bay.PathFiles[CardFile].Length, card.Megabytes, card.Check.Ok));
        Assert.Empty(card.List(string.Empty));
        Assert.Equal(McChange.Format(Old, Started), bay.PathFiles[CardFile]);
        Assert.Contains(BayWire.CommandPathDelete, bay.Commands.Skip(from));
        Assert.Contains(BayWire.CommandFileRuns, bay.Commands.Skip(from));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Theory]
    [InlineData("My card")]
    [InlineData("SLUS_207.45;_0")]
    public async Task ANameFileRunsCantTakeIsNeverChanged(string name)
    {
        using var bay = OplBay(null);
        var file = VmcFolder + "/" + BayWire.EscapeName(name + ".bin");
        bay.PathFiles[file] = Old;
        var card = new OplHddCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), VmcFolder, name, Source, Jobs(), Backups());

        var ex = await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.Equal(CardTexts.OplNameOnlyRead, ex.Message);
        Assert.Empty(bay.PathRequests);
        Assert.Empty(Jobs().OpenFor(Source));

        // Its saves are read and copied off it, and the whole card backed up; the toolbar says why nothing on it can be changed.
        var target = CardActions.Target(card, await card.ReadAsync(None), []);
        Assert.Equal((CardTexts.OplNameOnlyRead, CardTexts.OplNameOnlyRead), (target.CantTake, CardActions.ToolbarReason(target, target.Read.Saves, null, _ => null)));
        Assert.EndsWith(" · only read, for its file's name", target.Option, StringComparison.Ordinal);
        var reads = new List<SaveRead>();
        await card.ReadSavesAsync([.. target.Read.Saves.Select(row => row.Folder)], read => { reads.Add(read); return Task.CompletedTask; }, None);
        Assert.All(reads, read => Assert.NotNull(read.Save));
        Assert.Equal(Old, (await card.ReadWholeAsPs2Async(null, None)).Image);
        Assert.Equal(Old, bay.PathFiles[file]);

        // Held to the size its folder lists as any card is, by that name too.
        bay.FailReads(file, 5_000_000);
        await Assert.ThrowsAsync<LoadoutBayException>(() => card.ReadWholeAsPs2Async(null, None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChangeWhoseBackupCantBeUsedCanBeLeftForTheCardAsItIs(bool readable)
    {
        // 13d, as a drive card's (C13-4): the connection was lost after the delete, and the backup was changed or deleted
        // since, so no Connect can put the card back. Leaving it changes only this PC.
        using var bay = OplBay(Old);
        var job = await CutAsync(bay);
        var backup = Changed(Old, 0x5000);
        if (readable)
        {
            File.WriteAllBytes(job.BackupFile!, backup);
        }
        else
        {
            File.Delete(job.BackupFile!);
        }

        var from = bay.Commands.Count;

        var news = await Offline().AbandonAsync(job, None);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "OPL's card for Kingdom Hearts II is used as it is now",
                "Loadout leaves it as it is and no longer checks the change that didn't finish. "
                    + (readable ? "Its backup from before that change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS." : "Its backup from before that change is no longer on this PC, so Loadout keeps none.")),
            news);
        Assert.Equal(from, bay.Commands.Count);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        var kept = Backups().WholeCards();
        if (readable)
        {
            var whole = Assert.Single(kept);
            Assert.Equal(WholeCardReason.CutChange, whole.Reason);
            Assert.Equal(backup, WithoutEcc(File.ReadAllBytes(whole.File)));
        }
        else
        {
            Assert.Empty(kept);
        }

        // The card can be changed again.
        bay.PathFiles[CardFile] = Old;
        Assert.Null((await Card(bay).ReadAsync(None)).ReadOnlyReason);
        await Card(bay).ApplyAsync(AddKh2, null, None);
        Assert.Equal(New, bay.PathFiles[CardFile]);
    }

    [Fact]
    public async Task ALeaveWaitsWhileItsBackupCantBeReadNow()
    {
        using var bay = OplBay(Old);
        var job = await CutAsync(bay);
        var backup = Changed(Old, 0x5000);
        File.WriteAllBytes(job.BackupFile!, backup);

        // Another program holds the backup, shared with none.
        CardNews news;
        using (new FileStream(job.BackupFile!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            news = await Offline().AbandonAsync(job, None);
        }

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II is still only read"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout can't read its backup on this PC now: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Close any program that may be using it, then try again.", news.Detail, StringComparison.Ordinal);
        Assert.Equal(job.Id, Assert.Single(Jobs().OpenFor(Source)).Id);
        Assert.Equal(backup, File.ReadAllBytes(job.BackupFile!));
        Assert.False(Directory.Exists(Path.Combine(_root, "PS2 Saves", SaveBackups.WholeCardsFolder)));
        Assert.Equal(CardTexts.DriveNotPutRight, (await Card(bay).ReadAsync(None)).ReadOnlyReason);

        // Let go, it is left, its backup kept.
        Assert.Equal(CardNewsKind.Ok, (await Offline().AbandonAsync(job, None)).Kind);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Equal(backup, WithoutEcc(File.ReadAllBytes(Assert.Single(Backups().WholeCards()).File)));
    }

    [Theory]
    [InlineData("another console")]
    [InlineData("another card")]
    [InlineData("another kind")]
    [InlineData("no backup")]
    [InlineData("a backup elsewhere")]
    public async Task OnlyThisCardsWriteWithABackupOfItsOwnCanBeLeft(string job)
    {
        using var bay = OplBay(Old);
        var open = await CutAsync(bay);
        var other = job switch
        {
            "another console" => open with { Source = Source with { Key = "5eed|" + CardName } },
            "another card" => open with { Source = Source with { Key = "c0ffee|SLUS_203.12_0" } },
            "another kind" => open with { Kind = CardJobKind.WriteDrive },
            "no backup" => open with { BackupFile = null },
            _ => open with { BackupFile = Path.Combine(_root, "elsewhere.bin") },
        };

        await Assert.ThrowsAsync<ArgumentException>(() => Offline().AbandonAsync(other, None));

        Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(open.BackupFile!));
    }

    private static byte[] Changed(byte[] bytes, int at)
    {
        var changed = (byte[])bytes.Clone();
        changed[at] ^= 0xFF;
        return changed;
    }

    private SaveBackupStore Store() => new(TestDatabase.At(Path.Combine(Data, "loadout.sqlite")));

    private CardJobs Jobs() => new(Store(), Data);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, Data), () => Path.Combine(_root, "PS2 Saves"), _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    private OplHddCard Card(FakeLoadoutBay bay) =>
        new(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), VmcFolder, CardName, Source, Jobs(), Backups()) { Clock = new StillClock(Started) };

    // The card with no Loadout Bay to connect to: leaving a change needs none.
    private OplHddCard Offline() =>
        new(_ => throw new InvalidOperationException("Leaving a change needs no connection."), VmcFolder, CardName, Source, Jobs(), Backups()) { Clock = new StillClock(Started) };

    // A write cut after its delete, the card not on the hard disk: its record, open.
    private async Task<CardJobRecord> CutAsync(FakeLoadoutBay bay)
    {
        CutAt(bay, OplCut.AfterTheDelete);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay).ApplyAsync(AddKh2, null, None));
        Heal(bay);
        return Assert.Single(Jobs().OpenFor(Source));
    }
}
