using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

// A folder's delete with a damaged file, which went without a copy, cut short.
public sealed partial class FilesPutRightTests
{
    // Everything of CFG but one file, which can't be read, is copied; the PS2 goes off once so many files are gone.
    private async Task<Dictionary<string, byte[]>> CutWithDamagedAsync(string root, int gone, string damaged = "z.mkv")
    {
        var all = new Dictionary<string, byte[]> { [root + "CFG/a"] = Made(40, 1), [root + "CFG/b"] = Made(41, 2), [root + "CFG/" + damaged] = Made(42, 3) };
        foreach (var (path, bytes) in all)
        {
            _rig.Set(path, bytes);
        }

        _rig.Bay.PathReadStatus = path => path == root + "CFG/" + damaged ? BayWire.StatusIo : 0;
        _rig.Bay.DeletePlacesAReply = 1;
        var before = (await _rig.DeleteAsync(root + "CFG")).AgainDelete;
        var plan = await _rig.Runner.PlanDeleteAsync(
            await _rig.Rig.ReadAsync(PlaceOf(root)), ["CFG"], _rig.Context, new Progress<CardNews>(), CancellationToken.None, before).WaitAsync(Limit);
        Assert.Equal(["CFG/" + damaged], plan.Unread.Select(file => file.Inner));
        _rig.Bay.CutAfterSteps(gone);
        await _rig.Runner.DeleteAsync(plan, FileAnswer.Yes, new Progress<CardNews>(), CancellationToken.None).WaitAsync(Limit);
        _rig.NoCut();
        _rig.Bay.PathReadStatus = null;
        Assert.Equal(3 - gone, _rig.All(root).Count);
        return all;
    }

    // The damaged file is one of those still there, also where it is the only one.
    [Theory]
    [InlineData(Disk, 1, "2 of its 3 files are still on the PS2. 2 of the 3 files are on this PC. Put it back, or press Delete… for the rest.")]
    [InlineData(Stick, 1, "2 of its 3 files are still on the PS2. 2 of the 3 files are on this PC. Put it back, or press Delete… for the rest.")]
    [InlineData(Disk, 2, "1 of its 3 files is still on the PS2. 2 of the 3 files are on this PC. Put it back, or press Delete… for the rest.")]
    [InlineData(Stick, 2, "1 of its 3 files is still on the PS2. 2 of the 3 files are on this PC. Put it back, or press Delete… for the rest.")]
    public async Task ADamagedFileLeftByACutDeleteIsCounted(string root, int gone, string says)
    {
        var all = await CutWithDamagedAsync(root, gone);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "Deleting CFG didn't finish", says), Said(find.News));
        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(find)).News.Kind);
        Assert.All(all, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        await FindsNothingAsync();
    }

    // Where the damaged file went first, and one that was copied: only what is there is counted.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ADamagedFileThatWentIsntCounted(string root)
    {
        await CutWithDamagedAsync(root, 2, "0.mkv");
        Assert.Equal([root + "CFG/b"], _rig.All(root).Keys);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "Deleting CFG didn't finish", "1 of its 3 files is still on the PS2. 2 of the 3 files are on this PC. Put it back, or press Delete… for the rest."), Said(find.News));
    }

    // More than the damaged one there, none of it copied: a folder somebody made since.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ANewFolderOfThatNameIsStillSomebodysOwn(string root)
    {
        await CutWithDamagedAsync(root, 2);
        _rig.Set(root + "CFG/new", Made(50, 91));
        await FindsNothingAsync();
    }
}
