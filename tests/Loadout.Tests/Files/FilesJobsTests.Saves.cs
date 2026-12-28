using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Files.PutRightRig;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// What may hold saves never goes without a copy (<see cref="SavesRule"/>), whatever comes with it: damage beside other damage, a read-only
/// mark on the stick, a drop over it, and what a pulled-out drop of it left.
/// </summary>
public sealed partial class FilesJobsTests
{
    private byte[][] CopiesOf(string path) => [.. _rig.Rig.Copies.Versions(path, _rig.Key, _rig.Mark(path)).Select(copy => File.ReadAllBytes(copy.File))];

    // Beside a damaged file that may go after its question, a save that can't be read keeps both, and no question offers to lose it.
    [Theory]
    [InlineData("a.txt", 2)]
    [InlineData("z.txt", 1)]
    public Task ADamagedSaveIsNeverAskedToGoForGood(string beside, int questions) => RunAsync(async () =>
    {
        _rig.Set(Stick + beside, Made(30, 1));
        _rig.Set(Stick + "ff.psu", Made(60, 2));
        await OpenStickAsync();
        _files.Select([beside, "ff.psu"]);
        _rig.Bay.PathReadStatus = path => path == Stick + beside || path == Stick + "ff.psu" ? BayWire.StatusIo : 0;
        await _jobs.DeleteAsync();
        Assert.Equal(questions, _page.Asked.Count);
        Assert.DoesNotContain(_page.Asked.SelectMany(question => question.Items), item => item == FilesTexts.CantBeRead("ff.psu"));
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy ff.psu to this PC"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.NotNull(_rig.Get(Stick + beside));
        Assert.NotNull(_rig.Get(Stick + "ff.psu"));
        Assert.Empty(CopiesOf(Stick + "ff.psu"));
    });

    // Marked read-only too, the mark alone is told, and with the mark off the damage keeps it.
    [Fact]
    public Task ADamagedSaveMarkedReadOnlyIsOffByItsMark() => RunAsync(async () =>
    {
        _rig.Set(Stick + "ff.psu", Made(60, 2));
        await OpenStickAsync();
        _files.Select(["ff.psu"]);
        _rig.Bay.PathReadStatus = path => path == Stick + "ff.psu" ? BayWire.StatusIo : 0;
        _rig.Bay.MarkedReadOnly.Add(Stick + "ff.psu");
        await _jobs.DeleteAsync();
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Warn, "ff.psu" + Marked), (_page.Result!.News.Kind, _page.Result.News.Detail));

