using System.Security.Cryptography;
using System.Text;
using Loadout.Persistence;

namespace Loadout.Setup;

public sealed class SetupCopiesTests : IDisposable
{
    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    // 27 Nov 2026 10:42:05 by this PC's clock.
    private static readonly DateTimeOffset Morning = new(new DateTime(2026, 11, 27, 10, 42, 5, DateTimeKind.Local));

    private static readonly byte[] Before = Encoding.Latin1.GetBytes("Settings before the save\r\n");

    private static readonly byte[] After = Encoding.Latin1.GetBytes("Settings after the save\r\n");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-setup-copies-").FullName;

    private string Copies => Path.Combine(_root, "Settings");

    public void Dispose() => TempDirectory.Delete(_root);

    // A store opened anew each time, as Loadout opens it on each run.
    private SetupCopyStore Store() => new(Path.Combine(_root, "data", "loadout.sqlite"));

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    [Fact]
    public void ACopyGoesUnderItsSavesDateAndThePs2sPlace()
    {
        var copy = SetupCopies.Keep(Store(), SetupCopies.SaveFolder(Copies, Morning), CardSettings, Before, Morning, consoleKey: null);

        var file = Path.Combine(Copies, "2026-11-27 10.42.05", "Memory card 1", "OPL", "conf_opl.cfg");
        Assert.Equal(Before, File.ReadAllBytes(file));
        Assert.Equal(new SetupCopy("2026-11-27 10.42.05", CardSettings, Morning, Before.Length, Sha256(Before), file), copy);
        Assert.Equal([copy], Store().For(CardSettings));
    }

    [Theory]
    [InlineData("mc0:/OPL/conf_opl.cfg", @"Memory card 1\OPL\conf_opl.cfg")]
    [InlineData("mc1:/SYS-CONF/FREEMCB.CNF", @"Memory card 2\SYS-CONF\FREEMCB.CNF")]
    [InlineData("mass0:/conf_opl.cfg", @"USB stick\conf_opl.cfg")]
    [InlineData("hdd0:__sysconf/FMCB/FREEHDB.CNF", @"__sysconf\FMCB\FREEHDB.CNF")]
    [InlineData("hdd0:+OPL/conf_opl.cfg", @"+OPL\conf_opl.cfg")]
    public void RelativePathNamesEachPlace(string ps2Path, string relative)
    {
        Assert.Equal(relative, SetupCopies.RelativePath(ps2Path));
    }

