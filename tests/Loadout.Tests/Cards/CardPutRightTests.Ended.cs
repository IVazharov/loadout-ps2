using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>What fix round 16's re-review found of how a change ended, and of a card swapped as the put-right reads it (M2, M4, M8).</summary>
public sealed partial class CardPutRightTests
{
    // M2: a write that fails with the card in its slot, whose clean-up fails too, isn't one the card taken out, the PS2 going off
    // or a lost connection cut short: the next Connect says that Loadout couldn't finish it.
    [Theory]
    [InlineData("a copy")]
    [InlineData("a delete")]
    [InlineData("a format")]
    public async Task AChangeThatFailedWithTheCardThereIsToldAsThat(string change)
    {
        var card = new FakeCard().WithSave(Other);
        if (change == "a delete")
        {
            card.WithSave(ThreeFiles);
        }

        using var bay = CardBay(card);
        var backup = Backups().BackUp(ThreeFiles, Slot(bay), Title).File;
        var real = Real(bay, await ReadAsync(bay));
        bay.PathWriteStatus = path => path.EndsWith("extra.bin", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        bay.PathDeleteStatus = _ =>
        {
            if (change == "a delete")
            {
                card.Remove(DataBin);
            }

            return BayWire.StatusIo;
        };
        bay.FormatStatus = (BayWire.StatusIo, string.Empty);
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandCardFormat)
            {
                card.Kind = BayCardKind.Ps2Unformatted;
            }
        };

        await Assert.ThrowsAsync<LoadoutBayException>(() => change switch
        {
            "a copy" => real.ApplyAsync([new WriteSave(ThreeFiles) { Title = Title }], null, None),
            "a delete" => real.ApplyAsync([new DeleteSave(Kh2) { Title = Title, BackupFile = backup }], null, None),
            _ => real.FormatAsync(backup, None),
        });

        Assert.Equal(CardJobEnd.Failed, Assert.Single(Jobs().OpenForConsole(Key(bay))).Ended);
        bay.PathWriteStatus = null;
        bay.PathDeleteStatus = null;
        bay.BeforeCommand = null;
        var finding = Assert.Single(await FindAsync(bay));
        var told = finding.Question?.Body ?? finding.News!.Detail;
        Assert.Contains("Loadout couldn't finish " + (change == "a copy" ? "copying" : change == "a delete" ? "deleting" : "formatting") + " ", told, StringComparison.Ordinal);
        Assert.DoesNotContain("was lost", told, StringComparison.Ordinal);
    }

    // A Cancel whose clean-up the card refuses: the copy's part is still there, and nothing was taken out, went off or was lost.
    [Fact]
    public async Task ACancelWhoseCleanUpFailsIsToldAsACopyLoadoutCouldntFinish()
    {
        using var bay = CardBay(new FakeCard().WithSave(Other));
        var real = Real(bay, await ReadAsync(bay));
        using var stop = new CancellationTokenSource();
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathCommit && path.EndsWith("data.bin", StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        };
        bay.PathDeleteStatus = _ => BayWire.StatusIo;

        await Assert.ThrowsAnyAsync<Exception>(() => real.ApplyAsync([new WriteSave(ThreeFiles) { Title = Title }], null, stop.Token));

        Assert.Equal(CardJobEnd.Failed, Assert.Single(Jobs().OpenForConsole(Key(bay))).Ended);
        bay.BeforePathRequest = null;
        bay.PathDeleteStatus = null;
        var finding = Assert.Single(await FindAsync(bay));
        var told = finding.Question?.Body ?? finding.News!.Detail;
        Assert.Contains("Loadout couldn't finish copying ", told, StringComparison.Ordinal);
        Assert.DoesNotContain("was lost", told, StringComparison.Ordinal);
    }

    // M4: a delete whose record waited, its rest then deleted in the PS2's browser: what is said is true of that too.
    [Fact]
    public async Task ASaveDeletedInThePs2sBrowserWhileItsRecordWaitedIsSaidToBeGone()
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        await PartlyDeletedAsync(bay, card, save);
        bay.FailReads("mc0:/" + Kh2 + "/icon.sys", 52);
        Assert.Empty(await FindAsync(bay));
        card.Remove(Kh2);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is no longer on memory card 1", "Backups on this PC has it."), Assert.Single(await FindAsync(bay)).News);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // M8: another card put in between two of the put-right's reads, with the same other saves and a KINGDOM HEARTS II of its own:
    // its bytes are never taken for the first card's, whose part would then be told as changed since and its record closed, the
    // part a whole version to the next automatic backup. The record waits, nothing noted, asked or said of either.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ACardSwappedWhileThePutRightReadsItLeavesTheRecordWaiting(int at)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(ThreeFiles) { Title = Title }]);
        card.PutUnreadable(Kh2 + "/extra.bin", Cut, ThreeFiles.Files[1].Data[..24], DateTime.UtcNow);
        var reads = 0;
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path.StartsWith("mc0:/" + Kh2, StringComparison.Ordinal) && ++reads == at)
            {
                bay.SwapCard(0, new FakeCard().WithSave(Other).WithSave(Save(Kh2, Title, ("data.bin", 2_500), ("extra.bin", 1_900), ("icon.sys", 964))));
            }
        };

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(0, Notes());
    }
}
