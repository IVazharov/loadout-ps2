using System.Globalization;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.Bay;

/// <summary>"Put Loadout Bay on a USB stick": which drives are listed, which one is chosen, what is said of it, and whether Copy is on.</summary>
public sealed class BayStickTests : IDisposable
{
    private const long Gb = 1L << 30;
    private const long Mb = 1L << 20;

    // About what loadout-bay.elf has: 3.9 MB.
    private const long Elf = 4_090_000;

    private const string PlugOneIn = "Plug one in and it shows here. An SD card in a card reader works too.";
    private const string Choose = "Choose the stick that goes into the PS2.";

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    // A PC whose own numbers have a comma: Loadout's don't, as the README's.
    public BayStickTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("bg-BG");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    private static readonly DriveTarget Kingston = Stick("E", "KINGSTON");
    private static readonly DriveTarget Card = Stick("H", "EOS") with { Kind = DriveKind.SdCard };
    private static readonly DriveTarget Disk = Stick("F", "My Passport", "NTFS") with { IsFixedDisk = true };

    private static DriveTarget Stick(string letter, string label, string fileSystem = "FAT32", long free = 14 * Gb + (6 * Gb / 10), uint serial = 0) =>
        new(letter + @":\", label, fileSystem, 14 * Gb + (9 * Gb / 10), free, serial == 0 ? letter[0] : serial, DriveKind.Usb);

    private static BayStick Open(params DriveTarget[] drives) => BayStick.Open(drives, Elf);

    private static BayStickView View(BayStick stick, BayStickLook? look = null, string busy = "") =>
        stick.View(drive => drive.Letter == busy, _ => look);

    private static (string Headline, string Note, bool Warns, bool CanCopy) Note(BayStickView view) => (view.Headline, view.Note, view.Warns, view.CanCopy);

    // ---- The list.

    [Fact]
    public void ADriveBuiltIntoThePcIsNeverListedNorNamed()
    {
        // The finder gives none of the PC's own disks and never Windows' drive. What the SD and MMC bus lists besides cards is a chip in the PC.
        var chip = Card with { IsFixedDisk = true };
        var view = View(Open(chip));

        Assert.Empty(view.Rows);
        Assert.Equal((null, "", false), (view.Chosen, view.NotListed, view.CanCopy));
        Assert.Null(Open(chip).Pick(chip).Chosen);
    }

    [Theory]
    [InlineData("NTFS", "Not listed: My Passport (F:). It is NTFS, which the PS2 can't read.")]
    [InlineData("exFAT", "Not listed: My Passport (F:). It is exFAT, which the PS2 may not show.")]
    [InlineData("", "Not listed: My Passport (F:). It isn't formatted.")]
    public void AUsbHardDiskThatIsntFat32IsNamedAndCantBeChosen(string fileSystem, string said)
    {
        var disk = Disk with { FileSystem = fileSystem };
        var stick = Open(disk).Pick(disk);

        var view = View(stick);
        Assert.Empty(view.Rows);
        Assert.Null(view.Chosen);
        Assert.Equal(said, view.NotListed);
        Assert.Equal(("No USB stick in this PC", PlugOneIn, false, false), Note(view));
    }

    [Fact]
    public void SeveralSuchDisksGetALineEach() => Assert.Equal(
        "Not listed: My Passport (F:). It is NTFS, which the PS2 can't read.\nNot listed: OLD (G:). It is exFAT, which the PS2 may not show.",
        View(Open(Disk with { Root = @"G:\", Label = "OLD", FileSystem = "exFAT" }, Disk)).NotListed);

    [Fact]
    public void SticksComeByTheirLettersAndHardDisksAfterThem()
    {
        var disk = Disk with { Root = @"D:\", FileSystem = "FAT32" };
        var view = View(Open(Card, disk, Kingston, Stick("G", "", "NTFS") with { Model = "Generic Flash" }));

        Assert.Equal(["KINGSTON (E:)", "Generic Flash (G:)", "EOS (H:)", "My Passport (D:)"], view.Rows.Select(row => row.Name));
        Assert.Equal("", view.NotListed);
    }

    [Theory]
    [InlineData("FAT32", DriveKind.Usb, false, "FAT32 · 14.6 GB free of 14.9 GB")]
    [InlineData("FAT", DriveKind.Usb, false, "FAT · 14.6 GB free of 14.9 GB")]
    [InlineData("FAT32", DriveKind.SdCard, false, "FAT32 · 14.6 GB free of 14.9 GB · SD card")]
    [InlineData("FAT32", DriveKind.Usb, true, "FAT32 · 14.6 GB free of 14.9 GB · hard disk")]
    [InlineData("exFAT", DriveKind.Usb, false, "exFAT · 14.6 GB free of 14.9 GB")]
    [InlineData("NTFS", DriveKind.Usb, false, "NTFS: the PS2 can't read it")]
    [InlineData("", DriveKind.Usb, false, "Not formatted")]
    public void ARowsSecondLineSaysWhatTheDriveIs(string fileSystem, DriveKind kind, bool disk, string detail) =>
        Assert.Equal(detail, Assert.Single(View(Open(Kingston with { FileSystem = fileSystem, Kind = kind, IsFixedDisk = disk })).Rows).Detail);

    // ---- Which one is chosen.

    [Fact]
    public void TheOnlyStickThatCanTakeTheCopyIsChosen()
    {
        Assert.Equal("E:", Open(Kingston).Chosen?.Letter);
        Assert.Equal("E:", Open(
            Stick("A", "FULL", free: Elf - 1), Stick("B", "BIG", "exFAT"), Stick("C", "WIN", "NTFS"), Stick("D", "RAW", ""), Kingston, Stick("I", "LOCKED") with { IsWriteProtected = true }).Chosen?.Letter);
    }

    [Fact]
    public void ElseTheOnlyStickThereIs()
    {
        var view = View(Open(Stick("E", "KINGSTON", "NTFS"), Disk));

        Assert.Equal("E:", view.Chosen?.Letter);
        Assert.False(view.CanCopy);
    }

    [Fact]
    public void ElseNoneAndCopyIsOff()
    {
        foreach (var stick in new[] { Open(Kingston, Card), Open(Stick("E", "ONE", "exFAT"), Stick("G", "TWO", "NTFS")) })
        {
            var view = View(stick);
            Assert.Null(view.Chosen);
            Assert.Equal(("", Choose, false, false), Note(view));
            Assert.Equal("Copy", view.CopyLabel);
        }
    }

    [Fact]
    public void AHardDiskIsNeverChosenByItself()
    {
        var disk = Disk with { FileSystem = "FAT32" };
        Assert.Null(Open(disk).Chosen);
        Assert.Equal("E:", Open(disk, Kingston).Chosen?.Letter);
        Assert.Null(Open().Plugged([disk]).Chosen);

        // By hand it can be.
        var view = View(Open(disk).Pick(disk));
        Assert.Equal(("Copy to F:", true), (view.CopyLabel, view.CanCopy));
    }

    [Fact]
    public void AStickPluggedInWhileTheDialogIsOpenIsChosen()
    {
        Assert.Equal("E:", Open().Plugged([Kingston]).Chosen?.Letter);
        Assert.Equal("H:", Open(Kingston).Plugged([Kingston, Card]).Chosen?.Letter);
        Assert.Equal("G:", Open(Kingston, Card).Plugged([Kingston, Card, Stick("G", "NEW", "NTFS")]).Chosen?.Letter);
    }

    [Fact]
    public void ButNotOnceThePersonHasChosenOne()
    {
        var picked = Open(Kingston, Card).Pick(Card);
        Assert.Equal("H:", picked.Plugged([Kingston, Card, Stick("G", "NEW")]).Chosen?.Letter);

        // A press of Copy is a choice too.
        Assert.Equal("E:", Open(Kingston).Pressed().Plugged([Kingston, Card]).Chosen?.Letter);
    }

    // Pulled out, nothing takes its place by itself: Enter would copy to a stick nobody chose.
    [Fact]
    public void NothingTakesThePlaceOfAStickThePersonChose()
    {
        var gone = Open(Kingston, Card).Pick(Card).Plugged([Kingston]);
        Assert.Null(gone.Chosen);
        Assert.Null(gone.Plugged([Kingston]).Chosen);
        Assert.Equal(Choose, View(gone).Note);

        // What is plugged in next is what they mean, the same stick or another.
        Assert.Equal("H:", gone.Plugged([Kingston, Card]).Chosen?.Letter);
        Assert.Equal("G:", gone.Plugged([Kingston, Stick("G", "NEW")]).Chosen?.Letter);
    }

    [Fact]
    public void AStickPulledOutGoesFromTheList()
    {
        var view = View(Open(Kingston).Plugged([]));

        Assert.Empty(view.Rows);
        Assert.Equal(("No USB stick in this PC", PlugOneIn, false, false), Note(view));
    }

    // The letter alone isn't the stick: another one at it has another serial number.
    [Fact]
    public void AnotherStickAtTheSameLetterIsAnotherStick()
    {
        var other = Stick("E", "OTHER", serial: 0x77);
        Assert.Null(BayStick.Now(Kingston, [other, Card]));
        Assert.Null(BayStick.Now(Kingston, [Kingston with { Root = @"G:\" }]));
        Assert.Equal(Kingston, BayStick.Now(Kingston, [Card, Kingston]));

        // As it takes the letter of the one chosen by hand it is one just plugged in.
        var swapped = Open(Kingston, Card).Pick(Kingston).Plugged([other, Card]);
        Assert.Equal("OTHER", swapped.Chosen?.Label);
        Assert.False(swapped.ByHand);
    }

    [Fact]
    public void TheDriveChosenIsAsItIsNow()
    {
        var full = Kingston with { FreeBytes = 0 };
        Assert.Equal(0, Open(Kingston).Plugged([full]).Chosen?.FreeBytes);
        Assert.Equal(0, Open(Kingston).Pick(Kingston).Plugged([full]).Chosen?.FreeBytes);
    }

    // ---- What is said of it, and Copy.

    [Fact]
    public void AStickThePs2ReadsTakesTheCopyWithNothingToSay()
    {
        foreach (var fileSystem in new[] { "FAT32", "FAT" })
        {
            var view = View(Open(Kingston with { FileSystem = fileSystem }), new BayStickLook(null, 0));
            Assert.Equal(("", "", false, true), Note(view));
            Assert.Equal(("Copy to E:", false), (view.CopyLabel, view.OffersAnyway));
        }
    }

    // Where Prepare for PS2 was cut short a small FAT volume stands on the stick, and it was chosen by itself, with nothing said of it.
    [Fact]
    public void AStickWhosePrepareWasCutShortIsNoneThePs2Reads()
    {
        var cut = Stick("E", "", "FAT", free: DiskLayout.StandInBytes) with { TotalBytes = DiskLayout.StandInBytes };
        var view = View(Open(cut));
        Assert.Equal("FAT: the PS2 can't read it", Assert.Single(view.Rows).Detail);
        Assert.Equal(("", "The PS2 can't read this stick: it is FAT. Use another stick.", true, false), Note(view));
        Assert.Equal("H:", Open(cut, Card).Chosen?.Letter);
        Assert.Equal("Not listed: USB drive (E:). It is FAT, which the PS2 can't read.", View(Open(cut with { IsFixedDisk = true })).NotListed);

        // An old stick, as small, is what it says.
        var old = cut with { TotalBytes = DiskLayout.StandInBytes + 2048 };
        Assert.Equal(("", "", false, true), Note(View(Open(old), new BayStickLook(null, 0))));
    }

    public static TheoryData<string, DriveTarget, BayStickLook?, string> Off => new()
    {
        { "NTFS", Kingston with { FileSystem = "NTFS" }, null, "The PS2 can't read this stick: it is NTFS. Use another stick." },
        { "a card", Card with { FileSystem = "NTFS" }, null, "The PS2 can't read this card: it is NTFS. Use another stick." },
        { "not formatted", Kingston with { FileSystem = "" }, null, "Windows can't read this stick: it is new, damaged, or another system wrote it. Use another stick." },
        {
            "write-protected", Kingston with { IsWriteProtected = true }, null,
            "KINGSTON (E:) is write-protected. Slide the small switch on its side if it has one, or use another stick."
        },
        {
            "full", Kingston with { FreeBytes = (12 * Mb) / 10 }, null,
            "KINGSTON (E:) has 1.2 MB free, and Loadout Bay needs 3.9 MB. Delete something from it, or use another stick."
        },

        // The old file stays beside the new one: its room is no room.
        {
            "full with an old one", Kingston with { FreeBytes = Elf - 1 }, new BayStickLook(Elf - 1, 0),
            "KINGSTON (E:) has 3.9 MB free, and Loadout Bay needs 3.9 MB. Delete something from it, or use another stick."
        },
        {
            "exFAT", Kingston with { FileSystem = "exFAT" }, null,
            "The PS2 may show this stick as empty: it is exFAT, and the wLaunchELF that comes with FreeMcBoot and Free HDBoot can't read that. Use another stick: up to 32 GB they are usually FAT32."
        },
        {
            "exFAT with games", Kingston with { FileSystem = "exFAT" }, new BayStickLook(Elf, 12),
            "The PS2 may show this stick as empty: it is exFAT, and the wLaunchELF that comes with FreeMcBoot and Free HDBoot can't read that. It holds 12 games, so use another stick."
        },
        {
            "exFAT with a game", Kingston with { FileSystem = "exFAT" }, new BayStickLook(null, 1),
            "The PS2 may show this stick as empty: it is exFAT, and the wLaunchELF that comes with FreeMcBoot and Free HDBoot can't read that. It holds 1 game, so use another stick."
        },
    };

    [Theory]
    [MemberData(nameof(Off))]
    public void CopyIsOffAndTheNoteSaysWhy(string state, DriveTarget drive, BayStickLook? look, string note)
    {
        var view = View(Open(drive), look);
        Assert.True(("", note, true, false) == Note(view), state + ": " + view);
        Assert.Equal(state.StartsWith("exFAT", StringComparison.Ordinal), view.OffersAnyway);
    }

    [Fact]
    public void WhileLoadoutUsesTheStickCopyWaits()
    {
        var stick = Open(Kingston);
        Assert.Equal(("", "Loadout is using KINGSTON (E:). Copy once that is done.", false, false), Note(View(stick, busy: "E:")));
        Assert.True(View(stick, busy: "F:").CanCopy);

        // Also one that has to be ticked, or that holds a file already.
        Assert.False(View(Open(Kingston with { FileSystem = "exFAT" }) with { Anyway = true }, new BayStickLook(1, 0), busy: "E:").CanCopy);
    }

    [Fact]
    public void AnExFatStickTakesTheCopyOnceTheBoxIsTicked()
    {
        var exFat = Kingston with { FileSystem = "exFAT" };
        var ticked = Open(exFat) with { Anyway = true };

        Assert.True(View(ticked).CanCopy);
        Assert.True(View(ticked).Warns);
        Assert.False(View(ticked, busy: "E:").CanCopy);
        Assert.False(View(Open(exFat with { IsWriteProtected = true }) with { Anyway = true }).CanCopy);

        // The box is off for each stick: a yes for one isn't one for the next.
        Assert.False(ticked.Plugged([exFat, Stick("G", "NEW", "exFAT")]).Anyway);
        Assert.False(ticked.Plugged([]).Plugged([exFat]).Anyway);
        Assert.True(ticked.Plugged([exFat with { FreeBytes = 5 * Gb }]).Anyway);
        Assert.True(ticked.Pick(exFat).Anyway);

        // And it is no way round a file system the PS2 never reads.
        Assert.False(View(Open(Kingston with { FileSystem = "NTFS" }) with { Anyway = true }).CanCopy);
    }

    [Fact]
    public void AFileAlreadyThereIsNoQuestion()
    {
        var view = View(Open(Kingston), new BayStickLook(123, 0));
        Assert.Equal(
            ("", "It has a loadout-bay.elf already. If that is another version, this one (" + ProductInfo.Version + ") takes its place, and the old one stays as loadout-bay.elf.bak.", false, true),
            Note(view));

        // The same file, most likely, needs no room: the copy looks and writes nothing.
        Assert.True(View(Open(Kingston with { FreeBytes = 0 }), new BayStickLook(Elf, 0)).CanCopy);
    }

    // ---- What went wrong.

    [Theory]
    [InlineData(BayStickOutcome.WriteProtected, "", "KINGSTON (E:) is write-protected, so nothing was copied. Slide the small switch on its side if it has one, or use another stick.")]
    [InlineData(BayStickOutcome.PulledOut, "", "KINGSTON (E:) was pulled out before the copy was done. Plug it in again, then press Copy.")]
    [InlineData(BayStickOutcome.Full, "", "There isn't room on KINGSTON (E:): Loadout Bay needs 3.9 MB. Nothing was changed.")]
    [InlineData(BayStickOutcome.NotKept, "", "KINGSTON (E:) didn't keep the file as it was written. The stick may be worn out: use another one.")]
    [InlineData(BayStickOutcome.Failed, "Access is denied.", "Loadout couldn't copy to KINGSTON (E:): Access is denied. Nothing on it was changed.")]
    public void AFailureIsSaidInTheNotesPlaceAndCopyCanBePressedAgain(BayStickOutcome outcome, string why, string said)
    {
        var words = BayStickTexts.Failure(Kingston, new BayStickResult(outcome, why), Elf);
        Assert.Equal(said, words);

        var failed = Open(Kingston).Pressed().Failed(Kingston, words);
        Assert.Equal(("", said, true, true), Note(View(failed, new BayStickLook(5, 0))));
        Assert.Equal(said, View(failed.Plugged([Kingston])).Note);

        // Pressed again it is over; so it is once another stick is chosen.
        Assert.Equal("", View(failed.Pressed()).Note);
        Assert.Equal("", View(failed.Plugged([Kingston, Card]).Pick(Card)).Note);
    }

    [Fact]
    public void AfterItWasPulledOutTheWordsStayUntilItIsBack()
    {
        var failed = Open(Kingston).Pressed().Failed(Kingston, "Pulled out.");

        var away = failed.Plugged([]);
        Assert.Equal(("", "Pulled out.", true, false), Note(View(away)));
        var back = away.Plugged([Kingston]);
        Assert.Equal("E:", back.Chosen?.Letter);
        Assert.Equal(("", "", false, true), Note(View(back)));

        // With another stick there nothing is chosen by itself, and the words stay too, until that one is.
        var other = Open(Kingston, Card).Pick(Kingston).Pressed().Failed(Kingston, "Pulled out.").Plugged([Card]);
        Assert.Equal(("", "Pulled out.", true, false), Note(View(other)));
        Assert.Equal(("", "", false, true), Note(View(other.Pick(Card))));
    }

    [Fact]
    public void AFailureOnExFatKeepsTheBox()
    {
        var failed = (Open(Kingston with { FileSystem = "exFAT" }) with { Anyway = true }).Pressed().Failed(Kingston, "No.");

        var view = View(failed);
        Assert.Equal((true, true, "No."), (view.OffersAnyway, view.CanCopy, view.Note));
        Assert.False(View(failed with { Anyway = false }).CanCopy);
    }

    // ---- The result.

    [Fact]
    public void TheResultNamesTheStickAndSaysItCanGo()
    {
        Assert.Equal("Loadout Bay is on KINGSTON (E:)", BayStickTexts.Done(Kingston, already: false));
        Assert.Equal("Loadout Bay is already on KINGSTON (E:)", BayStickTexts.Done(Kingston, already: true));
        Assert.Equal("Press Eject " + Kingston.Letter + ", then take the stick out.", BayStickTexts.TakeOut(Kingston, runsHere: false));
        Assert.Equal("Press Eject " + Card.Letter + ", then take the card out.", BayStickTexts.TakeOut(Card, runsHere: false));
        Assert.Equal("The stick is ejected: take it out, and go on with the steps below.", BayStickTexts.CanComeOut(Kingston));
        Assert.Equal("Loadout runs from this stick: close Loadout before you take it out.", BayStickTexts.TakeOut(Kingston, runsHere: true));
        Assert.Equal("The stick is out. Go on with the steps below.", BayStickTexts.IsOut(Kingston));
        Assert.Equal("The card is out. Go on with the steps below.", BayStickTexts.IsOut(Card));
    }

    [Fact]
    public void SettingsSaysTheStepsInOneLine()
    {
        const string Rest = ", start wLaunchELF there, and open FileBrowser, then mass:, then loadout-bay.elf. Circle opens.";
        const string Then = " When the TV says \"Ready for the PC\", press Connect on Installed Games.";
        Assert.Equal("Loadout Bay is on KINGSTON (E:). Press Eject E:, plug it into the PS2" + Rest + Then, BayStickTexts.SettingsDone(Kingston, false, false));
        Assert.Equal("Loadout Bay is already on EOS (H:). Press Eject H:, put the card in a USB card reader, plug that into the PS2" + Rest + Then, BayStickTexts.SettingsDone(Card, true, false));
        Assert.Equal(
            "Loadout Bay is on KINGSTON (E:). Loadout runs from this stick: close Loadout before you take it out. Plug it into the PS2" + Rest
                + " Is mass: empty? Then your wLaunchELF can't read exFAT: use a FAT32 stick." + Then,
            BayStickTexts.SettingsDone(Kingston with { FileSystem = "exFAT" }, false, runsHere: true));
    }

    [Fact]
    public void LogsHaveWindowsOwnWords()
    {
        Assert.Equal("Loadout Bay " + ProductInfo.Version + " was copied to KINGSTON (E:).", BayStickTexts.LogLine(Kingston, new(BayStickOutcome.Copied)));
        Assert.Equal("Loadout Bay " + ProductInfo.Version + " is already on KINGSTON (E:).", BayStickTexts.LogLine(Kingston, new(BayStickOutcome.Already)));
        Assert.Equal("The copy of Loadout Bay to KINGSTON (E:) was cancelled.", BayStickTexts.LogLine(Kingston, new(BayStickOutcome.Cancelled)));
        Assert.Equal("Loadout Bay wasn't copied to KINGSTON (E:): it was pulled out. The device is not ready.", BayStickTexts.LogLine(Kingston, new(BayStickOutcome.PulledOut, "The device is not ready.")));
        Assert.Equal("Loadout Bay wasn't copied to KINGSTON (E:): it didn't read back as it was written.", BayStickTexts.LogLine(Kingston, new(BayStickOutcome.NotKept)));
        Assert.Equal("Loadout Bay wasn't copied to KINGSTON (E:): Access is denied.", BayStickTexts.LogLine(Kingston, new(BayStickOutcome.Failed, "Access is denied.")));
    }

    [Fact]
    public void WhatItWasPutOnIsKeptBetweenStarts()
    {
        foreach (var on in new[] { new BayOnStick(BayStickThing.Stick, false), new(BayStickThing.Card, true), new(BayStickThing.Disk, false) })
        {
            Assert.Equal(on, BayOnStick.Read(on.Kept));
        }

        Assert.Equal(new BayOnStick(BayStickThing.Card, true), BayOnStick.Of(Card with { FileSystem = "exFAT" }));
        Assert.Equal(new BayOnStick(BayStickThing.Disk, false), BayOnStick.Of(Disk with { FileSystem = "FAT32" }));
        Assert.All(new[] { null, "", "something", " exFAT", "7" }, kept => Assert.Null(BayOnStick.Read(kept)));
    }
}
