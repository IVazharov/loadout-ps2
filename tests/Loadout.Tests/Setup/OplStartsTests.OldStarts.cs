using Loadout.Apps;
using Loadout.Bay;
using Loadout.Files;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>
/// While a menu still starts programs from the partition OPL left (<see cref="OldStarts"/>): what OPL's settings, the Start-up menu tab and the Files tab
/// say of it, and that Finish, which they send a person to, ends it.
/// </summary>
public sealed partial class OplStartsTests
{
    private const string OplFile = "/APPS/OPL/OPNPS2LD.ELF";
    private const string OplN = "hdd0:+OPL2:pfs:" + OplFile;
    private const string OplP = "hdd0:+OPL:pfs:" + OplFile;
    private const string FinishFirst = "Loadout Bay could no longer be started. Free HDBoot's menu still starts the Loadout Bay in +OPL. Press Finish on the Files tab first.";
    private const string Unknown = "An OPL that Loadout doesn't know is on the PS2, so only the settings every OPL has are shown.";

    // After the move, with these paths of OPL's item and of Loadout Bay's, as Loadout Bay tells the files they start.
    private static SetupSnapshot AfterMove(string[] opl, string[] bay, string settings = "app_mode=1\r\n", bool known = true)
    {
        var setup = Plus(Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, Menu(("Open PS2 Loader", opl), ("Loadout Bay", bay))))), "hdd0:+OPL2/conf_opl.cfg", settings);
        var app = KnownOpl(KnownApps.Opl12Beta, "2026-10-13") with { Path = "hdd0:+OPL2/APPS/OPL", Files = [new PsAppFile("hdd0:+OPL2" + OplFile, 6000)] };
        return With(known ? setup with { Apps = [setup.Apps[0], app] } : setup with { Apps = [setup.Apps[0]] }, info => info with { LaunchPaths = [.. opl.Concat(bay).Select(path => path.Replace(":pfs:", string.Empty, StringComparison.Ordinal))] });
    }

    [Fact]
    public void TheOldCopyOfOplIsNamedUntilFinish()
    {
        var before = AfterMove([OplP], [P]);
        var builds = OplBuilds.Of(before);

        // Its file isn't read: another build than the one in use may number Default Menu otherwise.
        Assert.Equal((true, OplNumbering.Mixed, 2), (builds.AnyUnknown, builds.Numbering, builds.All.Count));
        Assert.Equal("Free HDBoot's menu still starts the old copy of OPL in +OPL. After Finish, on the Files tab, all settings show.", OplForm.From(before).UnknownNote);

        // As Finish leaves it: the old path only where the new one is gone.
        var after = before.With(OplMenus.PlanAsRead(before, ["+OPL"], "+OPL2", drops: false).Changes.Single().Files);
        after = With(after, info => info with { LaunchPaths = [.. new[] { OplN, OplP, N, P }.Select(path => path.Replace(":pfs:", string.Empty, StringComparison.Ordinal))] });
        Assert.Equal((false, OplNumbering.New, string.Empty), (OplBuilds.Of(after).AnyUnknown, OplBuilds.Of(after).Numbering, OplForm.From(after).UnknownNote));
    }

    // Finish does nothing for these, so it isn't named.
    [Fact]
    public void AnotherOplStaysOneLoadoutDoesntKnow()
    {
        // OPL's new partition doesn't have that file.
        Assert.Equal(Unknown, OplForm.From(AfterMove([OplP], [P], known: false)).UnknownNote);

        // A second one beside it that Finish leaves.
        var two = AfterMove([OplP], [P]);
        two = With(two, info => info with { LaunchPaths = [.. info.LaunchPaths, "mc0:/OPL/OPNPS2LD.ELF"] });
        Assert.Equal(Unknown, OplForm.From(two).UnknownNote);

        // The old one first, though the new one is an item's next choice: that is the one that starts.
        Assert.True(OplBuilds.Of(AfterMove([OplP, OplN], [P])).AnyUnknown);

        // While a change isn't over, nothing is said of Finish.
        Assert.Equal(Unknown, OplForm.From(With(AfterMove([OplP], [P]), info => info with { OplMove = info.OplMove! with { Now = OplMoveNow.Stopped } })).UnknownNote);
    }

    // The rule about the last way stays as strict; its words name what helps: the menu has the item already.
    [Fact]
    public void WhatKeepsTheLastWayNamesFinish()
    {
        var before = AfterMove([OplP], [P]);

        Assert.Equal("Off would leave no way to start Loadout Bay: press Finish on the Files tab first.", OplForm.From(before).AppsRefusal);
        Assert.Equal(FinishFirst, DeleteFiles.WhyLastWay(before, ["hdd0:+OPL2/APPS/Loadout-Bay"]));

        // Without the Loadout Bay in a partition OPL left there is nothing to finish for it.
        var other = AfterMove([OplP], ["mc0:/APPS/OTHER.ELF"]);
        Assert.Equal("Off would leave no way to start Loadout Bay: first add it to Free HDBoot's menu on the Start-up menu tab.", OplForm.From(other).AppsRefusal);
        Assert.Equal(FilesTexts.LastWay, DeleteFiles.WhyLastWay(other, ["hdd0:+OPL2/APPS/Loadout-Bay"]));
    }

    [Fact]
    public void TheStartUpMenuTabNamesFinishToo()
    {
        var before = AfterMove([OplN], [P], "app_mode=0\r\n");
        var session = MenuSession.From(StartupMenus.Of(before).Menus.Single(), before);

        // The row says itself that it starts the one in +OPL.
        Assert.Equal("loadout-bay.elf in +OPL", session.Rows[1].Starts);
        Assert.Equal((false, "First: Start it from +OPL2, above."), (session.Rows[1].RemoveEnabled, session.Rows[1].RemoveWhy));

        // By the name of the button the tab shows above it, by how many items it is about; where there is none, by Finish.
        Assert.Equal("Start it from +OPL2", Assert.Single(OplMenus.NotesOf(before, session.Menu)).Button);
        Assert.Equal("First: Start them from +OPL2, above.", FilesTexts.FinishFirst(FilesTexts.StartThemFrom("+OPL2")));
        Assert.Equal("Loadout Bay could no longer be started. Press Finish on the Files tab first.", FilesTexts.FinishFirst(null));
    }

    // PS2BBL has buttons, and no menu.
    [Fact]
    public void ButtonsStartItInThePlural() => Assert.Equal(
        "Loadout Bay could no longer be started. PS2BBL's buttons still start the Loadout Bay in +OPL. Press Finish on the Files tab first.", FilesTexts.BayStartsFromOld("PS2BBL's buttons", true, "+OPL"));
}
