using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class OplSettingsTests
{
    private static OplConfigText Text(string text) => OplConfigText.Parse(Latin1(text)) ?? throw new InvalidOperationException("The text didn't parse.");

    private static OplConfigText Fixture(string name) => OplConfigText.Parse(SetupFixture(name)) ?? throw new InvalidOperationException("The fixture didn't parse.");

    private static KeyValuePair<string, string> Pair(string key, string value) => KeyValuePair.Create(key, value);

    [Fact]
    public void TheFixturesReadAsOplWroteThem()
    {
        Assert.Equal(
            new OplValues(OplStartMode.Manual, ILink: false, Mx4sio: true, BdmHdd: false, OplStartMode.Auto, OplStartMode.Off, OplStartMode.Manual, OplMenu.HddGames, RememberLast: true),
            OplSettings.Read(Fixture("conf_opl-1.2.cfg"), OplNumbering.New));
        Assert.Equal(
            new OplValues(OplStartMode.Off, ILink: true, Mx4sio: false, BdmHdd: false, OplStartMode.Auto, OplStartMode.Manual, OplStartMode.Auto, OplMenu.HddGames, RememberLast: false),
            OplSettings.Read(Fixture("conf_opl-1.1.cfg"), OplNumbering.Old));
        Assert.Equal(
            new OplNetValues(Dhcp: false, "192.168.1.20", "255.255.255.0", "192.168.1.1", "192.168.1.1", NetBios: false, "192.168.1.5", string.Empty, 445, "PS2SMB", "ps2user", "ps2pass"),
            OplSettings.ReadNet(Fixture("conf_network.cfg")));
    }

    [Fact]
    public void AnEmptyFileReadsAsOplsDefaults()
    {
        Assert.Equal(
            new OplValues(OplStartMode.Off, false, false, false, OplStartMode.Off, OplStartMode.Off, OplStartMode.Off, OplMenu.Apps, false),
            OplSettings.Defaults);
        Assert.Equal(
            new OplNetValues(true, "192.168.0.10", "255.255.255.0", "192.168.0.1", "192.168.0.1", true, "192.168.0.2", string.Empty, 445, string.Empty, string.Empty, string.Empty),
            OplSettings.NetDefaults);

        Assert.Equal(OplSettings.Defaults, OplSettings.Read(null, OplNumbering.New));
        Assert.Equal(OplSettings.Defaults, OplSettings.Read(null, OplNumbering.Old));
        Assert.Equal(OplSettings.Defaults, OplSettings.Read(Text(string.Empty), OplNumbering.Mixed));
        Assert.Equal(OplSettings.NetDefaults, OplSettings.ReadNet(null));
        Assert.Equal(OplSettings.NetDefaults, OplSettings.ReadNet(Text("# nothing here\r\n")));
    }

    [Theory]
    [InlineData(OplNumbering.New, OplMenu.BdmGames, 0)]
    [InlineData(OplNumbering.New, OplMenu.EthGames, 5)]
    [InlineData(OplNumbering.New, OplMenu.HddGames, 6)]
    [InlineData(OplNumbering.New, OplMenu.Apps, 7)]
    [InlineData(OplNumbering.Old, OplMenu.BdmGames, 0)]
    [InlineData(OplNumbering.Old, OplMenu.EthGames, 1)]
    [InlineData(OplNumbering.Old, OplMenu.HddGames, 2)]
    [InlineData(OplNumbering.Old, OplMenu.Apps, 7)]
    [InlineData(OplNumbering.Mixed, OplMenu.BdmGames, 0)]
    [InlineData(OplNumbering.Mixed, OplMenu.Apps, 7)]
    public void DefaultMenuIsNumberedByOplsBuild(OplNumbering numbering, OplMenu menu, int value)
    {
        Assert.Equal(value, OplSettings.MenuValue(menu, numbering));
        Assert.Equal(menu, OplSettings.MenuOf(value, numbering));
    }

    [Theory]
    [InlineData(OplNumbering.New, 1, OplMenu.BdmGames)]
    [InlineData(OplNumbering.New, 2, OplMenu.BdmGames)]
    [InlineData(OplNumbering.New, 3, OplMenu.BdmGames)]
    [InlineData(OplNumbering.New, 4, OplMenu.BdmGames)]
    [InlineData(OplNumbering.New, 8, OplMenu.Apps)]
    [InlineData(OplNumbering.New, -1, OplMenu.Apps)]
    [InlineData(OplNumbering.Old, 3, OplMenu.Apps)]
    [InlineData(OplNumbering.Old, 7, OplMenu.Apps)]
    [InlineData(OplNumbering.Old, 5, OplMenu.Apps)]
    [InlineData(OplNumbering.Old, -1, OplMenu.Apps)]
    [InlineData(OplNumbering.Mixed, 2, OplMenu.BdmGames)]
    [InlineData(OplNumbering.Mixed, 5, OplMenu.EthGames)]
    [InlineData(OplNumbering.Mixed, 6, OplMenu.HddGames)]
    [InlineData(OplNumbering.Mixed, 3, OplMenu.BdmGames)]
    public void DefaultMenuReadsBackAsOplReadsIt(OplNumbering numbering, int value, OplMenu menu)
    {
        Assert.Equal(menu, OplSettings.MenuOf(value, numbering));
        Assert.Equal(menu, OplSettings.Read(Text("default_device=" + value + "\r\n"), numbering).DefaultMenu);
    }

    [Fact]
    public void ChangesNameOnlyWhatDiffers()
    {
        var was = OplSettings.Read(Fixture("conf_opl-1.1.cfg"), OplNumbering.Old);

        var changes = OplSettings.Changes(was, was with { Hdd = OplStartMode.Off, RememberLast = true }, OplNumbering.Old);

        Assert.Equal([Pair("hdd_mode", "0"), Pair("remember_last", "1")], changes);
        Assert.Empty(OplSettings.Changes(was, was, OplNumbering.Old));
        Assert.Equal(
            [Pair("usb_mode", "2"), Pair("enable_ilink", "1"), Pair("enable_mx4sio", "1"), Pair("enable_bdm_hdd", "1"), Pair("hdd_mode", "1"),
                Pair("eth_mode", "2"), Pair("app_mode", "1"), Pair("default_device", "5"), Pair("remember_last", "1")],
            OplSettings.Changes(
                OplSettings.Defaults,
                new OplValues(OplStartMode.Auto, true, true, true, OplStartMode.Manual, OplStartMode.Auto, OplStartMode.Manual, OplMenu.EthGames, true),
                OplNumbering.New));
        Assert.Equal([Pair("default_device", "1")], OplSettings.Changes(OplSettings.Defaults, OplSettings.Defaults with { DefaultMenu = OplMenu.EthGames }, OplNumbering.Old));
    }

    [Fact]
    public void ANetBiosNameAndAnIpGoToTheirOwnKeys()
    {
        var was = OplSettings.NetDefaults;

        Assert.Equal([Pair("smb_share_nb_addr", "MYPC")], OplSettings.NetChanges(was, was with { SmbName = "MYPC" }));
        Assert.Equal(
            [Pair("smb_share_use_nbns", "0"), Pair("smb_ip", "192.168.1.5")],
            OplSettings.NetChanges(was, was with { NetBios = false, SmbIp = "192.168.1.5" }));
        Assert.Equal(
            [Pair("ps2_ip_use_dhcp", "0"), Pair("ps2_ip_addr", "10.0.0.20"), Pair("ps2_netmask", "255.0.0.0"), Pair("ps2_gateway", "10.0.0.1"), Pair("ps2_dns", "10.0.0.2"),
                Pair("smb_share", "GAMES"), Pair("smb_user", "me"), Pair("smb_pass", "a=b")],
            OplSettings.NetChanges(was, was with
            {
                Dhcp = false, Ip = "10.0.0.20", Mask = "255.0.0.0", Gateway = "10.0.0.1", Dns = "10.0.0.2", Share = "GAMES", User = "me", Password = "a=b",
            }));
        Assert.Empty(OplSettings.NetChanges(was, was));
    }

    [Fact]
    public void ThePortIsWrittenAsANumber()
    {
        Assert.Equal([Pair("smb_port", "8445")], OplSettings.NetChanges(OplSettings.NetDefaults, OplSettings.NetDefaults with { Port = 8445 }));

        var file = System.Text.Encoding.Latin1.GetString(OplConfigText.New(OplSettings.AllNet(OplSettings.NetDefaults)));
        Assert.Contains("\r\nsmb_port=445\r\n", file, StringComparison.Ordinal);
        Assert.Equal(445, OplSettings.ReadNet(Text("smb_port=445\r\n")).Port);
    }

    [Fact]
    public void ANewFileHoldsEveryValueAsOplWritesIt()
    {
        Assert.Equal(
            [Pair("usb_mode", "0"), Pair("enable_ilink", "0"), Pair("enable_mx4sio", "0"), Pair("enable_bdm_hdd", "0"), Pair("hdd_mode", "2"),
                Pair("eth_mode", "0"), Pair("app_mode", "1"), Pair("default_device", "7"), Pair("remember_last", "0")],
            OplSettings.All(OplSettings.Defaults with { Hdd = OplStartMode.Auto, Apps = OplStartMode.Manual }, OplNumbering.Old));
        Assert.Equal(
            [Pair("ps2_ip_use_dhcp", "1"), Pair("ps2_ip_addr", "192.168.0.10"), Pair("ps2_netmask", "255.255.255.0"), Pair("ps2_gateway", "192.168.0.1"),
                Pair("ps2_dns", "192.168.0.1"), Pair("smb_share_use_nbns", "1"), Pair("smb_ip", "192.168.0.2"), Pair("smb_share_nb_addr", ""), Pair("smb_port", "445"),
                Pair("smb_share", ""), Pair("smb_user", ""), Pair("smb_pass", "")],
            OplSettings.AllNet(OplSettings.NetDefaults));

        // What a new file holds reads back as it was.
        var values = new OplValues(OplStartMode.Auto, true, false, true, OplStartMode.Off, OplStartMode.Manual, OplStartMode.Auto, OplMenu.EthGames, true);
        Assert.Equal(values, OplSettings.Read(OplConfigText.Parse(OplConfigText.New(OplSettings.All(values, OplNumbering.New))), OplNumbering.New));
        var net = OplSettings.NetDefaults with { Dhcp = false, Ip = "10.1.2.3", SmbName = "MYPC", Port = 139, Share = "PS2", User = "me", Password = "x=y" };
        Assert.Equal(net, OplSettings.ReadNet(OplConfigText.Parse(OplConfigText.New(OplSettings.AllNet(net)))));
    }

    [Fact]
    public void ValuesReadAsOplReadsThem()
    {
        // atoi: spaces before the number and anything after it don't count, no number is 0 (opl.c _loadConfig, configGetInt).
        // OPL starts a device for any value but 0, and on its own only for 2 (opl.c initSupport).
        var values = OplSettings.Read(Text("usb_mode= 2 \r\nhdd_mode=3\r\neth_mode=x\r\napp_mode=-1\r\nenable_ilink=5\r\nremember_last=\r\n"), OplNumbering.New);
        Assert.Equal(
            (OplStartMode.Auto, OplStartMode.Manual, OplStartMode.Off, OplStartMode.Manual, true, false),
            (values.Bdm, values.Hdd, values.Eth, values.Apps, values.ILink, values.RememberLast));

        // sscanf("%d.%d.%d.%d"): the numbers it reads take the place of the default's, the rest stay.
        var net = OplSettings.ReadNet(Text("ps2_ip_addr=10.0\r\nps2_netmask=garbage\r\nps2_gateway= 10. 1.2.3\r\nsmb_ip=192.168.001.010\r\n"));
        Assert.Equal(("10.0.0.10", "255.255.255.0", "10.1.2.3", "192.168.1.10"), (net.Ip, net.Mask, net.Gateway, net.SmbIp));

        // OPL keeps 31 characters of a share, user or password and 16 of a NetBIOS name (opl.c's buffers).
        var longer = OplSettings.ReadNet(Text("smb_share=" + new string('s', 40) + "\r\nsmb_pass=" + new string('p', 40) + "\r\nsmb_share_nb_addr=" + new string('n', 20) + "\r\n"));
        Assert.Equal((new string('s', 31), new string('p', 31), new string('n', 16)), (longer.Share, longer.Password, longer.SmbName));
    }

    [Fact]
    public void IpConfigDatReadsAsOplsLegacyReaderReadsIt()
    {
        // config.c configReadLegacyIP: sscanf("%d.%d.%d.%d %d.%d.%d.%d %d.%d.%d.%d") into the PS2's address, mask and
        // gateway; DNS is the gateway's address; DHCP and the PC's share stay OPL's defaults.
        Assert.Equal(
            OplSettings.NetDefaults with { Ip = "192.168.1.20", Mask = "255.255.255.0", Gateway = "192.168.1.1", Dns = "192.168.1.1" },
            OplSettings.ReadIpConfig(Latin1("192.168.1.20 255.255.255.0 192.168.1.1\r\n")));

        // The numbers it reads take the place of the default's, up to the first it can't read.
        Assert.Equal(
            ("10.0.0.5", "255.255.255.0", "192.168.0.1", "192.168.0.1"),
            Addresses(OplSettings.ReadIpConfig(Latin1("10.0.0.5\r\n"))));
        Assert.Equal(
            ("10.0.0.10", "255.255.255.0", "192.168.0.1", "192.168.0.1"),
            Addresses(OplSettings.ReadIpConfig(Latin1("10.0.x.5 255.0.0.0 10.0.0.1"))));
        Assert.Equal(
            ("10.1.2.3", "255.255.0.0", "10.1.0.1", "10.1.0.1"),
            Addresses(OplSettings.ReadIpConfig(Latin1("  10.1.2.3\t255.255.0.0\n10.1.0.1"))));

        // An empty file is read too: OPL's defaults, DNS the gateway's.
        Assert.Equal(OplSettings.NetDefaults with { Dns = "192.168.0.1" }, OplSettings.ReadIpConfig([]));

        // Reading stops at a NUL, as C's string does.
        Assert.Equal(
            ("10.0.0.5", "255.255.255.0", "192.168.0.1", "192.168.0.1"),
            Addresses(OplSettings.ReadIpConfig([.. Latin1("10.0.0.5 "), 0, .. Latin1("255.0.0.0 10.0.0.1")])));
    }

    private static (string Ip, string Mask, string Gateway, string Dns) Addresses(OplNetValues values) => (values.Ip, values.Mask, values.Gateway, values.Dns);

    [Fact]
    public void ThePasswordNeverShowsInToString()
    {
        var net = OplSettings.NetDefaults with { User = "ps2user", Password = "secret1" };

        Assert.DoesNotContain("secret1", net.ToString(), StringComparison.Ordinal);
        Assert.Contains("ps2user", net.ToString(), StringComparison.Ordinal);
    }
}
