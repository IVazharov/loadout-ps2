using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>
/// Put it back and Put them back after a delete of saves, ended before anything was written: the news says so
/// where the saves are, and keeps the button, which works once the PS2 answers again; once something may
/// have been written it doesn't.
/// </summary>
public sealed class PutBackCutShortTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-put-back-").FullName;
    private readonly StillClock _clock = new(SaveBackupsTests.NextMorning);
    private readonly OperationLog _log = new();
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    public PutBackCutShortTests()
    {
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _jobs = new CardJobs(store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Theory]
    [InlineData(1, 0, "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put it back again. Backups on this PC has the save.")]
    [InlineData(3, 0, "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put them back again. Backups on this PC has the saves.")]
    [InlineData(3, 1, "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put them back again. Backups on this PC has 2 of the 3.")]
    public async Task ThePs2GoneKeepsTheButton(int deleted, int forGood, string told)
    {
        using var bay = Bay();
        var (link, choice) = await DeletedAsync(bay, deleted, forGood);
        bay.HangUpOn = (BayWire.CommandPathList, bay.Commands.Count(command => command == BayWire.CommandPathList) + 1);

        var news = await RunAsync(choice with { Follows = link });

        Assert.Equal((CardNewsKind.Error, "Nothing was restored", told), (news.Kind, news.Headline, news.Detail));
        Assert.Same(link, news.Link);

        // What the connection said is in the log.
        Assert.Contains(_log.Recent, line => line.Contains("memory card 1: The connection to Loadout Bay was lost.", StringComparison.Ordinal));
        bay.HangUpOn = null;
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(choice with { Follows = link })).Kind);
        Assert.Equal(3 - forGood, (await ReadAsync(bay)).Saves.Count);
    }

    [Theory]
    [InlineData(1, 0, "No save was put back. Backups on this PC has the save.")]
    [InlineData(3, 0, "No save was put back. Backups on this PC has the saves.")]
    [InlineData(3, 1, "No save was put back. Backups on this PC has 2 of the 3.")]
    public async Task CancelledBeforeASaveWasWrittenItSaysSoAndKeepsTheButton(int deleted, int forGood, string told)
    {
        using var bay = Bay();
        var (link, choice) = await DeletedAsync(bay, deleted, forGood);
        using var stop = new CancellationTokenSource();

        var news = await RunAsync(choice with { Follows = link }, _ => stop.Cancel(), stop.Token);

        Assert.Equal((CardNewsKind.Warn, "Restoring stopped", told), (news.Kind, news.Headline, news.Detail));
        Assert.Same(link, news.Link);
        Assert.Equal(3 - deleted, (await ReadAsync(bay)).Saves.Count);
    }

    // Another card in the slot: nothing was written, so its own words come with the button, for the card put back in.
    [Fact]
    public async Task ACardThatChangedKeepsTheButtonWithItsOwnWords()
    {
        using var bay = Bay();
        var (link, choice) = await DeletedAsync(bay, 3, 0);
        bay.Cards[0] = new FakeCard().WithSave(Game(4));

        Assert.Equal(CardTexts.CardChanged("memory card 1") with { Link = link }, await RunAsync(choice with { Follows = link }));
    }

    // Written already, in part or all but one: the next Connect, or the news' own words, say what came of it, as before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnceASaveMayBeThereTheButtonGoes(bool cancelled)
    {
        using var bay = Bay();
        var (link, choice) = await DeletedAsync(bay, 3, 0);
        using var stop = new CancellationTokenSource();
        if (!cancelled)
        {
            bay.HangUpOn = (BayWire.CommandPathWrite, bay.Commands.Count(command => command == BayWire.CommandPathWrite) + 1);
        }

        var steps = 0;
        var news = await RunAsync(
            choice with { Follows = link },
            _ =>
            {
                // The first busy line is the job's, then one for each save as it begins.
                if (cancelled && ++steps == 3)
                {
                    stop.Cancel();
                }
            },
            stop.Token);

        Assert.Null(news.Link);
        Assert.NotEqual("Nothing was restored", news.Headline);
        Assert.DoesNotContain("No save was put back", news.Detail, StringComparison.Ordinal);
    }

    // Put it back of a save that is on the card again, with other bytes, deletes that one first;
    // a write that then finds no room changed the card, so the news isn't "Nothing was restored", and the button goes.
    [Fact]
    public async Task ARestoreThatDeletedTheSaveThereBeforeItFailedChangedTheCard()
    {
        using var bay = Bay();
        var (link, _) = await DeletedAsync(bay, 1, 0);
        bay.Cards[0]!.WithSave(Save("BASLUS-99901LOADOUT1", "Loadout test 1", ("icon.sys", 964), ("list.ico", 1_000), ("data.bin", 3_000)));
        var read = await ReadAsync(bay);
        var source = CardSource.OfSlot(BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!, 0);
        var now = new CardTarget(new RealCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), 0, source, _jobs, () => read), read, "Memory card 1", null, []);
        var choice = new RestoreChoice(now, _backups.Of(link.Folder!, link.Card!)[0]);
        bay.PathWriteStatus = path => path.StartsWith("mc0:", StringComparison.Ordinal) ? BayWire.StatusNoSpace : 0;

        var news = await RunAsync(choice with { Follows = link });

        Assert.Null(news.Link);
        Assert.NotEqual("Nothing was restored", news.Headline);
        Assert.DoesNotContain("No save was put back", news.Detail, StringComparison.Ordinal);
    }

    // Restore… of the toolbar follows no link, and gets none.
    [Fact]
    public async Task RestoreKeepsItsOwnWords()
    {
        using var bay = Bay();
        var (_, choice) = await DeletedAsync(bay, 1, 0);
        using var stop = new CancellationTokenSource();

        var news = await RunAsync(choice, _ => stop.Cancel(), stop.Token);

        Assert.Equal(CardTexts.Stopped(CardWork.Restore, [], 1), news);
    }

    // The same when it ends before its question: while the card is read again behind its busy line (CardJobLife).
    [Fact]
    public async Task TheSameBeforeItsQuestion()
    {
        var link = new CardNewsLink(CardNewsLinkKind.PutThemBack, CardTexts.PutThemBackLink) { Saves = [("A", "1"), ("B", "2")] };
        var noted = new List<Exception>();
        using var stop = new CancellationTokenSource();
        var frame = new CardJobFrame(CardWork.Restore, 2, stop.Token) { Follows = link, Note = noted.Add };
        async Task<CardNews?> EndAsync(Exception ex, CardJobFrame of)
        {
            CardNews? shown = null;
            await CardJobLife.RunAsync(() => Task.FromException<CardNews?>(ex), of, _ => { }, news => shown = news);
            return shown;
        }

        var lost = new LoadoutBayException("Loadout Bay could not be reached at 10.0.0.1:12345.");
        var gone = await EndAsync(lost, frame);
        Assert.Equal(
            (CardNewsKind.Error, "Nothing was restored", "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put them back again. Backups on this PC has the saves."),
            (gone!.Kind, gone.Headline, gone.Detail));
        Assert.Same(link, gone.Link);
        Assert.Equal([lost], noted);

        // A failure told by its own words, with the button; an older Loadout Bay isn't a PS2 that doesn't answer.
        var old = new LoadoutBayException("This Loadout Bay is too old to read the PS2's memory cards. Update Loadout Bay.") { NeedsNewerBay = true };
        Assert.Equal(CardTexts.JobFailed(CardWork.Restore, old.Message, [], 2) with { Link = link }, await EndAsync(old, frame));
        Assert.Equal([lost], noted);

        // An error nothing handled may have written: as before.
        Assert.Equal(CardTexts.JobStopped, await EndAsync(new ArgumentException("x"), frame));

        stop.Cancel();
        var stopped = await EndAsync(new OperationCanceledException(), frame);
        Assert.Equal((CardNewsKind.Warn, "Restoring stopped", "No save was put back. Backups on this PC has the saves."), (stopped!.Kind, stopped.Headline, stopped.Detail));
        Assert.Same(link, stopped.Link);
        Assert.Null(await EndAsync(new OperationCanceledException(), frame with { Follows = null }));

        // Its question answered with Cancel: no news, so the delete's, with its button, stays.
        Assert.Null(await CardJobLife.RunAsync(() => Task.FromResult<CardNews?>(null), frame, _ => { }, _ => { }));
    }

    private static SaveContent Game(int n) => Save($"BASLUS-9990{n}LOADOUT{n}", "Loadout test " + n, ("icon.sys", 964), ("list.ico", 1_000), ("data.bin", 2_000));

    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = new FakeCard().WithSave(Game(1)).WithSave(Game(2)).WithSave(Game(3));
        bay.Cards[1] = null;
        return bay;
    }

    private static async Task<CardRead> ReadAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, None)).Cards[0];
    }

    // The first saves deleted, the last of them for good, and what the link of that news then puts back.
    private async Task<(CardNewsLink Link, CardChoice Choice)> DeletedAsync(FakeLoadoutBay bay, int deleted, int forGood)
    {
        async Task<CardTarget> TargetAsync()
        {
            var read = await ReadAsync(bay);
            var source = CardSource.OfSlot(BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!, 0);
            return new CardTarget(new RealCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), 0, source, _jobs, () => read), read, "Memory card 1", null, []);
        }

        var on = await TargetAsync();
        var rows = on.Read.Saves.Take(deleted).ToList();
        var news = await RunAsync(new DeleteChoice(on, [.. rows.Take(deleted - forGood)], [.. rows.Skip(deleted - forGood)]));
        var link = news.Link!;
        var now = await TargetAsync();
        return (link, link.Kind == CardNewsLinkKind.PutBack
            ? new RestoreChoice(now, _backups.Of(link.Folder!, link.Card!)[0])
            : (CardChoice)CardActions.PlanPutBack(_backups, now, link.Card!, link.Saves, _ => null, link.Others).Choice(0, false)!);
    }

    private Task<CardNews> RunAsync(CardChoice choice, Action<CardNews>? told = null, CancellationToken ct = default) =>
        new CardJobRunner(_backups, _jobs, _log, _clock).RunAsync(choice, _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(told ?? (_ => { })), ct);
}