        _rig.Bay.MarkedReadOnly.Clear();
        await _jobs.DeleteAsync();
        Assert.False(Assert.Single(_page.Asked).Destructive);
        Assert.Equal(CardNewsKind.Error, _page.Result!.News.Kind);
        Assert.NotNull(_rig.Get(Stick + "ff.psu"));
    });

    // What a pulled-out drop of a save left is Loadout's own unfinished copy, which goes without a copy for any other file. Of a save it may be all there is.
    [Theory]
    [InlineData("big.dat", false)]
    [InlineData("ff.psu", true)]
    [InlineData("SLES_544.39_0.bin", true)]
    public Task WhatAPulledOutDropOfASaveLeftIsCopiedBeforeItGoes(string name, bool copied) => RunAsync(async () =>
    {
        await OpenAsync("+OPL");
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, 2);
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile(name, 3 * BayWire.FileChunkMaxBytes)]);
        Assert.Equal("The USB stick isn't in the PS2 any more", _page.Result!.News.Headline);

        _rig.Bay.StickOut = false;
        await OpenStickAsync();
        var part = _rig.Get(Stick + name + ".part")!;
        Assert.Equal(FileRowState.Unfinished, _files.Pane.Rows.Single(row => row.Name == name + ".part").State);
        _files.Select([name + ".part"]);
        await _jobs.DeleteAsync();
        Assert.Equal((CardNewsKind.Ok, copied), (_page.Result!.News.Kind, _page.Result.ShowOnPc is not null));
        Assert.Null(_rig.Get(Stick + name + ".part"));
        var copies = CopiesOf(Stick + name + ".part");
        Assert.Equal(copied ? 1 : 0, copies.Length);
        Assert.All(copies, copy => Assert.Equal(part, copy));
    });

    // A drop over a save, pulled out in its bytes and dropped once more: the older .bak that goes with it is on this PC whole, and the .part the
    // first one left is written over as any of Loadout's own.
    [Fact]
    public Task ADropOverASavePulledOutAndDroppedAgainLosesNoVersion() => RunAsync(async () =>
    {
        var (old, older) = (Made(60, 2), Made(35, 8));
        _rig.Set(Stick + "ff.psu", old);
        _rig.Set(Stick + "ff.psu.bak", older);
        await OpenStickAsync();
        var file = PcFile("ff.psu", 3 * BayWire.FileChunkMaxBytes);
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, 2);
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [file]);
        Assert.Equal("The USB stick isn't in the PS2 any more", _page.Result!.News.Headline);
        Assert.Equal(old, _rig.Get(Stick + "ff.psu"));
        Assert.Equal(older, _rig.Get(Stick + "ff.psu.bak"));

        _rig.Bay.StickOut = false;
        await OpenStickAsync();
        Assert.NotNull(_rig.Get(Stick + "ff.psu.part"));
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [file]);
        Assert.Equal((CardNewsKind.Ok, 2), (_page.Result!.News.Kind, _page.Asked.Count));
        Assert.All(_page.Asked, question => Assert.Contains(question.Items, item => item.StartsWith("Deletes ff.psu.bak ", StringComparison.Ordinal) && item.EndsWith(" This PC keeps a copy first.", StringComparison.Ordinal)));
        Assert.Equal(await File.ReadAllBytesAsync(file), _rig.Get(Stick + "ff.psu"));
        Assert.Equal(old, _rig.Get(Stick + "ff.psu.bak"));
        Assert.Null(_rig.Get(Stick + "ff.psu.part"));
        Assert.Contains(older, CopiesOf(Stick + "ff.psu.bak"));
        Assert.Contains(old, CopiesOf(Stick + "ff.psu"));
        Assert.Empty(CopiesOf(Stick + "ff.psu.part"));
    });

    // Its older .bak marked read-only is named by the mark, before a byte is sent, and nothing changes.
    [Fact]
    public Task ADropOverASaveWhoseBakIsMarkedNamesTheBak() => RunAsync(async () =>
    {
        var (old, older) = (Made(60, 2), Made(35, 8));
        _rig.Set(Stick + "ff.psu", old);
        _rig.Set(Stick + "ff.psu.bak", older);
        _rig.Bay.MarkedReadOnly.Add(Stick + "ff.psu.bak");
        await OpenStickAsync();
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile("ff.psu", 77)]);
        Assert.Contains("ff.psu.bak" + Marked, _page.Result!.News.Detail, StringComparison.Ordinal);
        Assert.NotEqual(CardNewsKind.Ok, _page.Result.News.Kind);
        Assert.DoesNotContain(BayWire.CommandPathWrite, _rig.Bay.Commands);
        Assert.Equal(old, _rig.Get(Stick + "ff.psu"));
        Assert.Equal(older, _rig.Get(Stick + "ff.psu.bak"));
    });

    // A .bak that counts by its length alone, as one of OPL's cards that a file of another length was put over: marked, that is told before a byte is sent, and
    // the other files go; deleted by itself it is off by its mark; with the mark off the replace takes it once its copy is on this PC.
    [Fact]
    public Task ACardsBakByItsLengthIsToldByItsMarkAndKeptWithoutIt() => RunAsync(async () =>
    {
        var (old, older) = (Made(60, 2), Made(8 << 20, 8));
        _rig.Set(Stick + "g.bin", old);
        _rig.Set(Stick + "g.bin.bak", older);
        _rig.Set(Stick + "h.txt", Made(5, 4));
        _rig.Bay.MarkedReadOnly.Add(Stick + "g.bin.bak");
        await OpenStickAsync();
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile("g.bin", 77), PcFile("h.txt", 78)]);

        Assert.Contains(_page.Asked.SelectMany(question => question.Items), item => item.StartsWith("Deletes g.bin.bak ", StringComparison.Ordinal) && item.EndsWith(" This PC keeps a copy first.", StringComparison.Ordinal));
        Assert.Contains("g.bin.bak" + Marked, _page.Result!.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(_rig.Bay.PathWrites, write => write.Path.StartsWith(Stick + "g.bin", StringComparison.Ordinal));
        Assert.Equal(old, _rig.Get(Stick + "g.bin"));
        Assert.Equal(older, _rig.Get(Stick + "g.bin.bak"));
        Assert.Null(_rig.Get(Stick + "g.bin.part"));
        Assert.Equal(78, _rig.Get(Stick + "h.txt")!.Length);
        Assert.Empty(CopiesOf(Stick + "g.bin"));
        Assert.Empty(CopiesOf(Stick + "g.bin.bak"));
        Assert.Empty(_rig.Open);

        _files.Select(["g.bin.bak"]);
        await _jobs.DeleteAsync();
        Assert.Contains("g.bin.bak" + Marked, _page.Result!.News.Detail, StringComparison.Ordinal);
        Assert.Equal(older, _rig.Get(Stick + "g.bin.bak"));

        _rig.Bay.MarkedReadOnly.Clear();
        await ReadAgainAsync();
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile("g.bin", 77)]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(old, _rig.Get(Stick + "g.bin.bak"));
        Assert.Equal(older, Assert.Single(CopiesOf(Stick + "g.bin.bak")));
    });

    // Another program's marked .part is told before the first byte too.
    [Fact]
    public Task AnotherProgramsMarkedPartIsToldBeforeTheFirstByte() => RunAsync(async () =>
    {
        var part = Made(35, 8);
        _rig.Set(Stick + "APPS/NEW.ELF.part", part);
        _rig.Bay.MarkedReadOnly.Add(Stick + "APPS/NEW.ELF.part");
        await OpenStickAsync();
        await _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("NEW.ELF", 77)]);
        Assert.Contains("NEW.ELF.part" + Marked, _page.Result!.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Bay.PathWrites);
        Assert.Equal(part, _rig.Get(Stick + "APPS/NEW.ELF.part"));
    });

    // The file replaced is only given the name .bak, so its own mark keeps nothing.
    [Fact]
    public Task AFileMarkedReadOnlyItselfIsReplaced() => RunAsync(async () =>
    {
        _rig.Bay.MarkedReadOnly.Add(Stick + "APPS/BOOT.ELF");
        await OpenStickAsync();
        await _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("BOOT.ELF", 77)]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(77, _rig.Get(Stick + "APPS/BOOT.ELF")!.Length);
    });

    // Loadout Bay reads no start-up menu over 32 KB, but the launcher may: deleted, Put it back undoes it, as its question says.
    [Fact]
    public Task AStartUpMenuOver32KbCanBePutBack() => RunAsync(async () =>
    {
        var setup = Starting("w|hdd0:+OPL:pfs:/APPS/X.ELF");
        var menu = Made(40 << 10, 1);
        _rig.Folder(FreeHdBootCnf[..FreeHdBootCnf.LastIndexOf('/')]);
        _rig.Set(FreeHdBootCnf, menu);
        _rig.Bay.Partitions = [new("__sysconf", 128), .. _rig.Bay.Partitions!];
        _rig.Bay.PlaceSpaces["hdd0:__sysconf"] = new(128 << 20, 100 << 20, 8192, true, 0);
        await OpenAsync("USB stick in the PS2", Context(setup));
        Assert.True(_files.ShowFile(FreeHdBootCnf));
        await ReadAgainAsync();
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.EndsWith(" Put it back, beside the result, undoes it.", Assert.Single(_page.Asked).Body, StringComparison.Ordinal);
        Assert.Null(_rig.Get(FreeHdBootCnf));
        var deleted = _page.Result;
        await ReadAgainAsync();
        await _jobs.PutBackAsync(deleted);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(menu, _rig.Get(FreeHdBootCnf));
    });

    // Restore… of the .bak beside such a file too.
    [Fact]
    public Task AnOlderVersionOver32KbCanBeRestored() => RunAsync(async () =>
    {
        var older = Made(40 << 10, 2);
        _rig.Set(Disk + "conf_opl.cfg", Made(100, 1));
        _rig.Set(Disk + "conf_opl.cfg.bak", older);
        await OpenAsync("+OPL", Context(Snapshot(_rig.Bay.ConsoleInfo, FileOf(Disk + "conf_opl.cfg", "x=1"))));
        _files.Select(["conf_opl.cfg"]);
        await _jobs.RestoreVersionAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(older, _rig.Get(Disk + "conf_opl.cfg"));
    });

    // On a memory card the save's .bak and the .part the first try left are the room of the drop once more.
    [Fact]
    public Task ADropOverASaveOnAFullCardTakesTheRoomOfWhatGoes() => RunAsync(async () =>
    {
        const int Free = 400 << 10;
        void Has(long free) => _rig.Bay.PlaceSpaces[Card] = new(8 << 20, free, 1024, true, 0);
        var (old, older) = (Made(60 << 10, 2), Made(35 << 10, 8));
        _rig.Set(Card + "ff.psu", old);
        _rig.Set(Card + "ff.psu.bak", older);
        Has(Free);
        await OpenAsync("Memory card 1");
        var file = PcFile("ff.psu", 3 * BayWire.FileChunkMaxBytes);
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, 2);
        await _jobs.DropAsync(new DropInto(Place.Card(0), string.Empty), [file]);
        Assert.Equal("Memory card 1 isn't in the PS2 any more", _page.Result!.News.Headline);

        _rig.TheCard.TakenOut = false;
        var left = _rig.Get(Card + "ff.psu.part")!.Length;
        Has(Free - left);
        await OpenAsync("Memory card 1");
        await _jobs.DropAsync(new DropInto(Place.Card(0), string.Empty), [file]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(await File.ReadAllBytesAsync(file), _rig.Get(Card + "ff.psu"));
        Assert.Contains(older, CopiesOf(Card + "ff.psu.bak"));
        Assert.Contains(old, CopiesOf(Card + "ff.psu"));
    });

    // A remove held by closing's question looks at everything again after it: a save that came meanwhile has no copy, so nothing goes. With nothing new
    // the damaged one goes, as the question named it, and the other has its copy.
    [Theory]
    [InlineData("checks", true)]
    [InlineData("looks", true)]
    [InlineData("checks", false)]
    [InlineData("looks", false)]
    public Task ARemoveHeldByClosingLosesNoSave(string at, bool comes) => RunAsync(async () =>
    {
        MediaIsThere();
        _rig.Set(Media + "/saves/Mcd001.ps2", Made(60, 2));
        _rig.Set(Media + "/saves/Mcd002.ps2", Made(62, 4));
        _rig.Bay.PathReadStatus = path => path == Media + "/saves/Mcd002.ps2" ? BayWire.StatusIo : 0;
        await OpenStickAsync();
        var closing = ClosesAt(at);
        var job = _jobs.RemovePartitionAsync(MediaPlace);
        Assert.Equal((null, NothingRemoved), await closing);
        await AMinuteAsync();
        if (comes)
        {
            _rig.Set(Media + "/saves/ff.psu", Made(63, 5));
        }

        _jobs.GoOn();
        await job;
        var question = Assert.Single(_page.Asked);
        Assert.Equal(["saves/Mcd002.ps2 can't be read to its end"], question.Items);
        Assert.Empty(question.Choices);
        Assert.Equal((comes, comes ? 0 : 1), (IsOnDisk("+MEDIA"), _rig.Bay.PartitionsRemoved.Count));
        var kept = Directory.Exists(_rig.Rig.Kept) ? Directory.GetFiles(_rig.Rig.Kept, "Mcd001.ps2", SearchOption.AllDirectories) : [];
        Assert.Equal(comes ? 0 : 1, kept.Length);
        Assert.Equal(comes, _page.Result!.News.Kind != CardNewsKind.Ok);
        Assert.Equal(!comes, _page.Result.News.Detail.StartsWith("saves/Mcd002.ps2 is gone for good, with any saves in it.", StringComparison.Ordinal));
    });
}
