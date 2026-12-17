using Loadout.Bay;

namespace Loadout.SpeedTest;

public sealed class PathCommandsTests
{
    // Every name of a folder is listed, as a path carries it, so a console test sees all a card holds and the next command can
    // take what it printed: a save with ':' in a file's name, GTA: LCS's, was missing before.
    [Fact]
    public async Task PathListListsEveryNameAsThePathCarriesItAndSaysWhichNoPathCan()
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0-dev.238");
        var time = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Utc);
        bay.Cards[0] = new FakeCard()
            .WithFolder("BESLES-54135S0", time)
            .WithFile("BESLES-54135S0/icon.sys", new byte[964], time)
            .WithFile("BESLES-54135S0/lcs: 1", new byte[10], time)
            .WithFile("BESLES-54135S0/caf" + (char)0xE9, new byte[20], time)
            .WithFile("BESLES-54135S0/what?", new byte[30], time);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();

        Assert.Equal(0, await PathCommands.ListAsync(client, "mc0:/BESLES-54135S0", to));

        var lines = to.ToString().Split(to.NewLine);
        Assert.Equal(
            [
                "  icon.sys | 964 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417",
                "  lcs%3A 1 | 10 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417 | its name is lcs: 1",
                "  caf%E9 | 20 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417 | its name is caf" + (char)0xE9,
                "  what%3F | 30 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417 | its name is what?; no path can carry it, so no command takes it",
            ],
            lines[..4]);
        Assert.StartsWith("4 entries; ", lines[4], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mc0:/", "BASLUS-21005KH2S00", true, "  BASLUS-21005KH2S00/ | folder | no time")]
    [InlineData("hdd0:+OPL", "APPS", true, "  APPS/ | folder | no time")]
    [InlineData("mass0:/", "a:b", false, "  a%3Ab | 5 bytes | no time | its name is a:b; no path can carry it, so no command takes it")]
    [InlineData("mc0:/", "\u0001\u0002", false, "  %01%02 | 5 bytes | no time | no path can carry it, so no command takes it")]
    public void AListLineGivesTheNameInItsPathForm(string folder, string name, bool isFolder, string line) =>
        Assert.Equal(line, PathCommands.ListLine(folder, new BayPathEntry(name, isFolder, 5, null) { Wire = BayWire.EscapeName(name), OddName = !BayWire.IsPathName(name) }));
}
