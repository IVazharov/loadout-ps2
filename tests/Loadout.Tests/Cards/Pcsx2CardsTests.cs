namespace Loadout.Cards;

public sealed class Pcsx2CardsTests : IDisposable
{
    private readonly string _documents = Directory.CreateTempSubdirectory("loadout-pcsx2-cards-").FullName;

    public void Dispose() => TempDirectory.Delete(_documents);

    private string Pcsx2 => Path.Combine(_documents, "PCSX2");

    private string Memcards => Path.Combine(Pcsx2, "memcards");

    [Fact]
    public void TheCardsInPcsx2sFolderGoWithTheirSlots()
    {
        Ini("""
            [UI]
            SettingsVersion = 1

            [Folders]
            Bios = bios
            MemoryCards = memcards

            [MemoryCards]
            Slot1_Enable = true
            Slot1_Filename = Mcd001.ps2
            Slot2_Enable = true
            Slot2_Filename = Mcd002
            Multitap1_Slot2_Enable = false
            Multitap1_Slot2_Filename = Mcd-Multitap1-Slot02.ps2
            """);
        CardFile(Memcards, "Mcd001.ps2");
        FolderCard(Memcards, "Mcd002");
        CardFile(Memcards, "Spare.ps2");
        FolderCard(Memcards, "Old.ps2");

        // Not cards: another file, and a folder that isn't a folder card and is in no slot.
        CardFile(Memcards, "notes.txt");
        Directory.CreateDirectory(Path.Combine(Memcards, "Plain"));

        var setup = Pcsx2Cards.Find(_documents);

        Assert.NotNull(setup);
        Assert.Equal(Memcards, setup.Folder);
        Assert.Equal(
            [
                new Pcsx2Card(Path.Combine(Memcards, "Mcd001.ps2"), false, "Mcd001", "Slot 1") { InSlot = true },
                new Pcsx2Card(Path.Combine(Memcards, "Mcd002"), true, "Mcd002", "Folder card · slot 2") { InSlot = true },
                new Pcsx2Card(Path.Combine(Memcards, "Old.ps2"), true, "Old", "Folder card · not in a slot"),
                new Pcsx2Card(Path.Combine(Memcards, "Spare.ps2"), false, "Spare", "Not in a slot"),
            ],
            setup.Cards);

        // H1: the cards PCSX2 holds while it runs are those in its slots, which ImageFileCard and Pcsx2FolderCard read twice then.
        Assert.Equal([true, true, false, false], setup.Cards.Select(card => card.InSlot));
    }

    [Fact]
    public void WhetherACardIsInASlotNowIsReadAgainEachTime()
    {
        // The owner's call 7: a card in no slot can be changed while PCSX2 runs, so each write asks PCSX2's settings again.
        Ini("""
            [Folders]
            MemoryCards = memcards

            [MemoryCards]
            Slot1_Filename = Mcd001.ps2
            Slot2_Filename = Mcd002
            """);
        Assert.True(Pcsx2Cards.InSlotNow(_documents, Path.Combine(Memcards, "Mcd001.ps2")));
        Assert.True(Pcsx2Cards.InSlotNow(_documents, Path.Combine(Memcards, "MCD002")));
        Assert.False(Pcsx2Cards.InSlotNow(_documents, Path.Combine(Memcards, "Spare.ps2")));

        // Put in slot 2 since: it is in a slot now.
        Ini("""
            [Folders]
            MemoryCards = memcards

            [MemoryCards]
            Slot1_Filename = Mcd001.ps2
            Slot2_Filename = Spare.ps2
            """);
        Assert.True(Pcsx2Cards.InSlotNow(_documents, Path.Combine(Memcards, "Spare.ps2")));
        Assert.False(Pcsx2Cards.InSlotNow(_documents, Path.Combine(Memcards, "Mcd002")));

        // Settings Loadout can't read: it can't tell, so it is taken as in a slot.
        File.Delete(Path.Combine(Pcsx2, "inis", "PCSX2.ini"));
        Assert.True(Pcsx2Cards.InSlotNow(_documents, Path.Combine(Memcards, "Mcd002")));
    }

