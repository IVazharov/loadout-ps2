using Loadout.Fakes;

namespace Loadout.Artwork;

/// <summary>What the window for a person's own picture says, and what came of it: never that a picture is on the PS2 when it isn't, nor that it is lost when it is kept.</summary>
public sealed class OwnPictureTextsTests
{
    private const string Send = "Send to PS2", Host = "192.168.1.50";

    [Theory]
    [InlineData(OplArtKind.Cover, null, "Cover sent for Son of Fire", "Open the game list in OPL to see it.")]
    [InlineData(OplArtKind.Icon, null, "Disc sent for Son of Fire", "Open the game list in OPL to see it.")]
    [InlineData(OplArtKind.Background, null, "Background sent for Son of Fire", "See it on the game's info page (Square) in OPL.")]
    [InlineData(OplArtKind.Screenshot1, null, "First screenshot sent for Son of Fire", "See it on the game's info page (Square) in OPL.")]
    [InlineData(OplArtKind.Cover, "KINGSTON (E:)", "Cover copied for Son of Fire", "It's on KINGSTON (E:).")]
    public void OnceItIsThere(OplArtKind kind, string? drive, string headline, string detail) =>
        Assert.Equal((headline, detail), OwnPictureTexts.Sent(kind, "Son of Fire", drive));

    [Theory]
    [InlineData(PictureMiss.NoAnswer, null, "Your cover isn't on the PS2 yet", "The PS2 didn't answer. It's kept on this PC. Send to PS2 tries again.")]
    [InlineData(PictureMiss.OtherPs2, null, "Your cover isn't on the PS2 yet", "Another PS2 answers at 192.168.1.50 now, so it wasn't sent. It's kept on this PC. Connect again on Installed Games.")]
    [InlineData(PictureMiss.MaybeOtherPs2, null, "Your cover isn't on the PS2 yet", "Loadout can't tell whether the PS2 at 192.168.1.50 is the one this list is of, so it wasn't sent. It's kept on this PC. Connect again on Installed Games.")]
    [InlineData(PictureMiss.OplElsewhere, null, "Your cover isn't on the PS2 yet", "OPL switched to another partition since the games were read, so it wasn't sent. It's kept on this PC. Connect again on Installed Games.")]
    [InlineData(PictureMiss.Cancelled, null, "Your cover isn't on the PS2 yet", "You cancelled it. It's kept on this PC. Send to PS2 tries again.")]
    [InlineData(PictureMiss.Cancelled, "KINGSTON (E:)", "Your cover isn't on KINGSTON (E:) yet", "You cancelled it. It's kept on this PC. Send to PS2 tries again.")]
    [InlineData(PictureMiss.Gone, "KINGSTON (E:)", "Your cover isn't on KINGSTON (E:) yet", "KINGSTON (E:) isn't there any more. It's kept on this PC. Send to PS2 tries again once the drive is back.")]
    [InlineData(PictureMiss.NoRoom, null, "Your cover isn't on the PS2 yet", "OPL's partition has no room for it (25 KB). It's kept on this PC.")]
    [InlineData(PictureMiss.NoRoom, "KINGSTON (E:)", "Your cover isn't on KINGSTON (E:) yet", "The drive has no room for it (25 KB). It's kept on this PC.")]
    [InlineData(PictureMiss.Else, null, "Your cover isn't on the PS2 yet", "Why not. It's kept on this PC. Send to PS2 tries again.")]
    [InlineData(PictureMiss.NotCopiedFirst, null, "Your cover isn't on the PS2 yet", "Why not. Yours is kept on this PC. Send to PS2 tries again.")]
    public void WhileItIsOnlyHere(PictureMiss miss, string? drive, string headline, string detail) =>
        Assert.Equal((headline, detail), OwnPictureTexts.Missed(OplArtKind.Cover, miss, drive, Send, Host, 24_600, miss == PictureMiss.OtherPs2 ? Loadout.Bay.Ps2Texts.AnswersAt(Host) : "Why not."));

