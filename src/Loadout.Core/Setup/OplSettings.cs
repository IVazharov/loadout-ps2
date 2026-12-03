using System.Globalization;
using System.Text;

namespace Loadout.Setup;

/// <summary>An OPL device's start mode, as OPL writes it: 0, 1 and 2.</summary>
public enum OplStartMode
{
    /// <summary>OPL hides the device's menu.</summary>
    Off = 0,

    /// <summary>OPL shows the menu, and starts the device when Start Device is chosen.</summary>
    Manual = 1,

    /// <summary>OPL starts the device when it starts.</summary>
    Auto = 2,
}

/// <summary>The menus Default Menu can open on, in OPL's order.</summary>
public enum OplMenu
{
    BdmGames,
    EthGames,
    HddGames,
    Apps,
}

/// <summary>
/// How the OPLs on the PS2 number Default Menu (<see cref="OplSettings.MenuValue"/>): <see cref="New"/> as OPL's master
/// since its merge 90cb644 of 2024-08-15 (Beta-2109; the commit b390bb8 of 2024-08-06 on its branch), <see cref="Old"/>
/// as OPL 1.1 and the builds before it, <see cref="Mixed"/> when OPLs of both or an OPL Loadout doesn't know are there.
/// </summary>
public enum OplNumbering
{
    New,
    Old,
    Mixed,
}

/// <summary>The values of <c>conf_opl.cfg</c> the PS2 Setup page shows, as OPL reads them.</summary>
public sealed record OplValues(
    OplStartMode Bdm,
    bool ILink,
    bool Mx4sio,
    bool BdmHdd,
    OplStartMode Hdd,
    OplStartMode Eth,
    OplStartMode Apps,
    OplMenu DefaultMenu,
    bool RememberLast);

/// <summary>
/// The values of <c>conf_network.cfg</c> the PS2 Setup page shows, as OPL reads them: the PS2's own address (by DHCP, or
/// the four static ones as <c>a.b.c.d</c>) and the PC that shares the games (by its NetBIOS name or its address). Its
/// <see cref="ToString"/> leaves <see cref="Password"/> out, so the SMB password never reaches a log or a message.
/// </summary>
public sealed record OplNetValues(
    bool Dhcp,
    string Ip,
    string Mask,
    string Gateway,
    string Dns,
    bool NetBios,
    string SmbIp,
    string SmbName,
    int Port,
    string Share,
    string User,
    string Password)
{
    // The record's own ToString, with the password left out: only whether there is one.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"Dhcp = {Dhcp}, Ip = {Ip}, Mask = {Mask}, Gateway = {Gateway}, Dns = {Dns}, NetBios = {NetBios}, ");
        builder.Append(CultureInfo.InvariantCulture, $"SmbIp = {SmbIp}, SmbName = {SmbName}, Port = {Port}, Share = {Share}, User = {User}, ");
        builder.Append("Password = ").Append(string.IsNullOrEmpty(Password) ? "(empty)" : "(set)");
        return true;
    }
}

/// <summary>
/// OPL's settings as the PS2 Setup page reads and writes them: OPL's own defaults, the values a file holds as OPL reads
/// them, and the <c>key=value</c> changes (<see cref="OplConfigText.With"/>) or new file (<see cref="OplConfigText.New"/>)
/// that write them. The keys and readings are OPL's, at tag v1.1.0 and commit b3a2199 of
/// ps2homebrew/Open-PS2-Loader, the same in both (<c>src/opl.c</c> _loadConfig, _saveConfig and setDefaults;
/// <c>include/config.h</c>).
/// </summary>
public static class OplSettings
{
    /// <summary>BDM Start Mode (OPL keeps the old name, usb).</summary>
    public const string BdmKey = "usb_mode";

    public const string ILinkKey = "enable_ilink";

    public const string Mx4sioKey = "enable_mx4sio";

    /// <summary>
    /// HDD (GPT/MBR), which OPL's master has only since its merge a626d98 of 2024-12-27 (Beta-2194; the commit 626e5e4 of
    /// 2024-12-15 on its branch).
    /// </summary>
    public const string BdmHddKey = "enable_bdm_hdd";

    public const string HddKey = "hdd_mode";

    public const string EthKey = "eth_mode";

    public const string AppsKey = "app_mode";

    public const string DefaultMenuKey = "default_device";

    public const string RememberLastKey = "remember_last";

    public const string DhcpKey = "ps2_ip_use_dhcp";

    public const string IpKey = "ps2_ip_addr";

    public const string MaskKey = "ps2_netmask";

    public const string GatewayKey = "ps2_gateway";

    public const string DnsKey = "ps2_dns";

    public const string NetBiosKey = "smb_share_use_nbns";

    public const string SmbIpKey = "smb_ip";

    public const string SmbNameKey = "smb_share_nb_addr";

