using Loadout.Bay;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// Delete this card… by the settings files and lines as OPL reads them: a game whose
/// header keeps its startup file's ";1" has its settings in SLUS_210.05;.cfg, which Loadout Bay names only by its path, reads and
/// deletes, and never makes; and a line counts after a byte order mark, and after spaces or tabs.
/// </summary>
public sealed partial class OplCardDeleteTests
{
    private const string CfgFolder = "hdd0:+OPL/CFG";

    // The card OPL gives such a game, and the file it names it in.
    private const string OddCard = "SLUS_210.05;_0";

    private const string OddFile = "SLUS_210.05;.cfg";

    private const string OddPath = CfgFolder + "/SLUS_210.05%3B.cfg";

    private static byte[] Bom => [0xEF, 0xBB, 0xBF];

    [Fact]
    public async Task AGameWhoseHeaderKeepsItsEndingIsSeenUsingItsCard()
    {
        using var bay = OddBay("$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray());
        var plan = await PlanAsync(bay, OddCard);
        Assert.Equal(("Delete the card Kingdom Hearts II uses?", "Kingdom Hearts II"), (plan.Question.Title, Assert.Single(plan.Choice(0, false).Use.Users).Title));

        var news = await RunAsync(plan);

        // Nothing but the card's line was in the file, so it goes; the file of the usual name isn't this game's, and stays.
        Assert.Equal(
            (CardNewsKind.Ok, "Kingdom Hearts II now saves to the memory card in slot 1. Its old card's backup is under WHOLE-CARD BACKUPS. 18.1 MB is free for game cards."),
            (news.Kind, news.Detail));
        Assert.Equal([VmcFolder + "/SLUS_210.05%3B_0.bin", OddPath], bay.PathDeletes);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Empty(news.OplCard!.Users);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // Loadout Bay makes no file of that name, so one that holds more stays as it is, line and all, and the news says so. Give
    // memory cards… would write another file, so it isn't offered.
    [Fact]
    public async Task SuchAFileThatHoldsMoreIsLeftAndTold()
    {
        var settings = "$DMA=4\r\n$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray();
        using var bay = OddBay(settings);
        var plan = await PlanAsync(bay, OddCard);

        var news = await RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, Name + " is deleted", "Loadout couldn't change Kingdom Hearts II's OPL settings: Loadout Bay can't write a file named SLUS_210.05;.cfg. OPL says its card is missing when the game starts."),
            (news.Kind, news.Headline, news.Detail));
        Assert.Equal(settings, bay.PathFiles[OddPath]);
        Assert.False(bay.PathFiles.ContainsKey(OddPath + ".part"));
        Assert.Equal(["Kingdom Hearts II"], news.OplCard!.Users.Select(user => user.Title));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // A leftover as it was found had its settings file beside it, its game no longer installed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFilesOfGamesNoLongerInstalledAreFoundByTheirPathsToo(bool holdsMore)
    {
        using var bay = Bay(null);
        bay.PathFolders.Add(CfgFolder);
        bay.PathFiles[VmcFolder + "/SLUS_207.45%3B_0.bin"] = Old;
        const string Path = CfgFolder + "/SLUS_207.45%3B.cfg";
        bay.PathFiles[Path] = holdsMore ? "$VMC_0=SLUS_207.45;_0\r\n$DMA=2\r\n"u8.ToArray() : "$VMC_0=SLUS_207.45;_0\r\n"u8.ToArray();
        var plan = await PlanAsync(bay, "SLUS_207.45;_0", "Bionicle");
        Assert.Equal("Delete OPL's card for Bionicle?", plan.Question.Title);

        Assert.Equal((CardNewsKind.Ok, "Its backup is under WHOLE-CARD BACKUPS. 18.1 MB is free for game cards."), await RunAsync(plan) is var news ? (news.Kind, news.Detail) : default);

        Assert.Equal(holdsMore, bay.PathFiles.ContainsKey(Path));
    }

    [Fact]
    public async Task SuchAFileThatDoesntReadLeavesItsGameUnknown()
    {
        using var bay = OddBay("$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray());
        bay.FailReads(OddPath, 5);

        var plan = await PlanAsync(bay, OddCard);

        Assert.StartsWith("Loadout couldn't read Kingdom Hearts II's OPL settings, so it can't tell whether that game uses this card. ", plan.Question.Body, StringComparison.Ordinal);
    }

    // The record names such a file too, and the next Connect deletes it.
    [Fact]
    public async Task ADeleteCutShortFinishesSuchAFileAtTheNextConnect()
    {
        using var bay = OddBay("$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray());
        var plan = await PlanAsync(bay, OddCard);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        bay.HangUpAfterDoing = true;
        await RunAsync(plan);
        Heal(bay);
        Assert.True(bay.PathFiles.ContainsKey(OddPath));

        Assert.Equal((CardNewsKind.Ok, Name + " is deleted"), Assert.Single(await FindAsync(bay)).News is { } news ? (news.Kind, news.Headline) : default);

        Assert.False(bay.PathFiles.ContainsKey(OddPath));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // One game installed twice, by tools whose headers differ: the job has it unknown as the list does, so the question stays the
    // one it goes by, and the line goes from both files.
    [Fact]
    public async Task AGameInstalledTwiceWithTwoSettingsFilesIsntKnownToTheJobEither()
    {
        using var bay = OddBay("$VMC_0=SLUS_210.05_0\r\n"u8.ToArray());
        bay.PathFiles[CardFile] = Old;
        bay.Games = [.. bay.Games, ("PP.SLUS-21005..KH2", BayGameTests.Synthetic("Kingdom Hearts II", "SLUS_210.05"))];
        var plan = await PlanAsync(bay);
        Assert.Equal(("Kingdom Hearts II", 0), (Assert.Single(plan.Choice(0, false).Use.Unread), plan.Choice(0, false).Use.Users.Count));

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan)).Kind);

        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.False(bay.PathFiles.ContainsKey(OddPath));
    }

    // A header in small letters has its file so named, which Loadout Bay writes as any.
    [Fact]
    public async Task AHeaderInSmallLettersHasItsFileInSmallLetters()
    {
        using var bay = Bay(Old, startup: "slus_210.05");
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = "$DMA=1\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "slus_210.05.cfg")] = "$DMA=4\r\n$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        var plan = await PlanAsync(bay);
        Assert.Equal("Delete the card Kingdom Hearts II uses?", plan.Question.Title);

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan)).Kind);

        Assert.Equal("$DMA=4\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, "slus_210.05.cfg")]);
    }

    // A byte order mark, as Notepad wrote, or spaces or tabs before the line: OPL reads it all the same (its util.c and config.c).
    [Theory]
    [InlineData("\uFEFF$VMC_0=SLUS_210.05_0\r\n$DMA=4\r\n", "\uFEFF$DMA=4\r\n")]
    [InlineData("$DMA=4\r\n \t$VMC_0=SLUS_210.05_0\r\n", "$DMA=4\r\n")]
    [InlineData("\uFEFF $VMC_0=SLUS_210.05_0\r\n", null)]
    public async Task ALineOplReadsIsSeenAndGoes(string settings, string? left)
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = System.Text.Encoding.UTF8.GetBytes(settings);
        var plan = await PlanAsync(bay);
        Assert.Equal("Delete the card Kingdom Hearts II uses?", plan.Question.Title);

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan)).Kind);

        Assert.Equal(left, bay.Files.TryGetValue((BayFolder.Cfg, Kh2Cfg), out var now) ? System.Text.Encoding.UTF8.GetString(now) : null);
    }

    // Kingdom Hearts II with such a header, its card and its settings; the file of its usual name is another program's.
    private static FakeLoadoutBay OddBay(byte[] settings)
    {
        var bay = Bay(null, startup: "SLUS_210.05;1");
        bay.PathFolders.Add(CfgFolder);
        bay.PathFiles[VmcFolder + "/SLUS_210.05%3B_0.bin"] = Old;
        bay.PathFiles[OddPath] = settings;
        return bay;
    }
}