    [Theory]
    [InlineData(PictureMiss.NoAnswer, true, "The PS2 didn't answer. Send to PS2 puts the one Loadout had there once it's on.")]
    [InlineData(PictureMiss.NoAnswer, false, "The PS2 didn't answer. Send to PS2 takes it away there once it's on.")]
    [InlineData(PictureMiss.OtherPs2, true, "Another PS2 answers at 192.168.1.50 now, so nothing on it was changed. Connect again on Installed Games.")]
    [InlineData(PictureMiss.OplElsewhere, true, "OPL switched to another partition since the games were read, so nothing on the PS2 was changed. Connect again on Installed Games.")]
    [InlineData(PictureMiss.MaybeOtherPs2, false, "Loadout can't tell whether the PS2 at 192.168.1.50 is the one this list is of, so nothing on it was changed. Connect again on Installed Games.")]
    [InlineData(PictureMiss.Cancelled, false, "The PS2 has it still. Send to PS2 takes it away there.")]
    [InlineData(PictureMiss.NoRoom, true, "The PS2 has it still: there is no room for the one Loadout had (25 KB).")]
    [InlineData(PictureMiss.Else, true, "The PS2 has it still. Why not.")]
    [InlineData(PictureMiss.Else, true, "The PS2 has it still. Send to PS2 puts the one Loadout had there.", "")]
    public void WhileItIsOnlyGoneHere(PictureMiss miss, bool downloaded, string detail, string why = "Why not.") =>
        Assert.Equal(("Your cover is gone from this PC", detail), OwnPictureTexts.TakenAwayHereOnly(OplArtKind.Cover, downloaded, miss, null, Send, Host, 24_600, miss == PictureMiss.OtherPs2 ? Loadout.Bay.Ps2Texts.AnswersAt(Host) : why));

    [Fact]
    public void OnceItIsGone()
    {
        Assert.Equal(("Your cover is gone", "Son of Fire has no cover now. Download artwork looks for one."), OwnPictureTexts.TakenAway(OplArtKind.Cover, "Son of Fire", downloaded: false));
        Assert.Equal(("Your disc is gone", "Son of Fire has the one Loadout had before."), OwnPictureTexts.TakenAway(OplArtKind.Icon, "Son of Fire", downloaded: true));
    }

    // One name for the page, in the window as in the news.
    [Fact]
    public void ThePageInOplHasOneName()
    {
        Assert.Equal("Behind the game's info page (Square) in OPL.", OwnPictureTexts.Where(OplArtKind.Background));
        Assert.Equal("On the game's info page (Square) in OPL.", OwnPictureTexts.Where(OplArtKind.Screenshot1));
        Assert.Equal("On the game's info page (Square) in OPL.", OwnPictureTexts.Where(OplArtKind.Screenshot2));
    }

    // Nobody could look there: that isn't the same as none.
    [Fact]
    public void WhatCouldntBeLookedForIsntCalledNone()
    {
        Assert.Equal(("Looking on the PS2…", "Couldn't look on the PS2", "Couldn't look on KINGSTON (E:)"), (OwnPictureTexts.Looking("the PS2"), OwnPictureTexts.NotLooked("the PS2"), OwnPictureTexts.NotLooked("KINGSTON (E:)")));
        Assert.Equal("Now: looking for the background on the PS2", OwnPictureTexts.NowSpoken(OplArtKind.Background, "the PS2", looks: true));
        Assert.Equal("Now: couldn't look for the background on the PS2", OwnPictureTexts.NowSpoken(OplArtKind.Background, "the PS2", looks: false));
    }

    // The list shows covers and discs; backgrounds and screenshots are on the page Square opens.
    [Fact]
    public void WhereToSeeWhatWasSent()
    {
        const string List = "Open the game list in OPL to see them.", Info = "See them on the game's info page (Square) in OPL.";
        Assert.Equal(List, OwnPictureTexts.See([OplArtKind.Cover, OplArtKind.Background], drive: false));
        Assert.Equal(List, OwnPictureTexts.See([OplArtKind.Icon], drive: false));
        Assert.Equal(Info, OwnPictureTexts.See([OplArtKind.Background], drive: false));
        Assert.Equal(Info, OwnPictureTexts.See([OplArtKind.Screenshot1, OplArtKind.Screenshot2, OplArtKind.Background], drive: false));
        Assert.Equal("OPL and NHDDL show them beside the games.", OwnPictureTexts.See([OplArtKind.Cover], drive: true));
        Assert.Equal(Info, OwnPictureTexts.See([OplArtKind.Screenshot2], drive: true));

        // One picture is "it".
        Assert.Equal("Open the game list in OPL to see it.", OwnPictureTexts.See([OplArtKind.Cover], drive: false, one: true));
        Assert.Equal("See it on the game's info page (Square) in OPL.", OwnPictureTexts.See([OplArtKind.Background], drive: false, one: true));
        Assert.Equal("OPL and NHDDL show it beside the game.", OwnPictureTexts.See([OplArtKind.Cover], drive: true, one: true));
    }

