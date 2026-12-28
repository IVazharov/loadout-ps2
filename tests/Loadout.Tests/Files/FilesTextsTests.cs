using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>Words no job of the Files tab gives yet: a damaged list of games and partitions, and the partitions' questions.</summary>
public sealed class FilesTextsTests
{
    private const string Until = "Until it's repaired, Loadout can't list, install or delete games.";
    private const string Stays = " Loadout changed nothing. OPL may still play your games; don't install or delete any on this disk, in OPL either.";
    private const string Signs = "The gap itself shows signs of a game or of PS2 files. They may be left from one deleted earlier.";

    private static BayPartitionCheck List(
        BayPartitionRepairKind kind, int games, int gamesBack = 0, int partitionsBack = 0, BayPartitionListState state = BayPartitionListState.Repairable, bool repaired = false,
        string warning = "") =>
        new(state, repaired, games, 3, state == BayPartitionListState.Whole ? string.Empty : "x") { Kind = kind, GamesBack = gamesBack, PartitionsBack = partitionsBack, Warning = warning };

    [Theory]
    [InlineData(BayPartitionRepairKind.End, 57, 0, 0, "All 57 games in the list are there. " + Until)]
    [InlineData(BayPartitionRepairKind.End, 1, 0, 0, "The 1 game in the list is there. " + Until)]
    [InlineData(BayPartitionRepairKind.End, 0, 0, 0, Until)]
    [InlineData(BayPartitionRepairKind.Last, 57, 0, 0, "The 57 games before the last entry are there. " + Until)]
    [InlineData(BayPartitionRepairKind.Last, 1, 0, 0, "The 1 game before the last entry is there. " + Until)]
    [InlineData(BayPartitionRepairKind.Last, 0, 0, 0, Until)]
    [InlineData(BayPartitionRepairKind.Gap, 45, 12, 1, "12 games and 1 partition don't show, in OPL either. They're still on the hard disk, and the repair brings them back.")]
    [InlineData(BayPartitionRepairKind.Gap, 45, 1, 0, "1 game doesn't show, in OPL either. It's still on the hard disk, and the repair brings it back.")]
    [InlineData(BayPartitionRepairKind.Gap, 45, 0, 2, "2 partitions don't show, in OPL either. They're still on the hard disk, and the repair brings them back.")]
    [InlineData(BayPartitionRepairKind.Gap, 45, 0, 0, "No game is missing. " + Until)]
    public void AListThatCanBeRepairedSaysWhatIsThere(BayPartitionRepairKind kind, int games, int gamesBack, int partitionsBack, string detail)
    {
        var check = List(kind, games, gamesBack, partitionsBack);

        var news = FilesTexts.ListDamaged(check);

        Assert.True(FilesTexts.IsRepairable(check));
        Assert.Equal((CardNewsKind.Warn, "The hard disk's list of games needs a repair", detail), (news.Kind, news.Headline, news.Detail));
        Assert.Equal("Its list needs a repair", FilesTexts.ListRowState(check));
    }

