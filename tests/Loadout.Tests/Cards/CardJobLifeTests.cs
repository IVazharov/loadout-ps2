using Loadout.Bay;
using Microsoft.Data.Sqlite;

namespace Loadout.Cards;

/// <summary>
/// A Memory cards tab's job, from its start to its one end (task 17's fix round 1, F1 and F2): whatever its plan, its
/// question or its run throws, it ends once, with the news it ends with: a card the plan's read found changed or taken out
/// told as the runner tells it (M13, M14, M19), another card failure as the job's, a cancel with none, and anything else as
/// the job's Error, for the log as well.
/// </summary>
public sealed class CardJobLifeTests
{
    private static readonly CardSource Card2 = new(CardSourceKind.Ps2Slot, "c0ffee|2", "Memory card 2", "Memory card 2", "memory card 2");

    private static readonly CardSource DriveKh2 = new(
        CardSourceKind.OplOnDrive, "x|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)");

    private static readonly CardNews Stopped =
        new(CardNewsKind.Error, "The card job stopped", "Loadout met an error it didn't expect. The Logs page has the details.");

    [Fact]
    public async Task AJobEndsOnceWithItsNews()
    {
        var news = new CardNews(CardNewsKind.Ok, "2 saves copied to memory card 2", "They're on memory card 1 as well.");
        var (ended, unexpected) = (new List<CardNews?>(), new List<Exception>());

        Assert.Same(news, await CardJobLife.RunAsync(() => Task.FromResult<CardNews?>(news), Frame(), unexpected.Add, ended.Add));
        Assert.Equal([news], ended);

        // A question answered with Cancel: no news, ended all the same.
        ended.Clear();
        Assert.Null(await CardJobLife.RunAsync(() => Task.FromResult<CardNews?>(null), Frame(), unexpected.Add, ended.Add));
        Assert.Equal([(CardNews?)null], ended);
        Assert.Empty(unexpected);
    }

    [Fact]
    public async Task APlansReadThatFindsTheCardChangedOrTakenOutIsToldAsTheRunnerTellsIt()
    {
        var memoryCard2 = Target(Card2, CardKind.Ps2Slot);

        // M13: the card changed since the page's read.
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "Memory card 2 changed since Loadout read it", "Loadout read it again and changed nothing. Check the saves and try again."),
            await EndOf(new CardReadFailedException(memoryCard2, new CardChangedException("Loadout Bay says another card was put in."))));

        // M14: taken out, nothing done.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 2 isn't in the PS2", "Nothing changed on it. Put it back and choose Connect again."),
            await EndOf(new CardReadFailedException(memoryCard2, new CardTakenOutException([], string.Empty))));

        // M19: a drive's card's drive taken out.
        var drive = Target(DriveKh2, CardKind.OplOnDrive) with { Drive = "USBSTICK (X:)" };
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "USBSTICK (X:) was taken out", "Nothing was added before that. Plug it in again to see its cards."),
            await EndOf(new CardReadFailedException(drive, new CardTakenOutException([], string.Empty)), CardWork.Add));

        // Any other card failure: the job's, nothing done.
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Copying stopped", "Loadout Bay closed the connection. Nothing was copied."),
            await EndOf(new CardReadFailedException(memoryCard2, new LoadoutBayException("Loadout Bay closed the connection."))));
    }

    [Fact]
    public async Task ACancelEndsWithNoNewsAndAnythingElseAsTheJobsErrorForTheLogToo()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var (ended, unexpected) = (new List<CardNews?>(), new List<Exception>());

        // The job's own Cancel: nothing to tell.
        Assert.Null(await CardJobLife.RunAsync(() => throw new OperationCanceledException(stop.Token), Frame() with { Stop = stop.Token }, unexpected.Add, ended.Add));
        Assert.Equal([(CardNews?)null], ended);
        Assert.Empty(unexpected);

        // A cancel not of the job's own, a list of backups that can't be read, a save file's reader that breaks: the job ends
        // all the same, with its Error, and the error goes to the log.
        foreach (var failure in new Exception[] { new OperationCanceledException(), new SqliteException("database is locked", 5), new ArgumentOutOfRangeException("count") })
        {
            ended.Clear();
            unexpected.Clear();
            Assert.Equal(Stopped, await CardJobLife.RunAsync(() => throw failure, Frame(), unexpected.Add, ended.Add));
            Assert.Equal([Stopped], ended);
            Assert.Same(failure, Assert.Single(unexpected));
        }

        // A card failure that isn't a plan's read (a backup that couldn't be listed): the job's, not for the log.
        ended.Clear();
        unexpected.Clear();
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Copying stopped", "The disk is full. Nothing was copied."),
            await CardJobLife.RunAsync(() => throw new IOException("The disk is full."), Frame(), unexpected.Add, ended.Add));
        Assert.Empty(unexpected);
    }

    private static CardJobFrame Frame() => new(CardWork.Copy, 2, CancellationToken.None);

    private static async Task<CardNews?> EndOf(Exception failure, CardWork work = CardWork.Copy)
    {
        var ended = new List<CardNews?>();
        var news = await CardJobLife.RunAsync(() => throw failure, Frame() with { Work = work, Of = 3 }, _ => { }, ended.Add);
        Assert.Equal([news], ended);
        return news;
    }

    private static CardTarget Target(CardSource source, CardKind kind) =>
        new(new NamedCard(source, kind), new CardRead(CardState.Ready, 8000, 8000, [], null, null, null), source.Name, null, []);

    /// <summary>A card that is only named: the job's end never reads or changes it.</summary>
    private sealed class NamedCard(CardSource source, CardKind kind) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct) => throw new NotSupportedException();

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
