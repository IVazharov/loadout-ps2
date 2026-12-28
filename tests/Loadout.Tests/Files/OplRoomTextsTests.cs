using System.Globalization;
using Loadout.Apps;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Images;
using Loadout.Updates;

namespace Loadout.Files;

/// <summary>
/// What the pages say where OPL's partition is full, byte for byte: with the link to a bigger one, and where Loadout can't make it
/// bigger, with a way that works.
/// </summary>
public sealed class OplRoomTextsTests : IDisposable
{
    private const string MakeRoom = "To make room, delete memory cards no game uses, or apps.";

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public OplRoomTextsTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    // T1: Artwork.
    [Fact]
    public void ArtworkThatFoundNoRoom()
    {
        const string See = "Open the game list in OPL to see them.";
        Assert.Equal(("Sent 9 of 12 pictures", "OPL's partition is full, so 3 weren't sent.", false), Sent(9, 12, 0, failed: 3, full: 3, bigger: true));
        Assert.Equal(("Sent 0 of 1 picture", "OPL's partition is full, so 1 wasn't sent.", false), Sent(0, 1, 0, failed: 1, full: 1, bigger: true));
        Assert.Equal(("Sent 9 of 12 pictures", "OPL's partition is full, so 3 weren't sent. " + MakeRoom, false), Sent(9, 12, 0, failed: 3, full: 3, bigger: false));
        Assert.Equal(
            ("Sent 7 of 12 pictures", "OPL's partition is full, so 3 weren't sent. 4 were there already. 2 pictures couldn't be written: Logs has the reasons.", false),
            Sent(7, 12, 4, failed: 5, full: 3, bigger: true));

        static (string, string, bool) Sent(int sent, int of, int kept, int failed, int full, bool bigger) =>
            ArtworkTexts.Sent("the PS2", "Sent", sent, of, kept, 0, 0, failed, See, full: full, bigger: bigger);
    }

    // T2 and T3: Install's result.
    [Fact]
    public void WhatAnInstallLeftOutForWantOfRoom()
    {
        const string Art = "It has no artwork: OPL's partition is full.";
        const string Card = "OPL's partition is full. Make it bigger, or delete cards no game uses on PS2 Setup's Memory cards tab. Then choose Give memory cards… on Installed Games.";
        var oneUnused = new OplCardsInUse(1, AllUsed: false);
        const string CardToday = "OPL's partition is full. Delete cards no game uses on PS2 Setup's Memory cards tab, then choose Give memory cards… on Installed Games.";
        Assert.Equal((Card, CardToday), (CardTexts.InstallNoRoomForCard(8, oneUnused, false, bigger: true), CardTexts.InstallNoRoomForCard(8, oneUnused, false)));
        foreach (var use in new[] { new OplCardsInUse(0, AllUsed: true), new OplCardsInUse(0, AllUsed: false), null })
        {
            Assert.Equal("OPL's partition is full. Make it bigger, then choose Give memory cards… on Installed Games.", CardTexts.InstallNoRoomForCard(8, use, false, bigger: true));
            Assert.Equal("OPL's partition is full." + (use?.AllUsed == true ? " Every card there is used by a game." : string.Empty), CardTexts.InstallNoRoomForCard(8, use, false));
        }

        var card = new InstallCardLeft(InstallCardWhy.NoRoom, InstallCardHas.None, "No memory card: " + CardToday) { SizeMb = 8, Room = CardToday, Grows = Card, OpensCards = true };
        Assert.Equal((Art, true, false, 40_000L), Said(true, Result(art: 40_000)));
        Assert.Equal((Art + " " + MakeRoom, false, false, 40_000L), Said(false, Result(art: 40_000)));
        Assert.Equal(("2 of the games have no artwork: OPL's partition is full.", true, false, 80_000L), Said(true, Result(art: 40_000), Result(art: 40_000), Result()));
        Assert.Equal((Card, true, true, 8L << 20), Said(true, Result(card)));
        Assert.Equal((CardToday, false, true, 8L << 20), Said(false, Result(card)));
        Assert.Equal((Card, true, true, 16L << 20), Said(true, Result(card), Result(card)));

        // Said once that it is full; and that a part of the artwork is missing, which nothing said before.
        Assert.Equal((Card + " It has no artwork either.", true, true, (8L << 20) + 40_000), Said(true, Result(card, 40_000)));
        Assert.Equal((Card + " 2 of the games have no artwork either.", true, true, (16L << 20) + 80_000), Said(true, Result(card, 40_000), Result(card, 40_000)));
        Assert.Equal(("Some of its artwork is missing: OPL's partition is full.", true, false, 40_000L), Said(true, Result(art: 40_000, some: true)));
        Assert.Equal(("Some artwork is missing: OPL's partition is full.", true, false, 40_000L), Said(true, Result(art: 40_000, some: true), Result()));

        // One for which there is no picture has that in its row alone; one missing for another reason: the Detail column has each one's.
        Assert.Equal(("1 of the games has no artwork: OPL's partition is full.", true, false, 40_000L), Said(true, Result(art: 40_000), Result() with { ArtworkMissing = true }));
        Assert.Equal(
            ("2 games got no artwork: the Detail column says why.", true, false, 40_000L),
            Said(true, Result(art: 40_000) with { ArtworkWhy = "Its artwork wasn't sent: Full." }, Result() with { ArtworkMissing = true, ArtworkWhy = "No artwork: is this PC on the internet?" }));
        Assert.Equal((Art, true, false, 40_000L), Said(true, Result(art: 40_000) with { ArtworkWhy = "Its artwork wasn't sent: Full." }));

        // A bigger card than fits, and an old one that stays: the size that didn't fit counts, and the sentence stays as it is.
        var stays = CardTexts.InstallOldCardStays(64);
        Assert.Equal((stays, true, true, 64L << 20), Said(true, Result(new InstallCardLeft(InstallCardWhy.OldStays, InstallCardHas.Old, stays) { SizeMb = 64, Room = stays })));

        // Nothing of it for a card that failed otherwise.
        Assert.Equal(0, Said(true, Result(new InstallCardLeft(InstallCardWhy.Other, InstallCardHas.None, "x"))).Wanted);

        static (string Detail, bool Bigger, bool Warns, long Wanted) Said(bool bigger, params BayQueueResult[] results)
        {
            var said = InstallQueueSummary.Installed(results, InstallTarget.Ps2("10.0.0.2"), bigger);
            return (said.Detail, bigger, said.Warns, InstallQueueSummary.NoRoomFor(results));
        }

        static BayQueueResult Result(InstallCardLeft? card = null, long art = 0, bool some = false) => new(
            new QueuePreviewItem { SourceFile = "game.iso", DetectedTitle = "Game", Status = QueueItemStatus.Ready }, BayInstallOutcome.Installed, "x")
            {
                CardLeftOut = card, ArtworkMissing = art > 0 && !some, ArtworkNoRoom = art,
            };
    }

