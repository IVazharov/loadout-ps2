using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Rename and New folder.</summary>
public sealed partial class RenameFilesTests
{
    private const string Item = "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private void AsksNow(string path, string reason, BayPathClass verdict = BayPathClass.Confirm)
    {
        _rig.Bay.Verdicts = each => each.TrimEnd('/') == path ? new(verdict, reason) : new(BayPathClass.Free, string.Empty);
        _rig.Bay.Guard = (each, confirmed) => each != path || (confirmed && verdict == BayPathClass.Confirm) ? (0, string.Empty)
            : (verdict == BayPathClass.Never ? BayWire.StatusAccessDenied : BayWire.StatusCancelled, reason);
        _rig.Bay.Cards[0]?.Places = each => Card + each == path ? (verdict, reason) : (BayPathClass.Free, string.Empty);
    }

    // ---- The name ----

    // A delete takes a file ending in .part for an unfinished copy, and keeps none of it.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFilesNewNameNeverEndsAsThePs2sOwnCopies(string root)
    {
        Put(root + "save.bin");
        Put(root + "old.part");
        Put(root + "sub/x");
        var check = (await AskAsync(root, string.Empty, "save.bin")).Question!.Text!.Check;

        Assert.Equal(("The PS2 uses names ending in .part for unfinished copies.", true, false), check("save.bin.part"));
        Assert.Equal(("The PS2 uses names ending in .part for unfinished copies.", true, false), check("save.PART"));
        Assert.Equal(("The PS2 uses names ending in .bak for older versions of files.", true, false), check("save.bin.Bak"));
        Assert.True(check("save.party").Ok);
        Assert.True(check("bak").Ok);

        // Away from such a name is fine, and a folder's files are looked at by their own names.
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(await AskAsync(root, string.Empty, "old.part"), "old.bin")).News.Kind);
        Assert.True((await AskFolderAsync(root)).Question!.Text!.Check("a.part").Ok);
    }

    [Fact]
    public async Task TheNameTypedIsLookedAtOnceMoreBeforeAnythingIsAskedFor()
    {
        Put(Disk + "a");
        Put(Disk + "b");
        var plan = await AskAsync(Disk, string.Empty, "a");
        var connections = _rig.Connections;

        foreach (var name in new[] { "B", "a", string.Empty, "x[", "x.part" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(plan, name));
        }

        Assert.Equal(connections, _rig.Connections);
    }

    // icon.sys makes a folder of a card a save, in which nothing could be changed here any more.
    [Fact]
    public async Task InACardsFolderNoFileBecomesASavesIcon()
    {
        Put(Card + "MINE/x");
        Put(Card + "MINE/sub/x");
        Put(Card + "x");

        Assert.Equal(("Saves are added on the Memory cards tab.", true, false), (await AskAsync(Card, "MINE", "x")).Question!.Text!.Check("icon.sys"));
        Assert.True((await AskAsync(Card, "MINE", "x")).Question!.Text!.Check("icon.sy").Ok);
        Assert.True((await AskAsync(Card, "MINE/sub", "x")).Question!.Text!.Check("icon.sys").Ok);
        Assert.True((await AskAsync(Card, string.Empty, "x")).Question!.Text!.Check("icon.sys").Ok);
    }

    // ---- The question ----

    [Theory]
    [InlineData(Disk, "VMC", "VMC holds OPL's memory cards.")]
    [InlineData(Disk, "ART", "ART holds the covers OPL shows.")]
    [InlineData(Disk, "CFG", "CFG holds each game's OPL settings.")]
    [InlineData(Disk, "THM", "THM holds OPL's themes.")]
    [InlineData(Disk, "LNG", "LNG holds OPL's languages.")]
    [InlineData(Disk, "APPS", "APPS holds the apps in OPL's Apps tab.")]
    [InlineData(Disk, "DVD", null)]
    [InlineData(Disk, "vmc", null)]
    [InlineData(Disk, "MINE", null)]
    [InlineData(Stick, "DVD", "DVD holds games OPL plays from the USB stick.")]
    [InlineData(Stick, "CD", "CD holds games OPL plays from the USB stick.")]
    [InlineData(Stick, "vmc", "vmc holds OPL's memory cards.")]
    [InlineData(Stick, "MINE", null)]
    public async Task OplsOwnFoldersSayWhatOplNoLongerFinds(string root, string name, string? holds)
    {
        Put(root + name + "/x");
        Put(root + "sub/" + name + "/x");
        Put(root + "FILE/x");

        var plan = await AskAsync(root, string.Empty, name);

        Assert.Equal(
            holds is null ? (CardQuestionKind.Question, false, string.Empty)
                : (CardQuestionKind.Warn, true, holds + " Under a new name, OPL no longer finds them; the old name brings them back."),
            (plan.Question!.Kind, plan.Question.CancelIsDefault, plan.Question.Body));
        Assert.Equal(string.Empty, (await AskAsync(root, "sub", name)).Question!.Body);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, "other")).News.Kind);
    }

    [Fact]
    public async Task OplsFolderInCommonAndAFileOfAFoldersName()
    {
        _setup = Snapshot("romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=__common\nopl_free=66756608\napa_jail=0\n");
        _rig.Bay.PathFolders.Add("hdd0:__common");
        Put("hdd0:__common/OPL/VMC/x");
        Put("hdd0:__common/OPL/ART");
        Put("hdd0:__common/VMC/x");

        Assert.StartsWith("VMC holds OPL's memory cards.", (await AskAsync("hdd0:__common/", "OPL", "VMC")).Question!.Body, StringComparison.Ordinal);
        Assert.Equal(string.Empty, (await AskAsync("hdd0:__common/", "OPL", "ART")).Question!.Body);
        Assert.Equal(string.Empty, (await AskAsync("hdd0:__common/", string.Empty, "VMC")).Question!.Body);
    }

    [Fact]
    public async Task LoadoutBaysTitleSaysWhatItIsFor()
    {
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("OPL|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")), FileOf(
            "hdd0:+OPL/conf_opl.cfg", "app_mode=2\r\nhdd_mode=2\r\n")) with { Apps = [BayInApps()] });
        Put(Disk + "APPS/Loadout-Bay/title.cfg");
        Assert.True(BayWays.Removing(_setup, [Disk + "APPS/Loadout-Bay/title.cfg"]).Refused);

        var refused = (await AskAsync(Disk, "APPS/Loadout-Bay", "title.cfg")).Refusal!;

        Assert.Equal((CardNewsKind.Warn, "title.cfg keeps its name", "Keep title.cfg: OPL's Apps tab finds Loadout Bay by this file."), Said(refused));
    }

    // ---- What the PS2 lists now ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AnItemALauncherStartsSinceTheQuestionIsAskedAboutAgain(string root)
    {
        var bytes = Put(root + "a.elf");
        var plan = await AskAsync(root, string.Empty, "a.elf");
        AsksNow(root + "a.elf", Launcher);
        var log = _rig.Log.Recent.Count;

        var first = await RunAsync(plan, "b.elf");

        AssertNothingRenamed(first);
        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", Launcher), Said(first));
        Assert.Equal(log, _rig.Log.Recent.Count);
        var again = first.Again!.Question!;
        Assert.StartsWith(Launcher + " Under a new name, its menu item no longer finds it.", again.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("before it gives the name", again.Body, StringComparison.Ordinal);
        Assert.Equal(("b.elf", CardQuestionKind.Warn, true), (again.Text!.Initial, again.Kind, again.CancelIsDefault));

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(first.Again, "b.elf")).News.Kind);
        Assert.Equal([(root + "a.elf", BayWire.PathFlagConfirmed)], Changes());
        Assert.Equal(bytes, OnPs2(root + "b.elf"));
        Assert.Equal(log + 1, _rig.Log.Recent.Count);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task AnItemThatIsNeverChangedSinceTheQuestionKeepsItsName(string root)
    {
        Put(root + "a");
        var plan = await AskAsync(root, string.Empty, "a");
        AsksNow(root + "a", "Loadout Bay keeps itself here.", BayPathClass.Never);

        var result = await RunAsync(plan, "b");

        AssertNothingRenamed(result);
        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", "Loadout Bay keeps itself here."), Said(result));
        Assert.Null(result.Again);
    }

    // A yes for the name's reason isn't one for a file inside, whose reason Loadout Bay doesn't give behind the name's.
    [Fact]
    public async Task EachReasonOfAFolderAndItsNameIsToldBeforeTheYesIsSent()
    {
        Put(Disk + "A/x.elf");
        var plan = await AskAsync(Disk, string.Empty, "A");
        _rig.Bay.Verdicts = path => path == Disk + "OPL/" ? new(BayPathClass.Confirm, "It asks.") : new(BayPathClass.Free, string.Empty);
        _rig.Bay.Guard = (path, confirmed) => confirmed ? (0, string.Empty)
            : path == Disk + "OPL" ? (BayWire.StatusCancelled, "It asks.") : path == Disk + "A" ? (BayWire.StatusCancelled, Launcher) : (0, string.Empty);

        var first = await RunAsync(plan, "OPL");
        Assert.Equal("Loadout asks before it gives the name OPL: It asks.", first.Again!.Question!.Body);
        var second = await RunAsync(first.Again, "OPL");
        Assert.Equal("Loadout asks before it gives the name OPL: It asks. " + Launcher, second.Again!.Question!.Body);
        Assert.Empty(Changes());

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(second.Again, "OPL")).News.Kind);
        Assert.Equal([(Disk + "A", BayWire.PathFlagConfirmed)], Changes());
    }

    // Files whose path gets too long would be in no listing any more.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AFoldersLongerNameNeverHidesWhatIsInIt(string root)
    {
        var deep = string.Join('/', Enumerable.Repeat(new string('d', 60), 3));
        var file = new string('f', 255 - (root + "A/" + deep + "/").Length - 2);
        Put(root + "A/" + deep + "/" + file);
        Put(root + "A/" + deep + "/short");
        var plan = await AskAsync(root, string.Empty, "A");

        var refused = await RunAsync(plan, "ABCD");
        AssertNothingRenamed(refused);
        Assert.Equal(
            (CardNewsKind.Warn, "Nothing was renamed", "With this name, 1 item in the folder would have a path too long for the PS2. Choose a shorter name."), Said(refused));

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, "ABC")).News.Kind);
        Assert.Equal(255, (root + "ABC/" + deep + "/" + file).Length);
        Assert.NotNull(OnPs2(root + "ABC/" + deep + "/" + file));

        // A shorter one needs no look.
        plan = await AskAsync(root, string.Empty, "ABC");
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, "B")).News.Kind);
        Assert.Single(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathBrowse);
    }

    // ---- The way to start Loadout Bay ----

    [Fact]
    public async Task AFolderWithoutTheSettingsFileIsRenamed()
    {
        _setup = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText(Item))) with { Apps = [BayInApps()] };
        _rig.Bay.PathFolders.Add("hdd0:__sysconf");
        Put("hdd0:__sysconf/mine/x");

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(await AskAsync("hdd0:__sysconf/", string.Empty, "mine"), "FMCB")).News.Kind);
    }

    // Two launchers' files name Loadout Bay. One goes with its old name, and the folder that gets the new one has a file the other launcher
    // reads too, which doesn't.
    [Fact]
    public async Task TheSettingsFileThatGoesWithItsOldNameCountsToo()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        const string Ps2bbl = "mc0:/SYS-CONF/PS2BBL.INI";
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "ps2bbl|" + Ps2bbl, "ps2bbl|hdd0:__sysconf/PS2BBL/CONFIG.INI"), FileOf(FreeHdBootCnf, MenuText(Item)),
            FileOf(Ps2bbl, "LK_AUTO_E1 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\nLK_R2_E1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\r\n")) with { Apps = [BayInApps()] });
        _rig.Bay.PathFolders.Add("hdd0:__sysconf");
        Put("hdd0:__sysconf/FMCB/x");
        _rig.Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText(Item));
        _rig.Bay.PathFiles["hdd0:__sysconf/FMCB/CONFIG.INI"] = Latin1("LK_AUTO_E1 = mc0:/x.elf\r\n");
        var plan = await AskAsync("hdd0:__sysconf/", string.Empty, "FMCB");

        Assert.Equal((CardNewsKind.Warn, "FMCB keeps its name", FilesTexts.LastWay), Said(await RunAsync(plan, "PS2BBL")));
        Assert.Empty(Changes());
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, "other")).News.Kind);
    }

    // ---- After an error ----

    // What the folder lists tells the end only where it is the file, on the stick it was on.
    [Theory]
    [InlineData(Card, "size")]
    [InlineData(Card, "old")]
    [InlineData(Stick, "stick")]
    public async Task AnErrorWithAnotherFileThereLeavesTheRecord(string root, string what)
    {
        Put(root + "a", 5000);
        var plan = await AskAsync(root, string.Empty, "a");
        if (root == Card)
        {
            _rig.Bay.StatusAfterDoing = (command, _) =>
            {
                if (command != BayWire.CommandPathRename)
                {
                    return 0;
                }

                if (what == "size")
                {
                    _rig.Bay.Cards[0]!.Put("b", new byte[7], _rig.Bay.PathClock);
                }
                else
                {
                    _rig.Bay.Cards[0]!.Remove("b");
                    Put(Card + "a", 7);
                }

                return BayWire.StatusIo;
            };
        }
        else
        {
            _rig.Bay.Guard = (path, _) =>
            {
                if (path != root + "a")
                {
                    return (0, string.Empty);
                }

                _rig.PutIn(CopyRig.AnotherStick);
                return (BayWire.StatusIo, string.Empty);
            };
        }

        var result = await RunAsync(plan, "b");

        Assert.EndsWith("Loadout doesn't know whether a was renamed. Connect again to see what's there.", result.News.Detail, StringComparison.Ordinal);
        Assert.Single(Open);
    }

    [Fact]
    public async Task WhereTheEndIsntKnownNothingIsAdvised()
    {
        Put(Card + "a");
        var plan = await AskAsync(Card, string.Empty, "a");
        _rig.Bay.StatusAfterDoing = (command, _) =>
        {
            if (command != BayWire.CommandPathRename)
            {
                return 0;
            }

            _rig.Bay.Cards[0] = null;
            return BayWire.StatusNoDevice;
        };

        Assert.Equal(
            (CardNewsKind.Error, "Memory card 1 isn't in the PS2 any more", "Loadout doesn't know whether a was renamed. Connect again to see what's there."),
            Said(await RunAsync(plan, "b")));
    }

    [Fact]
    public async Task AFolderThatIsThereByTheTimeItIsMadeIsNoError()
    {
        var plan = await AskFolderAsync(Disk);
        _rig.Bay.Guard = (path, _) => path == Disk + "Mine" ? (BayWire.StatusExists, string.Empty) : (0, string.Empty);

        Assert.Equal((CardNewsKind.Warn, "+OPL changed since Loadout read it", "No folder was made. Check the files and try again."), Said(await RunAsync(plan, "Mine")));
    }

    // ---- The record ----

    // On a card the hash alone tells the next Connect a whole copy from a part; a folder has no size either.
    [Theory]
    [InlineData(Disk, false)]
    [InlineData(Card, false)]
    [InlineData(Disk, true)]
    public async Task TheRecordTellsTheFileByItsHashOnACard(string root, bool folder)
    {
        var bytes = Put(root + (folder ? "a/x" : "a"), 70_000, 3);
        FilesRecord? record = null;
        _rig.Bay.BeforePathRequest = (command, _) => record = command == BayWire.CommandPathRename ? Assert.Single(Open) : record;

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(await AskAsync(root, string.Empty, "a"), "b")).News.Kind);

        var hash = root == Card ? Hash(bytes) : null;
        long? size = folder ? null : 70_000;
        Assert.Equal((size, hash, size, hash), (record!.OldSize, record.OldSha256, record.NewSize, record.NewSha256));
    }

    [Fact]
    public async Task ACardsFileThatDoesntReadToItsEndKeepsItsName()
    {
        Put(Card + "a", 5000);
        var plan = await AskAsync(Card, string.Empty, "a");
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.Bay.Cards[0]!.Put("a", new byte[100], _rig.Bay.PathClock);
            }
        };

        var result = await RunAsync(plan, "b");

        AssertNothingRenamed(result);
        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't rename a"), (result.News.Kind, result.News.Headline));
    }

    [Fact]
    public async Task ACardSwappedWhileItsFileIsReadKeepsBothAsTheyAre()
    {
        Put(Card + "a", 5000);
        var plan = await AskAsync(Card, string.Empty, "a");
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.Bay.SwapCard(0, _rig.Bay.Cards[0]);
            }
        };

        var result = await RunAsync(plan, "b");

        AssertNothingRenamed(result);
        Assert.Equal("Memory card 1 changed since Loadout read it", result.News.Headline);
    }

    // A part-written file is one under its next name too.
    [Fact]
    public async Task APartOfAFileStaysOneUnderANewName()
    {
        var part = Put(Card + "c", 100, 3);
        var key = _setup.Info.ConsoleKey!;
        _rig.Copies.KeepAsPart(Card + "c", key, Hash(part));

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(await AskAsync(Card, string.Empty, "c"), "d")).News.Kind);

        Assert.True(_rig.Copies.IsPart(Card + "d", key, Hash(part)));
        Assert.False(_rig.Copies.IsPart(Card + "e", key, Hash(part)));
        Assert.Empty(Open);
    }

    // ---- How long a card's rename takes ----

    // The read at 70,000 bytes a second and 1.5 s, then the card's own copy at 44,000 and 1.2 s.
    [Theory]
    [InlineData(Card, 3_150_000, "")]
    [InlineData(Card, 3_190_000, " This takes about 2 minutes.")]
    [InlineData(Card, 4_000_000, " This takes about 3 minutes.")]
    [InlineData(Stick, 4_000_000, null)]
    [InlineData(Disk, 4_000_000, null)]
    public async Task FromTwoMinutesOnACardsRenameSaysHowLongItTakes(string root, int size, string? says)
    {
        Put(root + "a", size);

        var body = (await AskAsync(root, string.Empty, "a")).Question!.Body;

        Assert.Equal(
            says is null ? string.Empty
                : "Loadout copies it to the new name, then deletes the old one, so the card needs " + FileSize.Text(size) + " free." + says + " " + LeaveCard,
            body);
    }

    // By the speeds this session measured, and in a question asked again too.
    [Fact]
    public async Task ACardsRenameTakesAsLongAsThisSessionMeasured()
    {
        Put(Card + "a", 4_000_000);
        _rig.Time.Learn(TransferWay.FromCard, 4_000_000, 1, TimeSpan.FromSeconds(201.5));
        var plan = await AskAsync(Card, string.Empty, "a");
        Assert.Contains(" This takes about 5 minutes. ", plan.Question!.Body, StringComparison.Ordinal);

        AsksNow(Card + "a", Launcher);
        Assert.Contains(" This takes about 5 minutes. ", (await RunAsync(plan, "b")).Again!.Question!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBusyLineSaysHowFarTheReadBeforeACardsRenameIs()
    {
        Put(Card + "a", 200_000);
        var plan = await AskAsync(Card, string.Empty, "a");
        _rig.Bay.BeforePathRequest = (command, _) => _rig.Clock.Advance(command == BayWire.CommandPathRead ? TimeSpan.FromSeconds(1) : TimeSpan.Zero);

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, "b")).News.Kind);

        var reading = _told.Where(news => news.Detail.StartsWith("Reading it first · ", StringComparison.Ordinal)).ToList();
        Assert.True(reading.Count > 1);
        Assert.All(reading, news => Assert.Equal((CardNewsKind.Busy, "Renaming a to b", "Renaming"), (news.Kind, news.Headline, news.RailLine)));
        Assert.All(reading, news => Assert.EndsWith(" of 195 KB. " + LeaveCard, news.Detail, StringComparison.Ordinal));

        // Then the card copies it, which tells nothing.
        Assert.Equal(("Renaming a to b", LeaveCard), (_told[^1].Headline, _told[^1].Detail));
    }

    [Fact]
    public async Task ACancelWhileACardsFileIsReadRenamesNothing()
    {
        Put(Card + "a", 200_000);
        var plan = await AskAsync(Card, string.Empty, "a");
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                cancel.Cancel();
            }
        };

        AssertNothingRenamed(await RunAsync(plan, "b", cancel.Token));
    }
}
