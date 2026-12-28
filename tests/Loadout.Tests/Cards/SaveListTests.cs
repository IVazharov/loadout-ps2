using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The save list's rows: line 1 and line 2 by the save's <c>icon.sys</c> and Loadout's titles,
/// Corrupted Data and a save that can't be read in AppWarn, the LOCKED rows with their reasons, the size and when it was
/// saved, the row's tooltip, Backups on this PC's rows, the sort that keeps the locked group last, and the empty texts.
/// </summary>
public sealed class SaveListTests
{
    private const string Kh2 = "BASLUS-21005KH2S00";

    // Noon UTC: the same day in every time zone from -11 to +11 hours.
    private static readonly DateTime Saved = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Func<DiscId, string?> Titles = disc => disc.Canonical switch
    {
        "SLUS-21005" => "Kingdom Hearts II",
        "SLUS-20312" => "Final Fantasy X",
        _ => null,
    };

    [Fact]
    public void ARowsNameIsItsIconSysTitleWithLoadoutsTitleUnderItWhenItDoesntStartWithIt()
    {
        var read = Read(
            Row("BASLUS-20312FFX001", Sys("FFX Save 01")),
            Row(Kh2, Sys("KINGDOM HEARTS II", "System Data")),
            Row("BEDATA-SYSTEM", Sys("Your System", "Configuration")));

        var rows = SaveList.OfCard(read, CardKind.Ps2Slot, Titles);

        Assert.Equal(("FFX Save 01", "Final Fantasy X", false), (rows[0].Name, rows[0].Line2, rows[0].Line2IsWarn));
        Assert.Equal(("KINGDOM HEARTS II System Data", (string?)null), (rows[1].Name, rows[1].Line2));
        Assert.Equal(("Your System Configuration", (string?)null), (rows[2].Name, rows[2].Line2));
    }

    [Fact]
    public void AFolderWithoutIconSysIsNamedByItsGameAndShownAsCorruptedData()
    {
        var rows = SaveList.OfCard(Read(Row(Kh2, null, files: [new SaveRowFile("data.bin", 100, Saved)]), Row("MYSAVE", null, files: [])), CardKind.Ps2Slot, Titles);

        Assert.Equal(("Kingdom Hearts II", CardTexts.CorruptedData, true), (rows[0].Name, rows[0].Line2, rows[0].Line2IsWarn));
        Assert.Equal(("MYSAVE", "The PS2's browser shows it as Corrupted Data; a program may still use it", true), (rows[1].Name, rows[1].Line2, rows[1].Line2IsWarn));
        Assert.All(rows, row => Assert.False(row.HasIcon));
    }

    [Fact]
    public void ASaveThatCantBeReadOrHoldsAFolderSaysSoInAppWarn()
    {
        var rows = SaveList.OfCard(
            Read(
                Row(Kh2, Sys("KINGDOM HEARTS II")) with { Problem = "Loadout Bay couldn't read it." },
                Row("BASLUS-20312FFX001", Sys("FFX Save 01")) with { Problem = CardTexts.HoldsFolder, HoldsFolder = true }),
            CardKind.Ps2Slot,
            Titles);

        Assert.Equal(("Can't be read: Loadout Bay couldn't read it", true), (rows[0].Line2, rows[0].Line2IsWarn));
        Assert.Equal(("Only a whole-card backup can keep it", true), (rows[1].Line2, rows[1].Line2IsWarn));
    }

    [Fact]
    public void ASaveWhoseNameLoadoutCantReadIsNamedSo()
    {
        // Never a row with no name, nor its raw folder name, for a name Loadout Bay can't take.
        var rows = SaveList.OfCard(
            Read(Row("BAD<NAME", null, files: []) with { Problem = CardTexts.NameUnread }, Row(Kh2, Sys("KINGDOM HEARTS II")) with { Problem = CardTexts.NameUnread }),
            CardKind.Ps2Slot,
            Titles);

        Assert.Equal(("Save with a name Loadout can't show", "Can't be read: its name is one Loadout can't read", true), (rows[0].Name, rows[0].Line2, rows[0].Line2IsWarn));
        Assert.Equal("KINGDOM HEARTS II", rows[1].Name);
    }