    // T5: why the update wasn't made, by the version that runs; the other way stays where a card can go.
    [Fact]
    public void LoadoutBayWasntUpdated()
    {
        var room = new BayUpgradeRoom(2_831_155, 3_670_016);
        const string T5 = "OPL's partition is too full: 2.7 MB is free, and it needs 3.5 MB. Loadout Bay 0.11.2 works until then.";
        Assert.Equal((T5, false), BayUpdateTexts.NoRoom(room, "0.11.2", bigger: true));
        Assert.Equal((T5, false), BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(0, true) }, "0.11.2", bigger: true));
        Assert.Equal(
            ("OPL's partition is too full: 2.7 MB is free, and it needs 3.5 MB. Make it bigger, or delete a card no game uses, then Connect again. Loadout Bay 0.11.2 works until then.", true),
            BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(2, false) }, "0.11.2", bigger: true));

        // One that gave no version Loadout can read.
        Assert.Equal("OPL's partition is too full: 2.7 MB is free, and it needs 3.5 MB. The one there works until then.", BayUpdateTexts.NoRoom(room, "?", bigger: true).Detail);

        // Where it can't be made bigger, as it was.
        Assert.Equal(
            ("It needs 3.5 MB in OPL's partition, which has 2.7 MB free. Delete a card no game uses, then Connect again. The one there works until then.", true),
            BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(2, false) }, "0.11.2", bigger: false));
    }

    // T6: Apps.
    [Fact]
    public void AnAppThatDoesntFit()
    {
        var tight = AppInstaller.Plan([], BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=300000\n"), KnownApps.Nhddl, "NHDDL", 1_100_000, false);
        const string Bigger = "Make the partition bigger, or remove an app you don't use, then try again.";
        const string Today = "Remove an app you don't use, then try again.";
        Assert.Equal(("NHDDL doesn't fit", "It needs 1.1 MB; OPL's partition has 0.3 MB free. " + Bigger), AppsPage.DoesntFit("NHDDL", tight, bigger: true));
        Assert.Equal(("NHDDL doesn't fit", "It needs 1.1 MB; OPL's partition has 0.3 MB free. " + Today), AppsPage.DoesntFit("NHDDL", tight));
        Assert.Equal(("OPL and Loadout Bay don't fit", "Together they need 6.2 MB; OPL's partition has 3.1 MB free. " + Bigger), AppsPage.DoesntFitWithBay("OPL", 6_500_000, 3_250_000, bigger: true));
        Assert.Equal(("Loadout Bay doesn't fit", "It needs 4.5 MB; OPL's partition has 2.7 MB free. " + Bigger), AppsPage.BayDoesntFit(4_720_000, 2_831_155, bigger: true));
        Assert.Equal(("Loadout Bay doesn't fit", "It needs 4.5 MB; OPL's partition has 2.7 MB free. " + Today), AppsPage.BayDoesntFit(4_720_000, 2_831_155));

        // Before the previous versions go for good: a bigger partition keeps them.
        Assert.Equal((string.Empty, "Make OPL's partition bigger… to keep them."), (AppsPage.MakeRoom("NHDDL", tight, []).Note, AppsPage.MakeRoom("NHDDL", tight, [], bigger: true).Note));
    }

    [Theory]
    [InlineData(1, "0.1 MB")]
    [InlineData((999L << 20) + (1 << 18), "999 MB")]
    [InlineData((999L << 20) + (1 << 19), "1.0 GB")]
    [InlineData(1000L << 20, "1.0 GB")]
    [InlineData(1024L << 20, "1.0 GB")]
    [InlineData(1200L << 20, "1.2 GB")]
    [InlineData(7982L << 20, "7.8 GB")]
    [InlineData(40L << 30, "40.0 GB")]
    public void FromAThousandMegabytesOnASizeIsInGigabytes(long bytes, string said) => Assert.Equal(said, AppsPage.Size(bytes));

    [Fact]
    public void TwoSizesThatWouldReadTheSameKeepWhatTellsThem()
    {
        Assert.Equal(("1.0 GB", "1.5 GB"), AppsPage.Sizes(1L << 30, 3L << 29));
        Assert.Equal(("1,028.0 MB", "1,024.0 MB"), AppsPage.Sizes(1028L << 20, 1024L << 20));
        Assert.Equal(("1.0 GB", "59 MB"), AppsPage.Sizes(1L << 30, 59L << 20));
    }

    // The room for Loadout Bay's next update and 16 MB: at the byte.
    [Fact]
    public void OplsPartitionIsGettingFullBelowTheUpdatesRoomAnd16Megabytes()
    {
        const long Elf = 4_729_880;
        const string Folder = "hdd0:+OPL/APPS/Loadout-Bay";
        PsApp bay = new("Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", Elf, null, null, "0.12.0", HasBackup: false, IsLoadoutBay: true, [])
        {
            Path = Folder, Files = [new PsAppFile(Folder + "/loadout-bay.elf", Elf)],
        };
        var enough = Elf + BayUpgrade.SaveOverheadBytes + (16L << 20);
        Assert.Equal((false, true), (Full(enough, bay), Full(enough - 1, bay)));

        // Without a copy of it there, only the 16 MB; and nothing without OPL's partition.
        Assert.Equal((false, true), (Full(16L << 20), Full((16L << 20) - 1)));
        Assert.False(AppsPage.IsGettingFull(new AppsScene([], BayConsoleInfo.Parse("opl_partition=\nopl_free=0\n"), new BayEntryPlan(BayEntryState.CantAdd, [], string.Empty), "0.12.0")));

        // Beside the link the page says why.
        Assert.Equal("Loadout Bay 0.12.0 · OPL's partition is almost full", AppsPage.AlmostFull("Loadout Bay 0.12.0"));

        static bool Full(long free, params PsApp[] apps) => AppsPage.IsGettingFull(Scene(free, apps));
        static AppsScene Scene(long free, params PsApp[] apps) =>
            new(apps, BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=" + free.ToString(CultureInfo.InvariantCulture) + "\n"), new BayEntryPlan(BayEntryState.CantAdd, [], string.Empty), "0.12.0");
    }

    // A card that can't go back: the button beside the sentence that has both ways.
    [Fact]
    public void ACardWithoutRoomToGoBack()
    {
        var asked = CardTexts.CardBackNoRoom("OPL's card for Narnia", 8, 2_300_000, bigger: true);
        Assert.Equal(
            ("There isn't room for OPL's card for Narnia", "It needs 8 MB, and 2.1 MB is free. Its backup stays under WHOLE-CARD BACKUPS. Make OPL's partition bigger, or delete a card no game uses, then try again.",
                "Make OPL's partition _bigger…", "OK"),
            (asked.Title, asked.Body, asked.Confirm, asked.Cancel));
        var today = CardTexts.CardBackNoRoom("OPL's card for Narnia", 8, 2_300_000);
        Assert.EndsWith(" Delete a card no game uses, then try again.", today.Body, StringComparison.Ordinal);
        Assert.Equal(string.Empty, today.Confirm);
    }

    // The Files tab's own: a copy that has no room in OPL's partition says what makes some; any other place as before.
    [Fact]
    public void ACopyIntoOplsPartitionSaysWhatMakesRoom()
    {
        var place = new Place(PlaceKind.Partition, "+OPL");
        Assert.Equal(
            "These need 48 MB, and 2.7 MB is free there. Nothing was copied. " + MakeRoom,
            FilesTexts.NoRoomOnPs2(place, false, 48L << 20, 2_831_155, 0, false, opl: true).Detail);
        Assert.Equal("These need 48 MB, and 2.7 MB is free there. Nothing was copied.", FilesTexts.NoRoomOnPs2(place, false, 48L << 20, 2_831_155, 0, false).Detail);
    }
}
