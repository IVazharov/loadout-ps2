using System.Security.Cryptography;
using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Files;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class SetupSaverTests : IDisposable
{
    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskNetwork = "hdd0:+OPL/conf_network.cfg";

    private const string OplsReason = "OPL keeps its settings in this file.";

    // Loadout Bay's file in OPL's APPS on the hard disk, as a launcher's settings write it.
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    // 27 Nov 2026 10:42:05 by this PC's clock.
    private static readonly DateTimeOffset Morning = new(new DateTime(2026, 11, 27, 10, 42, 5, DateTimeKind.Local));

    private static readonly byte[] Old = Latin1("app_mode=1\r\nhdd_mode=0\r\n");

    private static readonly byte[] New = Latin1("app_mode=2\r\nhdd_mode=0\r\n");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-setup-saver-").FullName;

    private readonly OperationLog _log = new();

    public void Dispose() => TempDirectory.Delete(_root);

    private string Copies => Path.Combine(_root, "Settings");

    // A store opened anew each time, as Loadout opens it on each run.
    private SetupCopyStore Store() => new(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));

    private Task<SetupSnapshot> ReadAsync(FakeLoadoutBay bay) => SetupScenes.ReadAsync(bay, new LoaderFileStore(TestDatabase.At(Path.Combine(_root, "hashes.sqlite"))));

    private Task<SaveResult> SaveAsync(FakeLoadoutBay bay, SetupSnapshot read, SaveRequest request, SetupCopyStore store, string? root = null) =>
        SetupSaver.SaveAsync(Host, read, request, store, root ?? Copies, () => Morning, _log, CancellationToken.None, bay.Port);

    private static SaveRequest Request(string path, byte[] content, bool newCardFolder = false) =>
        new(new Dictionary<string, byte[]?> { [path] = content }, newCardFolder, Restore: false);

    // As Loadout Bay's guard: OPL's settings files change only with a yes from the user.
    private static (int Status, string Reason) AsksTheYes(string path, bool confirmed) =>
        path.Contains("conf_", StringComparison.Ordinal) && !confirmed ? (BayWire.StatusCancelled, OplsReason) : (0, string.Empty);

    // Memory card 1 with OPL's folder, as OPL makes it (with its icon), and its settings in it.
    private static FakeLoadoutBay CardScene() => Bare().WithFile(IconSys, OplFiles.IconSys).WithFile(OplIcn, OplFiles.OplIcn);

    // Memory card 1 with an OPL folder that holds its settings but not OPL's icon (another tool's, or one cut short
    // between its PATH_MKDIR and the icon).
    private static FakeLoadoutBay Bare()
    {
        var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Old);
        bay.Guard = AsksTheYes;
        return bay;
    }

    private const string IconSys = "mc0:/OPL/icon.sys";

    private const string OplIcn = "mc0:/OPL/opl.icn";

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private static IEnumerable<uint> Changes(FakeLoadoutBay bay) =>
        bay.Commands.Where(command => command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathMkdir or BayWire.CommandPathDelete);

    [Fact]
    public async Task ASaveKeepsACopyThenWritesWithTheYesAndLeavesTheOldFileAsBackup()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Null(result.Reread);
        Assert.Equal(New, bay.PathFiles[CardSettings]);
        Assert.Equal(Old, bay.PathFiles[CardSettings + ".bak"]);
        Assert.DoesNotContain(CardSettings + ".part", bay.PathFiles.Keys);
        var copy = Assert.Single(store.For(CardSettings));
        Assert.Equal(Path.Combine(Copies, "2026-11-27 10.42.05", "Memory card 1", "OPL", "conf_opl.cfg"), copy.File);
        Assert.Equal(Old, File.ReadAllBytes(copy.File));
        Assert.Empty(store.Pending(Host));
        Assert.Equal(["Saved conf_opl.cfg on memory card 1."], _log.Recent);
    }

    // PS2 Setup's save or restore in Loadout Bay's turn, as the page runs it; taken hears when its turn comes.
    private Task<SaveResult> SaveInTurnAsync(
        BayTurn turn, FakeLoadoutBay bay, SetupSnapshot read, SaveRequest request, SetupCopyStore store, Action taken, CancellationToken stopWaiting) =>
        SetupSaver.SaveInTurnAsync(turn, null, taken, Host, read, request, store, Copies, () => Morning, _log, stopWaiting, bay.Port);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveOrRestoreCancelledWhileItWaitsForLoadoutBaySendsNothingAndKeepsNothing(bool restore)
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        var turn = new BayTurn();
        using var artwork = await turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var asked = bay.Commands.Count;
        var logged = _log.Recent.Count;
        using var stop = new CancellationTokenSource();
        var taken = false;

        var saving = SaveInTurnAsync(turn, bay, read, Request(CardSettings, New) with { Restore = restore }, store, () => taken = true, stop.Token);
        Assert.False(saving.IsCompleted);
        stop.Cancel();
        var result = await saving.WaitAsync(TimeSpan.FromSeconds(10));

        // Stopped before anything was sent: the PS2, the copies and the notes on this PC, and Logs are as they were.
        Assert.Same(SetupSaver.WaitStopped, result);
        Assert.Equal(SaveOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Written);
        Assert.False(taken);
        Assert.Equal(asked, bay.Commands.Count);
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.DoesNotContain(CardSettings + ".bak", bay.PathFiles.Keys);
        Assert.Empty(store.For(CardSettings));
        Assert.Empty(store.Pending(Host));
        Assert.False(Directory.Exists(Copies));
        Assert.Equal(logged, _log.Recent.Count);
        Assert.Equal(BayUse.Artwork, turn.Holder);
    }

    [Fact]
    public async Task ASaveThatGetsItsTurnRunsAsBeforeWithNoCancelAndGivesTheTurnBack()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        var turn = new BayTurn();
        var artwork = await turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        BayUse? holding = null;

        // Its turn comes, and a Cancel then stops nothing: a save isn't stopped halfway.
        var saving = SaveInTurnAsync(turn, bay, read, Request(CardSettings, New), store, () =>
        {
            holding = turn.Holder;
            stop.Cancel();
        }, stop.Token);
        Assert.False(saving.IsCompleted);
        artwork.Dispose();
        var result = await saving;

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(BayUse.Setup, holding);
        Assert.Equal(New, bay.PathFiles[CardSettings]);
        Assert.Equal(Old, bay.PathFiles[CardSettings + ".bak"]);
        Assert.Single(store.For(CardSettings));
        Assert.Empty(store.Pending(Host));
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task ANewCardFolderGetsOplsIconsFirstThenTheFile()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        Assert.False(read.Card1HasOplFolder);
        var written = new List<string>();
        bay.PathWriteStatus = path =>
        {
            if (!written.Contains(path))
            {
                written.Add(path);
            }

            return 0;
        };

        var result = await SaveAsync(bay, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(
            [BayWire.CommandPathMkdir, BayWire.CommandPathCommit, BayWire.CommandPathCommit, BayWire.CommandPathCommit],
            bay.Commands.Where(command => command is BayWire.CommandPathMkdir or BayWire.CommandPathCommit));
        Assert.Equal(["mc0:/OPL/opl.icn", "mc0:/OPL/icon.sys", CardSettings], written);
        Assert.Contains("mc0:/OPL", bay.PathFolders);
        Assert.Equal(OplFiles.IconSys, bay.PathFiles["mc0:/OPL/icon.sys"]);
        Assert.Equal(OplFiles.OplIcn, bay.PathFiles["mc0:/OPL/opl.icn"]);
        Assert.Equal(New, bay.PathFiles[CardSettings]);
        Assert.DoesNotContain(CardSettings + ".bak", bay.PathFiles.Keys);
    }

    // OPL in OPL's APPS on the hard disk and no settings file anywhere OPL looks; both memory cards and the stick in.
    private static FakeLoadoutBay NoSettingsYet()
    {
        var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1).WithCard(2).WithStick()
            .WithFile("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", AppFixtures.Elf(6000, 70));
        bay.Guard = AsksTheYes;
        return bay;
    }

    [Theory]
    [InlineData(OplPlace.Card2, "mc1:/OPL/conf_opl.cfg", "mc1:/OPL")]
    [InlineData(OplPlace.Card1, "mc0:/OPL/conf_opl.cfg", "mc0:/OPL")]
    [InlineData(OplPlace.Stick, "mass0:/conf_opl.cfg", null)]
    public async Task AChosenPlaceGetsTheNewFileWithItsFolderAndOplsIconOnACard(OplPlace place, string path, string? folder)
    {
        using var bay = NoSettingsYet();
        var read = await ReadAsync(bay);
        var form = OplForm.From(read).WithNewPlace(place);
        Assert.Equal(place, form.NewPlace);
        var written = new List<string>();
        bay.PathWriteStatus = at =>
        {
            if (!written.Contains(at))
            {
                written.Add(at);
            }

            return 0;
        };

        var files = form.Files();
        var result = await SaveAsync(bay, read, new SaveRequest(files, form.Choice.NewFolder, Restore: false), Store());

        // On a card: PATH_MKDIR of its OPL folder, OPL's icon, then the file; on the stick, only the file.
        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        string[] expected = folder is null ? [path] : [folder + "/opl.icn", folder + "/icon.sys", path];
        Assert.Equal(expected, written);
        Assert.Equal(folder is null ? 0 : 1, bay.Commands.Count(command => command == BayWire.CommandPathMkdir));
        Assert.Equal(files[path], bay.PathFiles[path]);
        Assert.DoesNotContain(DiskSettings, bay.PathFiles.Keys);
        if (folder is not null)
        {
            Assert.Contains(folder, bay.PathFolders);
            Assert.Equal(OplFiles.OplIcn, bay.PathFiles[folder + "/opl.icn"]);
        }

        // The read after it finds OPL reading that file, and no place is offered any more.
        var after = OplForm.From(await ReadAsync(bay));
        Assert.Equal((path, false), (after.Choice.Path, after.OffersPlaces));
    }

    [Fact]
    public async Task AChosenCardTakenOutBeforeTheSaveIsO13AndNothingIsWritten()
    {
        using var bay = NoSettingsYet();
        var read = await ReadAsync(bay);
        var form = OplForm.From(read).WithNewPlace(OplPlace.Card2);
        bay.PathFolders.RemoveWhere(folder => folder.StartsWith("mc1:", StringComparison.Ordinal));

        var result = await SaveAsync(bay, read, new SaveRequest(form.Files(), form.Choice.NewFolder, Restore: false), Store());

        Assert.Equal(SaveOutcome.PlaceGone, result.Outcome);
        Assert.DoesNotContain(BayWire.CommandPathMkdir, bay.Commands);
        Assert.DoesNotContain(BayWire.CommandPathCommit, bay.Commands);
        Assert.StartsWith("Memory card 2 isn't in the PS2", OplTexts.NotSaved(result, form, null).Headline, StringComparison.Ordinal);

        // The read after it keeps the changes for memory card 2, as O13 says.
        var kept = form.Rebase(await ReadAsync(bay));
        Assert.Equal((OplPlace.Card2, (OplPlace?)OplPlace.Card2), (kept.NewPlace, kept.Away));
    }

    [Fact]
    public async Task IconsAlreadyThereAreNeverReplaced()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);

        // Since the read, OPL made its folder on the TV, with its icon.
        var icon = Latin1("the icon.sys OPL wrote");
        var picture = Latin1("the opl.icn OPL wrote");
        bay.WithFile("mc0:/OPL/icon.sys", icon).WithFile("mc0:/OPL/opl.icn", picture);
        var result = await SaveAsync(bay, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal([BayWire.CommandPathCommit], bay.Commands.Where(command => command is BayWire.CommandPathMkdir or BayWire.CommandPathCommit));
        Assert.Equal(icon, bay.PathFiles["mc0:/OPL/icon.sys"]);
        Assert.Equal(picture, bay.PathFiles["mc0:/OPL/opl.icn"]);
        Assert.Equal(New, bay.PathFiles[CardSettings]);
    }

    [Fact]
    public async Task ANewFileInCommonsOplFolderGetsTheFolderFirst()
    {
        const string common = "hdd0:__common/OPL/conf_opl.cfg";
        using var bay = new FakeLoadoutBay().WithHardDisk("__common");
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);

        var result = await SaveAsync(bay, read, Request(common, New), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal([BayWire.CommandPathMkdir, BayWire.CommandPathCommit], bay.Commands.Where(command => command is BayWire.CommandPathMkdir or BayWire.CommandPathCommit));
        Assert.Contains("hdd0:__common/OPL", bay.PathFolders);
        Assert.Equal(New, bay.PathFiles[common]);
        Assert.DoesNotContain("hdd0:__common/OPL/icon.sys", bay.PathFiles.Keys);
    }

    // The paths written, each once, in the order their writes began.
    private static List<string> WriteOrder(FakeLoadoutBay bay)
    {
        var written = new List<string>();
        bay.PathWriteStatus = path =>
        {
            if (!written.Contains(path))
            {
                written.Add(path);
            }

            return 0;
        };
        return written;
    }

    [Fact]
    public async Task ARestoreThatMakesACardsOplFolderWritesOplsIconsFirstThenTheFile()
    {
        // No OPL folder on memory card 1, and a version of its conf_opl.cfg from this PC to put back.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var written = WriteOrder(bay);

        var result = await SaveAsync(bay, read, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = Old }, NewCardFolder: false, Restore: true), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(
            [BayWire.CommandPathMkdir, BayWire.CommandPathCommit, BayWire.CommandPathCommit, BayWire.CommandPathCommit],
            bay.Commands.Where(command => command is BayWire.CommandPathMkdir or BayWire.CommandPathCommit));
        Assert.Equal(["mc0:/OPL/opl.icn", "mc0:/OPL/icon.sys", CardSettings], written);
        Assert.Equal(OplFiles.IconSys, bay.PathFiles["mc0:/OPL/icon.sys"]);
        Assert.Equal(OplFiles.OplIcn, bay.PathFiles["mc0:/OPL/opl.icn"]);
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.Equal(["mc0:/OPL", "mc0:/OPL/opl.icn", "mc0:/OPL/icon.sys"], result.Prepared);

        // Memory card 2's folder, made by the restore of P12 after a save cut short, gets them too.
        using var second = new FakeLoadoutBay().WithHardDisk().WithCard(2);
        second.Guard = AsksTheYes;
        var secondRead = await ReadAsync(second);
        var secondWritten = WriteOrder(second);
        const string card2 = "mc1:/OPL/conf_opl.cfg";
        var back = await SaveAsync(second, secondRead, new SaveRequest(new Dictionary<string, byte[]?> { [card2] = Old }, NewCardFolder: false, Restore: true) { AfterCutShort = true }, Store());

        Assert.Equal(SaveOutcome.Saved, back.Outcome);
        Assert.Equal(["mc1:/OPL/opl.icn", "mc1:/OPL/icon.sys", card2], secondWritten);
        Assert.Equal(OplFiles.OplIcn, second.PathFiles["mc1:/OPL/opl.icn"]);
    }

    [Fact]
    public async Task AWriteIntoACardsOplFolderWithOplsIconWritesNoIcons()
    {
        // The folder is there with OPL's icon and without conf_opl.cfg, as after a save cut short; and with it, as any
        // restore or save over a file.
        using var empty = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(IconSys, OplFiles.IconSys).WithFile(OplIcn, OplFiles.OplIcn);
        empty.Guard = AsksTheYes;
        var read = await ReadAsync(empty);

        var result = await SaveAsync(empty, read, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = Old }, NewCardFolder: false, Restore: true) { AfterCutShort = true }, Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal([BayWire.CommandPathCommit], empty.Commands.Where(command => command is BayWire.CommandPathMkdir or BayWire.CommandPathCommit));
        Assert.Empty(result.Prepared);

        using var full = CardScene();
        var fullRead = await ReadAsync(full);
        var over = await SaveAsync(full, fullRead, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = New }, NewCardFolder: false, Restore: true), Store());

        Assert.Equal(SaveOutcome.Saved, over.Outcome);
        Assert.Equal([BayWire.CommandPathCommit], full.Commands.Where(command => command is BayWire.CommandPathMkdir or BayWire.CommandPathCommit));
        Assert.Empty(over.Prepared);
    }

    [Fact]
    public async Task AWriteIntoACardsOplFolderWithoutOplsIconAddsWhatItLacksFirst()
    {
        // conf_opl.cfg there, OPL's icon not: both icon files go in before the file, as OPL's own.
        using var bare = Bare();
        var read = await ReadAsync(bare);
        var written = WriteOrder(bare);

        var result = await SaveAsync(bare, read, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal([OplIcn, IconSys, CardSettings], written);
        Assert.Equal(OplFiles.IconSys, bare.PathFiles[IconSys]);
        Assert.Equal(OplFiles.OplIcn, bare.PathFiles[OplIcn]);
        Assert.Equal(New, bare.PathFiles[CardSettings]);
        Assert.Equal([OplIcn, IconSys], result.Prepared);
        Assert.DoesNotContain(BayWire.CommandPathMkdir, bare.Commands);

        // opl.icn there (another's): only icon.sys goes in; the one there is never written over.
        var theirs = Latin1("an opl.icn of another tool's");
        using var half = Bare().WithFile(OplIcn, theirs);
        var halfRead = await ReadAsync(half);
        var halfWritten = WriteOrder(half);
        var halfResult = await SaveAsync(half, halfRead, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.Saved, halfResult.Outcome);
        Assert.Equal([IconSys, CardSettings], halfWritten);
        Assert.Equal(theirs, half.PathFiles[OplIcn]);
    }

    [Fact]
    public async Task NoRoomForOplsIconStopsBeforeTheFile()
    {
        // No room for opl.icn, which goes first: nothing is written, the file is as it was.
        using var full = Bare();
        var read = await ReadAsync(full);
        full.PathWriteStatus = path => path == OplIcn ? BayWire.StatusNoSpace : 0;

        var result = await SaveAsync(full, read, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Empty(result.Written);
        Assert.Empty(result.Prepared);
        Assert.Equal(Old, full.PathFiles[CardSettings]);
        Assert.DoesNotContain(OplIcn, full.PathFiles.Keys);
        Assert.DoesNotContain(IconSys, full.PathFiles.Keys);
        Assert.DoesNotContain(CardSettings + ".bak", full.PathFiles.Keys);
        Assert.Empty(Store().Pending(Host));

        // Room for opl.icn, not icon.sys: opl.icn is written and said, never an icon.sys without its icon, and the file
        // is as it was; in a folder that was there, what was added stays.
        using var half = Bare();
        var halfRead = await ReadAsync(half);
        half.PathWriteStatus = path => path == IconSys ? BayWire.StatusNoSpace : 0;

        var stopped = await SaveAsync(half, halfRead, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.NoRoom, stopped.Outcome);
        Assert.Empty(stopped.Written);
        Assert.Equal([OplIcn], stopped.Prepared);
        Assert.Equal(OplFiles.OplIcn, half.PathFiles[OplIcn]);
        Assert.DoesNotContain(IconSys, half.PathFiles.Keys);
        Assert.Equal(Old, half.PathFiles[CardSettings]);
        Assert.DoesNotContain(BayWire.CommandPathDelete, half.Commands);
        Assert.Empty(Store().Pending(Host));
    }

    [Fact]
    public async Task NoRoomForOplsIconStopsARestoreBeforeTheFileToo()
    {
        // Restore previous settings… onto the same folder: no room for opl.icn, nothing is written, no note is left.
        using var full = Bare();
        var read = await ReadAsync(full);
        full.PathWriteStatus = path => path == OplIcn ? BayWire.StatusNoSpace : 0;

        var result = await SaveAsync(full, read, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = New }, NewCardFolder: false, Restore: true), Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Empty(result.Written);
        Assert.Empty(result.Prepared);
        Assert.Equal(Old, full.PathFiles[CardSettings]);
        Assert.DoesNotContain(OplIcn, full.PathFiles.Keys);
        Assert.DoesNotContain(IconSys, full.PathFiles.Keys);
        Assert.DoesNotContain(CardSettings + ".bak", full.PathFiles.Keys);
        Assert.Empty(Store().Pending(Host));
    }

    [Fact]
    public async Task ACardWithoutRoomForOplsIconAndTheFileRefusesTheSaveBeforeAnyWrite()
    {
        // Memory card 1's OPL folder holds conf_opl.cfg but not OPL's icon. Loadout Bay writes each file to its .part, and
        // its commit copies it: opl.icn takes 22 KB for its .part, then its commit needs 22 KB for the copy and a cluster
        // for the entry, 45 KB at the most; icon.sys and the file need less after it. CARD_INFO, asked on the save's own
        // connection, gives 44 KB free: nothing is written, copied or noted.
        using var full = Bare();
        full.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 44);
        var read = await ReadAsync(full);
        var store = Store();
        var asked = full.Commands.Count(command => command == BayWire.CommandCardInfo);

        var result = await SaveAsync(full, read, Request(CardSettings, New), store);

        Assert.Equal((SaveOutcome.NoRoom, CardSettings, (long?)(45 * 1024)), (result.Outcome, result.Path, result.RoomNeeded));
        Assert.Equal(asked + 1, full.Commands.Count(command => command == BayWire.CommandCardInfo));
        Assert.Empty(Changes(full));
        Assert.Empty(result.Written);
        Assert.Empty(result.Prepared);
        Assert.Equal(Old, full.PathFiles[CardSettings]);
        Assert.Empty(store.For(CardSettings));
        Assert.Empty(store.Pending(Host));
        Assert.Equal("Couldn't save conf_opl.cfg on memory card 1: There isn't room for conf_opl.cfg on the memory card.", Assert.Single(_log.Recent));

        // O15 says the room the check counted, and that nothing changed.
        var files = new Dictionary<string, byte[]?> { [CardSettings] = New };
        Assert.Equal(
            "OPL's settings need 45 KB on memory card 1. Free some room — delete a save you don't need in the PS2's memory card browser — then choose Restore previous settings… again. Nothing changed.",
            OplTexts.NotRestored(result, files, read).Detail);

        // 45 KB free: it is written.
        using var room = Bare();
        room.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 45);
        var roomRead = await ReadAsync(room);
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(room, roomRead, Request(CardSettings, New), Store())).Outcome);
        Assert.Equal(OplFiles.OplIcn, room.PathFiles[OplIcn]);
        Assert.Equal(OplFiles.IconSys, room.PathFiles[IconSys]);
        Assert.Equal(New, room.PathFiles[CardSettings]);
    }

    [Fact]
    public async Task ANewOplFolderCountsTheFolderAndEachCommitBeforeAnyWrite()
    {
        // The folder takes its entry in the card's root and its first cluster, 2 KB; opl.icn's .part 22 KB and a cluster for
        // the folder's entries, then its commit 22 KB and a cluster: 48 KB at the most, of which 28 KB stay once all is
        // written (OplFiles.NewFolderBytes).
        using var tight = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        tight.Guard = AsksTheYes;
        tight.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 47);
        var read = await ReadAsync(tight);

        var result = await SaveAsync(tight, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal((SaveOutcome.NoRoom, (long?)(48 * 1024)), (result.Outcome, result.RoomNeeded));
        Assert.Empty(Changes(tight));
        Assert.DoesNotContain("mc0:/OPL", tight.PathFolders);
        Assert.Equal(28 * 1024, OplFiles.NewFolderBytes);

        using var room = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        room.Guard = AsksTheYes;
        room.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 48);
        var roomRead = await ReadAsync(room);
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(room, roomRead, Request(CardSettings, New, newCardFolder: true), Store())).Outcome);
    }

    [Fact]
    public void TheRoomCountedIsTheMostAnyCommitTakesAsLoadoutBayWritesIt()
    {
        const string Folder = "mc0:/OPL";
        var one = new Dictionary<string, int> { [Folder] = 1 };
        SetupSaver.CardWrite Write(long kb, long? oldKb = null, long? olderBakKb = null) => new(Folder, kb * 1024, oldKb * 1024, olderBakKb * 1024);

        // A new file of 10 KB: its .part, then its commit's copy and a cluster for the entry.
        Assert.Equal(21, SetupSaver.CardNeedKb(0, one, [Write(10)]));

        // Over a file of 30 KB: the commit copies the larger one; an older .bak gives its room back first.
        Assert.Equal(41, SetupSaver.CardNeedKb(0, one, [Write(10, 30)]));
        Assert.Equal(11, SetupSaver.CardNeedKb(0, one, [Write(10, 30, 30)]));

        // Two new files in a folder made for them: the folder's 2 KB, the first .part's entry a cluster more, and the second
        // .part in the entry the first one left; the most is the second commit, after the first file.
        Assert.Equal(34, SetupSaver.CardNeedKb(1, new Dictionary<string, int>(), [Write(10), Write(10)]));

        // Over a file with no .bak yet, the old file's copy to its .bak takes a new entry before the .part is copied to the
        // name, which Loadout Bay checks again: with the folder's entries at three, the .part's makes four and the .bak's
        // crosses into another cluster, so a file of 1 KB over one of 1 KB needs 4 KB, not 3. An old file larger than the new
        // one already leaves that room once it is deleted.
        var three = new Dictionary<string, int> { [Folder] = 3 };
        Assert.Equal(4, SetupSaver.CardNeedKb(0, three, [Write(1, 1)]));
        Assert.Equal(12, SetupSaver.CardNeedKb(0, three, [Write(1, 10)]));
        Assert.Equal(2, SetupSaver.CardNeedKb(0, three, [Write(1, 1, 1)]));
    }

    [Fact]
    public async Task TheBakOfAFileReplacedCountsItsEntryBeforeTheLastCopy()
    {
        // Memory card 1's OPL folder holds conf_opl.cfg (no .bak) and opl.icn: icon.sys goes in (its .part and a cluster for
        // the folder's entries, 2 KB), then conf_opl.cfg's .part (3 KB in all); its commit copies the old file to its .bak,
        // whose entry takes another cluster, and then the .part to the name, 1 KB and a cluster: 6 KB. With 5 KB free the
        // last copy would fail and leave the name missing: the save is refused before anything is written.
        using var tight = Bare().WithFile(OplIcn, OplFiles.OplIcn);
        tight.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 5);
        var read = await ReadAsync(tight);

        var result = await SaveAsync(tight, read, Request(CardSettings, New), Store());

        Assert.Equal((SaveOutcome.NoRoom, (long?)(6 * 1024)), (result.Outcome, result.RoomNeeded));
        Assert.Empty(Changes(tight));
        Assert.DoesNotContain(IconSys, tight.PathFiles.Keys);

        using var room = Bare().WithFile(OplIcn, OplFiles.OplIcn);
        room.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 6);
        var roomRead = await ReadAsync(room);
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(room, roomRead, Request(CardSettings, New), Store())).Outcome);
        Assert.Equal(OplFiles.IconSys, room.PathFiles[IconSys]);
    }

    [Fact]
    public async Task WithoutCardInfoOrWithoutAnIconToWriteTheSaveGoesOnAsBefore()
    {
        // A Loadout Bay before CARD_INFO, and one whose CARD_INFO fails: no check, the writes go as before (the fake has
        // room for them whatever it says).
        foreach (var (knows, status) in new[] { (false, 0), (true, BayWire.StatusIo) })
        {
            using var bay = Bare();
            bay.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 1);
            bay.KnowsCards = knows;
            bay.CardInfoStatus = status;
            var read = await ReadAsync(bay);

            var result = await SaveAsync(bay, read, Request(CardSettings, New), Store());

            Assert.Equal((SaveOutcome.Saved, (long?)null), (result.Outcome, result.RoomNeeded));
            Assert.Equal(OplFiles.OplIcn, bay.PathFiles[OplIcn]);
        }

        // OPL's icon there already: no icon goes, so CARD_INFO isn't asked, and the file is written as before.
        using var icons = CardScene();
        icons.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.None, freeKb1: 0);
        var iconsRead = await ReadAsync(icons);
        var asked = icons.Commands.Count(command => command == BayWire.CommandCardInfo);
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(icons, iconsRead, Request(CardSettings, New), Store())).Outcome);
        Assert.Equal(asked, icons.Commands.Count(command => command == BayWire.CommandCardInfo));
    }

    [Fact]
    public async Task AReadAgainAfterAChangeOnThePs2KeepsWhatCardInfoSaid()
    {
        // Memory card 2 isn't formatted: after a change on the PS2, the snapshot read again still says so of it.
        using var bay = CardScene();
        bay.CardSlots = Slots(BayCardKind.Ps2, BayCardKind.Ps2Unformatted, freeKb1: 7_000);
        var read = await ReadAsync(bay);
        bay.PathFiles[CardSettings] = Latin1("app_mode=1\r\nhdd_mode=1\r\n");

        var result = await SaveAsync(bay, read, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.ChangedOnPs2, result.Outcome);
        Assert.False(result.Reread!.Card2);
        Assert.NotNull(read.CardSlots);
        Assert.Equal(read.CardSlots, result.Reread.CardSlots);
    }

    [Fact]
    public async Task AStopInANewOplFolderTakesAwayTheFilesPartToo()
    {
        // conf_opl.cfg written whole into the OPL folder this save made, then its commit refused for room, so its .part
        // stays there: the undo takes the .part, OPL's icon and the folder away, the folder last, and the card ends as it was.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        bay.Guard = (path, confirmed) =>
            path == CardSettings && bay.PathFiles.TryGetValue(path + ".part", out var part) && part.Length == New.Length
                ? (BayWire.StatusNoSpace, string.Empty)
                : AsksTheYes(path, confirmed);

        var result = await SaveAsync(bay, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Empty(result.Written);
        Assert.Empty(result.Prepared);
        Assert.DoesNotContain("mc0:/OPL", bay.PathFolders);
        Assert.DoesNotContain(bay.PathFiles.Keys, path => path.StartsWith("mc0:/OPL", StringComparison.Ordinal));
        Assert.Equal("mc0:/OPL", bay.PathDeletes[^1]);
        Assert.Equal([CardSettings + ".part", IconSys, OplIcn], bay.PathDeletes.SkipLast(1).Order(StringComparer.Ordinal));
        Assert.Empty(Store().Pending(Host));
    }

    [Fact]
    public async Task ASaveThatStopsInAnOplFolderItMadeTakesTheFolderAwayAgain()
    {
        // Memory card 1 without an OPL folder, too full for conf_opl.cfg: the folder and OPL's icon the save made go again,
        // so the card ends as it was, and the result says nothing was made.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = path => path == CardSettings ? BayWire.StatusNoSpace : 0;

        var result = await SaveAsync(bay, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Empty(result.Written);
        Assert.Empty(result.Prepared);
        Assert.DoesNotContain("mc0:/OPL", bay.PathFolders);
        Assert.DoesNotContain(bay.PathFiles.Keys, path => path.StartsWith("mc0:/OPL", StringComparison.Ordinal));
        Assert.Contains(BayWire.CommandPathDelete, bay.Commands);
        Assert.Empty(Store().Pending(Host));

        // Too full for icon.sys too: the same.
        using var fuller = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        fuller.Guard = AsksTheYes;
        var fullerRead = await ReadAsync(fuller);
        fuller.PathWriteStatus = path => path == IconSys ? BayWire.StatusNoSpace : 0;

        var stopped = await SaveAsync(fuller, fullerRead, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.NoRoom, stopped.Outcome);
        Assert.Empty(stopped.Prepared);
        Assert.DoesNotContain("mc0:/OPL", fuller.PathFolders);
        // Only this save's own files went, one by one, and the folder last, once empty: never a folder with things in it.
        Assert.Equal("mc0:/OPL", bay.PathDeletes[^1]);
        Assert.Equal([IconSys, OplIcn], bay.PathDeletes.SkipLast(1).Order(StringComparer.Ordinal));
        Assert.Equal([OplIcn, "mc0:/OPL"], fuller.PathDeletes);
    }

    [Fact]
    public async Task AnUndoRemovesNothingFromAnOplFolderThatHoldsAnythingElse()
    {
        // By the time the save stops, the slot holds another card's OPL folder (a card swapped since the read): its file,
        // and the icons this save wrote there, stay, and the result says what is there.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = path =>
        {
            if (path != CardSettings)
            {
                return 0;
            }

            bay.PathFiles["mc0:/OPL/conf_apps.cfg"] = Old;
            return BayWire.StatusNoSpace;
        };

        var result = await SaveAsync(bay, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Empty(bay.PathDeletes);
        Assert.Contains("mc0:/OPL", bay.PathFolders);
        Assert.Equal(Old, bay.PathFiles["mc0:/OPL/conf_apps.cfg"]);
        Assert.Equal(OplFiles.OplIcn, bay.PathFiles[OplIcn]);
        Assert.Equal(["mc0:/OPL", OplIcn, IconSys], result.Prepared);
    }

    [Fact]
    public async Task APlaceGoneStopUndoesNothing()
    {
        // The card was pulled as the file went: another card may be in the slot next, so nothing is taken away there.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = path => path == CardSettings ? BayWire.StatusNoDevice : 0;

        var result = await SaveAsync(bay, read, Request(CardSettings, New, newCardFolder: true), Store());

        Assert.Equal(SaveOutcome.PlaceGone, result.Outcome);
        Assert.Empty(bay.PathDeletes);
        Assert.DoesNotContain(BayWire.CommandPathDelete, bay.Commands);
        Assert.Contains("mc0:/OPL", bay.PathFolders);
        Assert.Equal(["mc0:/OPL", OplIcn, IconSys], result.Prepared);
    }

    [Fact]
    public async Task AStopAfterAFileWentIntoTheNewFolderKeepsIt()
    {
        // conf_opl.cfg and conf_network.cfg into the OPL folder the save made, the second refused for room: the first is
        // saved there, so the folder and its icon stay.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var writes = 0;
        bay.PathWriteStatus = path => path.EndsWith(".cfg", StringComparison.Ordinal) && ++writes == 2 ? BayWire.StatusNoSpace : 0;
        var request = new SaveRequest(
            new Dictionary<string, byte[]?> { [CardSettings] = New, ["mc0:/OPL/conf_network.cfg"] = Latin1("smb_port=445\r\n") },
            NewCardFolder: true,
            Restore: false);

        var result = await SaveAsync(bay, read, request, Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Single(result.Written);
        Assert.Empty(bay.PathDeletes);
        Assert.Contains("mc0:/OPL", bay.PathFolders);
        Assert.Equal(["mc0:/OPL", OplIcn, IconSys], result.Prepared);
    }

    [Fact]
    public async Task ASaveSaysWhichFilesItReplaced()
    {
        // Over the file there: replaced, kept as its backup and a copy on this PC.
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var over = await SaveAsync(bay, read, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = New }, NewCardFolder: false, Restore: true), Store());
        Assert.Equal([CardSettings], over.Replaced);

        // A file made where none was: nothing replaced, so nothing kept.
        using var none = new FakeLoadoutBay().WithHardDisk().WithCard(1);
        none.Guard = AsksTheYes;
        var noneRead = await ReadAsync(none);
        var made = await SaveAsync(none, noneRead, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = Old }, NewCardFolder: false, Restore: true), Store());
        Assert.Equal(SaveOutcome.Saved, made.Outcome);
        Assert.Empty(made.Replaced);

        // Of two files, the one that was there; and a save that stopped before writing replaced nothing.
        using var disk = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old);
        disk.Guard = AsksTheYes;
        var diskRead = await ReadAsync(disk);
        var both = await SaveAsync(disk, diskRead, new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = New, [DiskNetwork] = Latin1("eth_mode=1\r\n") }, NewCardFolder: false, Restore: true), Store());
        Assert.Equal(SaveOutcome.Saved, both.Outcome);
        Assert.Equal([DiskSettings], both.Replaced);

        disk.PathFiles[DiskSettings] = Latin1("app_mode=0\r\n");
        var changed = await SaveAsync(disk, diskRead, Request(DiskSettings, Old), Store());
        Assert.Equal(SaveOutcome.ChangedOnPs2, changed.Outcome);
        Assert.Empty(changed.Replaced);
    }

    [Fact]
    public async Task AFileChangedOnThePs2SinceTheReadIsNotWritten()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();

        // OPL saved its settings on the TV since the read.
        var onTv = Latin1("app_mode=1\r\nhdd_mode=1\r\n");
        bay.PathFiles[CardSettings] = onTv;
        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.ChangedOnPs2, result.Outcome);
        Assert.Equal(CardSettings, result.Path);
        Assert.Equal(onTv, bay.PathFiles[CardSettings]);
        Assert.DoesNotContain(CardSettings + ".bak", bay.PathFiles.Keys);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(CardSettings));
        Assert.Empty(store.Pending(Host));
        Assert.Equal(onTv, result.Reread!.File(CardSettings).Content);
        Assert.Equal(read.Info, result.Reread.Info);

        // A file there now that wasn't at the read, and one gone that was, are changes too.
        using var disk = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old);
        var diskRead = await ReadAsync(disk);
        disk.WithFile(DiskNetwork, Latin1("eth_mode=1\r\n"));
        Assert.Equal(SaveOutcome.ChangedOnPs2, (await SaveAsync(disk, diskRead, Request(DiskNetwork, New), store)).Outcome);
        disk.PathFiles.Remove(DiskSettings);
        var gone = await SaveAsync(disk, diskRead, Request(DiskSettings, New), store);
        Assert.Equal(SaveOutcome.ChangedOnPs2, gone.Outcome);
        Assert.Null(gone.Reread!.File(DiskSettings).Content);
        Assert.Empty(Changes(disk));
    }

    [Fact]
    public async Task ACardTakenOutSinceTheReadIsPlaceGone()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();

        foreach (var path in bay.PathFiles.Keys.Where(path => path.StartsWith("mc0:", StringComparison.Ordinal)).ToList())
        {
            bay.PathFiles.Remove(path);
        }

        bay.PathFolders.RemoveWhere(folder => folder.StartsWith("mc0:", StringComparison.Ordinal));
        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.PlaceGone, result.Outcome);
        Assert.Equal(CardSettings, result.Path);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(CardSettings));
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task AFullCardIsNoRoomAndNothingChanged()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        bay.PathWriteStatus = path => path == CardSettings ? BayWire.StatusNoSpace : 0;

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Equal(CardSettings, result.Path);
        Assert.Empty(result.Written);
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.DoesNotContain(CardSettings + ".bak", bay.PathFiles.Keys);
        Assert.DoesNotContain(CardSettings + ".part", bay.PathFiles.Keys);
        // The file reads back as it was, so no note of a save cut short is left.
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task AGuardRefusalGivesItsReason()
    {
        const string reason = "This memory card holds several ways to start the PS2, so Loadout only reads it.";
        using var bay = CardScene();
        bay.Guard = (path, _) => path == CardSettings ? (BayWire.StatusAccessDenied, reason) : (0, string.Empty);
        var read = await ReadAsync(bay);
        var store = Store();

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.Refused, result.Outcome);
        Assert.Equal(reason, result.Detail);
        Assert.Equal(CardSettings, result.Path);
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task ASaveThatWouldLeaveNoWayToStartTheBayIsRefusedBeforeItIsSent()
    {
        // The one sure way to start Loadout Bay.
        using var bay = OwnersFreeHdBoot().WithFile(DiskSettings, Latin1("app_mode=1\r\n"));
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        Assert.True(BayWays.Sure(read));
        var store = Store();
        var off = Latin1("app_mode=0\r\n");

        var result = await SaveAsync(bay, read, Request(DiskSettings, off), store);

        Assert.Equal(SaveOutcome.Refused, result.Outcome);
        Assert.Equal(SetupSaver.NoWayLeft, result.Detail);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(DiskSettings));

        // Bringing the PS2 back as it was after a save cut short isn't judged.
        var back = await SaveAsync(bay, read, Request(DiskSettings, off) with { AfterCutShort = true }, store);
        Assert.Equal(SaveOutcome.Saved, back.Outcome);
        Assert.Equal(off, bay.PathFiles[DiskSettings]);
    }

    [Fact]
    public async Task TheRefuseRuleSeesTheOtherFilesAsTheyAreNow()
    {
        // Free HDBoot's menu has Loadout Bay's item, and OPL's Apps tab is on: two sure ways, so Applications Off is allowed.
        var menu = Latin1(LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, Encoding.Latin1.GetString(Fixture("FREEHDB-1966.CNF")), BayItem)!.Value.Text);
        using var bay = OwnersFreeHdBoot().WithFile(DiskSettings, Latin1("app_mode=1\r\n"));
        bay.PathFiles[FreeHdBootCnf] = menu;
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var off = Latin1("app_mode=0\r\n");
        Assert.False(BayWays.Refuses(read, new Dictionary<string, byte[]?> { [DiskSettings] = off }));
        var store = Store();

        // Since the read, the item was taken out of the menu on the TV: OPL's Apps tab is the last way.
        bay.PathFiles[FreeHdBootCnf] = Fixture("FREEHDB-1966.CNF");
        var result = await SaveAsync(bay, read, Request(DiskSettings, off), store);

        Assert.Equal(SaveOutcome.Refused, result.Outcome);
        Assert.Equal(SetupSaver.NoWayLeft, result.Detail);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(DiskSettings));
        Assert.Equal(Latin1("app_mode=1\r\n"), bay.PathFiles[DiskSettings]);
    }

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    // Free HDBoot's menu on the hard disk and FreeMcBoot's on memory card 1, each starting OPL, and Loadout Bay's guard
    // keeping count files: OPL's, then made-up ones. The fake doesn't work CONSOLE_INFO out from the files, as Loadout
    // Bay does at a connection's first PATH command: a test adds a launch= line for each file it has a menu start.
    private static FakeLoadoutBay TwoMenus(int count)
    {
        var bay = new FakeLoadoutBay
        {
            ConsoleInfo = LaunchersInfo("1") + "config_unparsed=0\nlaunch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                + string.Concat(Enumerable.Range(1, count - 1).Select(at => "launch=hdd0:+OPL/APPS/A" + at + "/a.elf\n")),
        };
        return bay.WithHardDisk().WithCard(1)
            .WithLauncher("fmcb", FreeHdBootCnf, Latin1(MenuText("Open PS2 Loader|" + OplItem)))
            .WithLauncher("fmcb", Card1Fmcb, Latin1(MenuText("Open PS2 Loader|" + OplItem)));
    }

    // The session of the menu in path's file, on the read, with count items added that each start a file of their own.
    private static MenuSession Added(SetupSnapshot read, string path, string prefix, int count) =>
        Enumerable.Range(1, count).Aggregate(
            MenuSession.From(Assert.Single(StartupMenus.Of(read).Menus, menu => menu.Paths.Contains(path)), read),
            (session, at) => session.Add(new AddChoice(prefix + at, prefix + at, ["hdd0:+OPL:pfs:/APPS/" + prefix + at + "/x.elf"], []), prefix + at));

    private static int ConsoleInfos(FakeLoadoutBay bay) => bay.Commands.Count(command => command == BayWire.CommandConsoleInfo);

    [Fact]
    public async Task AMenusSaveCountsTheGuardsFilesOnThePs2AsItIsAtSave()
    {
        // 505 files: Free HDBoot's menu adds one (506 alone), FreeMcBoot's on memory card 1 seven (512 alone).
        using var bay = TwoMenus(505);
        var read = await ReadAsync(bay);
        var hardDisk = Added(read, FreeHdBootCnf, "H", 1);
        var card = Added(read, Card1Fmcb, "C", 7);
        Assert.True(hardDisk.CanSave);
        Assert.True(card.CanSave);
        var store = Store();

        // Free HDBoot's menu saves, Loadout Bay asked for its files at Save, and then it keeps 506.
        var asked = ConsoleInfos(bay);
        var first = await SaveAsync(bay, read, Request(FreeHdBootCnf, hardDisk.Files()[FreeHdBootCnf]!), store);
        Assert.Equal(SaveOutcome.Saved, first.Outcome);
        Assert.Equal(asked + 3, ConsoleInfos(bay));
        bay.ConsoleInfo += "launch=hdd0:+OPL/APPS/H1/x.elf\n";

        // The read after it failed, so the page still shows the read before, where the card's seven fit and Save is on.
        // At Save Loadout Bay keeps 506, and seven more make 513: nothing is written, and the tab says why.
        var cardFile = bay.PathFiles[Card1Fmcb];
        var changes = Changes(bay).Count();
        var files = card.Files();
        var refused = await SaveAsync(bay, read, Request(Card1Fmcb, files[Card1Fmcb]!), store);
        Assert.Equal(SaveOutcome.Refused, refused.Outcome);
        Assert.Equal(SetupSaver.TooManyFiles, refused.Detail);
        Assert.Equal(Card1Fmcb, refused.Path);
        Assert.Equal(changes, Changes(bay).Count());
        Assert.Equal(cardFile, bay.PathFiles[Card1Fmcb]);
        Assert.Empty(store.For(Card1Fmcb));
        Assert.Empty(store.Pending(Host));
        Assert.Equal(MenuTexts.GuardFullAtSave + " Nothing changed.", MenuTexts.NotSaved(refused, card.Menu, files).Detail);
        Assert.Equal(
            SetupSaver.TooManyFiles + " Remove an item you don't use from another start-up menu and save it, then choose Restore previous menu… again. Nothing changed.",
            MenuTexts.NotRestored(refused, card.Menu, files).Detail);

        // Without one of the items added it is 512, which fits: it saves.
        var fewer = card.Remove(card.Rows.Count - 1).Files()[Card1Fmcb]!;
        var saved = await SaveAsync(bay, read, Request(Card1Fmcb, fewer), store);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);
        Assert.Equal(fewer, bay.PathFiles[Card1Fmcb]);
    }

    [Fact]
    public async Task AMenuLongerThanLoadoutBayReadsIsNeverWritten()
    {
        using var bay = TwoMenus(1);
        var read = await ReadAsync(bay);
        var card = Added(read, Card1Fmcb, "C", 1);
        var store = Store();
        byte[] Long(int length) => [.. card.Files()[Card1Fmcb]!, .. Latin1("#" + new string('x', length - card.Files()[Card1Fmcb]!.Length - 1))];

        var asked = ConsoleInfos(bay);
        var refused = await SaveAsync(bay, read, Request(Card1Fmcb, Long(SetupSaver.MaxMenuBytes + 1)), store);

        Assert.Equal((SaveOutcome.Refused, SetupSaver.TooLong, Card1Fmcb), (refused.Outcome, refused.Detail, refused.Path));
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(Card1Fmcb));

        // As it connects, and for the ways into Loadout Bay as they are now; not for the files its guard keeps track of.
        Assert.Equal(asked + 2, ConsoleInfos(bay));
        Assert.Equal(
            "This menu would be longer than the 32 KB Loadout Bay reads. Remove an item you don't use, or shorten a name. Nothing changed.",
            MenuTexts.NotSaved(refused, card.Menu, card.Files()).Detail);
        Assert.StartsWith("PS2BBL's file would be longer than the 32 KB Loadout Bay reads. Take a program you don't use off its button.", MenuTexts.TooLongAtSave(buttons: true), StringComparison.Ordinal);
        Assert.Equal(SetupSaver.TooLong + " Nothing changed.", MenuTexts.NotRestored(refused, card.Menu, card.Files()).Detail);

        // Of two files the second alone may be the long one.
        var both = new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Added(read, FreeHdBootCnf, "H", 1).Files()[FreeHdBootCnf], [Card1Fmcb] = Long(SetupSaver.MaxMenuBytes + 1) };
        foreach (var files in new[] { both, both.Reverse().ToDictionary() })
        {
            refused = await SaveAsync(bay, read, new SaveRequest(files, NewCardFolder: false, Restore: false), store);
            Assert.Equal((SaveOutcome.Refused, SetupSaver.TooLong, Card1Fmcb), (refused.Outcome, refused.Detail, refused.Path));
            Assert.Empty(Changes(bay));
        }

        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(bay, read, Request(Card1Fmcb, Long(SetupSaver.MaxMenuBytes)), store)).Outcome);
    }

    // The card's only program on the hard disk is Loadout Bay, in OPL's partition past 128 GiB first, then in the one OPL left: only what its
    // FreeMcBoot was seen to start says that the second path may go, to the save as to the page.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSaveKnowsWhatALauncherWasSeenToStart(bool proven)
    {
        const string Moved = "opl_move=ended|move|+OLD|+OPL|1024|2026-12-24|done|0|0|0|5c1e9a02\nopl_left=+OLD|2026-12-24\n"
            + "opl_at=+OPL|268435457|270532609\nopl_at=+OLD|262144|524288\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n";
        var both = Latin1("CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = " + BayItem
            + "\r\npath2_OSDSYS_ITEM_1 = " + BayItem.Replace("+OPL", "+OLD", StringComparison.Ordinal) + "\r\n");
        var one = Latin1("CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = " + BayItem + "\r\n");
        using var bay = new FakeLoadoutBay { ConsoleInfo = LaunchersInfo("0") + "config_unparsed=0\n" + Moved }
            .WithHardDisk().WithCard(1).WithLauncher("fmcb", Card1Fmcb, both)
            .WithFile("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", Latin1("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"))
            .WithFile("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", AppFixtures.Elf(3000, 72))
            .WithFile("hdd0:+OLD/APPS/Loadout-Bay/loadout-bay.elf", AppFixtures.Elf(3000, 72));
        var read = await ReadAsync(bay);
        if (proven)
        {
            read = read with { ProvenLaunchers = [new ProvenLauncher("FreeMcBoot", "+OPL", 268435457, 270532609)] };
        }

        var request = Request(Card1Fmcb, one);
        Assert.Equal(!proven, BayWays.Refuses(read, request.Files));

        var result = await SaveAsync(bay, read, request, Store());

        Assert.Equal(proven ? SaveOutcome.Saved : SaveOutcome.Refused, result.Outcome);
        Assert.Equal(proven ? one : both, bay.PathFiles[Card1Fmcb]);
        if (!proven)
        {
            Assert.Equal(SetupSaver.NoWayLeft, result.Detail);
        }
    }

    [Fact]
    public async Task LoadoutBaysItemTheAppsPageAddedSinceTheReadCountsAtSave()
    {
        // 506 files: Free HDBoot's menu adds six, 512.
        using var bay = TwoMenus(506);
        var read = await ReadAsync(bay);
        var hardDisk = Added(read, FreeHdBootCnf, "H", 6);
        Assert.True(hardDisk.CanSave);
        var store = Store();

        // Since the read, the Apps page put Loadout Bay's item into FreeMcBoot's menu on memory card 1, which this menu
        // doesn't edit, so the guard keeps Loadout Bay's file too.
        var text = LauncherConfigs.AddBayEntry("fmcb", Card1Fmcb, Encoding.Latin1.GetString(bay.PathFiles[Card1Fmcb]), BayItem)!.Value.Text;
        bay.PathFiles[Card1Fmcb] = Latin1(text);
        bay.ConsoleInfo += "launch=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n";

        var result = await SaveAsync(bay, read, Request(FreeHdBootCnf, hardDisk.Files()[FreeHdBootCnf]!), store);

        Assert.Equal(SaveOutcome.Refused, result.Outcome);
        Assert.Equal(SetupSaver.TooManyFiles, result.Detail);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(FreeHdBootCnf));
        Assert.Equal(read.File(FreeHdBootCnf).Content, bay.PathFiles[FreeHdBootCnf]);
    }

    [Fact]
    public async Task WhatAMenuStartsAlreadyIsntCountedAgainAtSave()
    {
        // 512 files, one of them on a second USB stick (mass1:), which Loadout can't name as Loadout Bay does and counts
        // as one more file when an item adds it: renaming an item changes no file the guard keeps, so it saves.
        using var bay = TwoMenus(512);
        bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText("Open PS2 Loader|" + OplItem, "Second stick|mass1:/APPS/X.ELF"));
        var read = await ReadAsync(bay);
        var session = MenuSession.From(Assert.Single(StartupMenus.Of(read).Menus, menu => menu.Paths.Contains(FreeHdBootCnf)), read).Rename(0, "OPL");
        Assert.True(session.CanSave);

        var result = await SaveAsync(bay, read, Request(FreeHdBootCnf, session.Files()[FreeHdBootCnf]!), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(session.Files()[FreeHdBootCnf], bay.PathFiles[FreeHdBootCnf]);
    }

    [Fact]
    public async Task AMenusSaveWhoseFilesLoadoutBayDoesntSayWritesNothing()
    {
        using var bay = TwoMenus(505);
        var read = await ReadAsync(bay);
        var session = Added(read, FreeHdBootCnf, "H", 1);
        var store = Store();
        bay.HangUpOn = (BayWire.CommandConsoleInfo, ConsoleInfos(bay) + 2);

        var result = await SaveAsync(bay, read, Request(FreeHdBootCnf, session.Files()[FreeHdBootCnf]!), store);

        Assert.Equal(SaveOutcome.Failed, result.Outcome);
        Assert.Equal(FreeHdBootCnf, result.Path);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(FreeHdBootCnf));
        Assert.Empty(store.Pending(Host));
        Assert.Equal(read.File(FreeHdBootCnf).Content, bay.PathFiles[FreeHdBootCnf]);
    }

    // As TwoMenus, after a save of FreeMcBoot's menu on memory card 1 cut short between Loadout Bay's two renames: the file
    // before it is FREEMCB.CNF.bak, the new one FREEMCB.CNF.part, and there is no FREEMCB.CNF, so CONSOLE_INFO names no
    // such launcher and Loadout Bay's guard keeps none of the files that menu starts.
    private static FakeLoadoutBay CutShortCard(int count)
    {
        var bay = TwoMenus(count);
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("launcher=fmcb|" + Card1Fmcb + "\n", string.Empty, StringComparison.Ordinal);
        Assert.True(bay.PathFiles.Remove(Card1Fmcb, out var before));
        bay.PathFiles[Card1Fmcb + ".bak"] = before;
        bay.PathFiles[Card1Fmcb + ".part"] = Latin1(MenuText("Open PS2 Loader|" + OplItem, "New|hdd0:+OPL:pfs:/APPS/NEW/x.elf"));
        return bay;
    }

    // FreeMcBoot's menu as Loadout kept it on this PC before that save: OPL and count items that each start a file of
    // their own.
    private static byte[] KeptMenu(int count) =>
        Latin1(MenuText([.. Enumerable.Range(1, count).Select(at => "C" + at + "|hdd0:+OPL:pfs:/APPS/C" + at + "/x.elf").Prepend("Open PS2 Loader|" + OplItem)]));

    private static SaveRequest CutShortRestore(string path, byte[] content) =>
        new(new Dictionary<string, byte[]?> { [path] = content }, NewCardFolder: false, Restore: true) { AfterCutShort = true };

    [Fact]
    public async Task ARestoreAfterASaveCutShortCountsTheFilesOfTheMenuTheCutLeftMissing()
    {
        // 506 files; the menu Loadout kept starts OPL's and seven more, 513, all of them new to the guard.
        using var bay = CutShortCard(506);
        var read = await ReadAsync(bay);
        Assert.DoesNotContain(read.Info.Launchers, launcher => launcher.ConfigPath == Card1Fmcb);
        var store = Store();
        var asked = ConsoleInfos(bay);

        var refused = await SaveAsync(bay, read, CutShortRestore(Card1Fmcb, KeptMenu(7)), store);

        Assert.Equal(SaveOutcome.Refused, refused.Outcome);
        Assert.Equal(SetupSaver.TooManyFiles, refused.Detail);
        Assert.Equal(Card1Fmcb, refused.Path);
        Assert.Equal(asked + 2, ConsoleInfos(bay));
        Assert.Empty(Changes(bay));
        Assert.DoesNotContain(Card1Fmcb, bay.PathFiles.Keys);
        Assert.Contains(Card1Fmcb + ".part", bay.PathFiles.Keys);
        Assert.Empty(store.For(Card1Fmcb));
        Assert.Empty(store.Pending(Host));

        // With six more it is 512, which fits: the menu is back.
        var restored = await SaveAsync(bay, read, CutShortRestore(Card1Fmcb, KeptMenu(6)), store);
        Assert.Equal(SaveOutcome.Saved, restored.Outcome);
        Assert.Equal(KeptMenu(6), bay.PathFiles[Card1Fmcb]);
    }

    [Fact]
    public async Task AMenusWriteWhileLoadoutBayCantSayWhichFilesItsGuardKeepsWritesNothing()
    {
        // The read had the guard's files. At Save Loadout Bay says it couldn't read the launchers' settings, as it does when
        // one can't be read or when the files' lines don't fit its answer, and names none of them: what a menu would add
        // can't be counted, so neither a save nor a restore after a save cut short writes anything.
        var unread = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb) + "config_unparsed=1\n";
        using var bay = TwoMenus(505);
        var read = await ReadAsync(bay);
        Assert.False(read.Info.ConfigUnparsed);
        var session = Added(read, FreeHdBootCnf, "H", 1);
        var files = session.Files();
        var store = Store();
        bay.ConsoleInfo = unread;

        var saved = await SaveAsync(bay, read, Request(FreeHdBootCnf, files[FreeHdBootCnf]!), store);

        Assert.Equal(SaveOutcome.Refused, saved.Outcome);
        Assert.Equal(SetupSaver.CantCount, saved.Detail);
        Assert.Equal(FreeHdBootCnf, saved.Path);
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(FreeHdBootCnf));
        Assert.Empty(store.Pending(Host));
        Assert.Equal(read.File(FreeHdBootCnf).Content, bay.PathFiles[FreeHdBootCnf]);
        Assert.Equal(
            (session.Menu.Title + " wasn't saved", "Loadout couldn't read the settings your PS2 starts with now, so it leaves them as they are. Nothing changed."),
            MenuTexts.NotSaved(saved, session.Menu, files));
        Assert.Equal(
            (session.Menu.Title + " wasn't restored", "Loadout couldn't read the settings your PS2 starts with now, so it leaves them as they are. Nothing changed."),
            MenuTexts.NotRestored(saved, session.Menu, files));

        using var cut = CutShortCard(505);
        var cutRead = await ReadAsync(cut);
        cut.ConsoleInfo = unread;

        var restore = await SaveAsync(cut, cutRead, CutShortRestore(Card1Fmcb, KeptMenu(1)), store);

        Assert.Equal(SaveOutcome.Refused, restore.Outcome);
        Assert.Equal(SetupSaver.CantCount, restore.Detail);
        Assert.Empty(Changes(cut));
        Assert.DoesNotContain(Card1Fmcb, cut.PathFiles.Keys);
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task OplsSettingsSavesNeverAskLoadoutBayForTheGuardsFiles()
    {
        // OPL's settings files are never a start-up menu's, by their names: a save and a restore after a save cut short ask
        // Loadout Bay for nothing but which PS2 it is and the files; a save, once more, for the ways to start Loadout Bay.
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var asked = ConsoleInfos(bay);

        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(bay, read, Request(CardSettings, New), Store())).Outcome);
        Assert.Equal(asked + 2, ConsoleInfos(bay));

        var again = await ReadAsync(bay);
        asked = ConsoleInfos(bay);
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(bay, again, CutShortRestore(CardSettings, Old), Store())).Outcome);
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.Equal(asked + 1, ConsoleInfos(bay));
    }

    [Fact]
    public async Task TheNewReadOfAChangedFileHoldsThePs2AsItIsNow()
    {
        var menu = Latin1(MenuText("Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF"));
        var renamed = Latin1(MenuText("OPL|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF"));
        const string cardAddress = "mc0:/SYS-CONF/IPCONFIG.DAT";
        const string diskAddress = "hdd0:+OPL/IPCONFIG.DAT";
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true).WithFile(CardSettings, Old).WithFile(DiskSettings, Old)
            .WithFile(cardAddress, Latin1("192.168.0.10 255.255.255.0 192.168.0.1")).WithFile(diskAddress, Latin1("192.168.0.11 255.255.255.0 192.168.0.1"))
            .WithLauncher("fmcb", FreeHdBootCnf, menu);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        Assert.True(read.Card1HasOplFolder);
        Assert.NotNull(read.File(cardAddress).Content);

        // Since the read: memory card 1 came out, the menu was renamed on the TV, the hard disk's address changed, and so
        // did the file saved.
        var onTv = Latin1("app_mode=1\r\nhdd_mode=1\r\n");
        var newAddress = Latin1("192.168.0.12 255.255.255.0 192.168.0.1");
        bay.PathFiles.Remove(CardSettings);
        bay.PathFiles.Remove(cardAddress);
        bay.PathFolders.RemoveWhere(folder => folder.StartsWith("mc0:", StringComparison.Ordinal));
        bay.PathFiles[FreeHdBootCnf] = renamed;
        bay.PathFiles[diskAddress] = newAddress;
        bay.PathFiles[DiskSettings] = onTv;
        var result = await SaveAsync(bay, read, Request(DiskSettings, New), Store());

        Assert.Equal(SaveOutcome.ChangedOnPs2, result.Outcome);
        var now = result.Reread!;
        Assert.Equal((false, false), (now.Card1, now.Card1HasOplFolder));
        Assert.Null(now.File(CardSettings).Content);
        Assert.Null(now.File(cardAddress).Content);
        Assert.Equal(newAddress, now.File(diskAddress).Content);
        Assert.Equal(renamed, now.File(FreeHdBootCnf).Content);
        Assert.Equal(onTv, now.File(DiskSettings).Content);
        Assert.Same(read.Info, now.Info);
        Assert.Empty(Changes(bay));
    }

    [Fact]
    public async Task TheNewReadHoldsACardPutInSinceTheRead()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        Assert.False(read.Card1);

        // Since the read: memory card 1 went in, with OPL's settings and its network address; the file saved changed too.
        var onCard = Latin1("app_mode=1\r\n");
        var address = Latin1("192.168.0.10 255.255.255.0 192.168.0.1");
        bay.WithCard(1, oplFolder: true).WithFile(CardSettings, onCard).WithFile("mc0:/SYS-CONF/IPCONFIG.DAT", address);
        bay.PathFiles[DiskSettings] = Latin1("app_mode=1\r\nhdd_mode=1\r\n");
        var result = await SaveAsync(bay, read, Request(DiskSettings, New), Store());

        Assert.Equal(SaveOutcome.ChangedOnPs2, result.Outcome);
        var now = result.Reread!;
        Assert.Equal((true, true), (now.Card1, now.Card1HasOplFolder));
        Assert.Equal(onCard, now.File(CardSettings).Content);
        Assert.Equal(BayPathClass.Confirm, now.File(CardSettings).Class);
        Assert.Equal(address, now.File("mc0:/SYS-CONF/IPCONFIG.DAT").Content);
        Assert.Contains("mc0:/OPL/conf_network.cfg", now.Files.Keys);
    }

    [Fact]
    public async Task AConfirmedFileIsWrittenEvenWhenItCantBeReadBack()
    {
        var network = Latin1("eth_mode=1\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old).WithFile(DiskNetwork, network);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);

        // No room for the second file; then conf_opl.cfg, which Loadout Bay wrote, can't be read back.
        var full = false;
        bay.PathWriteStatus = path =>
        {
            full |= path == DiskNetwork;
            return path == DiskNetwork ? BayWire.StatusNoSpace : 0;
        };
        bay.PathReadStatus = path => full && path == DiskSettings ? BayWire.StatusIo : 0;
        var request = new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = New, [DiskNetwork] = Latin1("eth_mode=0\r\n") }, false, Restore: false);
        var result = await SaveAsync(bay, read, request, Store());

        Assert.Equal(SaveOutcome.NoRoom, result.Outcome);
        Assert.Equal([DiskSettings], result.Written);
        Assert.Equal(New, bay.PathFiles[DiskSettings]);
    }

    [Fact]
    public async Task ALostConnectionWhileTheOtherFilesAreReadNamesTheFileSaved()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old).WithLauncher("fmcb", FreeHdBootCnf, Latin1(MenuText("Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")));
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);

        // The save reads conf_opl.cfg, then Free HDBoot's menu, as the refuse rule reads it: the connection goes there.
        bay.HangUpOn = (BayWire.CommandPathRead, bay.Commands.Count(command => command == BayWire.CommandPathRead) + 2);
        var result = await SaveAsync(bay, read, Request(DiskSettings, New), Store());

        Assert.Equal((SaveOutcome.Failed, DiskSettings), (result.Outcome, result.Path));
        Assert.StartsWith("Couldn't save conf_opl.cfg on the hard disk: ", Assert.Single(_log.Recent), StringComparison.Ordinal);
        Assert.Empty(Changes(bay));
    }

    [Fact]
    public async Task AStopOnALaterFileSaysWhatWasWritten()
    {
        var network = Latin1("eth_mode=1\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old).WithFile(DiskNetwork, network);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var store = Store();
        bay.PathWriteStatus = path => path == DiskNetwork ? BayWire.StatusNoSpace : 0;

        var request = new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = New, [DiskNetwork] = Latin1("eth_mode=0\r\n") }, false, Restore: false);
        var result = await SaveAsync(bay, read, request, store);

        Assert.Equal((SaveOutcome.NoRoom, DiskNetwork), (result.Outcome, result.Path));
        Assert.Equal([DiskSettings], result.Written);
        Assert.Equal(New, bay.PathFiles[DiskSettings]);
        Assert.Equal(network, bay.PathFiles[DiskNetwork]);
        Assert.Empty(store.Pending(Host));
        Assert.Equal("Saved conf_opl.cfg on the hard disk.", _log.Recent[^1]);
        Assert.StartsWith("Couldn't save conf_network.cfg on the hard disk: ", _log.Recent[0], StringComparison.Ordinal);

        // The connection lost at the second file's commit: the first, which Loadout Bay confirmed, is written.
        bay.PathWriteStatus = null;
        var again = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathCommit, bay.Commands.Count(command => command == BayWire.CommandPathCommit) + 2);
        var request2 = new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = Old, [DiskNetwork] = Latin1("eth_mode=0\r\n") }, false, Restore: false);
        var lost = await SaveAsync(bay, again, request2, store);
        Assert.Equal((SaveOutcome.ConnectionLost, DiskNetwork), (lost.Outcome, lost.Path));
        Assert.Equal([DiskSettings], lost.Written);
    }

    [Fact]
    public async Task ALostConnectionBeforeTheCommitIsConnectionLost()
    {
        // The file itself is the old one, whole, as nothing was committed; but Loadout can't read it back, so its note
        // stays and the next Connect checks it.
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        bay.HangUpOn = (BayWire.CommandPathWrite, 1);

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.ConnectionLost, result.Outcome);
        Assert.Empty(result.Written);
        Assert.Single(store.Pending(Host));
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.DoesNotContain(BayWire.CommandPathCommit, bay.Commands);

        // One line in Logs, which says what to do as the status does ("Connect again checks …").
        Assert.Equal("Couldn't save conf_opl.cfg on memory card 1: the connection was lost while it was written; Connect again checks it.", Assert.Single(_log.Recent));
    }

    [Fact]
    public async Task ASavesCopiesAndNotesKeepThePs2sConsoleKey()
    {
        // The PS2 gives its console ID: the copy and the note of a save cut short carry its hash, which a cut-short Restore
        // goes by.
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        bay.HangUpOn = (BayWire.CommandPathWrite, 1);

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.ConnectionLost, result.Outcome);
        Assert.NotNull(read.Info.ConsoleKey);
        Assert.Equal(read.Info.ConsoleKey, Assert.Single(store.For(CardSettings)).ConsoleKey);
        Assert.Equal(read.Info.ConsoleKey, Assert.Single(store.Pending(Host)).ConsoleKey);

        // A Loadout Bay that gives no console ID: none, so they count as any PS2's.
        using var older = CardScene();
        older.ConsoleInfo = PlusOplInfo;
        var olderRead = await ReadAsync(older);
        var olderStore = new SetupCopyStore(TestDatabase.At(Path.Combine(_root, "data", "older.sqlite")));
        older.HangUpOn = (BayWire.CommandPathWrite, 1);

        Assert.Equal(SaveOutcome.ConnectionLost, (await SaveAsync(older, olderRead, Request(CardSettings, New), olderStore)).Outcome);
        Assert.Null(olderRead.Info.ConsoleKey);
        Assert.Null(Assert.Single(olderStore.For(CardSettings)).ConsoleKey);
        Assert.Null(Assert.Single(olderStore.Pending(Host)).ConsoleKey);
    }

    [Fact]
    public async Task AFileThatDoesntReadBackAsSentFailsWithItsNoteKept()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();

        // As the commit is asked, a byte of what arrived is another: the file the PS2 makes isn't the one sent.
        bay.Guard = (path, confirmed) =>
        {
            if (path == CardSettings && bay.PathFiles.TryGetValue(path + ".part", out var part) && part.Length == New.Length)
            {
                part[0] = (byte)'A';
            }

            return AsksTheYes(path, confirmed);
        };
        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.Failed, result.Outcome);
        Assert.Equal("conf_opl.cfg on memory card 1 doesn't read back as Loadout Bay wrote it.", result.Detail);
        // Loadout Bay confirmed the write, so the file on the PS2 isn't the one from before.
        Assert.Equal([CardSettings], result.Written);
        Assert.Equal([CardSettings], result.InDoubt);
        Assert.Single(store.Pending(Host));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AFailedCommitIsInDoubtOnlyWhereTheFileIsntAsItWas(bool damaged, bool unreadable)
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        bay.Guard = (path, confirmed) =>
        {
            if (path != CardSettings || !bay.PathFiles.TryGetValue(path + ".part", out var part) || part.Length != New.Length)
            {
                return AsksTheYes(path, confirmed);
            }

            bay.PathFiles[CardSettings] = damaged ? [1] : bay.PathFiles[CardSettings];
            bay.PathReadStatus = _ => unreadable ? BayWire.StatusNoDevice : 0;
            return (BayWire.StatusIo, string.Empty);
        };
        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.Failed, result.Outcome);
        Assert.Empty(result.Written);
        Assert.Equal(damaged ? [CardSettings] : [], result.InDoubt);
        Assert.Equal(damaged ? 1 : 0, store.Pending(Host).Count);
    }

    [Fact]
    public async Task AWriteThatNeverReachedItsCommitLeavesNoDoubt()
    {
        // The card is pulled as the new bytes go beside the file, so it can't be read again; the file was never touched.
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = _ =>
        {
            bay.PathReadStatus = _ => BayWire.StatusNoDevice;
            return BayWire.StatusNoDevice;
        };
        var result = await SaveAsync(bay, read, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.PlaceGone, result.Outcome);
        Assert.Empty(result.InDoubt);
    }

    [Fact]
    public async Task AConnectionLostWhileWritingKeepsTheNote()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        bay.HangUpOn = (BayWire.CommandPathCommit, 1);

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.ConnectionLost, result.Outcome);
        Assert.Equal(CardSettings, result.Path);
        var note = Assert.Single(store.Pending(Host));
        Assert.Equal((CardSettings, New.LongLength, Sha256(New), Morning), (note.Ps2Path, note.Size, note.Sha256, note.Started));
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.Single(store.For(CardSettings));
    }

    // D-M1: another PS2 with the same file at the same address gets nothing.
    [Fact]
    public async Task ASaveNeverGoesToAnotherPs2ThanTheOneRead()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("console_id=0123456789ABCDEF", "console_id=FEDCBA9876543210", StringComparison.Ordinal);

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal((SaveOutcome.OtherPs2, CardSettings), (result.Outcome, result.Path));
        Assert.Empty(Changes(bay));
        Assert.Empty(store.For(CardSettings));
        Assert.False(store.AnyPending());
        Assert.Equal(
            ("Another PS2 answers at 127.0.0.1 now", "This page shows another PS2's settings, so nothing was changed. Connect again to see this one's."),
            SetupTexts.OtherPs2(result));
    }

    // D-M2: both names of a rename cut short on the stick may be on one cluster chain, which a save of either would free.
    [Theory]
    [InlineData("mass0:/conf_old.cfg", "mass0:/conf_opl.cfg")]
    [InlineData("mass0:/conf_opl.cfg.bak", "mass0:/conf_old.cfg")]
    [InlineData("mass0:/conf_old.cfg", "mass0:/conf_opl.cfg.part")]
    public async Task ASaveLeavesAFileOnTheStickThatARenameCutShortHolds(string from, string to)
    {
        const string StickSettings = "mass0:/conf_opl.cfg";
        using var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion).WithHardDisk().WithFile(StickSettings, Old);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var files = new FilesStore(TestDatabase.At(Path.Combine(_root, "files.sqlite")));
        var pcCopies = new PcCopies(() => Path.Combine(_root, "Files"), files, TimeProvider.System);
        PlaceMark stick;
        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            stick = PlaceMark.Of((await client.BrowseAsync("mass0:/")).Stick);
        }

        Assert.NotEqual(PlaceMark.None, stick);
        Task<SaveResult> Save() =>
            SetupSaver.SaveAsync(Host, read, Request(StickSettings, New), Store(), Copies, () => Morning, _log, CancellationToken.None, bay.Port, pcCopies);
        var rename = files.Open(new FilesRecord(
            0, read.Info.ConsoleKey, FilesChange.Rename, from, to, Old.LongLength, null, Old.LongLength, null, null, null, Morning, stick));

        var held = await Save();

        Assert.Equal(SaveOutcome.Failed, held.Outcome);
        Assert.StartsWith("Renaming conf_o", held.Detail, StringComparison.Ordinal);
        Assert.Empty(Changes(bay));

        // Once the rename's record is closed, the save goes through.
        files.Close(rename!.Id);
        Assert.Equal(SaveOutcome.Saved, (await Save()).Outcome);
    }

    // The same pair with no record of it, as another program or an older Loadout leaves it: the save says what is wrong with the stick.
    [Fact]
    public async Task ASaveSaysThatTheStickListsAFileUnderTwoNames()
    {
        const string StickSettings = "mass0:/conf_opl.cfg";
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(StickSettings, Old);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = _ => BayWire.StatusBusy;

        var result = await SaveAsync(bay, read, Request(StickSettings, New), Store());

        Assert.Equal(SaveOutcome.Failed, result.Outcome);
        Assert.StartsWith("The USB stick lists conf_opl.cfg, or its older copy, under two names", result.Detail, StringComparison.Ordinal);
        Assert.Equal(Old, bay.PathFiles[StickSettings]);
    }

    [Fact]
    public async Task ACopyThatCantBeWrittenStopsTheSaveBeforeThePs2()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();

        // A file where the copies' folder should be.
        File.WriteAllBytes(Copies, []);
        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.CopyFailed, result.Outcome);
        Assert.Equal(CardSettings, result.Path);

        // In Loadout's own words, as a delete's copy says it, not Windows'.
        Assert.Contains("the files backups folder", result.Detail, StringComparison.Ordinal);
        Assert.Empty(Changes(bay));
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.Empty(store.For(CardSettings));
        Assert.Empty(store.Pending(Host));

        // Documents that Windows can't name gives a root that isn't a full path: no copy goes under the current folder.
        var relative = Path.Combine("PS2 Files", "Settings");
        var underCurrent = Path.GetFullPath("PS2 Files");
        var there = Directory.Exists(underCurrent);
        var unnamed = await SaveAsync(bay, read, Request(CardSettings, New), store, relative);
        Assert.Equal(SaveOutcome.CopyFailed, unnamed.Outcome);
        Assert.Equal(there, Directory.Exists(underCurrent));
        Assert.Empty(Changes(bay));
    }

    // A full drive has a way out, as where the Files tab's copies have no room: PS2 Setup's saves, the Apps page and a change of OPL's partition say it.
    [Fact]
    public void ACopyAFullDriveKeepsNoRoomForSaysWhatHelps()
    {
        var why = SaveCopies.Why(new IOException("full") { HResult = unchecked((int)0x80070070) }, @"C:\PS2 Files\Settings");

        Assert.Equal("This PC's drive C: is full. Make room there, or choose another files backups folder in Settings.", why);
        Assert.DoesNotContain("Make room", SaveCopies.Why(new IOException("in use") { HResult = unchecked((int)0x80070020) }, @"C:\PS2 Files\Settings"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoSaveReplacesAFileWhileTheDriveOfItsCopyIsErased()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        string? held = "it is being prepared for the PS2";
        var asked = new List<string>();
        store.FolderHeld = folder =>
        {
            asked.Add(folder);
            return held;
        };

        var result = await SaveAsync(bay, read, Request(CardSettings, New), store);

        Assert.Equal(SaveOutcome.CopyFailed, result.Outcome);
        Assert.Contains("The drive of those copies is busy: it is being prepared for the PS2.", result.Detail, StringComparison.Ordinal);
        Assert.Empty(Changes(bay));
        Assert.Equal(Old, bay.PathFiles[CardSettings]);
        Assert.False(Directory.Exists(Copies));
        Assert.Equal([Copies], asked);

        held = null;
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(bay, read, Request(CardSettings, New), store)).Outcome);
        Assert.Single(store.For(CardSettings));
    }

    [Fact]
    public async Task TwoFilesOfOneSaveShareOneCopyFolder()
    {
        var network = Latin1("eth_mode=1\r\nsmb_ip=192.168.0.2\r\n");
        var newNetwork = Latin1("eth_mode=1\r\nsmb_ip=192.168.0.3\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskSettings, Old).WithFile(DiskNetwork, network);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var store = Store();

        var request = new SaveRequest(new Dictionary<string, byte[]?> { [DiskSettings] = New, [DiskNetwork] = newNetwork }, false, Restore: false);
        var result = await SaveAsync(bay, read, request, store);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal([DiskSettings, DiskNetwork], result.Written);
        var settings = Assert.Single(store.For(DiskSettings));
        var net = Assert.Single(store.For(DiskNetwork));
        Assert.Equal(settings.SaveId, net.SaveId);
        Assert.Equal(Path.GetDirectoryName(settings.File), Path.GetDirectoryName(net.File));
        Assert.Equal([DiskSettings, DiskNetwork], store.OfSave(settings.SaveId).Select(copy => copy.Ps2Path));
        Assert.Equal(network, File.ReadAllBytes(net.File));
        Assert.Equal(New, bay.PathFiles[DiskSettings]);
        Assert.Equal(newNetwork, bay.PathFiles[DiskNetwork]);
        Assert.Equal(["Saved conf_network.cfg on the hard disk.", "Saved conf_opl.cfg on the hard disk."], _log.Recent);
        Assert.Single(Directory.GetDirectories(Copies));
    }

    [Fact]
    public async Task ThePs2ChangedPlaceBetweenReadAndSave()
    {
        using var bay = CardScene();
        bay.ConsoleInfo += "bay=" + SetupScenes.Apps + "/Loadout-Bay/loadout-bay.elf\n";
        var read = await ReadAsync(bay);

        // Loadout Bay was started again, from the USB stick.
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("bay=" + SetupScenes.Apps + "/Loadout-Bay/loadout-bay.elf", "bay=mass0:/loadout-bay.elf", StringComparison.Ordinal);
        var result = await SaveAsync(bay, read, Request(CardSettings, New), Store());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(New, bay.PathFiles[CardSettings]);
    }

    [Fact]
    public async Task NothingOfAValueIsLogged()
    {
        var network = Latin1("smb_ip=192.168.0.2\r\nsmb_pass=secret1\r\n");
        var changed = Latin1("smb_ip=192.168.0.2\r\nsmb_pass=secret2\r\n");
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile(DiskNetwork, network);
        bay.Guard = AsksTheYes;
        var read = await ReadAsync(bay);
        var store = Store();

        var saved = await SaveAsync(bay, read, Request(DiskNetwork, changed), store);
        var noCopy = await SaveAsync(bay, await ReadAsync(bay), Request(DiskNetwork, network) with { Restore = true }, store, Path.Combine("PS2 Files", "Settings"));

        // The outcomes that carry Loadout Bay's own words.
        bay.Guard = (path, confirmed) => confirmed && path == DiskNetwork ? (BayWire.StatusAccessDenied, "Loadout Bay never changes this file.") : AsksTheYes(path, confirmed);
        var refused = await SaveAsync(bay, await ReadAsync(bay), Request(DiskNetwork, network), store);
        bay.Guard = AsksTheYes;
        bay.PathWriteStatus = path => path == DiskNetwork ? BayWire.StatusNoSpace : 0;
        var full = await SaveAsync(bay, await ReadAsync(bay), Request(DiskNetwork, network), store);
        bay.PathWriteStatus = null;
        var again = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathCommit, bay.Commands.Count(command => command == BayWire.CommandPathCommit) + 1);
        var lost = await SaveAsync(bay, again, Request(DiskNetwork, network), store);

        Assert.Equal(
            [SaveOutcome.Saved, SaveOutcome.CopyFailed, SaveOutcome.Refused, SaveOutcome.NoRoom, SaveOutcome.ConnectionLost],
            new[] { saved, noCopy, refused, full, lost }.Select(result => result.Outcome));
        Assert.Equal(5, _log.Recent.Count);
        Assert.All(_log.Recent, line => Assert.DoesNotContain("secret", line, StringComparison.Ordinal));
        Assert.All(new[] { saved, noCopy, refused, full, lost }, result => Assert.DoesNotContain("secret", result.Detail, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASaveNeverDeletesAFile()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);

        await Assert.ThrowsAsync<ArgumentException>(() => SaveAsync(bay, read, new SaveRequest(new Dictionary<string, byte[]?> { [CardSettings] = null }, false, false), Store()));
        Assert.Empty(Changes(bay));
    }

    // A save the PS2 refused changed nothing, so an older save cut short is still told of.
    [Fact]
    public async Task ARefusedSaveLeavesTheNoteOfAnOlderCutOne()
    {
        using var bay = CardScene();
        var read = await ReadAsync(bay);
        var store = Store();
        var older = new PendingWrite(Host, CardSettings, 999, new string('a', 64), Morning.AddDays(-1)) { ConsoleKey = read.Info.ConsoleKey };
        store.Note(older);
        bay.Guard = (_, _) => (BayWire.StatusAccessDenied, "It stays.");

        Assert.Equal(SaveOutcome.Refused, (await SaveAsync(bay, read, Request(CardSettings, New), store)).Outcome);
        Assert.Equal(older, Assert.Single(store.Pending(Host)));

        // One that is written clears every note of this PS2's file, also at an address it had before.
        store.Note(older with { Host = "192.168.77.9" });
        store.Note(older with { Host = "192.168.77.9", ConsoleKey = new string('f', 64), Ps2Path = DiskSettings });
        bay.Guard = AsksTheYes;
        Assert.Equal(SaveOutcome.Saved, (await SaveAsync(bay, await ReadAsync(bay), Request(CardSettings, New), store)).Outcome);
        Assert.Equal(DiskSettings, Assert.Single(store.Pending("192.168.77.9")).Ps2Path);
        Assert.Empty(store.Pending(Host));
    }

    // M3 at Save, which reads only its own folders again: what the page's read listed still counts.
    // The menu has Loadout Bay's app and the copy that runs. The copy went since the read, by itself, with its folder, or was one with Loadout
    // Bay's own name: the item of the app is the last one that starts it.
    [Theory]
    [InlineData("mine/BAY.ELF", "mine/BAY.ELF")]
    [InlineData("mine/BAY.ELF", "mine")]
    [InlineData("mine/loadout-bay.elf", "mine")]
    [InlineData("mine/loadout-bay.elf", "mine/loadout-bay.elf")]
    [InlineData("mine/BAY.ELF", "")]
    public async Task AMenusSaveNeverGoesByACopyThatWentSinceTheRead(string runs, string gone)
    {
        using var bay = OwnersFreeHdBoot();
        const string App = "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
        bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=hdd0:+OPL/" + runs + "\n";
        bay.WithFile("hdd0:+OPL/" + runs, Latin1("the running one"));
        bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText(App, "Mine|hdd0:+OPL:pfs:/" + runs));
        var read = await ReadAsync(bay);
        foreach (var path in bay.PathFiles.Keys.Where(path => gone.Length > 0 && path.StartsWith("hdd0:+OPL/" + gone, StringComparison.Ordinal)).ToList())
        {
            bay.PathFiles.Remove(path);
        }

        var result = await SaveAsync(bay, read, Request(FreeHdBootCnf, Latin1(MenuText("Mine|hdd0:+OPL:pfs:/" + runs))), Store());

        Assert.Equal(gone.Length == 0 ? (SaveOutcome.Saved, "") : (SaveOutcome.Refused, SetupSaver.NoWayLeft), (result.Outcome, result.Detail));
    }

    // One that can't be looked at ends the save, and is named.
    [Fact]
    public async Task AWayThatCantBeLookedAtEndsTheSave()
    {
        using var bay = OwnersFreeHdBoot();
        var read = await ReadAsync(bay);
        bay.PathTreeStatus = path => path.EndsWith("/loadout-bay.elf", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        var menu = bay.PathFiles[FreeHdBootCnf];
        var result = await SaveAsync(bay, read, Request(FreeHdBootCnf, Latin1(MenuText("Browser|mc?:/BOOT/BOOT.ELF"))), Store());
        Assert.Equal(SaveOutcome.Failed, result.Outcome);
        Assert.StartsWith("Loadout couldn't check loadout-bay.elf, which starts Loadout Bay: ", result.Detail, StringComparison.Ordinal);
        Assert.Equal(menu, bay.PathFiles[FreeHdBootCnf]);
    }

    [Fact]
    public async Task AnOldItemOfAMissingLoadoutBayCanBeSavedAway()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: false).WithCard(2, oplFolder: false);
        bay.WithLauncher("fmcb", Card1Fmcb, Latin1(MenuText("Browser|mc?:/BOOT/BOOT.ELF", "Old|mc1:/APPS/loadout-bay.elf")));
        var read = await ReadAsync(bay);

        var result = await SaveAsync(bay, read, Request(Card1Fmcb, Latin1(MenuText("Browser|mc?:/BOOT/BOOT.ELF"))), Store());

        Assert.Equal((SaveOutcome.Saved, ""), (result.Outcome, result.Detail));
    }
}