    [Fact]
    public void AFullDiskIsToldByItsLetter()
    {
        var full = new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        Assert.Equal(("Your picture wasn't kept", "There's no room on C:."), OwnPictureTexts.NotKept(full, @"C:\Loadout\data\artwork-own"));
        Assert.Equal(("Your picture wasn't kept", "Access is denied."), OwnPictureTexts.NotKept(new UnauthorizedAccessException("Access is denied."), @"C:\Loadout"));
        Assert.Equal((true, true, false), (OwnPictureTexts.IsFull(full), OwnPictureTexts.IsFull(new IOException("", unchecked((int)0x80070027))), OwnPictureTexts.IsFull(new IOException("x"))));
    }

    [Fact]
    public void TheQuestionSaysHowManyAndWhatIsLost()
    {
        Assert.Equal(
            ("Replace 42 pictures on the PS2?", "They're replaced by the ones on this PC. Pictures put there by hand, as on the Files tab, are lost. Your own pictures from here stay.", "_Replace them"),
            OwnPictureTexts.Replace(42, null));
        Assert.Equal(
            ("Replace 1 picture on KINGSTON (E:)?", "It's replaced by the one on this PC. Pictures put there by hand are lost. Your own pictures from here stay.", "_Replace it"),
            OwnPictureTexts.Replace(1, "KINGSTON (E:)"));
    }

    [Fact]
    public void ThePicturesHaveNamesForAScreenReader()
    {
        var own = new CachedArtwork("SLUS-20297", OplArtKind.Cover, "", "", "", ArtworkFormat.Png, []) { IsOwn = true };
        Assert.Equal(("Now: no cover yet", "None yet"), (OwnPictureTexts.NowSpoken(null, OplArtKind.Cover), OwnPictureTexts.Now(null)));
        Assert.Equal(("Now: your cover", "Yours"), (OwnPictureTexts.NowSpoken(own, OplArtKind.Cover), OwnPictureTexts.Now(own)));
        Assert.Equal(("Now: downloaded disc", "Downloaded"), (OwnPictureTexts.NowSpoken(own with { IsOwn = false }, OplArtKind.Icon), OwnPictureTexts.Now(own with { IsOwn = false })));
        Assert.Equal("New: none chosen yet", OwnPictureTexts.NewSpoken(null, PictureShow.Middle, PictureShape.Same));
        Assert.Equal("New: My photo.jpg, middle shown", OwnPictureTexts.NewSpoken("My photo.jpg", PictureShow.Middle, PictureShape.Wider));
        Assert.Equal("New: My photo.jpg, top shown", OwnPictureTexts.NewSpoken("My photo.jpg", PictureShow.Start, PictureShape.Higher));
        Assert.Equal("New: My photo.jpg, all of it shown", OwnPictureTexts.NewSpoken("My photo.jpg", PictureShow.All, PictureShape.Higher));
        Assert.Equal("New: My photo.jpg", OwnPictureTexts.NewSpoken("My photo.jpg", PictureShow.Middle, PictureShape.Same));
    }

    // Send to PS2, once a picture was taken away here while the PS2 was off.
    [Fact]
    public void ASendSaysWhatItTookAway()
    {
        Assert.Equal(("Took 1 picture away from the PS2", "", true), Sent(sent: 0, of: 0, kept: 5, failed: 0, tookAway: 1));
        Assert.Equal(("Sent 3 of 3 pictures", "Open the game list in OPL to see them. 5 were there already. Took 2 pictures away.", true), Sent(sent: 3, of: 3, kept: 5, failed: 0, tookAway: 2));
        Assert.Equal(("The PS2 has all of it already", "", true), Sent(sent: 0, of: 0, kept: 5, failed: 0, tookAway: 0));

        static (string, string, bool) Sent(int sent, int of, int kept, int failed, int tookAway) =>
            ArtworkTexts.Sent("the PS2", "Sent", sent, of, kept, 0, 0, failed, "Open the game list in OPL to see them.", tookAway);
    }
}
