using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Setup;

/// <summary>
/// PS2s for the PS2 Setup tests: a <see cref="FakeLoadoutBay"/> filled as people's PS2s are, read as the page reads it,
/// and snapshots built by hand. The fill helpers change the fake they are given and return it, so they chain.
/// </summary>
internal static class SetupScenes
{
    /// <summary>Free HDBoot's settings file on the hard disk.</summary>
    public const string FreeHdBootCnf = "hdd0:__sysconf/FMCB/FREEHDB.CNF";

    /// <summary>OPL's <c>APPS</c> folder in its partition <c>+OPL</c>.</summary>
    public const string Apps = "hdd0:+OPL/APPS";

    /// <summary>CONSOLE_INFO's text for a hard disk with OPL's partition <c>+OPL</c> and no launcher.</summary>
    public const string PlusOplInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n";

    /// <summary>The address the snapshots name; the fake's port is its own.</summary>
    public const string Host = "127.0.0.1";

    /// <summary>A file of <c>ps2/tests/fixtures</c>, byte for byte (SOURCES.txt there says where each comes from).</summary>
    public static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Setup", "LauncherFixtures", name));

    /// <summary>A file of <c>tests/Loadout.Tests/Setup/SetupFixtures</c>, byte for byte (SOURCES.txt there says where each comes from).</summary>
    public static byte[] SetupFixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Setup", "SetupFixtures", name));

    /// <summary>Text as the PS2's files hold it: Latin-1.</summary>
    public static byte[] Latin1(string text) => Encoding.Latin1.GetBytes(text);

    /// <summary>The fake's hard disk with OPL's partition, <c>+OPL</c> or another such as <c>__common</c>, as CONSOLE_INFO tells it.</summary>
    public static FakeLoadoutBay WithHardDisk(this FakeLoadoutBay bay, string partition = "+OPL")
    {
        bay.ConsoleInfo = WithInfo(bay.ConsoleInfo, "opl_partition", partition);
        bay.PathFolders.Add("hdd0:" + partition);
        return bay;
    }

    /// <summary>A slim: no hard disk, so CONSOLE_INFO names no OPL partition, and nothing on any device yet.</summary>
    public static FakeLoadoutBay Slim()
    {
        var bay = new FakeLoadoutBay();
        bay.ConsoleInfo = WithInfo(WithInfo(bay.ConsoleInfo, "opl_partition", string.Empty), "opl_free", "0");
        return bay;
    }

    /// <summary>A memory card in slot 1 or 2, with OPL's folder on it or without; a card no helper puts in isn't there.</summary>
    public static FakeLoadoutBay WithCard(this FakeLoadoutBay bay, int slot, bool oplFolder = false)
    {
        var device = slot == 1 ? "mc0:" : "mc1:";
        bay.PathFolders.Add(device);
        if (oplFolder)
        {
            bay.PathFolders.Add(device + "/OPL");
        }

        return bay;
    }

    /// <summary>A USB stick in the PS2; a stick no helper puts in isn't there.</summary>
    public static FakeLoadoutBay WithStick(this FakeLoadoutBay bay)
    {
        bay.PathFolders.Add("mass0:");
        return bay;
    }

    /// <summary>A file at a path, with its folders and its device (a card or the stick then is in the PS2).</summary>
    public static FakeLoadoutBay WithFile(this FakeLoadoutBay bay, string path, byte[] content)
    {
        bay.PathFiles[path] = content;
        for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            bay.PathFolders.Add(path[..slash]);
        }

