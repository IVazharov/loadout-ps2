using Loadout.Bay;
using Loadout.Files;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>
/// The question is about one start, the one that runs as it is asked: another may have run the copy in the old partition, and a truthful
/// yes about that one would prove the new one's.
/// </summary>
public sealed partial class OplStartsTests
{
    private static readonly (string Path, string Text) OnDisk = (FreeHdBootCnf, BayItem(N, P));

    // What Loadout Bay tells of the next start: why the menus may have been another's, when, how and from where, and the menus before and after.
    public static TheoryData<string, string?, string, string, (string Path, string Text)[], (string Path, string Text)[]> OtherStarts => new()
    {
        { "the old copy", "300", "launcher", "+OPL", [OnDisk], [OnDisk] },
        { "the old copy, and the PS2's clock stopped", null, "launcher", "+OPL", [OnDisk], [OnDisk] },
        { "a memory card was put in", "300", "launcher", "+OPL", [OnDisk], [OnDisk, (Card1, NoItem)] },
        { "a memory card was pulled", "300", "launcher", "+OPL", [OnDisk, (Card1, NoItem)], [OnDisk] },
        { "a menu changed", "300", "launcher", "+OPL", [OnDisk], [(FreeHdBootCnf, Menu(("Loadout Bax", [N, P])))] },
        { "another launcher's item names the old one first", "300", "launcher", "+OPL", [OnDisk, (Card1, BayItem(P))], [OnDisk, (Card1, BayItem(P))] },
        { "the stick's copy", "300", "unknown", "mass0:/loadout-bay.elf", [OnDisk], [OnDisk] },
        { "a copy in a partition of its own", "300", "launcher", "hdd0:__common/loadout-bay.elf", [OnDisk], [OnDisk] },
        { "an older partition's", "300", "launcher", "+OPL0", [OnDisk], [OnDisk] },
        { "OPL's Apps tab", "300", "opl", "+OPL2", [OnDisk], [OnDisk] },
        { "Loadout", "300", "tag", "+OPL2", [OnDisk], [OnDisk] },
        { "by itself", "300", "restarted", "+OPL2", [OnDisk], [OnDisk] },
        { "the new copy once more", "300", "launcher", "+OPL2", [OnDisk], [OnDisk] },
        { "the new copy, and the clock stopped", null, "launcher", "+OPL2", [OnDisk], [OnDisk] },
    };

    [Theory]
    [MemberData(nameof(OtherStarts))]
    public void AnyOtherStartEndsTheQuestion(string why, string? started, string start, string bay, (string Path, string Text)[] before, (string Path, string Text)[] after)
    {
        Assert.NotEmpty(why);
        var asked = Seen("launcher", "+OPL2", Past, before);
        Assert.Equal((OplStart.Started, "200|Launcher|hdd0:+OPL2" + BayFile), (asked.Verdict, asked.MenuRun));
        var read = Ps2(start, bay, started, Past, after);
        foreach (var now in new[] { read, Unread(read, FreeHdBootCnf) })
        {
            // The person comes back to the question, and says yes for the start they have just made.
            Assert.Equal(asked, OplStarts.Answered(now, asked, asked.MenuRun!, byTheMenu: true));

            // The same after the look at that start, which asks about it only where it was one like the menu's from the new partition.
            var seen = OplStarts.Judge(now, asked);
            var again = (start, bay) == ("launcher", "+OPL2");
            Assert.NotEqual(asked.MenuRun, seen.MenuRun);
            if (ReferenceEquals(now, read))
            {
                Assert.Equal(again, seen.MenuRun is not null);
                Assert.Equal(again ? OplStart.Started : why == "the old copy" ? OplStart.NotWorking : OplStart.NotSeen, seen.Verdict);
            }

            Assert.Equal(seen, OplStarts.Answered(Later(now), seen, asked.MenuRun!, byTheMenu: true));
            Assert.Empty(OplStarts.Proven(seen));
        }
    }