    public const string PortKey = "smb_port";

    public const string ShareKey = "smb_share";

    public const string UserKey = "smb_user";

    /// <summary>The SMB password's key; its value never goes into a log, a question or a status.</summary>
    public const string PasswordKey = "smb_pass";

    // The longest share, user and password OPL keeps (char[32] in opl.c, read by configGetStrCopy), and NetBIOS name
    // (char[17]).
    private const int MaxText = 31;

    private const int MaxName = 16;

    // The buffer configReadLegacyIP reads IPCONFIG.DAT into (char ipconfig[256]).
    private const int IpConfigBytes = 256;

    /// <summary>
    /// OPL's values with no settings file (opl.c setDefaults): every start mode Off, Default Menu Apps, iLink, MX4SIO,
    /// HDD (GPT/MBR) and Remember Last Played Game off.
    /// </summary>
    public static OplValues Defaults { get; } = new(
        OplStartMode.Off, ILink: false, Mx4sio: false, BdmHdd: false, OplStartMode.Off, OplStartMode.Off, OplStartMode.Off, OplMenu.Apps, RememberLast: false);

    /// <summary>
    /// OPL's network values with no <c>conf_network.cfg</c> (opl.c setDefaults): DHCP on, the static address
    /// 192.168.0.10, mask 255.255.255.0, gateway and DNS 192.168.0.1; the PC by its NetBIOS name, none yet, else at
    /// 192.168.0.2, port 445; Share, User and Password empty.
    /// </summary>
    public static OplNetValues NetDefaults { get; } = new(
        Dhcp: true, "192.168.0.10", "255.255.255.0", "192.168.0.1", "192.168.0.1", NetBios: true, "192.168.0.2", string.Empty, 445, string.Empty, string.Empty, string.Empty);

    /// <summary>
    /// The values <paramref name="text"/> holds as OPL reads them, its defaults for a key the file hasn't (and for no
    /// file): a number as C's <c>atoi</c> reads it (spaces before it and anything after it don't count, none is 0); a
    /// start mode Off for 0, Auto for 2 and Manual for any other number, as OPL starts a device for any but 0 and on its
    /// own only for 2 (opl.c initSupport); a switch on for any number but 0; Default Menu by
    /// <see cref="MenuOf"/>.
    /// </summary>
    public static OplValues Read(OplConfigText? text, OplNumbering numbering)
    {
        OplStartMode Mode(string key, OplStartMode fallback) => Number(text, key) switch
        {
            null => fallback,
            0 => OplStartMode.Off,
            2 => OplStartMode.Auto,
            _ => OplStartMode.Manual,
        };

        bool Switch(string key, bool fallback) => Number(text, key) is { } value ? value != 0 : fallback;

        return new OplValues(
            Mode(BdmKey, Defaults.Bdm),
            Switch(ILinkKey, Defaults.ILink),
            Switch(Mx4sioKey, Defaults.Mx4sio),
            Switch(BdmHddKey, Defaults.BdmHdd),
            Mode(HddKey, Defaults.Hdd),
            Mode(EthKey, Defaults.Eth),
            Mode(AppsKey, Defaults.Apps),
            Number(text, DefaultMenuKey) is { } menu ? MenuOf(menu, numbering) : Defaults.DefaultMenu,
            Switch(RememberLastKey, Defaults.RememberLast));
    }

    /// <summary>
    /// The network values <paramref name="text"/> holds as OPL reads them (opl.c _loadConfig), its defaults for a key the
    /// file hasn't (and for no file): an address as <c>sscanf("%d.%d.%d.%d")</c> reads it, each number it reads taking
    /// the place of the default's, written back as <c>a.b.c.d</c>; a switch or the port as <c>atoi</c> reads it; the
    /// share, user and password cut to the 31 characters OPL keeps, the NetBIOS name to 16.
    /// </summary>
    public static OplNetValues ReadNet(OplConfigText? text)
    {
        var defaults = NetDefaults;
        bool Switch(string key, bool fallback) => Number(text, key) is { } value ? value != 0 : fallback;
        string Text(string key, int length) => text?.Get(key) is { } value ? value[..Math.Min(value.Length, length)] : string.Empty;
        string Address(string key, string fallback) => ReadAddress(text?.Get(key), fallback);

        return new OplNetValues(
            Switch(DhcpKey, defaults.Dhcp),
            Address(IpKey, defaults.Ip),
            Address(MaskKey, defaults.Mask),
            Address(GatewayKey, defaults.Gateway),
            Address(DnsKey, defaults.Dns),
            Switch(NetBiosKey, defaults.NetBios),
            Address(SmbIpKey, defaults.SmbIp),
            Text(SmbNameKey, MaxName),
            Number(text, PortKey) ?? defaults.Port,
            Text(ShareKey, MaxText),
            Text(UserKey, MaxText),
            Text(PasswordKey, MaxText));
    }

