using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// G10: a write of OPL's card on the PS2's hard disk run as a card job (<see cref="CardJobRunner"/>; Add from a file… here,
/// which writes the card as Copy to… does), with Loadout Bay failing or not answering at each step. Whatever happens, the job
/// ends with its news; the card's record and its backup go only once the card is proved the new one or the one from before;
/// and while a write that failed is put back, a whole write and read again, the busy line says so, with closing's wait.
/// A reply that never comes is a connection closed unanswered here (<see cref="FakeLoadoutBay.HangUpOn"/>): the client gives
/// up on a reply after its 30 seconds the same way, a <see cref="LoadoutBayException"/> without a status.
/// </summary>
public sealed class OplHddCardJobTests : IDisposable
{
    private const string Name = "OPL's card for Kingdom Hearts II";

    private static readonly CardSource Source = SaveBackupsTests.OplCard;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-opl-hdd-job-").FullName;

    private readonly List<CardNews> _busy = [];

    private readonly OperationLog _log = new();

    public static TheoryData<OplCut> Cuts => [.. Enum.GetValues<OplCut>()];

    private string Data => Path.Combine(_root, "data");

    private string JobFolder => Path.Combine(Data, "card-jobs");

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task AReadBackLoadoutBayFailsPutsTheCardBackUnderItsOwnBusyLineAndTheJobEndsWithItsNews()
    {
        // G's picture: the backup's read (~128 s on PCSX2), the write (a few seconds) and its read-back (~128 s), which fails
        // with Loadout Bay's status; then the card is put back as it was, a whole write and read again (~130 s more), the
        // record and its backup going only once the card reads back as its backup; the job ends with its Error.
        using var bay = OplBay(Old);
        var commits = 0;
        var failed = false;
        bay.BeforePathRequest = (command, _) => commits += command == BayWire.CommandPathCommit ? 1 : 0;
        bay.PathReadStatus = path =>
        {
            if (path != CardFile || commits != 1 || failed)
            {
                return 0;
            }

            failed = true;
            return BayWire.StatusIo;
        };
        var (card, to) = await TargetAsync(bay);
        var from = bay.Commands.Count;

        var news = await RunAsync(new AddChoice(to, [SaveBackupsTests.Kh2Save()]));

        Assert.Equal((CardNewsKind.Error, Name + " couldn't be written"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout put it back as it was: ", news.Detail, StringComparison.Ordinal);
        Assert.Equal(
            [
                BayWire.CommandHello,
                BayWire.CommandPathList,
                BayWire.CommandPathRead,
                BayWire.CommandPathDelete,
                BayWire.CommandPathWrite,
                BayWire.CommandPathCommit,
                BayWire.CommandPathRead,
                BayWire.CommandPathDelete,
                BayWire.CommandPathWrite,
                BayWire.CommandPathCommit,
                BayWire.CommandPathRead,
                BayWire.CommandFileRuns,
            ],
            Steps(bay.Commands.Skip(from)));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));

        // The write's busy line, then the put-back's own: each a step no Cancel stops, closing waiting with its words.
        Assert.Equal(["Writing " + Name, "Putting " + Name + " back as it was"], _busy.Select(line => line.Headline));
        var back = _busy[^1];
        Assert.Equal(
            (CardNewsKind.Busy, "Its change didn't go through. Leave the PS2 on until Loadout says it's done.", "Putting a card back"),
            (back.Kind, back.Detail, back.RailLine));
        Assert.Equal("Loadout is putting " + Name + " back as it was, after a change that didn't finish. Wait until it's done: stopping now could leave the card unusable.", back.NoStop);
        Assert.NotNull(_busy[0].NoStop);
        Assert.Equal(CardKind.OplOnHdd, card.Kind);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("not as written")]
    [InlineData("in pieces")]
    public async Task EveryWriteThatFailsWhileConnectedIsPutBackUnderItsBusyLine(string how)
    {
        using var bay = OplBay(Old);
        var runs = (BayFolder.Vmc, CardName + ".bin");
        switch (how)
        {
            case "refused":
                var refused = 0;
                bay.PathWriteStatus = path => path == CardFile && refused++ == 0 ? BayWire.StatusNoSpace : 0;
                break;
            case "not as written":
                var commits = 0;
                var changed = false;
                bay.BeforePathRequest = (command, _) =>
                {
                    commits += command == BayWire.CommandPathCommit ? 1 : 0;
                    if (command == BayWire.CommandPathRead && commits == 1 && !changed)
                    {
                        changed = true;
                        var spoiled = (byte[])bay.PathFiles[CardFile].Clone();
                        spoiled[100_000] ^= 0xFF;
                        bay.PathFiles[CardFile] = spoiled;
                    }
                };
                break;
            default:
                bay.FileRuns[runs] = BayWire.VmcMaxRuns;
                bay.BeforeCommand = command =>
                {
                    if (command == BayWire.CommandFileRuns && bay.Commands.Count(seen => seen == command) == 2)
                    {
                        bay.FileRuns[runs] = 2;
                    }
                };
                break;
        }

        var (_, to) = await TargetAsync(bay);
        var news = await RunAsync(new AddChoice(to, [SaveBackupsTests.Kh2Save()]));

        Assert.Equal(CardNewsKind.Error, news.Kind);
        Assert.StartsWith(Name + " couldn't be written", news.Headline, StringComparison.Ordinal);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Equal("Putting " + Name + " back as it was", _busy[^1].Headline);
    }

