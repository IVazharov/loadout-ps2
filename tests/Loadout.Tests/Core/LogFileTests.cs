using System.Text.RegularExpressions;
using Loadout.Bay;
using Loadout.Drives;
using Loadout.Files;

namespace Loadout.Core;

/// <summary>
/// The Logs page as a file: what a helper needs is in it, and nothing private is, whichever line it stood in.
/// </summary>
public sealed class LogFileTests
{
    private const string RawConsoleId = "0123456789ABCDEF";
    private const string ConsoleKey = "9F2C4A6B8D0E1F3A5C7B9D1E2F4A6C8B0D1E3F5A7B9C2D4E6F8A0B1C3D5E7F92";

    private static readonly PcNames Marta = new("marta", @"C:\Users\marta", @"C:\Users\marta\Documents", "LIVING-ROOM");

    private static LoggedLine At(string time, string text) =>
        new(new DateTimeOffset(DateTime.ParseExact("2026-12-25 " + time, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(2)), text);

    private static string Whole(IReadOnlyList<LoggedLine> newestFirst, IReadOnlyList<string>? errors = null, string? bay = "0.12.0", PcNames? names = null) =>
        LogFile.Text(new LogAbout("0.12.0", bay, new Version(10, 0, 26300, 0), At("14:05:41", "").At), newestFirst, errors ?? [], errors?.Count ?? 0, names ?? Marta);

    [Fact]
    public void TheFileSaysWhatRanThenEachLineWithItsTimeOldestFirstThenTheErrorsOfThisStart()
    {
        var text = Whole([At("13:59:40", "Added 3 images."), At("13:58:02", "14 games on the PS2, 612.4 of 931.5 GB free.")]);

        Assert.Equal(
            """
            Loadout 0.12.0, Loadout Bay 0.12.0, Windows 11 (26300)
            Saved 25 Dec 2026, 14:05. Times are this PC's.

            13:58:02  14 games on the PS2, 612.4 of 931.5 GB free.
            13:59:40  Added 3 images.

            Unexpected errors since Loadout started: none

            """.ReplaceLineEndings(),
            text);
        Assert.Equal("Loadout log 2026-12-25 14.05.txt", LogFile.Name(At("14:05:41", "").At));
    }

    [Fact]
    public void APs2ThatNeverAnsweredAndAnOlderWindowsAreSaid()
    {
        Assert.StartsWith("Loadout 0.12.0, Loadout Bay not connected yet, Windows 11 (26300)", Whole([At("13:58:02", "x")], bay: null), StringComparison.Ordinal);
        Assert.Equal("Windows 10 (19045)", LogFile.Windows(new Version(10, 0, 19045)));
        Assert.Equal("Windows 11 (22000)", LogFile.Windows(new Version(10, 0, 22000)));
    }

    [Fact]
    public void ALogOfMoreThanOneDaySaysTheDays()
    {
        // Loadout stays open over night while a pile of games installs.
        var before = At("23:59:58", "Installed Gran Turismo 4.") with { At = At("23:59:58", "").At.AddDays(-1) };

        Assert.Contains(
            """

            24 Dec 2026
            23:59:58  Installed Gran Turismo 4.

            25 Dec 2026
            00:06:11  Installed Okami.

            """.ReplaceLineEndings(),
            Whole([At("00:06:11", "Installed Okami."), before]),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheErrorsStandWholeAtTheEndAndSayWhenOlderOnesAreLeftOut()
    {
        var error = "2026-12-25 13:59:41 +02:00 Files tab\r\nSystem.IO.IOException: The file 'C:\\Users\\marta\\Desktop\\GT4.iso' is in use.\r\n   at Loadout.Files.Copy()\r\n\r\n";
        var names = LogFile.Text(new LogAbout("0.12.0", null, new Version(10, 0, 26300), At("14:05:41", "").At), [At("13:58:02", "x")], [error], 37, Marta);

        Assert.EndsWith(
            """
            Unexpected errors since Loadout started: 37, here the newest

            2026-12-25 13:59:41 +02:00 Files tab
            System.IO.IOException: The file '%USERPROFILE%\Desktop\GT4.iso' is in use.
               at Loadout.Files.Copy()

            """.ReplaceLineEndings(),
            names,
            StringComparison.Ordinal);
        Assert.Contains("Unexpected errors since Loadout started: 1" + Environment.NewLine, Whole([At("13:58:02", "x")], [error]), StringComparison.Ordinal);
    }

    /// <summary>What may stand in a line about this PC and its owner, and the line as it leaves the PC.</summary>
    public static TheoryData<string, string> Private => new()
    {
        // The user's folders, however they are written.
        { @"Disc backups are kept in C:\Users\marta\Documents\PS2 Backups.", @"Disc backups are kept in Documents\PS2 Backups." },
        { @"Saves backups are kept in c:\users\MARTA\documents.", "Saves backups are kept in Documents." },
        { @"Left out C:\Users\marta\Downloads\Playstation 2\Okami.iso: it is already in the queue.", @"Left out %USERPROFILE%\Downloads\Playstation 2\Okami.iso: it is already in the queue." },
        { @"C:\Users\marta", "%USERPROFILE%" },
        { "file:///C:/Users/marta/Downloads/a.zip", "file:///%USERPROFILE%/Downloads/a.zip" },
        { @"Could not open 'C:\\Users\\marta\\Downloads\\a.iso'.", @"Could not open '%USERPROFILE%\\Downloads\\a.iso'." },
        { @"\\?\C:\Users\marta\Documents\a.iso", @"\\?\Documents\a.iso" },

        // Somebody else's folder on this PC, a short name, and a text cut in the middle of it.
        { @"D:\Users\jonas.berg\Games\Okami.iso", @"D:\Users\…\Games\Okami.iso" },
        { @"C:\Users\MARTAB~1\AppData\Local\Temp\x.cue", @"C:\Users\…\AppData\Local\Temp\x.cue" },
        { @"C:\Users\mar", @"C:\Users\…" },
        { @"C:\Users\Public\Games\Okami.iso", @"C:\Users\Public\Games\Okami.iso" },

        // Where a work account keeps the desktop.
        { @"C:\Users\marta\OneDrive - Contoso Ltd\Desktop\a.iso", @"%USERPROFILE%\OneDrive - …\Desktop\a.iso" },

        // A folder beside the user's Documents isn't Documents.
        { @"C:\Users\marta\Documents2\a.iso", @"%USERPROFILE%\Documents2\a.iso" },

        // Computers on the network, by whatever name.
        { @"Found no iso, bin, cue or chd file in \\LIVING-ROOM\games.", @"Found no iso, bin, cue or chd file in \\…\games." },
        { @"'\\nas-of-marta.fritz.box\ps2\Okami.iso' is gone.", @"'\\…\ps2\Okami.iso' is gone." },
        { @"\\192.168.1.20\ps2\a.iso", @"\\…\ps2\a.iso" },
        { @"\\?\UNC\nas\ps2\a.iso", @"\\?\UNC\…\ps2\a.iso" },
        { @"\\.\PhysicalDrive3 is in use.", @"\\.\PhysicalDrive3 is in use." },

        // The names anywhere else.
        { @"Saved the report as E:\Marta\Okami.txt.", @"Saved the report as E:\…\Okami.txt." },
        { @"D:\marta_backup\Okami.iso", @"D:\…_backup\Okami.iso" },
        { "The drive MARTA (E:) was ejected.", "The drive … (E:) was ejected." },
        { "Access is denied: LIVING-ROOM.", "Access is denied: …." },
        { "Martagon and Smarta stay.", "Martagon and Smarta stay." },

        // The console, by its ID, its key here and its network adapter's address.
        { "launcher=fhdb console_id=" + RawConsoleId + " bay=1", "launcher=fhdb console_id=… bay=1" },
        { "The PS2 " + RawConsoleId + " answered.", "The PS2 … answered." },
        { "Backups of " + ConsoleKey + " moved.", "Backups of … moved." },
        { "Backups of " + ConsoleKey.ToLowerInvariant() + " moved.", "Backups of … moved." },
        { "The adapter 00:04:1F:82:3A:C1 answers.", "The adapter … answers." },
        { "The adapter 00-04-1f-82-3a-c1 answers.", "The adapter … answers." },

        // The PS2's address is what half of all questions are about, and says nothing outside the house. An address the world can reach does.
        { "PS2 address set to 192.168.1.50.", "PS2 address set to 192.168.1.50." },
        { "Nothing answered at 10.0.0.7:9876.", "Nothing answered at 10.0.0.7:9876." },
        { "The search looked at 172.16.0.1 to 172.16.0.254 and 169.254.7.7.", "The search looked at 172.16.0.1 to 172.16.0.254 and 169.254.7.7." },
        { "The search looked at 84.15.201.7 and 172.32.0.1.", "The search looked at … and …." },
        { "Loadout Bay 0.12.0.1 and OPL v1.2.0.5 answered.", "Loadout Bay 0.12.0.1 and OPL v1.2.0.5 answered." },

        // What a helper needs.
        { @"Installed Ratchet & Clank (SCES_509.16) from F:\PS2\Ratchet.iso.", @"Installed Ratchet & Clank (SCES_509.16) from F:\PS2\Ratchet.iso." },
        { "Loadout couldn't read hdd0:+OPL:pfs:/VMC/SLUS_200.02_0.bin.", "Loadout couldn't read hdd0:+OPL:pfs:/VMC/SLUS_200.02_0.bin." },
        { "https://github.com/ps2homebrew/Open-PS2-Loader", "https://github.com/ps2homebrew/Open-PS2-Loader" },
    };

    [Theory]
    [MemberData(nameof(Private))]
    public void ALineLeavesThePcWithoutWhatIsPrivate(string line, string cleaned) => Assert.Equal(cleaned, LogFile.Clean(line, Marta));

    [Fact]
    public void NothingPrivateIsInTheWholeTextWhereverItStood()
    {
        string[] planted = ["marta", "living-room", "jonas", "contoso", "nas-of", "0123456789abcdef", ConsoleKey.ToLowerInvariant(), "00:04:1f", "84.15.201.7"];
        var lines = Private.Select(row => (string)row[0]).ToList();
        lines.RemoveAll(line => line.Contains("Martagon", StringComparison.Ordinal));
        var newestFirst = lines.Select((line, i) => At("13:00:" + (i % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture), line)).ToList();

        // In the lines and in the errors, which are written as Windows and .NET say them.
        foreach (var text in new[] { Whole(newestFirst, [string.Join("\r\n", lines)]), LogFile.Lines(newestFirst, Marta) })
        {
            Assert.All(planted, one => Assert.DoesNotContain(one, text, StringComparison.OrdinalIgnoreCase));
            Assert.Contains("192.168.1.50", text, StringComparison.Ordinal);
            Assert.Contains(@"F:\PS2\Ratchet.iso", text, StringComparison.Ordinal);
        }
    }

    // The lines of a stick for Loadout Bay, of the folder of the files backups, and of what a delete or removal copied there first.
    [Fact]
    public void TheLinesOfSticksPartitionsAndCopiesHoldNoNameEither()
    {
        static DriveTarget Stick(string label) => new(@"E:\", label, "FAT32", 8L << 30, 1L << 30, 0x5A3C1E07, DriveKind.Usb);
        string Left(string line) => LogFile.Clean(line, Marta);

        Assert.Equal("Loadout Bay wasn't copied to …'s stick (E:): it is write-protected.", Left(BayStickTexts.LogLine(Stick("Marta's stick"), new BayStickResult(BayStickOutcome.WriteProtected))));
        Assert.Equal("The copy of Loadout Bay to KINGSTON (E:) was cancelled.", Left(BayStickTexts.LogLine(Stick("KINGSTON"), new BayStickResult(BayStickOutcome.Cancelled))));
        Assert.Equal(
            @"Files backups are kept in D:\…\PS2 Files. Older copies stay in Documents\PS2 Files.",
            Left(@"Files backups are kept in D:\Marta\PS2 Files. Older copies stay in C:\Users\marta\Documents\PS2 Files."));
        Assert.Equal(
            @"Removed SMS. Its files are on this PC first, in %USERPROFILE%\PS2\Deleted\2026-12-25 14.05.",
            Left("Removed SMS. Its files are on this PC first, in " + FilesTexts.Shown(@"C:\Users\marta\PS2\Deleted\2026-12-25 14.05") + "."));

        // The one OPL left, with its copy in the user's folders or on another drive: the news are what the log gets.
        foreach (var (folder, shown) in new[] { (@"C:\Users\marta\Documents\PS2 Files\Deleted\2026-12-25 14.05", @"Documents\PS2 Files\Deleted\2026-12-25 14.05"), (@"D:\Marta\Deleted\2026-12-25 14.05", @"D:\…\Deleted\2026-12-25 14.05") })
        {
            Assert.Equal("Its files are on this PC, in " + shown + ".", Left(FilesTexts.OldOplRemoved(folder, string.Empty).Detail));
        }

        // The partitions and folders on the PS2 stay, as a question about a move of OPL's is about them.
        const string Partitions = "OPL's partition is +OPL2 now, and +OPL is kept. hdd0:__common:pfs:/OPL/conf_hdd.cfg names it.";
        Assert.Equal(Partitions, Left(Partitions));
    }

    [Fact]
    public void ThePcsOwnNamesNeverTakeTheLogsWordsAway()
    {
        // Documents at a drive's root, a PC named PC, a user named PS2 and one of a single letter: the lines can still be read.
        var names = new PcNames("PS2", @"C:\Users\PS2", @"D:\", "PC");
        Assert.Equal(@"D:\Games\a.iso went to the PS2 from this PC.", LogFile.Clean(@"D:\Games\a.iso went to the PS2 from this PC.", names));
        Assert.Equal(@"%USERPROFILE%\a.iso", LogFile.Clean(@"C:\Users\PS2\a.iso", names));
        Assert.Equal("Installed a game.", LogFile.Clean("Installed a game.", new PcNames("a", @"C:\Users\a", "", "")));

        // And Documents that Windows keeps elsewhere, on a server too.
        Assert.Equal(@"Documents\PS2 Saves\x", LogFile.Clean(@"E:\Marta's\Docs\PS2 Saves\x", new PcNames("marta", @"C:\Users\marta", @"E:\Marta's\Docs\", "")));
        Assert.Equal(@"Documents\PS2 Saves\x", LogFile.Clean(@"\\server\users\marta\Docs\PS2 Saves\x", new PcNames("marta", @"C:\Users\marta", @"\\server\users\marta\Docs", "")));
    }

    [Fact]
    public void TheProfilesFolderNameCountsAsTheUsersNameWhereWindowsNamedItOtherwise()
    {
        // A Microsoft account "Marta Berg" gets the folder "marta" or "berg.": both names are hers.
        var names = new PcNames("Marta Berg", @"C:\Users\mberg", @"C:\Users\mberg\Documents", "");
        Assert.Equal(@"E:\…\a.iso and E:\…\b.iso", LogFile.Clean(@"E:\Marta Berg\a.iso and E:\mberg\b.iso", names));
    }

    [Fact]
    public void ThisPcsNamesAreRead()
    {
        var here = PcNames.Here();
        Assert.Equal(Environment.UserName, here.UserName);
        Assert.Equal(Environment.MachineName, here.ComputerName);
        Assert.Equal(Loadout.Persistence.UserFolders.Documents, here.Documents);
        Assert.Equal("%USERPROFILE%", LogFile.Clean(here.UserFolder, here with { UserName = "" }));
    }

    [Fact]
    public void AnEntryNotesItsTimeAsItIsMade()
    {
        var clock = new Loadout.Cards.StillClock(new DateTimeOffset(2026, 12, 25, 11, 58, 2, TimeSpan.Zero));
        var log = new OperationLog(clock);
        var told = new List<LoggedLine>();
        log.Added += told.Add;
        log.Add("First.");
        clock.Now = clock.Now.AddMinutes(3);
        log.AddOnce("Second.");

        Assert.Equal(["Second.", "First."], log.Recent);
        Assert.Equal(["Second.", "First."], log.Entries.Select(entry => entry.Text));
        Assert.Equal(TimeSpan.FromMinutes(3), log.Entries[0].At - log.Entries[1].At);
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 11, 58, 2, TimeSpan.Zero), log.Entries[1].At);
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(log.Entries[1].At), log.Entries[1].At.Offset);
        Assert.Equal(log.Entries.Reverse(), told);
    }

    [Fact]
    public void ThePageGivesTheTextOnlyCleaned()
    {
        // Its buttons, Ctrl+S and Ctrl+C: none hands on a line as the page shows it.
        var views = Path.Combine(Repository, "src", "Loadout.App", "Views");
        var page = File.ReadAllText(Path.Combine(views, "MainWindow.xaml"));
        Assert.Matches("Content=\"\\{x:Static core:LogFile.SaveButton\\}\"\\s+ToolTip=\"\\{x:Static core:LogFile.SaveTip\\}\"\\s+IsEnabled=\"\\{Binding CanSave\\}\"\\s+Command=\"\\{Binding SaveCommand\\}\"", page);
        Assert.Matches("ToolTip=\"\\{x:Static core:LogFile.CopyTip\\}\"\\s+IsEnabled=\"\\{Binding CanSave\\}\"\\s+Click=\"CopyAllLogs_OnClick\"", page);
        var window = File.ReadAllText(Path.Combine(views, "MainWindow.xaml.cs"));
        Assert.Matches(@"case Key\.S when ctrl && page is LogsViewModel \{ CanSave: true \} logs:\s+logs\.SaveCommand\.Execute\(null\);", window);
        Assert.Contains("Copy(model.Logs.CopyAll());", window, StringComparison.Ordinal);
        Assert.Contains("Copy(LogsViewModel.Copy(list.Items.Cast<LogEntry>()", window, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(window, @"Clipboard\.SetText\("));
    }

    // The folder with the solution, above the tests' own.
    private static string Repository
    {
        get
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
            {
                root = root.Parent;
            }

            return root.FullName;
        }
    }

    [Fact]
    public void NoLineOfTheLogIsMadeFromTheConsolesId()
    {
        // The console's ID is hashed as it is read, and neither it nor that key is ever for the log.
        var calls = Directory.EnumerateFiles(Path.Combine(Repository, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"[lL]og\??\.Add(?:Once)?\((?:[^;""]|""[^""\r\n]*"")*;").Select(call => (File: Path.GetFileName(file), Call: call.Value)))
            .ToList();

        Assert.InRange(calls.Count, 200, 2000);
        Assert.DoesNotContain(calls, call => call.Call.Contains("ConsoleKey", StringComparison.OrdinalIgnoreCase) || call.Call.Contains("console_id", StringComparison.OrdinalIgnoreCase));
    }
}