    [Fact]
    public void LockedRowsSayWhyAndAFolderAnotherTabOwnsSaysWhose()
    {
        var facts = Facts(["FreeMcBoot"], "BAEXEC-SYSTEM", "OPL", Kh2);
        var rows = SaveList.OfCard(Read(facts, Row("BAEXEC-SYSTEM", Sys("Free McBoot")), Row("OPL", Sys("Open PS2 Loader")), Row(Kh2, Sys("KINGDOM HEARTS II"))), CardKind.Ps2Slot, Titles);

        Assert.Equal(("Free McBoot", "FreeMcBoot, which starts the PS2", false, true), (rows[0].Name, rows[0].Line2, rows[0].Line2IsWarn, rows[0].IsLocked));
        Assert.Equal(SaveLockKind.Locked, rows[0].Lock!.Kind);
        Assert.Equal(("OPL's settings", false), (rows[1].Line2, rows[1].IsLocked));
        Assert.Equal(SaveLockKind.OtherTab, rows[1].Lock!.Kind);
        Assert.False(rows[2].IsLocked);

        // A card that can't tell (no facts) locks nothing.
        Assert.All(SaveList.OfCard(Read(Row("BAEXEC-SYSTEM", Sys("Free McBoot"))), CardKind.Ps2Slot, Titles), row => Assert.False(row.IsLocked));
    }

    [Fact]
    public void ARowsSizeAndSavedTimeAreInKbAndThisPcsTimeWithTheTimeInItsTooltip()
    {
        var row = SaveList.OfCard(Read(Row(Kh2, Sys("KINGDOM HEARTS II"), kb: 1_203)), CardKind.Ps2Slot, Titles)[0];

        Assert.Equal((1_203, "1.2 MB"), (row.Kb, row.SizeText));
        // The time in the column itself, so saves of one day tell apart.
        Assert.Equal((Saved, CardTexts.When(Saved), CardTexts.When(Saved)), (row.Saved, row.SavedText, row.SavedTip));
        Assert.Matches("^27 Nov 2026, [0-9]{2}:00$", row.SavedText);

        var undated = SaveList.OfCard(Read(Row(Kh2, Sys("KINGDOM HEARTS II")) with { Modified = null }), CardKind.Ps2Slot, Titles)[0];
        Assert.Equal((string.Empty, (string?)null), (undated.SavedText, undated.SavedTip));
    }

    [Fact]
    public void ARowsTooltipIsItsFolderAndOnACardImageItsFilesToo()
    {
        var save = Row(Kh2, Sys("KINGDOM HEARTS II"), files: [new SaveRowFile("icon.sys", 964, Saved), new SaveRowFile("list.ico", 33_000, Saved)]);

        Assert.Equal(Kh2, SaveList.OfCard(Read(save), CardKind.Ps2Slot, Titles)[0].Tooltip);
        Assert.Equal(Kh2 + "\nicon.sys · 1 KB\nlist.ico · 33 KB", SaveList.OfCard(Read(save), CardKind.Pcsx2File, Titles)[0].Tooltip);
    }

    [Fact]
    public void ARowsCoverIsByTheDiscIdInItsFolderAndItsIconByItsIconSys()
    {
        var read = Read(Row(Kh2, Sys("KINGDOM HEARTS II")), Row("MYSAVE", Sys("Homebrew")));
        var rows = SaveList.OfCard(read, CardKind.Ps2Slot, Titles);

        Assert.Equal(("SLUS-21005", true, Kh2), (rows[0].Disc?.Canonical, rows[0].HasIcon, rows[0].Key));
        Assert.Equal(((string?)null, true), (rows[1].Disc?.Canonical, rows[1].HasIcon));
        Assert.Same(read.Saves[0], rows[0].Row);
        Assert.Same(read.Saves[1], rows[1].Row);
    }