    [Theory]
    [MemberData(nameof(Cuts))]
    public async Task AReplyThatNeverComesAtAnyStepEndsTheJobWithItsNewsAndKeepsTheRecordAndItsBackup(OplCut cut)
    {
        using var bay = OplBay(Old);
        var (_, to) = await TargetAsync(bay);
        CutAt(bay, cut);

        var news = await RunAsync(new AddChoice(to, [SaveBackupsTests.Kh2Save()]));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be added",
                "Their files are still on this PC. The connection was lost while Loadout was writing " + Name + ". Choose Connect again: Loadout checks that card and puts it back as it was if needed."),
            news);
        Assert.Equal(AfterCut(cut), bay.PathFiles.GetValueOrDefault(CardFile));
        var job = Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));
        Assert.DoesNotContain(_busy, line => line.Headline.StartsWith("Putting", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(CardWork.Add)]
    [InlineData(CardWork.Copy)]
    public async Task AReplyThatNeverComesForTheBackupsReadChangesNothingAndSaysSo(CardWork work)
    {
        // Round 3a's Minor 2 (J3): the card only read for its backup, no record opened and nothing written: the job's words for
        // an end that wrote nothing, never "… was writing … Connect again: Loadout puts its backup back".
        using var bay = OplBay(Old);
        var (_, to) = await TargetAsync(bay);
        var backups = Backups();
        var kh2 = SaveBackupsTests.Kh2Save();
        backups.BackUp(kh2, SaveBackupsTests.Card1, null);
        CardChoice choice = work == CardWork.Add
            ? new AddChoice(to, [kh2])
            : new CopyChoice(new CopyFrom(null, backups), to, [CardActions.BackupRow(Assert.Single(backups.AllSaves()))], DeleteAfter: false);
        bay.HangUpOn = (BayWire.CommandPathRead, bay.Commands.Count(seen => seen == BayWire.CommandPathRead) + 1);

        var news = await RunAsync(choice);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                work == CardWork.Add ? "Nothing was added" : "Nothing was copied",
                "Loadout couldn't read " + Name + ": The connection to Loadout Bay was lost."),
            news);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.False(Directory.Exists(JobFolder) && Directory.EnumerateFiles(JobFolder).Any());
    }

    [Theory]
    [InlineData(BayWire.CommandPathDelete)]
    [InlineData(BayWire.CommandPathWrite)]
    [InlineData(BayWire.CommandPathRead)]
    [InlineData(BayWire.CommandFileRuns)]
    public async Task APutBackWhoseReplyNeverComesKeepsTheRecordAndItsBackupAndTheJobEndsWithItsNews(uint step)
    {
        // The write is refused once; then Loadout Bay stops answering at a step of the put-back.
        using var bay = OplBay(Old);
        var refused = 0;
        bay.PathWriteStatus = path => path == CardFile && refused++ == 0 ? BayWire.StatusIo : 0;
        var (_, to) = await TargetAsync(bay);
        bay.BeforeCommand = command =>
        {
            if (refused > 0 && command == step && bay.HangUpOn is null)
            {
                bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command));
            }
        };

        var news = await RunAsync(new AddChoice(to, [SaveBackupsTests.Kh2Save()]));

        Assert.Equal(CardNewsKind.Error, news.Kind);
        var job = Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));
        Assert.Equal("Putting " + Name + " back as it was", _busy[^1].Headline);
    }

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

    private SaveBackupStore Store() => new(Path.Combine(Data, "loadout.sqlite"));

    private CardJobs Jobs() => new(Store(), Data);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, Data), () => Path.Combine(_root, "PS2 Saves"), _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    // OPL's card on the fake's hard disk, read as the tab reads it, and its target.
    private async Task<(OplHddCard Card, CardTarget Target)> TargetAsync(FakeLoadoutBay bay)
    {
        var card = new OplHddCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), VmcFolder, CardName, Source, Jobs(), Backups()) { Clock = new StillClock(Started) };
        return (card, CardActions.Target(card, await card.ReadAsync(CancellationToken.None), []));
    }

    private Task<CardNews> RunAsync(CardChoice choice) =>
        new CardJobRunner(Backups(), Jobs(), _log, new StillClock(Started)).RunAsync(
            choice,
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_busy.Add),
            CancellationToken.None);
}