    [Fact]
    public void AMultitapSlotIsNamed()
    {
        Ini("""
            [MemoryCards]
            slot1_filename=Mcd001.ps2
            Multitap1_Slot2_Filename = Tap.ps2
            Multitap2_Slot4_Filename = Far.ps2
            Slot2_Filename =
            """);
        CardFile(Memcards, "Mcd001.ps2");
        CardFile(Memcards, "Tap.ps2");
        CardFile(Memcards, "Far.ps2");

        var cards = Pcsx2Cards.Find(_documents)!.Cards;

        Assert.Equal(
            [("Far", "Multitap 2, slot 4"), ("Mcd001", "Slot 1"), ("Tap", "Multitap 1, slot 2")],
            cards.Select(card => (card.Name, card.SlotText)));
    }

    [Fact]
    public void AFullPathFolderIsTakenAsItIs()
    {
        var elsewhere = Path.Combine(_documents, "Elsewhere", "cards");
        Ini($"""
            [Folders]
            MemoryCards = {elsewhere}

            [MemoryCards]
            Slot1_Filename = Mcd001.ps2
            """);
        CardFile(elsewhere, "Mcd001.ps2");
        CardFile(Memcards, "NotThisOne.ps2");

        var setup = Pcsx2Cards.Find(_documents)!;

        Assert.Equal(elsewhere, setup.Folder);
        Assert.Equal([new Pcsx2Card(Path.Combine(elsewhere, "Mcd001.ps2"), false, "Mcd001", "Slot 1") { InSlot = true }], setup.Cards);
    }

    [Fact]
    public void WithoutItsSettingsPcsx2IsntFound()
    {
        CardFile(Memcards, "Mcd001.ps2");

        Assert.Null(Pcsx2Cards.Find(_documents));
    }

    [Fact]
    public void SettingsWithoutACardFolderFindNoCards()
    {
        Ini("[MemoryCards]\r\nSlot1_Filename = Mcd001.ps2\r\n");

        var setup = Pcsx2Cards.Find(_documents)!;

        Assert.Equal(Memcards, setup.Folder);
        Assert.Empty(setup.Cards);
    }

    [Fact]
    public void PathsWindowsCantTakeAreNoCards()
    {
        var nul = ((char)0).ToString();
        Ini("[MemoryCards]\r\nSlot1_Filename = Mcd" + nul + "001.ps2\r\nSlot2_Filename = Mcd002.ps2\r\n");
        CardFile(Memcards, "Mcd002.ps2");

        Assert.Equal([("Mcd002", "Slot 2")], Pcsx2Cards.Find(_documents)!.Cards.Select(card => (card.Name, card.SlotText)));

        Ini("[Folders]\r\nMemoryCards = mem" + nul + "cards\r\n");
        Assert.Null(Pcsx2Cards.Find(_documents));
    }

    [Theory]
    [InlineData("pcsx2-qt", true)]
    [InlineData("pcsx2", true)]
    [InlineData("PCSX2-QT", true)]
    [InlineData("pcsx2-qtx64-avx2", true)]
    [InlineData("explorer", false)]
    [InlineData("Loadout", false)]
    public void Pcsx2IsKnownByItsProcessName(string name, bool pcsx2) => Assert.Equal(pcsx2, Pcsx2Cards.IsPcsx2(name));

    private static void CardFile(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name), new byte[16]);
    }

    private static void FolderCard(string folder, string name)
    {
        var card = Path.Combine(folder, name);
        Directory.CreateDirectory(card);
        File.WriteAllBytes(Path.Combine(card, "_pcsx2_superblock"), new byte[8192]);
    }

    private void Ini(string text)
    {
        Directory.CreateDirectory(Path.Combine(Pcsx2, "inis"));
        File.WriteAllText(Path.Combine(Pcsx2, "inis", "PCSX2.ini"), text);
    }
}
