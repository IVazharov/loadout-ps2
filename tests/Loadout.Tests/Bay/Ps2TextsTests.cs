using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Bay;

/// <summary>The words of several PS2s that turn on a day or a name (<see cref="Ps2Texts"/>).</summary>
public sealed class Ps2TextsTests
{
    private static readonly DateTimeOffset Now = Local(2026, 12, 26, 0, 30);

    [Fact]
    public void TheDayIsTodayThenADateWithItsYearOnlyWhereItIsAnother()
    {
        Assert.Equal("PS2, last connected today", Ps2Texts.OtherRow(Local(2026, 12, 26, 0, 10), Now));
        Assert.Equal("PS2, last connected 25 Dec", Ps2Texts.OtherRow(Local(2026, 12, 25, 23, 50), Now));
        Assert.Equal("PS2, last connected 31 Dec 2025", Ps2Texts.OtherRow(Local(2025, 12, 31, 12, 0), Now));
        Assert.Equal("192.168.1.50 · connected today", Ps2Texts.SettingsRow("192.168.1.50", Now, Now));
        Assert.Equal("192.168.1.51 · last connected 21 Dec", Ps2Texts.SettingsRow("192.168.1.51", Local(2026, 12, 21, 9, 0), Now));
    }

    [Fact]
    public void ANameIsShownAsItWasTyped()
    {
        Assert.Equal("_Use my__PS2", Ps2Texts.UseOther("my_PS2"));
        Assert.Equal(("the kids' address", "Living room's address"), (Ps2Texts.Of("the kids") + " address", Ps2Texts.Of("Living room") + " address"));
        Assert.Equal("Another PS2 answers at 192.168.1.50 now, not the kids.", Ps2Texts.AnotherAnswers("the kids", "192.168.1.50", null));
        Assert.Equal("Another PS2 answers at 192.168.1.50 now.", Ps2Texts.AnotherAnswers(null, "192.168.1.50", null));
    }

    // One text for every page, by the keys of the two, as a job knows them. The window says what each is called; these two keys are this test's own.
    [Fact]
    public void ThePs2ThatAnswersIsNamedWhereLoadoutKnowsIt()
    {
        const string Living = "named-living", Bedroom = "named-bedroom", At = "192.168.1.50";
        Ps2Texts.NameFor = key => key switch { Living => "Living room", Bedroom => "Bedroom", _ => null };
        Assert.Equal("Bedroom answers at 192.168.1.50 now, not Living room", Ps2Texts.AnswersAt(At, Bedroom, Living));
        Assert.Equal("Another PS2 answers at 192.168.1.50 now, not Living room", Ps2Texts.AnswersAt(At, "not met", Living));
        Assert.Equal("Bedroom answers at 192.168.1.50 now", Ps2Texts.AnswersAt(At, Bedroom));
        Assert.Equal("Another PS2 answers at 192.168.1.50 now", Ps2Texts.AnswersAt(At, "not met", "nor this one"));
        Assert.Equal("Bedroom answers at 192.168.1.50 now, not Living room. Connect looks for Living room.", Ps2Texts.AnotherAtItsAddress("Living room", At, Bedroom));
        Assert.Equal("Another PS2 answers at 192.168.1.50 now. Connect looks for yours.", Ps2Texts.AnotherAtItsAddress(null, At, "not met"));

        var other = ListedPs2.WithoutOpl(At, Living).Other(ListedPs2.WithoutOpl(At, Bedroom))!;
        Assert.Equal(
            ("Bedroom answers at 192.168.1.50 now, not Living room", "The list is Living room's, so nothing on Bedroom was changed. Connect again to see what's on it."),
            (other.Headline, other.Detail));
        Assert.Equal("Bedroom answers at 192.168.1.50 now, not Living room. Connect again on Installed Games, then install", other.InstallReason);
        Assert.Equal(
            "The list is Living room's, so nothing on this one was changed. Connect again to see what's on it.",
            ListedPs2.WithoutOpl(At, Living).Other(ListedPs2.WithoutOpl(At, "not met"))!.Detail);
        Assert.Equal("This may be another PS2", ListedPs2.WithoutOpl(At, Living).Other(ListedPs2.WithoutOpl(At, null))!.Headline);
    }

    [Fact]
    public void WhatWasSaidOfAnAddressIsToldFromWhatIsSaidOfAnother()
    {
        const string At = "192.168.1.5";
        Assert.True(Ps2Texts.SaysWhoAnswers("Not saved. " + Ps2Texts.AnswersAt(At, "x", "y") + ". Connect again.", " " + At + " "));
        Assert.True(Ps2Texts.SaysWhoAnswers(ListedPs2.WithoutOpl(At, null).Other(ListedPs2.WithoutOpl(At, "x"))!.Message, At));
        Assert.False(Ps2Texts.SaysWhoAnswers(Ps2Texts.AnswersAt("192.168.1.50", "x", "y"), At));
        Assert.False(Ps2Texts.SaysWhoAnswers(Ps2Texts.AnswersAt(At, "x", "y"), string.Empty));
        Assert.False(Ps2Texts.SaysWhoAnswers("Nothing answers at 192.168.1.5.", At));
    }

    [Fact]
    public void TheLineUnderGamesOnSaysWhoseTheListIs()
    {
        Assert.Equal("This is the list of Living room. Connect reads the PS2 at 127.0.0.2.", Ps2Texts.ListOf("Living room", "192.168.77.2", "127.0.0.2"));
        Assert.Equal("This is the list of the PS2 at 192.168.77.2. Connect reads the PS2 at 127.0.0.2.", Ps2Texts.ListOf(null, "192.168.77.2", "127.0.0.2"));
    }

    [Fact]
    public void TheNoteUnderConnectWhenLoadoutStartsSaysWhichPs2()
    {
        Assert.Equal("Only to the address above. If the PS2 is off, Loadout shows the games it listed last.", BaySearch.AtStartNote(hasAddress: true));
        Assert.Equal("Only to the PS2 chosen above. If the PS2 is off, Loadout shows the games it listed last.", BaySearch.AtStartNote(hasAddress: true, several: true));
        Assert.Equal(BaySearch.AtStartNote(hasAddress: false), BaySearch.AtStartNote(hasAddress: false, several: true));
        Assert.Equal("For Living room.", CardTexts.AutoBackupForNamed("Living room"));
    }

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) => new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));
}