    // As a no does: what the old copy's start told stays, while the menus do.
    [Fact]
    public void AnotherStartPutsBackThatTheMenuPassedTheNewOneBy()
    {
        (string, string)[] menus = [OnDisk, (Card1, NoItem)];
        var asked = OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, menus), Seen("launcher", "+OPL", Past, menus));
        Assert.Equal((OplStart.Started, "+OPL"), (asked.Verdict, asked.FromOld));
        foreach (var (start, bay) in new[] { ("opl", "+OPL2"), ("tag", "+OPL2"), ("unknown", "mass0:/loadout-bay.elf") })
        {
            var ended = OplStarts.Judge(Ps2(start, bay, "400", Past, menus), asked);
            Assert.Equal((OplStart.NotWorking, null, "+OPL"), (ended.Verdict, ended.MenuRun, ended.FromOld));
            ended = OplStarts.Judge(Ps2(start, bay, "400", Past, OnDisk), asked);
            Assert.Equal((OplStart.NotSeen, null, null), (ended.Verdict, ended.MenuRun, ended.FromOld));
        }
    }

    // What runs now is told only by a read made since the question was: the PS2 may have been started again meanwhile.
    [Fact]
    public void AYesNeedsAReadMadeAfterTheQuestion()
    {
        var older = Ps2("launcher", "+OPL2", "200", Past, OnDisk);
        var setup = Ps2("launcher", "+OPL2", "200", Past, OnDisk);
        var seen = OplStarts.Judge(setup, null);
        foreach (var read in new[] { setup, older, setup with { Read = null } })
        {
            Assert.Equal(seen, OplStarts.Answered(read, seen, seen.MenuRun!, byTheMenu: true));
        }

        // Where the clock tells one start from another, on any connection.
        foreach (var read in new[] { Later(setup), OnAnother(setup) })
        {
            Assert.Equal(OplStart.Proven, OplStarts.Answered(read, seen, seen.MenuRun!, byTheMenu: true).Verdict);
        }

        // One that no read asked about can't be told from any other.
        var none = seen with { Read = null };
        Assert.Equal(none, OplStarts.Answered(Later(setup), none, seen.MenuRun!, byTheMenu: true));

        // A no proves nothing, so it needs no read.
        foreach (var read in new[] { setup, setup with { Read = null }, Ps2("launcher", "+OPL", "300", Past, OnDisk) })
        {
            Assert.Equal((OplStart.NotSeen, null), (OplStarts.Answered(read, seen, seen.MenuRun!, byTheMenu: false) is var no ? no.Verdict : default, no.MenuRun));
        }
    }

    // Two starts look alike then, but one connection is to one of them.
    [Fact]
    public void WithAStoppedClockAYesCountsOnTheConnectionItWasAskedOnAlone()
    {
        var setup = Ps2("launcher", "+OPL2", null, Past, OnDisk);
        var asked = OplStarts.Judge(setup, null);
        Assert.Equal(OplStart.Started, asked.Verdict);
        var other = OnAnother(setup);
        Assert.Equal(asked, OplStarts.Answered(other, asked, asked.MenuRun!, byTheMenu: true));

        // By the same menus the start found there is asked about anew, and the yes for the first is none for it.
        var anew = OplStarts.Judge(other, asked);
        Assert.Equal((OplStart.Started, "|Launcher|hdd0:+OPL2" + BayFile + "|" + other.Read!.Connection), (anew.Verdict, anew.MenuRun));
        Assert.Equal(anew, OplStarts.Answered(Later(other), anew, asked.MenuRun!, byTheMenu: true));
        Assert.Equal(["Free HDBoot"], Launchers(Yes(other, anew)));

        // By others it may be the first start still, which was another launcher's, or a new one: neither is asked about.
        (string, string)[] changed = [(FreeHdBootCnf, NoItem), (Card1, BayItem(N))];
        var ended = OplStarts.Judge(OnAnother(Ps2("launcher", "+OPL2", null, Past, changed)), asked);
        Assert.Equal((OplStart.NotSeen, null), (ended.Verdict, ended.MenuRun));

        // On the connection itself it is that start, whatever Loadout changed meanwhile, and the yes is for the launcher of then.
        var same = Ps2("launcher", "+OPL2", null, Past, changed);
        var still = OplStarts.Judge(same, asked);
        Assert.Equal((OplStart.Started, asked.MenuRun), (still.Verdict, still.MenuRun));
        Assert.Equal(["Free HDBoot"], Launchers(Yes(same, still)));
    }

    // Of two launchers one did it. Then one card is out, and wLaunchELF starts the new copy, which only the other can have.
    [Fact]
    public void ANoLeavesAnEarlierYesAsItWas()
    {
        var known = Yes("launcher", "+OPL2", Past, OnDisk, (Card1, BayItem(N, P)));
        Assert.Equal(["Free HDBoot", "FreeMcBoot"], OneOf(known));
        var setup = Ps2("launcher", "+OPL2", "300", Past, OnDisk);
        var asked = OplStarts.Judge(setup, known);
        Assert.Equal(OplStart.Started, asked.Verdict);
        Assert.Empty(OplStarts.Proven(asked));

        var no = Answer(setup, asked, byTheMenu: false);
        var other = OplStarts.Judge(Ps2("opl", "+OPL2", "400", Past, OnDisk), asked);
        var twice = Answer(Ps2("launcher", "+OPL2", "500", Past, OnDisk), OplStarts.Judge(Ps2("launcher", "+OPL2", "500", Past, OnDisk), asked), byTheMenu: false);
        foreach (var back in new[] { no, other, twice })
        {
            Assert.Equal((OplStart.CantTell, known.MenuRun, null), (back.Verdict, back.MenuRun, back.Known));
            Assert.Equal(["Free HDBoot", "FreeMcBoot"], OneOf(back));
        }

        // The same start isn't asked about again, and a yes is for the one launcher.
        Assert.Equal(OplStart.CantTell, OplStarts.Judge(Later(setup), no).Verdict);
        var yes = Yes(setup, asked);
        Assert.Equal((OplStart.Proven, null), (yes.Verdict, yes.Known));
        Assert.Equal(["Free HDBoot"], Launchers(yes));

        // The old copy's start by the same menus takes back what was known, also while the question is open.
        Assert.Equal(OplStart.NotWorking, OplStarts.Judge(Ps2("launcher", "+OPL", "600", Past, OnDisk), asked).Verdict);
    }

    // ---- A look at which a start-up file couldn't be read, and then it isn't there any more ----

    // FreeMcBoot's settings on the card may name the new partition too, and it may be the one that did it.
    [Fact]
    public void ALauncherWhoseFileCouldntBeReadIsntForgottenOnceItsCardIsOut()
    {
        (string, string)[] menus = [OnDisk, (Card1, BayItem(N, P))];
        var setup = Unread(Ps2("launcher", "+OPL2", "200", Past, menus), Card1);
        var asked = OplStarts.Judge(setup, OplStarts.Judge(Ps2("tag", "+OPL2", "100", Past, menus), null));
        var pulled = Ps2("launcher", "+OPL2", "200", Past, OnDisk);

        // The yes before the card goes, and after it.
        var yes = Yes(setup, asked);
        Assert.Equal(OplStart.CantTell, yes.Verdict);
        foreach (var known in new[] { OplStarts.Judge(pulled, yes), Yes(pulled, OplStarts.Judge(pulled, asked)) })
        {
            Assert.Equal(OplStart.CantTell, known.Verdict);
            Assert.Equal(["Free HDBoot", "FreeMcBoot"], OneOf(known));
            Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), Apps(pulled) with { ProvenLaunchers = OplStarts.Proven(known) }));

            // The next start tells.
            var next = Ps2("launcher", "+OPL2", "300", Past, OnDisk);
            Assert.Equal(["Free HDBoot"], Launchers(Yes(next, OplStarts.Judge(next, known))));
        }
    }

    // The clock stands still, and since the start that is asked about the menu got an item for something else. The same launcher may have made
    // that start or the next, which look alike: it is asked about on the connection of now, not told for ever to start it once more.
    [Fact]
    public void WithAStoppedClockAMenuThatChangedElsewhereDoesntEndTheQuestion()
    {
        var asked = OplStarts.Judge(Ps2("launcher", "+OPL2", null, Past, OnDisk), null);
        var other = OnAnother(Ps2("launcher", "+OPL2", null, Past, (FreeHdBootCnf, Menu(("Loadout Bay", [N, P]), ("Browser", ["OSDSYS"])))));

        var anew = OplStarts.Judge(other, asked);

        Assert.Equal((OplStart.Started, "|Launcher|hdd0:+OPL2" + BayFile + "|" + other.Read!.Connection), (anew.Verdict, anew.MenuRun));
        Assert.Equal(anew, OplStarts.Answered(Later(other), anew, asked.MenuRun!, byTheMenu: true));
        Assert.Equal((OplStart.Proven, "Free HDBoot"), (Yes(other, anew) is var yes ? yes.Verdict : default, Assert.Single(Launchers(yes))));

        // With a second launcher that may have made it, it isn't known any more whose start that was.
        var two = OplStarts.Judge(OnAnother(Ps2("launcher", "+OPL2", null, Past, OnDisk, (Card1, BayItem(N)))), asked);
        Assert.Equal((OplStart.NotSeen, null), (two.Verdict, two.MenuRun));
    }
}