    [Theory]
    [InlineData(BayPartitionRepairKind.End, 57, 0, 0, "Your 57 games stay as they are: Loadout mends only the list.")]
    [InlineData(BayPartitionRepairKind.Last, 1, 0, 0, "Your game stays as it is: Loadout mends only the list.")]
    [InlineData(BayPartitionRepairKind.End, 0, 0, 0, "Loadout mends only the list.")]
    [InlineData(BayPartitionRepairKind.Gap, 45, 0, 0, "Your 45 games stay as they are: Loadout mends only the list.")]
    [InlineData(BayPartitionRepairKind.Gap, 45, 12, 1, "This brings back 12 games and 1 partition. The other 45 games stay as they are.")]
    [InlineData(BayPartitionRepairKind.Gap, 1, 1, 0, "This brings back 1 game. The other game stays as it is.")]
    [InlineData(BayPartitionRepairKind.Gap, 0, 0, 1, "This brings back 1 partition. Loadout mends only the list.")]
    public void TheQuestionBeforeARepairSaysFirstWhatBecomesOfTheGames(BayPartitionRepairKind kind, int games, int gamesBack, int partitionsBack, string first)
    {
        var question = FilesTexts.AskRepair(List(kind, games, gamesBack, partitionsBack));

        Assert.Equal(first + " A list can break like this when the PS2 goes off during an install or a delete. Leave the PS2 on until it's done.", question.Body);
        Assert.Equal(
            ("Repair the hard disk's list of games?", CardQuestionKind.Warn, true, "_Repair", "Not now"),
            (question.Title, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
        Assert.True(question.NoteWarns);
    }

    [Theory]
    [InlineData(BayPartitionRepairKind.End, "", "If there is a game Loadout can't see past the list's end, it stays hidden, and a later install may write over it.")]
    [InlineData(BayPartitionRepairKind.Last, "", "If there is a game Loadout can't see past the list's end, it stays hidden, and a later install may write over it.")]
    [InlineData(BayPartitionRepairKind.Gap, "", "A game that was in the gap itself doesn't come back, and a later install may write over it.")]
    [InlineData(
        BayPartitionRepairKind.Gap, Signs,
        "There may be a game or files in the gap itself, perhaps deleted earlier. They don't come back, and a later install may write over them.")]
    public void TheQuestionWarnsOfWhatARepairCantBringBack(BayPartitionRepairKind kind, string warning, string note) =>
        Assert.Equal(note, FilesTexts.AskRepair(List(kind, 5, warning: warning)).Note);

    [Theory]
    [InlineData(BayPartitionRepairKind.End, 57, 0, 0, "All 57 games are there.")]
    [InlineData(BayPartitionRepairKind.End, 1, 0, 0, "Your game is there.")]
    [InlineData(BayPartitionRepairKind.End, 0, 0, 0, "")]
    [InlineData(BayPartitionRepairKind.Gap, 57, 12, 1, "12 games and 1 partition are back.")]
    [InlineData(BayPartitionRepairKind.Gap, 57, 1, 0, "1 game is back.")]
    public void ARepairedListSaysWhatIsThereNow(BayPartitionRepairKind kind, int games, int gamesBack, int partitionsBack, string detail)
    {
        var news = FilesTexts.RepairAnswered(List(kind, games, gamesBack, partitionsBack, BayPartitionListState.Whole, repaired: true));

        Assert.Equal((CardNewsKind.Ok, "The hard disk's list of games is repaired", detail), (news.Kind, news.Headline, news.Detail));
    }

    [Fact]
    public void ARepairThatChangedNothingSaysSo()
    {
        var whole = FilesTexts.RepairAnswered(List(BayPartitionRepairKind.None, 57, state: BayPartitionListState.Whole));
        Assert.Equal((CardNewsKind.Info, "The list doesn't need a repair any more", "Nothing was changed."), (whole.Kind, whole.Headline, whole.Detail));

        var broken = List(BayPartitionRepairKind.None, 57, state: BayPartitionListState.Broken);
        Assert.Equal(FilesTexts.ListDamaged(broken).Headline, FilesTexts.RepairAnswered(broken).Headline);
        Assert.Equal("Its list is damaged", FilesTexts.ListRowState(broken));
        Assert.False(FilesTexts.IsRepairable(broken));
    }

    // After a repair was asked for, that nothing was changed isn't said.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListStillDamagedAfterARepairDoesntSayThatNothingWasChanged(bool repaired)
    {
        const string Rest = "It's damaged in a way Loadout can't repair safely. OPL may still play your games; don't install or delete any on this disk, in OPL either.";
        var broken = List(BayPartitionRepairKind.None, 57, state: BayPartitionListState.Broken, repaired: repaired);

        Assert.Equal(Rest, FilesTexts.RepairAnswered(broken).Detail);
        Assert.Equal(!repaired, FilesTexts.ListDamaged(broken).Detail.Contains("Loadout changed nothing.", StringComparison.Ordinal));
    }

    // By Loadout Bay's own sentences, as its source has them, so that a change there is met here.
    [Theory]
    [InlineData("UNREADABLE", "A part of it can't be read. Try once more; if it stays so, the hard disk may be failing: copy what you want to keep.")]
    [InlineData("SHORT", "A game may be missing from it, and a repair could lose that game for good.")]
    [InlineData("MORE", "A game may be missing from it, and a repair could lose that game for good.")]
    [InlineData("PIECE_LOST", "A game may be missing from it, and a repair could lose that game for good.")]
    [InlineData("ROUND", "It's damaged in a way Loadout can't repair safely.")]
    [InlineData("DAMAGED", "It's damaged in a way Loadout can't repair safely.")]
    [InlineData("JAIL", "This disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't repair it.")]
    public void AListThatCantBeRepairedSaysWhy(string state, string detail)
    {
        var news = FilesTexts.ListDamaged(new BayPartitionCheck(BayPartitionListState.Broken, false, 57, 3, Bays(state == "JAIL" ? "#define JAIL_REPAIR_REASON" : "[LOADOUT_LIST_" + state + "] =")));

        Assert.Equal((CardNewsKind.Error, "Loadout can't use the hard disk's list of games", detail + Stays), (news.Kind, news.Headline, news.Detail));
    }

    [Fact]
    public void TheGapsSignsAreInLoadoutBaysWarning() => Assert.StartsWith(Signs, Bays("return found->signs ?"), StringComparison.Ordinal);

    [Fact]
    public void OnlyAWholeListMeansThatTheDiskMayBeFailing()
    {
        const string Said = "The hard disk didn't take the change, so the game wasn't deleted whole.";

        Assert.Equal(Said, FilesTexts.ChangeNotTaken(Said, null));
        Assert.Equal(Said + " The disk may be failing.", FilesTexts.ChangeNotTaken(Said, List(BayPartitionRepairKind.None, 5, state: BayPartitionListState.Whole)));
        Assert.Equal(Said + " The hard disk's list of games needs a repair.", FilesTexts.ChangeNotTaken(Said, List(BayPartitionRepairKind.End, 5)));
        Assert.Equal(
            Said + " Loadout can't use the hard disk's list of games.", FilesTexts.ChangeNotTaken(Said, List(BayPartitionRepairKind.None, 5, state: BayPartitionListState.Broken)));
    }

    [Fact]
    public void ARemoveSaysThatItDeletesEverything()
    {
        const long Room = 2L << 30;
        Assert.Equal("Remove +OPL2 and its 214 files?", FilesTexts.AskRemovePartition("+OPL2", 214, empty: false));
        Assert.Equal(
            "This deletes everything in the partition +OPL2 from the PS2: 214 files, 1 GB. Leave the PS2 on until it's done.",
            FilesTexts.RemovePartitionBody("+OPL2", 214, 1L << 30, Room));
        Assert.Equal("Remove the empty partition +OPL2?", FilesTexts.AskRemovePartition("+OPL2", 0, empty: true));
        Assert.Equal(
            "The partition +OPL2 is deleted from the PS2, and its 2 GB become free. Leave the PS2 on until it's done.", FilesTexts.RemovePartitionBody("+OPL2", 0, 0, Room));
        Assert.Equal("Copy its files to this PC first (1 GB, about 9 minutes)", FilesTexts.RemoveChoice(DeleteWay.CopyFirst, 214, 214, 1L << 30, TimeSpan.FromMinutes(9)));
        Assert.Equal("Remove it without a copy: its files are gone for good", FilesTexts.RemoveChoice(DeleteWay.WithoutCopy, 214, 214, 1L << 30, TimeSpan.Zero));
        Assert.Equal("Remove it without a copy: its file is gone for good", FilesTexts.RemoveChoice(DeleteWay.WithoutCopy, 1, 1, 1L << 30, TimeSpan.Zero));
        Assert.Equal(("_Remove partition", "_Remove for good"), (FilesTexts.RemoveButton(DeleteWay.CopyFirst), FilesTexts.RemoveButton(DeleteWay.WithoutCopy)));
        Assert.Equal("Remove +DATA without knowing what's in it?", FilesTexts.AskRemoveUnread("+DATA"));
        Assert.Equal(
            "Loadout can't open it, so it can't copy anything from it first. If another program keeps files there, they're gone for good. Its 2 GB become free. "
                + "Leave the PS2 on until it's done.",
            FilesTexts.RemoveUnreadBody(Room));
        Assert.StartsWith("You don't need one for games or for OPL. ", FilesTexts.MakePartitionBody, StringComparison.Ordinal);
    }

    // Loadout Bay's words for a mark, in paths.h and here, are the same, and each says which file or folder has it.
    [Theory]
    [InlineData("define PATHS_MARKED_ITSELF ", FilesTexts.MarkedItself, "", "a.bin")]
    [InlineData("define PATHS_MARKED_INSIDE ", FilesTexts.MarkedInside, "sub/x.bin", "sub/x.bin in a.bin")]
    [InlineData("define PATHS_MARKED_BAK ", FilesTexts.MarkedBak, "", "a.bin.bak")]
    [InlineData("define PATHS_MARKED_PART ", FilesTexts.MarkedPart, "", "a.bin.part")]
    public void AMarkOnTheStickIsToldByLoadoutBaysWords(string named, string words, string before, string marked)
    {
        Assert.Equal(words, Bays(named, "paths.h"));
        var told = marked + " is marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.";
        Assert.Equal(told, FilesTexts.MarkedReadOnly("a.bin", before + words + " Take the mark off on a PC, then try again."));
        Assert.Null(FilesTexts.MarkedReadOnly("a.bin", "It's an app's."));
    }

    // The sentence in Loadout Bay's source after these words.
    private static string Bays(string after, string file = "parts.c")
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Loadout.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        var source = File.ReadAllText(Path.Combine(folder, "ps2", "src", file));
        var said = new System.Text.StringBuilder();
        var at = source.IndexOf(after, StringComparison.Ordinal) + after.Length;
        while (true)
        {
            // C's strings one after the other are one.
            while (char.IsWhiteSpace(source[at]) || source[at] == '\\')
            {
                at++;
            }

            if (source[at] != '"')
            {
                return said.ToString();
            }

            var end = source.IndexOf('"', at + 1);
            said.Append(source, at + 1, end - at - 1);
            at = end + 1;
        }
    }

    // A long path keeps its first two folders and its name: one of this PC's with its \, one on the PS2 with its /.
    [Theory]
    [InlineData('\\')]
    [InlineData('/')]
    public void ALongPathOfAQuestionIsShortenedInItsMiddle(char between)
    {
        var name = new string('n', 40) + ".bin";
        Assert.Equal(
            "Without a copy on this PC: " + string.Join(between, "MEDIA", "old", "\u2026", name), FilesTexts.WithoutCopy(string.Join(between, "MEDIA", "old", new string('f', 30), "2003", name)));
        Assert.Equal("Without a copy on this PC: " + string.Join(between, "MEDIA", "old", name), FilesTexts.WithoutCopy(string.Join(between, "MEDIA", "old", name)));
    }

    // A PS2 that doesn't answer is told with a question, which gets no full stop after it.
    [Fact]
    public void AReasonThatAsksGetsNoFullStop()
    {
        var reason = Loadout.Bay.BaySearch.NoAnswer("192.168.77.2");
        Assert.EndsWith("on the TV?", reason, StringComparison.Ordinal);
        Assert.Equal(reason, FilesTexts.NothingRemoved(reason).Detail);
        Assert.Equal(reason, FilesTexts.NoneMade(CardNewsKind.Error, reason).Detail);
        Assert.Equal(reason + " Connect again to try once more.", FilesTexts.NotChecked("notes.txt", reason).Detail);
        Assert.Equal("It stays.", FilesTexts.NothingRemoved("It stays").Detail);
    }
}
