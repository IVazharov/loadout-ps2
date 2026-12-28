using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The save list as the Memory cards tab shows it: what the filter box finds, that a row it hides is
/// never selected, so never acted on, and when the filter goes: another card, or a save a job put on the card shown.
/// </summary>
public sealed class ShownSavesTests
{
    private const string Kh2 = "BASLUS-21005KH2S00";
    private const string Ffx = "BASLUS-20312FFX001";
    private const string Homebrew = "MYSAVE";
    private const string Fmcb = "BAEXEC-SYSTEM";

    private const string Card1 = "mc|1";
    private const string Card2 = "mc|2";

    private static readonly DateTime Saved = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Func<DiscId, string?> Titles = disc => disc.Canonical switch
    {
        "SLUS-21005" => "Kingdom Hearts II",
        "SLUS-20312" => "Final Fantasy X",
        _ => null,
    };

    [Theory]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("save 01", true)] // its title
    [InlineData("SAVE", true)]
    [InlineData("20312ffx", true)] // its folder's name
    [InlineData("slus-20312", true)] // its disc ID, as the app shows it
    [InlineData("fantasy", true)] // its game's title, which line 2 shows
    [InlineData("01 slus-203", true)] // each word in any of them
    [InlineData("  x   FFX  ", true)]
    [InlineData("sávé 01", true)] // whatever its accents
    [InlineData("slus20312", true)] // its disc ID without its signs
    [InlineData("SLUS_203.12", true)] // and as it is on the disc
    [InlineData("save 21005", false)] // every word
    [InlineData("hearts", false)]
    [InlineData("412 KB", false)] // nothing else: not its size, nor when it was saved
    [InlineData("2026", false)]
    public void TheFilterFindsASaveByItsTitleFolderNameOrGameId(string filter, bool found)
    {
        var row = Rows(Save(Ffx, "FFX Save 01", 412))[0];

        Assert.Equal(found, SaveList.Matches(row, filter));
        Assert.True(SaveList.Matches(row, null));
    }

    [Fact]
    public void TheFilterFindsASaveByTheGameIdShownEvenWhereItsFolderDoesntHoldIt()
    {
        var row = Rows(Save(Homebrew, "Homebrew"))[0] with { Disc = SaveNames.DiscIdOf(Ffx) };

        Assert.True(SaveList.Matches(row, "slus-20312"));
        Assert.False(SaveList.Matches(Rows(Save(Homebrew, "Homebrew"))[0], "slus-20312"));
    }

    [Fact]
    public void TheFilterFindsABackupAndALockedRowAlikeAndAFolderNameAsSaveDetailsShowsIt()
    {
        var source = CardSource.OfSlot("c0ffee", 0);
        var backup = SaveList.OfBackups([Backed(Ffx, "FFX Save 01", source)], Titles)[0];
        Assert.All(["ffx save", "SLUS-20312", "baslus", "final fantasy"], filter => Assert.True(SaveList.Matches(backup, filter)));

        // Where it came from isn't its title.
        Assert.False(SaveList.Matches(backup, "memory card"));

        var rows = Rows(Save(Fmcb, "Free McBoot"), Save("CAF\u00C9", "Cafe"));
        Assert.True(SaveList.Matches(rows[0], "mcboot"));
        Assert.Equal(Loadout.Bay.BayWire.NameText("CAF\u00C9"), rows[1].FolderName);
        Assert.True(SaveList.Matches(rows[1], rows[1].FolderName));
    }

    [Fact]
    public void ARowTheFilterHidesIsNeverSelected()
    {
        // The rule that keeps a delete or a move off a save the user can't see.
        var saves = new ShownSaves();
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II"), Save(Ffx, "FINAL FANTASY X"), Save(Homebrew, "Homebrew")));
        saves.Select([Kh2, Ffx, Homebrew]);
        Assert.Equal([Kh2, Ffx, Homebrew], Folders(saves.Selected));

        saves.FilterBy("x");
        Assert.Equal([Ffx], Folders(saves.Shown));
        Assert.Equal([Ffx], Folders(saves.Selected));

        // It doesn't come back to the selection once it shows again.
        saves.FilterBy(string.Empty);
        Assert.Equal([Kh2, Ffx, Homebrew], Folders(saves.Shown));
        Assert.Equal([Ffx], Folders(saves.Selected));

        // A selection naming a row the filter hides, or one the card doesn't hold, doesn't select it, now or later.
        saves.FilterBy("king");
        saves.Select([Kh2, Homebrew, "GONE"]);
        Assert.Equal([Kh2], Folders(saves.Selected));
        saves.FilterBy(string.Empty);
        Assert.Equal([Kh2], Folders(saves.Selected));
    }

    [Fact]
    public void WhateverIsFilteredReadAgainOrSelectedWhatIsActedOnIsAmongTheRowsShown()
    {
        // Every order of filters, reads and selections of a few rows: Selected is always a subset of Shown, and Shown of All.
        var rows = Rows(Save(Kh2, "KINGDOM HEARTS II"), Save(Ffx, "FINAL FANTASY X"), Save(Homebrew, "Homebrew"), Save(Fmcb, "Free McBoot"));
        var random = new Random(7);
        var saves = new ShownSaves();
        string[] filters = ["", "king", "slus", "x", "home", "nothing", " "];
        var hid = 0;
        for (var step = 0; step < 2_000; step++)
        {
            switch (random.Next(4))
            {
                case 0:
                    saves.FilterBy(filters[random.Next(filters.Length)]);
                    break;
                case 1:
                    saves.Show(random.Next(8) == 0 ? Card2 : Card1, [.. rows.Where(_ => random.Next(4) > 0)]);
                    break;
                case 2:
                    saves.Select(rows.Where(_ => random.Next(2) == 0).Select(row => row.Key));
                    break;
                default:
                    saves.Written(Card1, [rows[random.Next(rows.Count)].Folder]);
                    break;
            }

            Assert.All(saves.Selected, row => Assert.Contains(saves.Shown, shown => ReferenceEquals(shown, row)));
            Assert.All(saves.Shown, row => Assert.Contains(saves.All, each => ReferenceEquals(each, row)));
            Assert.All(saves.Shown, row => Assert.True(SaveList.Matches(row, saves.Filter)));
            Assert.All(saves.Selectable, row => Assert.Contains(row, saves.Shown));
            hid += saves.All.Count - saves.Shown.Count;
        }

        Assert.True(hid > 0);
    }

    [Fact]
    public void CtrlASelectsOnlyWhatShowsAndNoLockedRow()
    {
        var saves = new ShownSaves();
        saves.Show(Card1, Rows(Save(Fmcb, "Free McBoot"), Save(Kh2, "KINGDOM HEARTS II"), Save(Ffx, "FINAL FANTASY X")));
        Assert.Equal([Kh2, Ffx], Folders(saves.Selectable));

        saves.FilterBy("f");
        Assert.Equal([Fmcb, Ffx], Folders(saves.Shown));
        Assert.Equal([Ffx], Folders(saves.Selectable));
    }

    [Fact]
    public void ACardReadAgainKeepsItsFilterAndItsSelectionAsTheRowsAreNow()
    {
        var saves = new ShownSaves();
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II"), Save(Ffx, "FINAL FANTASY X")));
        saves.FilterBy("kingdom");
        saves.Select([Kh2]);

        // While it is read it has no rows for a moment: the filter stays, its box too, and nothing is selected.
        saves.Show(Card1, []);
        Assert.Equal(("kingdom", true, false), (saves.Filter, saves.OffersFilter, saves.NothingMatches));
        Assert.Empty(saves.Selected);

        var again = Rows(Save(Kh2, "KINGDOM HEARTS II", 200), Save(Ffx, "FINAL FANTASY X"));
        saves.Show(Card1, again);
        Assert.Equal([Kh2], Folders(saves.Shown));
        Assert.Empty(saves.Selected);
        saves.Select([Kh2]);

        // Read again with its rows: the selection holds the row as it is now; a save that went leaves it.
        again = Rows(Save(Kh2, "KINGDOM HEARTS II", 210), Save(Ffx, "FINAL FANTASY X"));
        saves.Show(Card1, again);
        Assert.Same(again[0], Assert.Single(saves.Selected));
        saves.Show(Card1, Rows(Save(Ffx, "FINAL FANTASY X")));
        Assert.Empty(saves.Selected);
        Assert.Equal(("kingdom", true), (saves.Filter, saves.NothingMatches));
    }

    [Fact]
    public void TheFilterBoxStaysWhileTheSameCardIsReadAgain()
    {
        // F5 with the keyboard in the empty box: it keeps its place, and shows as the saves do again.
        var saves = new ShownSaves();
        saves.Show(Card1, [], reading: true);
        saves.Show(Card1, [], reading: true);
        Assert.False(saves.OffersFilter);
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II")));
        Assert.True(saves.OffersFilter);

        saves.Show(Card1, [], reading: true);
        saves.Show(Card1, [], reading: true);
        Assert.Equal((true, false), (saves.OffersFilter, saves.NothingMatches));
        saves.FilterBy("k");
        saves.FilterBy(string.Empty);
        Assert.True(saves.OffersFilter);
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II")));
        Assert.True(saves.OffersFilter);

        // Read, the card holds nothing any more: no box.
        saves.Show(Card1, [], reading: true);
        saves.Show(Card1, []);
        Assert.False(saves.OffersFilter);

        // Another card picked while this one is read has none until its saves show.
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II")));
        saves.Show(Card1, [], reading: true);
        saves.Show(Card2, [], reading: true);
        Assert.False(saves.OffersFilter);
    }

    [Fact]
    public void AnotherCardPickedStartsWithNoFilterAndNothingSelected()
    {
        // The same save, the same key, on both cards: what was selected on one is never selected on the other.
        var saves = new ShownSaves();
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II"), Save(Ffx, "FINAL FANTASY X")));
        saves.FilterBy("kingdom");
        saves.Select([Kh2]);

        saves.Show(Card2, Rows(Save(Kh2, "KINGDOM HEARTS II"), Save(Homebrew, "Homebrew")));

        Assert.Equal(string.Empty, saves.Filter);
        Assert.Empty(saves.Selected);
        Assert.Equal([Kh2, Homebrew], Folders(saves.Shown));
        saves.Show(null, []);
        Assert.False(saves.OffersFilter);
    }

    [Fact]
    public void TheFilterBoxShowsWithSavesAndSaysWhenNothingMatches()
    {
        var saves = new ShownSaves();
        saves.Show(Card1, []);
        Assert.Equal((false, false), (saves.OffersFilter, saves.NothingMatches));

        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II")));
        Assert.Equal((true, false), (saves.OffersFilter, saves.NothingMatches));
        saves.FilterBy("tekken");
        Assert.Equal((true, true), (saves.OffersFilter, saves.NothingMatches));
        Assert.Empty(saves.Shown);
        Assert.Single(saves.All);
        Assert.Equal("No save here matches \"tekken\".", CardTexts.NoSaveMatches(saves.Filter));
        Assert.Equal("No save here matches \"tekken 4\".", CardTexts.NoSaveMatches(" tekken 4 "));

        // On Backups on this PC, whose rows don't hold what is in the whole-card backups, while there are any.
        Assert.Equal("No save here matches \"tekken\". Saves in whole-card backups aren't listed here.", CardTexts.NoSaveMatches("tekken", CardItemKind.Backups, wholeCards: 1));
        Assert.Equal("No save here matches \"tekken\".", CardTexts.NoSaveMatches("tekken", CardItemKind.Backups, wholeCards: 0));
        Assert.Equal("No save here matches \"tekken\".", CardTexts.NoSaveMatches("tekken", CardItemKind.MemoryCard, wholeCards: 3));
    }

    [Fact]
    public void ASaveAJobPutOnTheCardShownIsNeverHiddenByTheFilter()
    {
        var kh2 = Save(Kh2, "KINGDOM HEARTS II");
        var ffx = Save(Ffx, "FINAL FANTASY X");
        var saves = new ShownSaves();
        saves.Show(Card1, Rows(kh2));
        saves.FilterBy("kingdom");

        // Added, it isn't listed until the card is read again: the filter goes then.
        saves.Written(Card1, [Ffx]);
        Assert.Equal("kingdom", saves.Filter);
        saves.Show(Card1, Rows(kh2));
        Assert.Equal("kingdom", saves.Filter);
        saves.Show(Card1, Rows(kh2, ffx));
        Assert.Equal(string.Empty, saves.Filter);
        Assert.Equal([Kh2, Ffx], Folders(saves.Shown));

        // A filter typed after that is the user's, and stays through the next reads.
        saves.FilterBy("kingdom");
        saves.Show(Card1, Rows(kh2, ffx));
        Assert.Equal("kingdom", saves.Filter);

        // Restored, the save was there, hidden: the filter goes at once. One the filter shows leaves it as it is.
        saves.Written(Card1, [Kh2]);
        Assert.Equal("kingdom", saves.Filter);
        saves.Written(Card1, [Kh2, Ffx]);
        Assert.Equal(string.Empty, saves.Filter);

        // Nor does one that showed the save keep it in sight for good: the next filter typed may hide it.
        saves.FilterBy("kingdom");
        saves.Written(Card1, [Kh2]);
        saves.FilterBy("final");
        saves.Show(Card1, Rows(kh2, ffx));
        Assert.Equal("final", saves.Filter);
        Assert.Equal([Ffx], Folders(saves.Shown));

        // On another card than the one shown, nothing changes.
        saves.FilterBy("kingdom");
        saves.Written(Card2, [Ffx]);
        saves.Show(Card1, Rows(kh2, ffx));
        Assert.Equal("kingdom", saves.Filter);
    }

    [Fact]
    public void AJobWritesTheSavesItAddsCopiesOrRestores()
    {
        var row = Save(Kh2, "KINGDOM HEARTS II");
        var card = CardActions.MissingRead;
        var target = new CardTarget(null!, card, "Memory card 1", null, []);
        var content = new SaveContent(Ffx, 0, Saved, Saved, []);

        Assert.Equal([Ffx], ShownSaves.WrittenBy(new AddChoice(target, [content])));
        Assert.Equal([Kh2], ShownSaves.WrittenBy(new CopyChoice(new CopyFrom(target, null), target, [row], DeleteAfter: true) { AlreadyThere = [Save(Homebrew, "Homebrew")] }));
        Assert.Equal([Ffx], ShownSaves.WrittenBy(new RestoreChoice(target, Backed(Ffx, "FFX", CardSource.OfSlot("c0ffee", 0)).Newest)));
        Assert.Equal(
            [Ffx, Kh2],
            ShownSaves.WrittenBy(new PutBackChoice(target, [Backed(Ffx, "FFX", CardSource.OfSlot("c0ffee", 0)).Newest, Backed(Kh2, "KH2", CardSource.OfSlot("c0ffee", 0)).Newest])));
        Assert.Empty(ShownSaves.WrittenBy(new DeleteChoice(target, [row], [])));
        Assert.Empty(ShownSaves.WrittenBy(new BackUpChoice(target, [row])));
    }

    [Fact]
    public void SortingByFolderIsByItsNameWhateverItsCaseTheLockedLast()
    {
        var rows = Rows(Save(Fmcb, "Free McBoot"), Save("another", "Zzz"), Save(Kh2, "Bbb"), Save(Ffx, "Ccc"));

        Assert.Equal(["another", Ffx, Kh2, Fmcb], Folders(SaveList.Sorted(rows, SaveSortKey.Folder, descending: false)));
        Assert.Equal([Kh2, Ffx, "another", Fmcb], Folders(SaveList.Sorted(rows, SaveSortKey.Folder, descending: true)));
    }

    [Fact]
    public void ThatNoSaveMatchesIsToldOnlyAsTheListEmpties()
    {
        // A screen reader is told "No save here matches …" as the last row goes, not again at each letter typed.
        var saves = new ShownSaves();
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II"), Save(Ffx, "FINAL FANTASY X")));
        Assert.False(saves.JustEmptied);

        saves.FilterBy("z");
        Assert.True(saves.JustEmptied);
        saves.FilterBy("zz");
        Assert.False(saves.JustEmptied);
        saves.FilterBy("zzq");
        Assert.False(saves.JustEmptied);

        // Read again with the same filter, its rows gone for a moment meanwhile: still none, nothing new to tell.
        saves.Show(Card1, [], reading: true);
        Assert.False(saves.JustEmptied);
        saves.Show(Card1, Rows(Save(Kh2, "KINGDOM HEARTS II")));
        Assert.False(saves.JustEmptied);

        // Some again, then none again: told again.
        saves.FilterBy("k");
        Assert.False(saves.JustEmptied);
        saves.FilterBy("kq");
        Assert.True(saves.JustEmptied);

        // Another card starts with no filter.
        saves.Show(Card2, Rows(Save(Ffx, "FINAL FANTASY X")));
        Assert.False(saves.JustEmptied);
    }

    private static List<string> Folders(IReadOnlyList<SaveListRow> rows) => [.. rows.Select(row => row.Folder)];

    private static SaveRow Save(string folder, string title, int kb = 184) => new(
        folder,
        IconSys.Parse(IconFixtures.StillSys())! with { Line1 = title, Line2 = string.Empty },
        kb,
        Saved,
        [new SaveRowFile("icon.sys", 964, Saved), new SaveRowFile("list.ico", 4_000, Saved)],
        null);

    // Memory card 1's rows, FreeMcBoot's folder locked.
    private static IReadOnlyList<SaveListRow> Rows(params SaveRow[] saves) => SaveList.OfCard(
        new CardRead(
            CardState.Ready,
            3_412,
            8_000,
            saves,
            new CardFacts(CardKind.Ps2Slot, 0, saves.ToDictionary(save => save.Folder, _ => (IReadOnlyList<string>)["icon.sys"], StringComparer.Ordinal), [], [], [], [], false),
            null,
            null),
        CardKind.Ps2Slot,
        Titles);

    private static BackedUpSave Backed(string folder, string title, CardSource source) => new(
        folder,
        title,
        source,
        new SaveBackupRecord(@"C:\PS2 Saves\" + title + @"\" + folder + ".psu", folder, title, SaveNames.DiscIdOf(folder), "hash", Saved, Saved, source, 188_416, 184, 190_000, IsFirst: true, Usable: true),
        1);
}