        return bay;
    }

    /// <summary>A launcher's settings file: the file, and its <c>launcher=</c> line in CONSOLE_INFO.</summary>
    public static FakeLoadoutBay WithLauncher(this FakeLoadoutBay bay, string kind, string path, byte[] content)
    {
        bay.ConsoleInfo += "launcher=" + kind + "|" + path + "\n";
        return bay.WithFile(path, content);
    }

    /// <summary>
    /// Free HDBoot's FREEHDB.CNF (FREEHDB-1966.CNF) in <c>__sysconf/FMCB</c>, whose menu
    /// starts the OPL in <c>+OPL/APPS/OPL</c> and HDLGameInstaller (neither with a title.cfg) and wLaunchELF from the
    /// stick; Loadout Bay in OPL's Apps tab, started from there. No card or stick: tests put them in.
    /// </summary>
    public static FakeLoadoutBay OwnersFreeHdBoot()
    {
        var bay = new FakeLoadoutBay
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=1\nopl_partition=+OPL\nopl_free=2831155\napa_jail=0\nconfig_unparsed=0\n"
                + "bay=" + Apps + "/Loadout-Bay/loadout-bay.elf\n"
                + "launch=" + Apps + "/OPL/OPNPS2LD.ELF\nlaunch=" + Apps + "/HDLGameInstaller/HDLGameInstaller.elf\nlaunch=mass0:/WLE_ISR.ELF\n"
                + "launch_by=" + FreeHdBootCnf + "|" + Apps + "/OPL/OPNPS2LD.ELF\n"
                + "launch_by=" + FreeHdBootCnf + "|" + Apps + "/HDLGameInstaller/HDLGameInstaller.elf\n"
                + "launch_by=" + FreeHdBootCnf + "|mass0:/WLE_ISR.ELF\n",
        };
        bay.WithHardDisk()
            .WithLauncher("fmcb", FreeHdBootCnf, Fixture("FREEHDB-1966.CNF"))
            .WithFile(Apps + "/OPL/OPNPS2LD.ELF", AppFixtures.Elf(6000, 70))
            .WithFile(Apps + "/HDLGameInstaller/HDLGameInstaller.elf", AppFixtures.Elf(5000, 71))
            .WithFile(Apps + "/Loadout-Bay/title.cfg", Latin1("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"))
            .WithFile(Apps + "/Loadout-Bay/loadout-bay.elf", AppFixtures.Elf(3000, 72));
        return bay;
    }

    /// <summary>Reads the fake's PS2 as PS2 Setup does, on a connection of its own.</summary>
    public static async Task<SetupSnapshot> ReadAsync(FakeLoadoutBay bay, LoaderFileStore hashes)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await SetupReader.ReadAsync(client, Host, hashes, CancellationToken.None);
    }

    /// <summary>A file there, with this text as Latin-1, and whether its backup is beside it.</summary>
    public static SetupFile FileOf(string path, string text, bool hasBak = false) => new(path, Latin1(text), hasBak, false, null);

    /// <summary>
    /// A snapshot built by hand: CONSOLE_INFO's text (by default a hard disk with <c>+OPL</c>), no apps, and these files.
    /// A card or the stick is in when a file is on it, and a card's OPL folder is there when a file in it is, its backup or
    /// its <c>.part</c>; <c>with</c> sets them otherwise.
    /// </summary>
    public static SetupSnapshot Snapshot(string consoleInfo, params SetupFile[] files)
    {
        bool On(string device) => files.Any(file => file.Path.StartsWith(device, StringComparison.OrdinalIgnoreCase));
        bool InOpl(string device) => files.Any(file => file.Path.StartsWith(device + "/OPL/", StringComparison.OrdinalIgnoreCase)
            && (file.Content is not null || file.HasBak || file.HasPart));
        return new SetupSnapshot(
            Host,
            SetupReader.MinBayVersion,
            BayConsoleInfo.Parse(consoleInfo),
            [],
            On("mc0:"),
            On("mc1:"),
            InOpl("mc0:"),
            InOpl("mc1:"),
            On("mass0:"),
            files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase));
    }

    /// <inheritdoc cref="Snapshot(string, SetupFile[])"/>
    public static SetupSnapshot Snapshot(params SetupFile[] files) => Snapshot(PlusOplInfo, files);

    /// <summary>
    /// What CARD_INFO says of the two slots, for a snapshot's <see cref="SetupSnapshot.CardSlots"/> (<c>with</c>) or the
    /// fake's answer: each slot's kind, and a formatted card's free KB.
    /// </summary>
    public static IReadOnlyList<BayCardSlot> Slots(BayCardKind card1, BayCardKind card2, int freeKb1 = 0, int freeKb2 = 0) =>
        [new BayCardSlot(card1, freeKb1, 0, Swapped: false), new BayCardSlot(card2, freeKb2, 0, Swapped: false)];

    /// <summary>
    /// CONSOLE_INFO's text for a hard disk with <c>+OPL</c>, whether the PS2 starts from it ("1", "0", "unknown"), and
    /// these launchers' files ("fmcb|mc0:/SYS-CONF/FREEMCB.CNF").
    /// </summary>
    public static string LaunchersInfo(string hardDiskBoot, params string[] launchers) =>
        "romver=0160EC20020319\nhdd_boot=" + hardDiskBoot + "\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n"
        + string.Concat(launchers.Select(launcher => "launcher=" + launcher + "\n"));

    /// <summary>A FreeMcBoot-family file with its menu on and these items, each "name|path".</summary>
    public static string MenuText(params string[] items) =>
        "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n" + string.Concat(items.Select((item, at) =>
            "name_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[0] + "\r\npath1_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[1] + "\r\n"));

    /// <summary>
    /// Makes the fake's PS2 have what a way to start Loadout Bay goes by in <paramref name="setup"/>: CONSOLE_INFO's launchers and files, the
    /// settings files as they read there, and the apps, whose files stay where it has them; its console's ID stays.
    /// </summary>
    public static SetupSnapshot Holding(this FakeLoadoutBay bay, SetupSnapshot setup)
    {
        var info = setup.Info;
        bay.ConsoleInfo = LaunchersInfo("1", [.. info.Launchers.Select(launcher => launcher.Kind + "|" + launcher.ConfigPath)])
            + (info.BayPath is { } running ? "bay=" + running + "\n" : string.Empty) + string.Concat(bay.ConsoleInfo.Split('\n').Where(line => line.StartsWith("console_id=", StringComparison.Ordinal)).Select(line => line + "\n"));
        foreach (var file in setup.Files.Values.Where(file => file.Content is not null))
        {
            bay.WithFile(file.Path, file.Content!);
        }

        foreach (var file in setup.Apps.SelectMany(app => app.Files).Where(file => !bay.PathFiles.ContainsKey(file.Path)))
        {
            bay.WithFile(file.Path, new byte[file.Size]);
        }

        return setup;
    }

    /// <summary>Loadout Bay in OPL's APPS on the hard disk, as PsApps reads it: its title.cfg and its file.</summary>
    public static PsApp BayInApps() =>
        new(PsApps.LoadoutBayFolder, "Loadout Bay for PS2", "loadout-bay.elf", 3000, null, null, null, false, true, [])
        {
            Path = Apps + "/" + PsApps.LoadoutBayFolder,
            Files =
            [
                new PsAppFile(Apps + "/" + PsApps.LoadoutBayFolder + "/title.cfg", 45),
                new PsAppFile(Apps + "/" + PsApps.LoadoutBayFolder + "/loadout-bay.elf", 3000),
            ],
        };

    /// <summary>An app in OPL's APPS on the hard disk (<c>+OPL</c>), as PsApps reads it: its folder, title and file, its file there.</summary>
    public static PsApp AppInApps(string folder, string title, string boot) =>
        new(folder, title, boot, 4000, new string('c', 64), null, null, false, false, [])
        {
            Path = Apps + "/" + folder,
            Files = [new PsAppFile(Apps + "/" + folder + "/" + boot, 4000)],
        };

    /// <summary>
    /// An OPL in OPL's APPS (in <c>APPS/OPL</c> unless another folder is given) that Loadout knows by its SHA-256: the
    /// 1.2 beta of the day <paramref name="version"/> names, or OPL 1.1 ("1.1.0").
    /// </summary>
    public static PsApp KnownOpl(KnownApp known, string version, string folder = "OPL") =>
        new(folder, known.Title, "OPNPS2LD.ELF", 6000, new string('b', 64), known, version, false, false, [])
        {
            Path = Apps + "/" + folder,
            Files = [new PsAppFile(Apps + "/" + folder + "/OPNPS2LD.ELF", 6000)],
            KnownBy = AppKnownBy.Hash,
        };

    // CONSOLE_INFO's text with key's line set to value, in place of the line it had.
    private static string WithInfo(string info, string key, string value) =>
        string.Concat(info.Split('\n').Where(line => line.Length > 0 && !line.StartsWith(key + "=", StringComparison.Ordinal)).Select(line => line + "\n"))
        + key + "=" + value + "\n";
}