    /// <summary>
    /// The network values OPL takes from <c>IPCONFIG.DAT</c>, uLaunchELF's and FreeMcBoot's network file, when it reads
    /// no <c>conf_network.cfg</c> (src/config.c configReadLegacyIP, the same at tag v1.1.0 and commit b3a2199): the
    /// PS2's address, mask and gateway as <c>sscanf("%d.%d.%d.%d %d.%d.%d.%d %d.%d.%d.%d")</c> reads them from the
    /// file, each number it reads taking the place of the default's and the reading stopping at the first it can't
    /// read, written back as <c>a.b.c.d</c>; the DNS server the gateway's address, as the file has none; DHCP and the
    /// PC's share OPL's defaults. OPL reads the file into a buffer of 256 bytes as a C string, so only the bytes before
    /// the first NUL, of the first 256, count.
    /// </summary>
    public static OplNetValues ReadIpConfig(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var text = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, IpConfigBytes));
        if (text.IndexOf('\0', StringComparison.Ordinal) is var nul and >= 0)
        {
            text = text[..nul];
        }

        var defaults = NetDefaults;
        var numbers = new[] { defaults.Ip, defaults.Mask, defaults.Gateway }
            .SelectMany(address => address.Split('.').Select(part => int.Parse(part, CultureInfo.InvariantCulture)))
            .ToArray();
        ReadNumbers(text, numbers);
        string Address(int first) => string.Join('.', numbers[first..(first + 4)].Select(part => part.ToString(CultureInfo.InvariantCulture)));
        return defaults with { Ip = Address(0), Mask = Address(4), Gateway = Address(8), Dns = Address(8) };
    }

    /// <summary>
    /// The number Default Menu is written as: BDM Games 0 and Apps 7 for every OPL (OPL 1.1 turns 7 into Apps, as any
    /// number above its last menu, opl.c applyConfig); ETH Games and HDD Games 5 and 6 in the <see cref="OplNumbering.New"/>
    /// numbering, 1 and 2 in the <see cref="OplNumbering.Old"/> one. <see cref="OplNumbering.Mixed"/> numbers as the
    /// newest OPL, whose 5 and 6 an older OPL takes as Apps: the page offers only BDM Games and Apps then.
    /// </summary>
    public static int MenuValue(OplMenu menu, OplNumbering numbering) => (menu, numbering) switch
    {
        (OplMenu.BdmGames, _) => 0,
        (OplMenu.Apps, _) => 7,
        (OplMenu.EthGames, OplNumbering.Old) => 1,
        (OplMenu.HddGames, OplNumbering.Old) => 2,
        (OplMenu.EthGames, _) => 5,
        (OplMenu.HddGames, _) => 6,
        _ => throw new ArgumentOutOfRangeException(nameof(menu)),
    };

    /// <summary>
    /// The menu a Default Menu number opens, as OPL reads it (include/iosupport.h IO_MODES; opl.c applyConfig turns a
    /// number below 0 or above Apps into Apps): in the <see cref="OplNumbering.New"/> numbering, and the
    /// <see cref="OplNumbering.Mixed"/> one, 0 to 4 are BDM Games (OPL's five BDM devices), 5 ETH Games, 6 HDD Games and
    /// 7 Apps; in the <see cref="OplNumbering.Old"/> one 0 BDM Games, 1 ETH Games, 2 HDD Games and 3 Apps.
    /// </summary>
    public static OplMenu MenuOf(int value, OplNumbering numbering) => numbering == OplNumbering.Old
        ? value switch
        {
            0 => OplMenu.BdmGames,
            1 => OplMenu.EthGames,
            2 => OplMenu.HddGames,
            _ => OplMenu.Apps,
        }
        : value switch
        {
            >= 0 and <= 4 => OplMenu.BdmGames,
            5 => OplMenu.EthGames,
            6 => OplMenu.HddGames,
            _ => OplMenu.Apps,
        };

    /// <summary>
    /// The <c>key=value</c> changes that turn <paramref name="was"/> into <paramref name="now"/>: only the values that
    /// differ, in the order of the page's rows, each as OPL writes it (<see cref="All"/>).
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Changes(OplValues was, OplValues now, OplNumbering numbering)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        var before = All(was, numbering);
        return [.. All(now, numbering).Where((pair, index) => !string.Equals(pair.Value, before[index].Value, StringComparison.Ordinal))];
    }

    /// <summary>
    /// The <c>key=value</c> changes that turn <paramref name="was"/> into <paramref name="now"/>: only the values that
    /// differ, in the order of the page's rows (<see cref="AllNet"/>). The list holds the SMB password as it is, for the
    /// file: never log it or show it.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> NetChanges(OplNetValues was, OplNetValues now)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        var before = AllNet(was);
        return [.. AllNet(now).Where((pair, index) => !string.Equals(pair.Value, before[index].Value, StringComparison.Ordinal))];
    }

    /// <summary>
    /// Every value of <paramref name="values"/> as OPL writes it, for a new file, in the order of the page's rows: the
    /// start modes 0, 1 or 2, the switches 0 or 1, Default Menu by <see cref="MenuValue"/>.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> All(OplValues values, OplNumbering numbering)
    {
        ArgumentNullException.ThrowIfNull(values);
        return
        [
            Pair(BdmKey, Mode(values.Bdm)),
            Pair(ILinkKey, Switch(values.ILink)),
            Pair(Mx4sioKey, Switch(values.Mx4sio)),
            Pair(BdmHddKey, Switch(values.BdmHdd)),
            Pair(HddKey, Mode(values.Hdd)),
            Pair(EthKey, Mode(values.Eth)),
            Pair(AppsKey, Mode(values.Apps)),
            Pair(DefaultMenuKey, MenuValue(values.DefaultMenu, numbering).ToString(CultureInfo.InvariantCulture)),
            Pair(RememberLastKey, Switch(values.RememberLast)),
        ];
    }

    /// <summary>
    /// Every network value of <paramref name="values"/> as OPL writes it, for a new file, in the order of the page's
    /// rows: the switches 0 or 1, the addresses as they are, the port as a number. The list holds the SMB password as it
    /// is, for the file: never log it or show it.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> AllNet(OplNetValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return
        [
            Pair(DhcpKey, Switch(values.Dhcp)),
            Pair(IpKey, values.Ip),
            Pair(MaskKey, values.Mask),
            Pair(GatewayKey, values.Gateway),
            Pair(DnsKey, values.Dns),
            Pair(NetBiosKey, Switch(values.NetBios)),
            Pair(SmbIpKey, values.SmbIp),
            Pair(SmbNameKey, values.SmbName),
            Pair(PortKey, values.Port.ToString(CultureInfo.InvariantCulture)),
            Pair(ShareKey, values.Share),
            Pair(UserKey, values.User),
            Pair(PasswordKey, values.Password),
        ];
    }

    private static KeyValuePair<string, string> Pair(string key, string value) => KeyValuePair.Create(key, value);

    private static string Mode(OplStartMode mode) => ((int)mode).ToString(CultureInfo.InvariantCulture);

    private static string Switch(bool on) => on ? "1" : "0";

    // The key's value as C's atoi reads it; null when the file hasn't the key.
    private static int? Number(OplConfigText? text, string key)
    {
        if (text?.Get(key) is not { } value)
        {
            return null;
        }

        var at = 0;
        return ReadInt(value, ref at) ?? 0;
    }

    // An address as sscanf("%d.%d.%d.%d") reads it into OPL's four numbers, which start as the default's: each number
    // read takes its place, and the reading stops at the first that can't be read or a missing dot.
    private static string ReadAddress(string? value, string fallback)
    {
        var parts = fallback.Split('.').Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        if (value is not null)
        {
            ReadNumbers(value, parts);
        }

        return string.Join('.', parts.Select(part => part.ToString(CultureInfo.InvariantCulture)));
    }

    // Addresses as sscanf reads "%d.%d.%d.%d", or several of them with a space between ("%d.%d.%d.%d %d.%d.%d.%d"),
    // into numbers that start as the defaults': within an address a dot must come right before each number but the
    // first; a space in the format takes any white space, as %d skips it anyway. Each number read takes its place, and
    // the reading stops at the first that can't be read or a missing dot.
    private static void ReadNumbers(string value, int[] numbers)
    {
        var at = 0;
        for (var index = 0; index < numbers.Length; index++)
        {
            if (index % 4 > 0)
            {
                if (at >= value.Length || value[at] != '.')
                {
                    return;
                }

                at++;
            }

            if (ReadInt(value, ref at) is not { } number)
            {
                return;
            }

            numbers[index] = number;
        }
    }

    // A decimal number as C's %d and atoi read it from value at at: white space skipped, then a sign and digits (kept
    // within an int); null with no digit. at moves past what was read.
    private static int? ReadInt(string value, ref int at)
    {
        var position = at;
        while (position < value.Length && value[position] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
        {
            position++;
        }

        var negative = false;
        if (position < value.Length && value[position] is '+' or '-')
        {
            negative = value[position] == '-';
            position++;
        }

        long number = 0;
        var digits = position;
        while (position < value.Length && char.IsAsciiDigit(value[position]))
        {
            number = Math.Min(number * 10 + (value[position] - '0'), (long)int.MaxValue + 1);
            position++;
        }

        if (position == digits)
        {
            return null;
        }

        at = position;
        return (int)Math.Clamp(negative ? -number : number, int.MinValue, int.MaxValue);
    }
}