    [Theory]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("mc2:/OPL/conf_opl.cfg")]
    [InlineData("mc0:/")]
    [InlineData("mass0:/OPL/../../conf_opl.cfg")]
    [InlineData("mc0:/OPL./conf_opl.cfg")]
    [InlineData("mc0:/OPL/conf_opl.cfg ")]
    [InlineData("mc1:/.. /conf_opl.cfg")]
    [InlineData("mc1:/.../conf_opl.cfg")]
    public void RelativePathRefusesWhatIsNoFileOnThePs2(string ps2Path)
    {
        Assert.Throws<ArgumentException>(() => SetupCopies.RelativePath(ps2Path));
    }

    [Fact]
    public void TwoSavesInOneSecondGetTwoFolders()
    {
        var store = Store();
        var first = SetupCopies.SaveFolder(Copies, Morning);
        var kept = SetupCopies.Keep(store, first, CardSettings, Before, Morning, consoleKey: null);

        // The same second as the clock gives it in UTC: still named by this PC's time.
        var second = SetupCopies.SaveFolder(Copies, Morning.ToUniversalTime());
        SetupCopies.Keep(store, second, CardSettings, After, Morning, consoleKey: null);
        var third = SetupCopies.SaveFolder(Copies, Morning);

        Assert.Equal(Path.Combine(Copies, "2026-11-27 10.42.05"), first);
        Assert.Equal(Path.Combine(Copies, "2026-11-27 10.42.05 (2)"), second);
        Assert.Equal(Path.Combine(Copies, "2026-11-27 10.42.05 (3)"), third);
        Assert.True(Directory.Exists(third));
        Assert.Equal(Before, File.ReadAllBytes(kept.File));
        Assert.Equal(After, File.ReadAllBytes(Path.Combine(second, "Memory card 1", "OPL", "conf_opl.cfg")));
        // The later of two copies with the same time is listed first.
        Assert.Equal(["2026-11-27 10.42.05 (2)", "2026-11-27 10.42.05"], store.For(CardSettings).Select(copy => copy.SaveId));
    }

    [Fact]
    public void ACopyIsNeverWrittenOverAnother()
    {
        var store = Store();
        var folder = SetupCopies.SaveFolder(Copies, Morning);
        var kept = SetupCopies.Keep(store, folder, CardSettings, Before, Morning, consoleKey: null);

        Assert.ThrowsAny<IOException>(() => SetupCopies.Keep(store, folder, CardSettings, After, Morning.AddSeconds(1), consoleKey: null));

        Assert.Equal(Before, File.ReadAllBytes(kept.File));
        Assert.Equal([kept], store.For(CardSettings));
    }

    [Fact]
    public void ACopyThatWasEditedOrDeletedIsNotRestorable()
    {
        var store = Store();
        SetupCopy KeepAt(int minutes) =>
            SetupCopies.Keep(store, SetupCopies.SaveFolder(Copies, Morning.AddMinutes(minutes)), CardSettings, Before, Morning.AddMinutes(minutes), consoleKey: null);
        var oldest = KeepAt(0);
        var edited = KeepAt(1);
        var deleted = KeepAt(2);
        var newest = KeepAt(3);

        // One byte changed keeps the size: only the SHA-256 tells.
        var bytes = File.ReadAllBytes(edited.File);
        bytes[0] ^= 1;
        File.WriteAllBytes(edited.File, bytes);
        File.Delete(deleted.File);

        Assert.Equal([newest, oldest], SetupCopies.Restorable(store, CardSettings, null));
        Assert.Equal([newest, deleted, edited, oldest], store.For(CardSettings));
    }

    [Fact]
    public void ACopyKeepsThePs2sConsoleKeyAndOnlyTheSamePs2sAreRestorableForIt()
    {
        const string ThisPs2 = "2125b2c332b1113aae9bfc5e9f7e3b4c91d828cb942c2df1eeb02502eccae9e9";
        var otherPs2 = new string('f', 64);
        var store = Store();
        SetupCopy KeepAt(int minutes, string? key) =>
            SetupCopies.Keep(store, SetupCopies.SaveFolder(Copies, Morning.AddMinutes(minutes)), CardSettings, Before, Morning.AddMinutes(minutes), key);
        var keyless = KeepAt(0, null);
        var mine = KeepAt(1, ThisPs2);
        var other = KeepAt(2, otherPs2);

        Assert.Equal((ThisPs2, otherPs2, (string?)null), (mine.ConsoleKey, other.ConsoleKey, keyless.ConsoleKey));
        Assert.Equal([other, mine, keyless], Store().For(CardSettings));

        // A PS2 is offered its own and those made before Loadout kept the key.
        Assert.Equal([mine, keyless], SetupCopies.Restorable(store, CardSettings, ThisPs2));
        Assert.Equal([other, keyless], SetupCopies.Restorable(store, CardSettings, otherPs2));

        // A PS2 whose Loadout Bay gives no console ID can't tell its copies from another's: every copy counts as its own.
        Assert.Equal([other, mine, keyless], SetupCopies.Restorable(store, CardSettings, null));
    }

    [Fact]
    public void ACopyThatCantBeWrittenLeavesNoRecord()
    {
        var store = Store();
        var folder = SetupCopies.SaveFolder(Copies, Morning);
        // A file where the card's folder should be.
        File.WriteAllBytes(Path.Combine(folder, "Memory card 1"), []);

        Assert.ThrowsAny<IOException>(() => SetupCopies.Keep(store, folder, CardSettings, Before, Morning, consoleKey: null));

        Assert.Empty(store.For(CardSettings));
        Assert.Empty(store.OfSave("2026-11-27 10.42.05"));
    }

    [Fact]
    public void TheCopiesGoInTheUsersDocumentsWhereverWindowsKeepsThem()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);

        // The part of the files backups folder that is theirs, wherever that folder is.
        Assert.Equal(Path.Combine(documents, "PS2 Files", "Settings"), SetupCopies.RootIn(AppSettings.Defaults.FilesFolderOrDefault()));
        Assert.Equal(@"D:\PS2 Files\Settings", SetupCopies.RootIn(@"D:\PS2 Files"));
    }
}
