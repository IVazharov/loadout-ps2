using Loadout.Bay;
using Loadout.Setup;
using Loadout.Vmc;

namespace Loadout.Cards;

public sealed class Ps2CardReaderTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private const string Vmc = "hdd0:+OPL/VMC";

    private const string OplCard = "SLUS_210.05_0";

    private static readonly DateTime Saved = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-ps2cards-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // A Loadout Bay new enough for the Memory cards tab, with these cards in its slots.
    private static FakeLoadoutBay Bay(FakeCard? card1, FakeCard? card2 = null)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = card1;
        bay.Cards[1] = card2;
        return bay;
    }

    // A save with an icon.sys titled so, its list icon (a box) and some data, as a game writes one.
    private static SaveContent Save(string folder, string title, int data = 3_000)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("list.ico", 1), ("data.bin", data));
        return save with { Files = [.. save.Files.Select(file => file.Name == "list.ico" ? file with { Data = IconFixtures.Box() } : file)] };
    }

    // The same save with its icon.sys made longer, as the PS2's own system folder's is: 1,776 bytes, the title where it was.
    private static SaveContent WithLongIconSys(SaveContent save) => save with
    {
        Files = [.. save.Files.Select(file => file.Name == "icon.sys" ? file with { Data = [.. file.Data, .. new byte[1_776 - 964]] } : file)],
    };

    private static async Task<Ps2CardsRead> ReadAsync(FakeLoadoutBay bay, SetupSnapshot? ps2 = null)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();
        return await Ps2CardReader.ReadAsync(client, info, ps2, CancellationToken.None);
    }

    // The requests that named a path on or under this one.
    private static List<(uint Command, string Path, uint Flags)> RequestsUnder(FakeLoadoutBay bay, string path) =>
        [.. bay.PathRequests.Where(request => request.Path == path || request.Path.StartsWith(path + "/", StringComparison.Ordinal))];

    // What a row shows, as one line, to compare rows read two ways.
    private static string Shown(SaveRow row) =>
        $"{row.Folder}|{row.Sys?.Title}|{row.Kb}|{row.Modified:O}|{row.Problem}|{row.HoldsFolder}|{row.CanDelete}|"
        + string.Join(",", row.Files.Select(file => $"{file.Name}:{file.Size}:{file.Modified:O}"));

    [Fact]
    public async Task BothSlotsAreReadWithNamesSizesTimesAndTitles()
    {
        var kh = Save("BASLUS-21005KH2S00", "Loadout test 1");
        var system = WithLongIconSys(Save("BADATA-SYSTEM", "Loadout test 2", data: 100));
        var other = Save("BESLES-50000LOADOUT3", "Loadout test 3", data: 40_000);
        var card1 = new FakeCard().WithSave(kh).WithSave(system);
        var card2 = new FakeCard().WithSave(other);
        using var bay = Bay(card1, card2);

        var read = await ReadAsync(bay);

        Assert.Equal([new BayCardSlot(BayCardKind.Ps2, card1.FreeKb, 0, false), new BayCardSlot(BayCardKind.Ps2, card2.FreeKb, 0, false)], read.Slots);
        Assert.Equal([CardState.Ready, CardState.Ready], read.Cards.Select(card => card.State));
        Assert.Equal([card1.FreeKb, card2.FreeKb], read.Cards.Select(card => card.FreeKb));
        Assert.Equal(["BASLUS-21005KH2S00", "BADATA-SYSTEM"], read.Cards[0].Saves.Select(row => row.Folder));
        Assert.Equal(["Loadout test 1", "Loadout test 2"], read.Cards[0].Saves.Select(row => row.Sys!.Title));
        Assert.Equal(["Loadout test 3"], read.Cards[1].Saves.Select(row => row.Sys!.Title));
        Assert.Equal([CardRoom.SaveKb(kh), CardRoom.SaveKb(system)], read.Cards[0].Saves.Select(row => row.Kb));
        Assert.Equal(CardRoom.SaveKb(other), read.Cards[1].Saves[0].Kb);
        var row = read.Cards[0].Saves[0];
        Assert.Equal(kh.Modified, row.Modified);
        Assert.Equal(kh.Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified)), row.Files);
        Assert.All(read.Cards.SelectMany(card => card.Saves), save => Assert.Null(save.ContentHash));
        Assert.All(read.Cards.SelectMany(card => card.Saves), save => Assert.Null(save.Problem));
        Assert.All(read.Cards, card => Assert.Null(card.Facts));
        Assert.Equal(BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey, read.ConsoleKey);
        Assert.NotNull(read.ConsoleKey);

        // The long icon.sys is asked for whole, not cut at the 964 bytes a save's has.
        Assert.Equal(1_776, system.Files[0].Data.Length);
        Assert.Equal([("mc0:/BADATA-SYSTEM/icon.sys", 0u, (uint)BayWire.FileReadChunkBytes)], bay.PathReads.Where(request => request.Path.EndsWith("BADATA-SYSTEM/icon.sys", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(BayCardKind.None, CardState.NoCard)]
    [InlineData(BayCardKind.Ps2Unformatted, CardState.NotFormatted)]
    [InlineData(BayCardKind.PlayStation, CardState.PlayStation)]
    [InlineData(BayCardKind.Other, CardState.PlayStation)]
    public async Task ASlotWithoutAPs2CardSaysWhatItHolds(BayCardKind kind, CardState state)
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")), new FakeCard(kind));

        var read = await ReadAsync(bay);

        Assert.Equal(state, read.Cards[1].State);
        Assert.Empty(read.Cards[1].Saves);
        Assert.Null(read.Cards[1].FreeKb);
        Assert.Equal(CardState.Ready, read.Cards[0].State);
        Assert.Empty(RequestsUnder(bay, "mc1:"));
    }

    [Theory]
    [InlineData(BayWire.StatusIo, 0)]
    [InlineData(BayWire.StatusBusy, 0)]
    [InlineData(0, 31)]
    public async Task WhenCardInfoFailsEachSlotIsToldByItsListing(int status, int replyBytes)
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")));
        bay.CardInfoStatus = status;
        bay.CardInfoPayload = replyBytes > 0 ? new byte[replyBytes] : null;

        var read = await ReadAsync(bay);

        Assert.Null(read.Slots);
        Assert.Equal(CardState.Ready, read.Cards[0].State);
        Assert.Null(read.Cards[0].FreeKb);
        Assert.Equal(["Loadout test 1"], read.Cards[0].Saves.Select(row => row.Sys!.Title));
        Assert.Equal(CardState.NoCard, read.Cards[1].State);
    }

    [Fact]
    public async Task OnlyTheSlotWhoseListingFailsCantBeRead()
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")), new FakeCard().WithSave(Save("BASLUS-20000OTHER", "Other")));
        bay.CardInfoStatus = BayWire.StatusIo;
        bay.PathListStatus = path => path.StartsWith("mc1:", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var read = await ReadAsync(bay);

        Assert.Equal(CardState.Ready, read.Cards[0].State);
        Assert.Equal(CardState.CantRead, read.Cards[1].State);
        Assert.False(string.IsNullOrEmpty(read.Cards[1].Problem));
        Assert.Empty(read.Cards[1].Saves);
    }

    [Theory]
    [InlineData(1, CardState.Ready)]
    [InlineData(2, CardState.CantRead)]
    public async Task ATopFolderListingThatMeetsASwapIsListedOnceMore(int stale, CardState state)
    {
        // A read that meets the card driver's "another card" gets -ESTALE; reading is never refused after it, so the slot
        // is listed once more on the same connection, and only a second -ESTALE leaves it unread, said as a read.
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")));
        var met = 0;
        bay.PathListStatus = path => path == "mc0:/" && met++ < stale ? BayWire.StatusStale : 0;

        var read = await ReadAsync(bay);

        Assert.Equal(state, read.Cards[0].State);
        Assert.Equal(stale == 1 ? ["Loadout test 1"] : [], read.Cards[0].Saves.Select(row => row.Sys!.Title));
        Assert.Equal(stale == 1 ? null : CardTexts.SwappedWhileRead(0), read.Cards[0].Problem);
        Assert.Equal(2, bay.PathRequests.Count(request => request.Path == "mc0:/"));
    }

    [Fact]
    public async Task ASavesListingThatMeetsASwapSaysSoAsARead()
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")).WithSave(Save("BASLUS-20000OTHER", "Other")));
        bay.PathListStatus = path => path == "mc0:/BASLUS-21005KH2S00" ? BayWire.StatusStale : 0;

        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var copy = await Ps2CardReader.ReadSaveAsync(client, 0, read.Cards[0].Saves[1] with { Folder = "BASLUS-21005KH2S00" }, CancellationToken.None);

        Assert.Equal([CardTexts.SwappedWhileRead(0), null], read.Cards[0].Saves.Select(row => row.Problem));
        Assert.Equal(CardTexts.SwappedWhileRead(0), copy.Problem);
        Assert.Null(copy.Save);
    }

    [Fact]
    public async Task ALostConnectionFailsTheRead()
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")));
        bay.HangUpOn = (BayWire.CommandPathRead, 1);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => ReadAsync(bay));

        Assert.Equal(0, error.Status);
    }

    [Fact]
    public async Task AnOddNameIsListedThroughAllNamesAndReadEscaped()
    {
        var odd = Save("BASLUS-21005KINGDOM#2", "Kingdom #2");
        using var bay = Bay(new FakeCard().WithSave(odd));

        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var save = await Ps2CardReader.ReadSaveAsync(client, 0, read.Cards[0].Saves[0], CancellationToken.None);

        var row = Assert.Single(read.Cards[0].Saves);
        Assert.Equal("BASLUS-21005KINGDOM#2", row.Folder);
        Assert.Equal("Kingdom #2", row.Sys!.Title);
        Assert.Null(row.Problem);
        Assert.True(row.CanDelete);
        Assert.All(
            bay.PathRequests.Where(request => request.Command == BayWire.CommandPathList && request.Path.StartsWith("mc", StringComparison.Ordinal)),
            request => Assert.Equal(BayWire.PathFlagAllNames, request.Flags));
        Assert.Contains(bay.PathReads, request => request.Path == "mc0:/BASLUS-21005KINGDOM%232/icon.sys");
        Assert.Null(save.Problem);
        Assert.Equal(odd.ContentHash, save.Save!.ContentHash);
    }

    [Fact]
    public async Task ANameLoadoutBayCantTakeGivesAProblemAndNoRequestButItsTitlesRead()
    {
        // Real saves' names: GTA III's file ends in dots, which a memory card keeps; '<', '?' and Shift-JIS's 0x5C ('\')
        // as a second byte are names no path to a card may carry.
        var gta = CardFixtureBuilder.Save("BASLUS-20062GTA30000", "GTA3", ("icon.sys", 964), ("1 'THE EXCHANGE'...", 2_000));
        var lessThan = CardFixtureBuilder.Save("BESLES-50288C<", "Less than", ("icon.sys", 964), ("data", 10));
        var shiftJis = CardFixtureBuilder.Save("BISLPM-65000\u0083\\", "Shift-JIS", ("icon.sys", 964), ("data", 10));
        var colon = CardFixtureBuilder.Save("BESLES-51234GODFATHER", "Godfather", ("icon.sys", 964), ("1? The Sicilian Gambit", 10));
        using var bay = Bay(new FakeCard().WithSave(gta).WithSave(lessThan).WithSave(shiftJis).WithSave(colon));

        var read = await ReadAsync(bay);
        var rows = read.Cards[0].Saves;
        var before = bay.PathRequests.Count;
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var copies = new List<SaveRead>();
        foreach (var row in rows.Skip(1))
        {
            copies.Add(await Ps2CardReader.ReadSaveAsync(client, 0, row, CancellationToken.None));
        }

        var gtaCopy = await Ps2CardReader.ReadSaveAsync(client, 0, rows[0], CancellationToken.None);

        Assert.Equal(["BASLUS-20062GTA30000", "BESLES-50288C<", "BISLPM-65000\u0083\\", "BESLES-51234GODFATHER"], rows.Select(row => row.Folder));
        Assert.Equal(
            [null, CardTexts.NameUnread, CardTexts.NameUnread, CardTexts.FileNameUnread],
            rows.Select(row => row.Problem));
        Assert.Equal([true, false, false, false], rows.Select(row => row.CanDelete));
        Assert.Equal("GTA3", rows[0].Sys!.Title);
        Assert.Empty(RequestsUnder(bay, "mc0:/BESLES-50288C%3C"));
        Assert.Empty(RequestsUnder(bay, "mc0:/BISLPM-65000%83%5C"));

        // The save holding a file no path can name is listed and its title read (its icon.sys is a path), nothing more.
        Assert.Equal("Godfather", rows[3].Sys!.Title);
        Assert.Equal(
            [(BayWire.CommandPathList, "mc0:/BESLES-51234GODFATHER", BayWire.PathFlagAllNames), (BayWire.CommandPathRead, "mc0:/BESLES-51234GODFATHER/icon.sys", 0u)],
            RequestsUnder(bay, "mc0:/BESLES-51234GODFATHER"));
        Assert.All(copies, copy => Assert.Null(copy.Save));
        Assert.Equal([CardTexts.NameUnread, CardTexts.NameUnread, CardTexts.FileNameUnread], copies.Select(copy => copy.Problem));
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => !request.Path.StartsWith("mc0:/BASLUS-20062GTA30000", StringComparison.Ordinal) && request.Path != "mc0:/");
        Assert.Equal(gta.ContentHash, gtaCopy.Save!.ContentHash);
    }

    [Fact]
    public async Task ASaveWithAColonInItsNamesIsReadWhole()
    {
        // A game's file named with a ':', and a folder with one, which a memory card's driver keeps; Loadout
        // Bay takes them in a path since 0.12.0-dev.231, so they are read, copied and deleted as any save.
        var vice = CardFixtureBuilder.Save("BESLES-54135GTA30001", "Vice City", ("icon.sys", 964), ("1: The Sicilian Gambit", 2_000));
        var folder = CardFixtureBuilder.Save("BESLES-54135GTA:", "Colon", ("icon.sys", 964), ("A:B", 10));
        using var bay = Bay(new FakeCard().WithSave(vice).WithSave(folder));

        var read = await ReadAsync(bay);
        var rows = read.Cards[0].Saves;
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var copies = new List<SaveRead>();
        foreach (var row in rows)
        {
            copies.Add(await Ps2CardReader.ReadSaveAsync(client, 0, row, CancellationToken.None));
        }

        Assert.Equal(["BESLES-54135GTA30001", "BESLES-54135GTA:"], rows.Select(row => row.Folder));
        Assert.All(rows, row => Assert.Null(row.Problem));
        Assert.All(rows, row => Assert.True(row.CanDelete));
        Assert.All(copies, copy => Assert.Null(copy.Problem));
        Assert.Equal([vice.ContentHash, folder.ContentHash], copies.Select(copy => copy.Save!.ContentHash));
        Assert.Contains(bay.PathReads, request => request.Path == "mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit");
        Assert.Contains(bay.PathReads, request => request.Path == "mc0:/BESLES-54135GTA%3A/A%3AB");
    }

    // H-M4: a damaged card's folders may lead back to themselves, two ways at each level: no save's listing goes on for ever.
    [Fact]
    public async Task ASaveOfVeryManyFoldersIsListedOnlySoFar()
    {
        static SaveContent Nested(string name, int levels) => CardFixtureBuilder.Save(name, name, ("a", 1)) with
        {
            Folders = levels == 0 ? [] : [Nested("x", levels - 1), Nested("y", levels - 1)],
        };
        using var bay = Bay(new FakeCard().WithSave(Nested("DEEP", 9)));

        var row = Assert.Single((await ReadAsync(bay)).Cards[0].Saves);

        Assert.True(row.HoldsFolder);
        Assert.Null(row.Tree);
        Assert.InRange(bay.PathRequests.Count(request => request.Command == BayWire.CommandPathList), 256, 600);
    }

    [Fact]
    public async Task ASaveWithAFolderInsideIsListedButNotCopied()
    {
        var save = Save("BASLUS-99999HOMEBREW", "Homebrew") with { Folders = [CardFixtureBuilder.Save("inner", "Inner", ("a.bin", 10))] };
        using var bay = Bay(new FakeCard().WithSave(save));

        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var copy = await Ps2CardReader.ReadSaveAsync(client, 0, read.Cards[0].Saves[0], CancellationToken.None);

        var row = Assert.Single(read.Cards[0].Saves);
        Assert.True(row.HoldsFolder);
        Assert.Equal(CardTexts.HoldsFolder, row.Problem);

        // J4: its tree as the card lists it, every file and folder in it, for the proof that a whole-card backup keeps it.
        Assert.Equal(
            CardJobRunnerTests.TreeOf(save).OrderBy(entry => entry.Path, StringComparer.Ordinal),
            row.Tree!.OrderBy(entry => entry.Path, StringComparer.Ordinal));
        Assert.True(row.CanDelete);
        Assert.Equal("Homebrew", row.Sys!.Title);
        Assert.Null(copy.Save);
        Assert.Equal(CardTexts.HoldsFolder, copy.Problem);

        // G8: its KB counts the folders inside it as the card's driver does, their entries and files, so deleting it frees
        // what the list says, down to a folder in a folder.
        Assert.Equal(CardRoom.SaveKb(save), row.Kb);
        var deep = save with { Folder = "BASLUS-99999DEEP", Folders = [save.Folders[0] with { Folders = [CardFixtureBuilder.Save("deeper", "Deeper", ("b.bin", 2_000), ("c.bin", 1))] }] };
        using var other = Bay(new FakeCard().WithSave(deep));
        Assert.Equal(CardRoom.SaveKb(deep), Assert.Single((await ReadAsync(other)).Cards[0].Saves).Kb);
    }

    [Fact]
    public async Task AModeOfZeroIsReadAsTheUsualModesAndAGivenOneAsItIs()
    {
        var save = Save("BASLUS-21005KH2S00", "Loadout test 1");
        save = save with { Mode = 0xA427, Files = [.. save.Files.Select((file, index) => index == 2 ? file with { Mode = 0x8437 } : file)] };
        var card = new FakeCard().WithSave(save);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var given = await Ps2CardReader.ReadSaveAsync(client, 0, read.Cards[0].Saves[0], CancellationToken.None);
        card.GivesModes = false;
        var none = await Ps2CardReader.ReadSaveAsync(client, 0, read.Cards[0].Saves[0], CancellationToken.None);

        Assert.Equal((ushort)0xA427, given.Save!.Mode);
        Assert.Equal([FakeCard.FileMode, FakeCard.FileMode, (ushort)0x8437], given.Save.Files.Select(file => file.Mode));
        Assert.Equal((ushort)0x8427, none.Save!.Mode);
        Assert.All(none.Save.Files, file => Assert.Equal((ushort)0x8497, file.Mode));
        Assert.Equal(save.ContentHash, none.Save.ContentHash);
        Assert.Equal(save.Modified, none.Save.Modified);
        Assert.Equal(save.Files.Select(file => file.Modified), none.Save.Files.Select(file => file.Modified));
    }

    [Fact]
    public async Task ANeverFromPathTreeLocksAFolderWithItsReason()
    {
        const string Reason = "The PS2 can start from this folder.";
        var boot = CardFixtureBuilder.Save("BOOT", "Boot", ("BOOT.ELF", 100));
        var game = Save("BASLUS-21005KH2S00", "Loadout test 1");
        var system = Save("BADATA-SYSTEM", "Your System Configuration", data: 100);
        var card = new FakeCard { Places = path => path.StartsWith("BOOT", StringComparison.Ordinal) ? (BayPathClass.Never, Reason) : (BayPathClass.Free, string.Empty) }
            .WithSave(boot)
            .WithSave(game)
            .WithSave(system);
        using var bay = Bay(card);
        var ps2 = SetupScenes.Snapshot(SetupScenes.PlusOplInfo);

        var withSetup = await ReadAsync(bay, ps2);
        var trees = bay.PathRequests.Where(request => request.Command == BayWire.CommandPathTree).Select(request => request.Path).Distinct().ToList();
        bay.PathRequests.Clear();
        var without = await ReadAsync(bay);

        var facts = withSetup.Cards[0].Facts!;
        Assert.Equal(new Dictionary<string, string> { ["BOOT"] = Reason }, facts.GuardNever);
        Assert.Equal(SaveLockKind.Locked, CardRules.Lock(facts, "BOOT").Kind);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(facts, "BASLUS-21005KH2S00").Kind);
        Assert.Equal(["mc0:/BOOT", "mc0:/BASLUS-21005KH2S00"], trees);
        Assert.Equal(withSetup.Cards[0].Saves.ToDictionary(row => row.Folder, row => row.Kb), facts.FolderKb);
        Assert.Equal(["BOOT.ELF"], facts.TopFolders["BOOT"]);
        Assert.Equal(CardKind.Ps2Slot, facts.Kind);
        Assert.Equal(0, facts.Slot);
        Assert.Null(without.Cards[0].Facts);
        Assert.DoesNotContain(bay.PathRequests, request => request.Command == BayWire.CommandPathTree);
    }

    [Fact]
    public async Task SignsSendNoPathReadAndChangeWithTheTopFolder()
    {
        var card = new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1"));
        using var bay = Bay(card);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var first = await Ps2CardReader.SignsAsync(client, CancellationToken.None);
        var again = await Ps2CardReader.SignsAsync(client, CancellationToken.None);
        card.WithSave(Save("BASLUS-20000OTHER", "Other"));
        var changed = await Ps2CardReader.SignsAsync(client, CancellationToken.None);
        bay.CardInfoStatus = BayWire.StatusIo;
        bay.PathListStatus = path => path.StartsWith("mc0:", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        var unread = await Ps2CardReader.SignsAsync(client, CancellationToken.None);

        Assert.Matches("^[0-9a-f]{64}$", first.Card1);
        Assert.Equal(string.Empty, first.Card2);
        Assert.Equal(first, again);
        Assert.NotEqual(first.Card1, changed.Card1);
        Assert.Equal((null, string.Empty), unread);
        Assert.DoesNotContain(bay.Commands, command => command is BayWire.CommandPathRead or BayWire.CommandPathTree);
    }

    // OPL's card for a game as OPL's own sizes make one (no ECC), holding these saves.
    private static byte[] OplCardWith(params SaveContent[] saves) =>
        McChange.Apply(VmcImage.Create(8, Saved), [.. saves.Select(save => new WriteSave(save))]).Image;

    private static FakeLoadoutBay BayWithOplCard(byte[] image)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.PathFolders.UnionWith(["hdd0:+OPL", Vmc]);
        bay.PathFiles[Vmc + "/" + OplCard + ".bin"] = image;
        return bay;
    }

    // A card in OPL's folder under a name a path must escape, as an early Loadout made SLUS_207.45;_0.bin: listed like any other,
    // its name as it is, and read; but only read, as Loadout Bay makes no file of such a name, nor does FILE_RUNS take one, with
    // a space in it alone too.
    [Theory]
    [InlineData("SLUS_207.45;_0", true)]
    [InlineData("My card #2", true)]
    [InlineData("My card", true)]
    [InlineData(OplCard, false)]
    public async Task AnOplCardWhoseNameAPathMustEscapeIsListedAndOnlyRead(string name, bool onlyRead)
    {
        using var bay = OplHddCardTests.OplBay(null);
        var image = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.PathFiles[Vmc + "/" + BayWire.EscapeName(name + ".bin")] = image;
        bay.ConsoleInfo = SetupScenes.PlusOplInfo;
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var listed = (await Ps2CardReader.ReadAsync(client, info, null, CancellationToken.None)).OplCards;
        var read = await Ps2CardReader.ReadOplCardAsync(client, Vmc, name, CancellationToken.None);

        Assert.Equal([name], listed.Select(card => card.Name));
        Assert.Equal((CardState.Ready, 3), (read.State, read.Saves.Count));
        Assert.Equal(onlyRead ? "Loadout only reads this card, because of its file's name. You can copy its saves to another card, or delete the card." : null, read.ReadOnlyReason);
        Assert.NotNull(read.FreeKb);
    }

    public static TheoryData<string> OplCards => ["whole", "saves of PCSX2's", nameof(Damage.SizeDisagrees), nameof(Damage.NoDotEntries), nameof(Damage.BadSuperblock)];

    // The card each case names: a whole one with icons, PCSX2's committed one without its ECC, or that one damaged so.
    private static byte[] OplCardOf(string kind) => kind switch
    {
        "whole" => OplCardWith(Save("BASLUS-21005KH2S00", "Loadout test 1"), Save("BASLUS-21006KH2S01", "Loadout test 2", data: 9_000)),
        "saves of PCSX2's" => CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves),
        _ => CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Enum.Parse<Damage>(kind))),
    };

    [Theory]
    [MemberData(nameof(OplCards))]
    public async Task AnOplCardIsListedFromAtMost64KiBAndAsItsWholeImageIs(string kind)
    {
        var image = OplCardOf(kind);
        using var bay = BayWithOplCard(image);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var read = await Ps2CardReader.ReadOplCardAsync(client, Vmc, OplCard, CancellationToken.None);

        var whole = CardImage.Read(image, CardKind.OplOnHdd, null);
        Assert.Equal((whole.State, whole.FreeKb, whole.TotalKb, whole.ReadOnlyReason, whole.Problem), (read.State, read.FreeKb, read.TotalKb, read.ReadOnlyReason, read.Problem));
        Assert.Equal(whole.Saves.Select(Shown), read.Saves.Select(Shown));
        Assert.Equal(whole.Saves.Select(row => row.Sys?.ListIcon), read.Saves.Select(row => row.Sys?.ListIcon));
        Assert.All(read.Saves, row => Assert.Null(row.ContentHash));
        Assert.Equal(whole.Facts?.FolderKb, read.Facts?.FolderKb);
        Assert.Equal(whole.Facts?.TopFolders.Keys, read.Facts?.TopFolders.Keys);
        Assert.Equal(whole.Facts?.MultiInstall, read.Facts?.MultiInstall);
        Assert.InRange(bay.PathReads.Sum(request => (long)request.Length), 0, 64 * 1024);
        Assert.All(bay.PathReads, request => Assert.InRange(request.Length, 1u, (uint)BayWire.FileReadChunkBytes));
    }

    [Fact]
    public async Task AnOplCardThatIsntACardOrIsntThereCantBeRead()
    {
        using var bay = BayWithOplCard(new byte[1_000]);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var notACard = await Ps2CardReader.ReadOplCardAsync(client, Vmc, OplCard, CancellationToken.None);
        var missing = await Ps2CardReader.ReadOplCardAsync(client, Vmc, "SLUS_999.99_0", CancellationToken.None);

        Assert.Equal(CardState.CantRead, notACard.State);
        Assert.False(string.IsNullOrEmpty(notACard.Problem));
        Assert.Equal(CardState.CantRead, missing.State);
        Assert.False(string.IsNullOrEmpty(missing.Problem));
    }

    [Fact]
    public async Task OplsCardsAreListedWithTheReadAndAPartitionWithoutAPlusKeepsThemInItsOplFolder()
    {
        var image = OplCardWith(Save("BASLUS-21005KH2S00", "Loadout test 1"));
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion)
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=__common\nopl_free=66756608\napa_jail=0\n",
        };
        bay.PathFolders.UnionWith(["hdd0:__common", "hdd0:__common/OPL", "hdd0:__common/OPL/VMC"]);
        bay.PathFiles["hdd0:__common/OPL/VMC/" + OplCard + ".bin"] = image;
        bay.PathFiles["hdd0:__common/OPL/VMC/notes.txt"] = [1];

        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();
        var card = await Ps2CardReader.ReadOplCardAsync(client, Ps2CardReader.VmcFolderOf(info)!, OplCard, CancellationToken.None);

        Assert.Equal("hdd0:__common/OPL/VMC", Ps2CardReader.VmcFolderOf(info));
        Assert.Equal([(OplCard, (long)image.Length, (DateTime?)bay.PathClock)], read.OplCards);
        Assert.Equal(["Loadout test 1"], card.Saves.Select(row => row.Sys!.Title));
        Assert.Null(Ps2CardReader.VmcFolderOf(BayConsoleInfo.Parse("romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\n")));
        Assert.Equal("hdd0:+OPL/VMC", Ps2CardReader.VmcFolderOf(BayConsoleInfo.Parse(SetupScenes.PlusOplInfo)));
    }

    // A card that isn't listed isn't on the PS2 only where the folder was: not when its listing failed, nor without OPL's partition.
    [Fact]
    public async Task WhetherOplsCardsWereListedIsKnown()
    {
        using var bay = Bay(new FakeCard());
        bay.ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n";

        Assert.Equal((0, true), await ReadAsync(bay) is var none ? (none.OplCards.Count, none.OplListed) : default);
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/VMC"]);
        bay.PathFiles["hdd0:+OPL/VMC/" + OplCard + ".bin"] = [1];
        Assert.Equal((1, true), await ReadAsync(bay) is var one ? (one.OplCards.Count, one.OplListed) : default);
        bay.PathListStatus = path => path == "hdd0:+OPL/VMC" ? BayWire.StatusIo : 0;
        Assert.Equal((0, false), await ReadAsync(bay) is var failed ? (failed.OplCards.Count, failed.OplListed) : default);
        bay.PathListStatus = null;
        bay.ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\n";
        Assert.False((await ReadAsync(bay)).OplListed);
    }

    [Fact]
    public async Task AnOplPartitionNoPathCanNameGivesNoOplCardsAndNoException()
    {
        // Loadout Bay's partition finder takes "OPL." (files.c), but a partition's name never ends in a dot in a path.
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")));
        bay.ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=OPL.\nopl_free=66756608\napa_jail=0\n";

        var read = await ReadAsync(bay);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();
        var card = await Ps2CardReader.ReadOplCardAsync(client, Ps2CardReader.VmcFolderOf(info)!, OplCard, CancellationToken.None);

        Assert.Empty(read.OplCards);
        Assert.Equal(CardState.Ready, read.Cards[0].State);
        Assert.Equal(CardState.CantRead, card.State);
        Assert.Equal(CardTexts.NameUnread, card.Problem);
        Assert.DoesNotContain(bay.PathRequests, request => request.Path.StartsWith("hdd0:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALoadoutBayOlderThanTheTabsNeedsANewerOne()
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0-dev.136");
        bay.Cards[0] = new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1"));
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();
        var sent = bay.Commands.Count;
        var row = new SaveRow("BASLUS-21005KH2S00", null, 1, null, [], null);
        var cache = new IconCache(Path.Combine(_root, "icons"));

        var errors = new[]
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => Ps2CardReader.ReadAsync(client, info, null, CancellationToken.None)),
            await Assert.ThrowsAsync<LoadoutBayException>(() => Ps2CardReader.SignsAsync(client, CancellationToken.None)),
            await Assert.ThrowsAsync<LoadoutBayException>(() => Ps2CardReader.ReadSaveAsync(client, 0, row, CancellationToken.None)),
            await Assert.ThrowsAsync<LoadoutBayException>(() => Ps2CardReader.ReadOplCardAsync(client, Vmc, OplCard, CancellationToken.None)),
            await Assert.ThrowsAsync<LoadoutBayException>(() => Ps2CardReader.ReadIconAsync(client, 0, row, 40, cache, CancellationToken.None)),
            await Assert.ThrowsAsync<LoadoutBayException>(() => Ps2CardReader.ReadIconAsync(client, Vmc, OplCard, row, 40, cache, CancellationToken.None)),
        };

        Assert.All(errors, error => Assert.True(error.NeedsNewerBay));
        Assert.Equal(sent, bay.Commands.Count);
        Assert.True(Ps2CardReader.TooOld(client.Hello));
        Assert.False(Ps2CardReader.TooOld(client.Hello with { Version = Ps2CardReader.MinBayVersion }));
    }

    [Fact]
    public async Task ASavesListIconIsDrawnOnceAndThenTakenFromTheCache()
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")).WithSave(CardFixtureBuilder.Save("BASLUS-20000NOICON", "No icon", ("data", 10))));
        var read = await ReadAsync(bay);
        var cache = new IconCache(Path.Combine(_root, "icons"));
        var row = read.Cards[0].Saves[0];
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var still = await Ps2CardReader.ReadIconAsync(client, 0, row, 40, cache, CancellationToken.None);
        var reads = bay.PathReads.Count;
        var again = await Ps2CardReader.ReadIconAsync(client, 0, row, 40, cache, CancellationToken.None);
        var none = await Ps2CardReader.ReadIconAsync(client, 0, read.Cards[0].Saves[1], 40, cache, CancellationToken.None);

        Assert.Equal(IconRenderer.Render(Ps2Icon.Parse(IconFixtures.Box())!, row.Sys, 40), still);
        Assert.Equal(still, again);
        Assert.Equal(reads, bay.PathReads.Count);
        Assert.Null(none);
        Assert.Contains(bay.PathReads, request => request.Path == "mc0:/BASLUS-21005KH2S00/list.ico");
    }

    [Fact]
    public async Task AListIconIsKeptForSaveDetailsTooAndReadAgainWhenOnlyTheListsStillIsKept()
    {
        using var bay = Bay(new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")));
        var read = await ReadAsync(bay);
        var row = read.Cards[0].Saves[0];
        var icon = SaveIcons.ListIconOf(row)!;
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        // The list's still drawn, SAVE DETAILS' is kept with it, under the memory card's key.
        var cache = new IconCache(Path.Combine(_root, "icons"));
        await Ps2CardReader.ReadIconAsync(client, 0, row, 40, cache, CancellationToken.None);
        Assert.Equal(IconRenderer.Render(Ps2Icon.Parse(IconFixtures.Box())!, row.Sys, SaveIcons.DetailsSize), SaveIcons.Kept(Ps2CardReader.IconCacheKey(0), row, SaveIcons.DetailsSize, cache));

        // A cache with the list's still alone, as one kept before SAVE DETAILS' was: the icon is read again for both.
        var older = new IconCache(Path.Combine(_root, "older"));
        older.Put(Ps2CardReader.IconCacheKey(0), row.Folder, icon.Size, icon.Modified, 40, new byte[40 * 40 * 4]);
        var reads = bay.PathReads.Count;
        var still = await Ps2CardReader.ReadIconAsync(client, 0, row, 40, older, CancellationToken.None);

        Assert.Contains(bay.PathReads.Skip(reads), request => request.Path == "mc0:/BASLUS-21005KH2S00/list.ico");
        Assert.Equal(IconRenderer.Render(Ps2Icon.Parse(IconFixtures.Box())!, row.Sys, 40), still);
        Assert.NotNull(SaveIcons.Kept(Ps2CardReader.IconCacheKey(0), row, SaveIcons.DetailsSize, older));
    }

    [Fact]
    public async Task AnOplCardsListIconIsReadAtItsClusters()
    {
        var image = OplCardWith(Save("BASLUS-21005KH2S00", "Loadout test 1"));
        using var bay = BayWithOplCard(image);
        var cache = new IconCache(Path.Combine(_root, "icons"));
        SaveRow row;
        byte[]? still;
        List<(string Path, uint Offset, uint Length)> iconReads;
        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            var read = await Ps2CardReader.ReadOplCardAsync(client, Vmc, OplCard, CancellationToken.None);
            row = read.Saves[0];
            var listed = bay.PathReads.Count;
            still = await Ps2CardReader.ReadIconAsync(client, Vmc, OplCard, row, 40, cache, CancellationToken.None);
            iconReads = [.. bay.PathReads.Skip(listed)];
        }

        // Another connection hasn't the card's listing: it reads it again.
        using var other = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var fresh = await Ps2CardReader.ReadIconAsync(other, Vmc, OplCard, row, 40, new IconCache(Path.Combine(_root, "other")), CancellationToken.None);

        var expected = IconRenderer.Render(Ps2Icon.Parse(IconFixtures.Box())!, row.Sys, 40);
        Assert.Equal(expected, still);
        Assert.Equal(expected, fresh);
        Assert.InRange(iconReads.Sum(request => (long)request.Length), IconFixtures.Box().Length, IconFixtures.Box().Length + 2_048);
        Assert.All(bay.PathReads, request => Assert.Equal(Vmc + "/" + OplCard + ".bin", request.Path));
        Assert.Equal("list.ico", row.Sys!.ListIcon);
    }
}