    [Fact]
    public void TwoEntriesOfOneNameOnACardImageAreBothListedEachWithAKeyOfItsOwn()
    {
        // A card image can hold two entries of one name (CardImage keeps both): the list shows both, as far as it reads.
        var read = Read(Row("MYSAVE", Sys("Homebrew"), kb: 3), Row(Kh2, Sys("KINGDOM HEARTS II")), Row("MYSAVE", Sys("Homebrew"), kb: 5));

        var rows = SaveList.OfCard(read, CardKind.Pcsx2File, Titles);

        Assert.Equal(3, rows.Count);
        Assert.Equal(3, rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(("MYSAVE", "MYSAVE"), (rows[0].Folder, rows[2].Folder));
        Assert.Equal((Kh2, Kh2), (rows[1].Key, rows[1].Folder));
        Assert.Equal([3, 5, 184], SaveList.Sorted(rows, SaveSortKey.Size, descending: false).Select(row => row.Kb));
    }

    // H-M7: a card allows '|' in a name, never '/'.
    [Fact]
    public void ASecondFolderOfOneNameNeverHasARealFoldersKey()
    {
        var rows = SaveList.OfCard(Read(Row("MYSAVE", Sys("Homebrew")), Row("MYSAVE", Sys("Homebrew")), Row("MYSAVE|1", Sys("Homebrew"))), CardKind.Pcsx2File, Titles);

        Assert.Equal(3, rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count());
    }

    // Two PS2s each have a memory card 1. A backup may go to either on purpose, so its row says whose it is; a card on no PS2 has none.
    [Fact]
    public void ABackupsRowNamesItsPs2WhereLoadoutKnowsSeveral()
    {
        var several = new SeveralPs2s(key => key == "c0ffee" ? "Living room" : "another PS2");
        var (mine, theirs, opl, pc) = (CardSource.OfSlot("c0ffee", 0), CardSource.OfSlot("beef", 0), BayMemoryCards.SourceOf("c0ffee", "SLUS_210.05_0", "Kingdom Hearts II"),
            new CardSource(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"));
        BackedUpSave[] saves = [.. new[] { mine, theirs, opl, pc, CardSource.Unknown }.Select(source => Backed(Kh2, "KINGDOM HEARTS II", source, 2))];

        Assert.Equal(
            [
                "From memory card 1 of Living room · 2 backups",
                "From memory card 1 of another PS2 · 2 backups",
                "From OPL's card for Kingdom Hearts II on Living room · 2 backups",
                "From PCSX2's Mcd001 · 2 backups",
                "From a card Loadout doesn't know · 2 backups",
            ],
            SaveList.OfBackups(saves, null, several).Select(row => row.Line2));

        // What the row does goes by the source as it was kept.
        Assert.Equal(saves.Select(save => save.Source), SaveList.OfBackups(saves, null, several).Select(row => row.Backup!.Source));
        Assert.Equal(["From memory card 1 · 2 backups", "From memory card 1 · 2 backups"], SaveList.OfBackups(saves[..2]).Select(row => row.Line2));

        // SAVE DETAILS says the same.
        string From(BackedUpSave save, SeveralPs2s? known) => SavePane.Of(new SavePaneInput { Kind = CardItemKind.Backups, Selected = SaveList.OfBackups([save]), Several = known }).Details.Lines
            .Single(line => line.StartsWith("From ", StringComparison.Ordinal));
        Assert.Equal(
            ["From memory card 1 of Living room", "From memory card 1 of another PS2", "From OPL's card for Kingdom Hearts II on Living room", "From PCSX2's Mcd001", "From a card Loadout doesn't know"],
            saves.Select(save => From(save, several)));
        Assert.Equal("From memory card 1 of the PS2", From(saves[1], null));
    }

    [Fact]
    public void BackupsOnThisPcListEachSaveByItsNewestBackupWithWhereItCameFrom()
    {
        var slot1 = CardSource.OfSlot("c0ffee", 0);
        var rows = SaveList.OfBackups(
        [
            Backed(Kh2, "KINGDOM HEARTS II", slot1, 5),
            Backed(Kh2, "KINGDOM HEARTS II", CardSource.Unknown, 1),
            Backed("BAEXEC-SYSTEM", "Free McBoot", slot1, 1),
        ]);

        Assert.Equal(("KINGDOM HEARTS II", "From memory card 1 · 5 backups", false, false), (rows[0].Name, rows[0].Line2, rows[0].Line2IsWarn, rows[0].IsLocked));
        Assert.Equal("From a card Loadout doesn't know · 1 backup", rows[1].Line2);
        Assert.NotEqual(rows[0].Key, rows[1].Key);
        Assert.True(rows[2].IsLocked);
        Assert.Equal((184, "184 KB", Saved, CardTexts.When(Saved), "SLUS-21005", Kh2), (rows[0].Kb, rows[0].SizeText, rows[0].Saved, rows[0].SavedText, rows[0].Disc?.Canonical, rows[0].Tooltip));
        Assert.Equal(5, rows[0].Backup!.Count);
        Assert.Null(rows[0].Row);
    }

    [Fact]
    public void SortingKeepsTheLockedGroupLastAndSortsInsideEachGroup()
    {
        var facts = Facts(["FreeMcBoot"], "BAEXEC-SYSTEM", "BEDATA-SYSTEM");
        var rows = SaveList.OfCard(
            Read(
                facts,
                Row("BAEXEC-SYSTEM", Sys("Free McBoot"), kb: 1_520, saved: Saved.AddYears(-14)),
                Row("BEDATA-SYSTEM", Sys("Your System Configuration"), kb: 5, saved: Saved),
                Row(Kh2, Sys("kingdom hearts II"), kb: 184, saved: Saved),
                Row("BASLUS-20312FFX001", Sys("FINAL FANTASY X"), kb: 412, saved: Saved.AddMonths(-1)),
                Row("MYSAVE", Sys("Homebrew"), kb: 3, undated: true)),
            CardKind.Ps2Slot,
            Titles);

        Assert.Equal(["FINAL FANTASY X", "Homebrew", "kingdom hearts II", "Free McBoot", "Your System Configuration"], Names(SaveList.Sorted(rows, SaveSortKey.Name, descending: false)));
        Assert.Equal(["kingdom hearts II", "Homebrew", "FINAL FANTASY X", "Your System Configuration", "Free McBoot"], Names(SaveList.Sorted(rows, SaveSortKey.Name, descending: true)));
        Assert.Equal(["Homebrew", "kingdom hearts II", "FINAL FANTASY X", "Your System Configuration", "Free McBoot"], Names(SaveList.Sorted(rows, SaveSortKey.Size, descending: false)));
        Assert.Equal(["FINAL FANTASY X", "kingdom hearts II", "Homebrew", "Free McBoot", "Your System Configuration"], Names(SaveList.Sorted(rows, SaveSortKey.Size, descending: true)));
        Assert.Equal(["Homebrew", "FINAL FANTASY X", "kingdom hearts II", "Free McBoot", "Your System Configuration"], Names(SaveList.Sorted(rows, SaveSortKey.Saved, descending: false)));
        Assert.Equal(["kingdom hearts II", "FINAL FANTASY X", "Homebrew", "Your System Configuration", "Free McBoot"], Names(SaveList.Sorted(rows, SaveSortKey.Saved, descending: true)));
    }

    // A save Loadout knows may be incomplete says so in its row, in place of the Corrupted Data line, under the name the
    // questions about it use; a lock, a folder inside and a save that can't be read keep their own line.
    [Fact]
    public void ASaveThatMayBeIncompleteSaysSoUnderTheNameTheQuestionsUse()
    {
        var part = Row("LOADOUT-44", null, files: [new SaveRowFile("data.bin", 4_000, Saved)]) with { Incomplete = true, NotedTitle = "Loadout test 44" };
        SaveListRow Shown(SaveRow row) => Assert.Single(SaveList.OfCard(new CardRead(CardState.Ready, 7_000, 8_000, [row], null, null, null), CardKind.Ps2Slot, _ => "A game"));

        Assert.Equal(("Loadout test 44", "May be incomplete: a change to it didn't finish", true), (Shown(part).Name, Shown(part).Line2, Shown(part).Line2IsWarn));
        Assert.Equal(CardTexts.HoldsFolderLine, Shown(part with { HoldsFolder = true }).Line2);
        Assert.Equal("Can't be read: x", Shown(part with { Problem = "x." }).Line2);
        Assert.Equal(CardTexts.CorruptedData, Shown(part with { Incomplete = false }).Line2);

        // Its own icon.sys names it first, as the questions do; without a title kept, its game's or its folder's, as any save.
        Assert.Equal("KH2", SaveNames.Title(part with { Sys = IconSys.Parse(IconFixtures.StillSys())! with { Line1 = "KH2", Line2 = string.Empty } }, _ => null));
        Assert.Equal("LOADOUT-44", SaveNames.Title(part with { NotedTitle = null }, _ => null));
        Assert.Equal("Loadout test 44", SaveNames.RestoreTitle(part, [], _ => "A game"));
    }

    [Fact]
    public void TheEmptyListSaysWhatToDoAndTheListIsNamedByItsCard()
    {
        Assert.Equal("No saves on memory card 2. Copy some here from another card, or choose Add from a file…", SaveList.EmptyText(CardItemKind.MemoryCard, "memory card 2", missing: false));
        Assert.Equal("No saves on OPL's card for Kingdom Hearts II. Copy some here from another card, or choose Add from a file…", SaveList.EmptyText(CardItemKind.OplOnHdd, "OPL's card for Kingdom Hearts II", missing: false));
        Assert.Equal(CardTexts.MissingCardSaves, SaveList.EmptyText(CardItemKind.OplOnHdd, "OPL's card for Kingdom Hearts II", missing: true));
        Assert.Equal("No save backups yet. Back up copies saves here.", SaveList.EmptyText(CardItemKind.Backups, string.Empty, missing: false));
        Assert.Equal(CardTexts.NoSavesInBackup, SaveList.EmptyText(CardItemKind.WholeCard, "memory card 1", missing: false));

        // A card whose check fails and that lists no save: nothing can be copied there either.
        const string CantList = "Loadout can't list the saves on this card: its files don't add up. You can back up the whole card";
        Assert.Equal(CantList + ", or delete it.", SaveList.EmptyText(CardItemKind.OplOnHdd, "OPL's card for Bionicle", missing: false, unlisted: true, canDelete: true));
        Assert.Equal(CantList + ".", SaveList.EmptyText(CardItemKind.Pcsx2, "PCSX2's Mcd001", missing: false, unlisted: true));
        Assert.Equal("Loadout can't list the saves in this backup: its files don't add up.", SaveList.EmptyText(CardItemKind.WholeCard, "Bionicle", missing: false, unlisted: true));
        var read = new CardRead(CardState.Ready, 7_000, 8_000, [], null, CardTexts.FilesDontAddUp, "A write to the card was cut short.");
        Assert.Equal(
            (true, false, false, false),
            (read.Unlisted, (read with { Problem = null }).Unlisted, (read with { Saves = [Row("SAVE", null)] }).Unlisted, (read with { State = CardState.CantRead }).Unlisted));

        // While a job writes to the card, never an invitation to copy there.
        Assert.Equal("Loadout is writing to this card.", SaveList.EmptyText(CardItemKind.OplOnHdd, "OPL's card for Kingdom Hearts II", missing: false, writing: true));
        Assert.Equal(CardTexts.NoBackups, SaveList.EmptyText(CardItemKind.Backups, string.Empty, missing: false, writing: true));

        Assert.Equal("Saves on memory card 1", SaveList.ListName(CardItemKind.MemoryCard, "memory card 1", "Memory card 1"));
        Assert.Equal("Saves on PCSX2's Mcd001", SaveList.ListName(CardItemKind.Pcsx2, "PCSX2's Mcd001", "Mcd001"));
        Assert.Equal(CardTexts.SavesBackedUp, SaveList.ListName(CardItemKind.Backups, string.Empty, "Backups on this PC"));
        Assert.Equal("Saves backed up on this PC", CardTexts.SavesBackedUp);
        Assert.Equal("Saves in Memory card 1, 27 Nov 2026", SaveList.ListName(CardItemKind.WholeCard, "memory card 1", "Memory card 1, 27 Nov 2026"));
    }

    private static List<string> Names(IReadOnlyList<SaveListRow> rows) => [.. rows.Select(row => row.Name)];

    private static IconSys Sys(string line1, string line2 = "") => IconSys.Parse(IconFixtures.StillSys())! with { Line1 = line1, Line2 = line2 };

    private static SaveRow Row(string folder, IconSys? sys, int kb = 184, DateTime? saved = null, IReadOnlyList<SaveRowFile>? files = null, bool undated = false) => new(
        folder,
        sys,
        kb,
        undated ? null : saved ?? Saved,
        files ?? [new SaveRowFile("icon.sys", 964, Saved), new SaveRowFile("list.ico", 4_000, Saved)],
        null);

    private static CardRead Read(params SaveRow[] rows) => Read(null, rows);

    private static CardRead Read(CardFacts? facts, params SaveRow[] rows) => new(CardState.Ready, 3_412, 8_000, rows, facts, null, null);

    private static CardFacts Facts(IReadOnlyList<string> launchers, params string[] folders) => new(
        CardKind.Ps2Slot,
        0,
        folders.ToDictionary(folder => folder, _ => (IReadOnlyList<string>)["icon.sys"], StringComparer.Ordinal),
        [],
        [],
        [],
        launchers,
        false);

    private static BackedUpSave Backed(string folder, string title, CardSource source, int count) => new(
        folder,
        title,
        source,
        new SaveBackupRecord(@"C:\PS2 Saves\" + title + @"\" + folder + ".psu", folder, title, SaveNames.DiscIdOf(folder), "hash", Saved, Saved, source, 188_416, 184, 190_000, IsFirst: count == 1, Usable: true),
        count);
}
