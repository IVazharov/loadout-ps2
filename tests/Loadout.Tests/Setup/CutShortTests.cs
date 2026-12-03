using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class CutShortTests : IDisposable
{
    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string OtherAddress = "192.168.77.2";

    private static readonly DateTimeOffset Morning = new(new DateTime(2026, 11, 27, 10, 42, 5, DateTimeKind.Local));

    // OPL's settings before the save, and as the save sent them: longer, as a value was added.
    private static readonly byte[] Before = Latin1("app_mode=1\r\nhdd_mode=0\r\n");

    private static readonly byte[] Sent = Latin1("app_mode=2\r\nhdd_mode=0\r\nusb_mode=2\r\n");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-cut-short-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private string Copies => Path.Combine(_root, "Settings");

    private SetupCopyStore Store() => new(Path.Combine(_root, "data", "loadout.sqlite"));

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // The note a save leaves before it writes, as SetupSaver notes it.
    private static void Noted(SetupCopyStore store, string path, byte[] sent, string host = Host, int minutes = 0) =>
        store.Note(new PendingWrite(host, path, sent.LongLength, Sha256(sent), Morning.AddMinutes(minutes)));

    private void KeepCopy(SetupCopyStore store, string path, byte[] content, DateTimeOffset when) =>
        SetupCopies.Keep(store, SetupCopies.SaveFolder(Copies, when), path, content, when);

    private static async Task<IReadOnlyList<CutShortFind>> CheckAsync(FakeLoadoutBay bay, SetupCopyStore store, string host = Host)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await CutShort.CheckAsync(client, host, store, CancellationToken.None);
    }

    private static FakeLoadoutBay Card() => new FakeLoadoutBay().WithHardDisk().WithCard(1, oplFolder: true);

    [Fact]
    public async Task AFileMissingWithItsBackupThereIsFound()
    {
        using var bay = Card().WithFile(CardSettings + ".bak", Before);
        var store = Store();
        Noted(store, CardSettings, Sent);

        var find = Assert.Single(await CheckAsync(bay, store));

        Assert.Equal((CardSettings, "OPL's settings on memory card 1"), (find.Ps2Path, find.What));
        Assert.Equal(Before, Assert.Single(find.Restore, file => file.Key == CardSettings).Value);
        // The note stays until the file is restored.
        Assert.Single(store.Pending(Host));
    }

    [Fact]
    public async Task AFileThatIsOnlyTheStartOfWhatWasSentIsFound()
    {
        // Only the start arrived; it still reads as OPL's settings.
        using var bay = Card().WithFile(CardSettings, Sent[..12]).WithFile(CardSettings + ".part", Sent[..20]).WithFile(CardSettings + ".bak", Before);
        var store = Store();
        Noted(store, CardSettings, Sent);

        var find = Assert.Single(await CheckAsync(bay, store));

        Assert.Equal(Before, find.Restore[CardSettings]);
    }

    [Fact]
    public async Task AFileThatCantBeReadEveryLineOfIsFound()
    {
        var sent = Latin1(MenuText("Open PS2 Loader|" + OplItem, "Browser|mc?:/BOOT/BOOT.ELF"));
        var before = Latin1(MenuText("Open PS2 Loader|" + OplItem));
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithLauncher("fmcb", FreeHdBootCnf, [.. sent, .. Latin1("name_OSDSYS_ITE")])
            .WithFile(FreeHdBootCnf + ".bak", before);
        var store = Store();
        Noted(store, FreeHdBootCnf, sent);

        var find = Assert.Single(await CheckAsync(bay, store));

        Assert.Equal("Free HDBoot's menu on the hard disk", find.What);
        Assert.Equal(before, find.Restore[FreeHdBootCnf]);
    }

    [Fact]
    public async Task AWholeFileAsSentClearsTheNote()
    {
        using var bay = Card().WithFile(CardSettings, Sent).WithFile(CardSettings + ".bak", Before);
        var store = Store();
        Noted(store, CardSettings, Sent);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task AWholeFileAsSentIsSaidOnceSavedWhole()
    {
        // The note of a save the connection was lost during, whose file reads back as sent: the check names it as saved
        // whole after all, once though both files of the save had notes; a file OPL rewrote since isn't "saved whole".
        const string CardNetwork = "mc0:/OPL/conf_network.cfg";
        var network = Latin1("smb_port=139\r\n");
        using var bay = Card().WithFile(CardSettings, Sent).WithFile(CardSettings + ".bak", Before).WithFile(CardNetwork, network);
        var store = Store();
        Noted(store, CardSettings, Sent);
        Noted(store, CardNetwork, network);
        var whole = new List<string>();

        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            Assert.Empty(await CutShort.CheckAsync(client, Host, store, CancellationToken.None, whole));
        }

        Assert.Equal(["OPL's settings on memory card 1"], whole);
        Assert.Empty(store.Pending(Host));

        var opl = Latin1("scrolling=1\r\nautosort=1\r\nusb_mode=2\r\nhdd_mode=0\r\neth_mode=0\r\napp_mode=2\r\ndefault_device=5\r\n");
        using var rewritten = Card().WithFile(CardSettings, opl).WithFile(CardSettings + ".bak", Before);
        var other = new SetupCopyStore(Path.Combine(_root, "data", "other.sqlite"));
        Noted(other, CardSettings, Sent);
        var none = new List<string>();
        Assert.Empty(await CutShort.CheckAsync(Host, other, CancellationToken.None, rewritten.Port, none));
        Assert.Empty(none);
    }

    [Fact]
    public async Task AFileOplRewroteSinceClearsTheNote()
    {
        // OPL saved its settings on the TV since: a whole file, every key in OPL's order.
        var opl = Latin1("scrolling=1\r\nautosort=1\r\nusb_mode=2\r\nhdd_mode=0\r\neth_mode=0\r\napp_mode=2\r\ndefault_device=5\r\n");
        using var bay = Card().WithFile(CardSettings, opl).WithFile(CardSettings + ".bak", Before);
        var store = Store();
        Noted(store, CardSettings, Sent);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task AFileTheWriteNeverReplacedClearsTheNote()
    {
        // The connection was lost before the file was made: it is the one from before, whole, which Loadout kept a copy
        // of, and only part of the new one is in its .part. Its backup is from an older save and mustn't come back.
        using var bay = Card().WithFile(CardSettings, Before).WithFile(CardSettings + ".part", Sent[..20]).WithFile(CardSettings + ".bak", Latin1("app_mode=0\r\n"));
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning);
        Noted(store, CardSettings, Sent);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task ACopyOfABrokenFileFromAnEarlierSaveDoesntClearTheNote()
    {
        // An earlier save replaced a file that was only the start of another, and kept a copy of it; this save was cut
        // short the same way. Only the copy this save kept says the write never replaced the file.
        var broken = Sent[..12];
        using var bay = Card().WithFile(CardSettings, broken).WithFile(CardSettings + ".part", Sent[..20]).WithFile(CardSettings + ".bak", Before);
        var store = Store();
        KeepCopy(store, CardSettings, broken, Morning.AddDays(-1));
        Noted(store, CardSettings, Sent);

        var find = Assert.Single(await CheckAsync(bay, store));

        Assert.Equal(Before, find.Restore[CardSettings]);
    }

    [Fact]
    public async Task ABackupThatIsEmptyOrCutShortFallsBackToTheCopy()
    {
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning);
        Noted(store, CardSettings, Sent);

        // An empty backup, as a card can leave one.
        using (var bay = Card().WithFile(CardSettings + ".bak", []))
        {
            Assert.Equal(Before, Assert.Single(await CheckAsync(bay, store)).Restore[CardSettings]);
        }

        // A backup cut short while the old file was copied to it.
        using (var bay = Card().WithFile(CardSettings + ".bak", Latin1("app_mode=1\r\nhdd_mo")))
        {
            Assert.Equal(Before, Assert.Single(await CheckAsync(bay, store)).Restore[CardSettings]);
        }
    }

    [Fact]
    public async Task ABackupThatIsntTheFileFromBeforeThisSaveGivesTheOwnCopy()
    {
        // The backup reads whole but is an older save's: the file from before this save is the copy it kept.
        using var bay = Card().WithFile(CardSettings + ".bak", Latin1("app_mode=0\r\n"));
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning);
        Noted(store, CardSettings, Sent);

        Assert.Equal(Before, Assert.Single(await CheckAsync(bay, store)).Restore[CardSettings]);
    }

    [Fact]
    public async Task ARestoreCutShortOverABrokenFileIsFound()
    {
        // P12's restore kept a copy of the broken file it was to replace, then was cut short before its commit: the file
        // is still that copy, which reads only in part, so it is still a save cut short.
        var broken = Latin1("app_mode=2\r\nhdd_mo");
        using var bay = Card().WithFile(CardSettings, broken).WithFile(CardSettings + ".part", Before[..10]).WithFile(CardSettings + ".bak", Before);
        var store = Store();
        KeepCopy(store, CardSettings, broken, Morning);
        Noted(store, CardSettings, Before);

        Assert.Equal(Before, Assert.Single(await CheckAsync(bay, store)).Restore[CardSettings]);
    }

    [Fact]
    public async Task AnOwnCopyDeletedOnThisPcStillClearsTheNote()
    {
        // The write never replaced the file. The user deleted the copy this save kept, but its record still says what the
        // file was.
        using var bay = Card().WithFile(CardSettings, Before).WithFile(CardSettings + ".part", Sent[..20]).WithFile(CardSettings + ".bak", Latin1("app_mode=0\r\n"));
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning);
        File.Delete(Assert.Single(store.For(CardSettings)).File);
        Noted(store, CardSettings, Sent);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task ACopyOnThisPcThatCantBeReadWholeIsntRestored()
    {
        // The newest copy is of a file cut short; the one before it is whole.
        using var bay = Card().WithFile(CardSettings + ".part", Sent[..20]);
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning.AddDays(-2));
        KeepCopy(store, CardSettings, Latin1("app_mode=1\r\nhdd_mo"), Morning.AddDays(-1));
        Noted(store, CardSettings, Sent);

        Assert.Equal(Before, Assert.Single(await CheckAsync(bay, store)).Restore[CardSettings]);
    }

    [Fact]
    public async Task AMissingBackupFallsBackToTheNewestCopyOnThisPc()
    {
        var newest = Latin1("app_mode=1\r\nhdd_mode=1\r\n");
        using var bay = Card().WithFile(CardSettings + ".part", Sent[..20]);
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning.AddDays(-1));
        KeepCopy(store, CardSettings, newest, Morning);
        Noted(store, CardSettings, Sent);

        var find = Assert.Single(await CheckAsync(bay, store));

        Assert.Equal(newest, find.Restore[CardSettings]);
    }

    [Fact]
    public async Task AFileWithNeitherBackupNorPartIsNoFind()
    {
        // Deleted on the TV since: nothing on the PS2 says a write was cut short, so there is nothing to restore.
        using var bay = Card();
        var store = Store();
        KeepCopy(store, CardSettings, Before, Morning.AddDays(-1));
        Noted(store, CardSettings, Sent);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Empty(store.Pending(Host));
    }

    [Fact]
    public async Task ANoteOfAnotherAddressIsLeftAlone()
    {
        using var bay = Card().WithFile(CardSettings + ".bak", Before);
        var store = Store();
        Noted(store, CardSettings, Sent, OtherAddress);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Empty(await CutShort.CheckAsync(Host, store, CancellationToken.None, bay.Port));
        Assert.Single(store.Pending(OtherAddress));

        // Through its own address it is found.
        Assert.Single(await CheckAsync(bay, store, OtherAddress));
    }

    [Fact]
    public async Task ACardThatIsOutLeavesTheNote()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk();
        var store = Store();
        Noted(store, CardSettings, Sent);

        Assert.Empty(await CheckAsync(bay, store));
        Assert.Single(store.Pending(Host));
    }

    [Fact]
    public async Task NoNoteMeansNoConnection()
    {
        using var bay = Card().WithFile(CardSettings + ".bak", Before);

        Assert.Empty(await CutShort.CheckAsync(Host, Store(), CancellationToken.None, bay.Port));
        Assert.Empty(bay.Commands);
    }

    [Fact]
    public async Task TheFindReadsAsP12()
    {
        var sent = Latin1(MenuText("Open PS2 Loader|" + OplItem, "Browser|mc?:/BOOT/BOOT.ELF"));
        using var bay = Card().WithFile(CardSettings + ".bak", Before)
            .WithLauncher("fmcb", FreeHdBootCnf, sent[..30])
            .WithFile(FreeHdBootCnf + ".bak", Latin1(MenuText("Open PS2 Loader|" + OplItem)));
        var store = Store();
        Noted(store, CardSettings, Sent);
        Noted(store, FreeHdBootCnf, sent, minutes: 1);

        var finds = await CutShort.CheckAsync(Host, store, CancellationToken.None, bay.Port);

        // Oldest first: the page shows the next once the first is restored.
        Assert.Equal(
            [
                ("OPL's settings on memory card 1 weren't saved whole", "The PS2 went off or the card came out while they were saved.", "Restore memory card 1's settings…"),
                ("Free HDBoot's menu on the hard disk wasn't saved whole", "The PS2 went off or the card came out while they were saved.", "Restore Free HDBoot's menu…"),
            ],
            finds.Select(find => (find.Headline, find.Detail, find.Button)));
    }
}
