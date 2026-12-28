using System.Buffers.Binary;
using System.Text;
using Loadout.Fakes;

namespace Loadout.Bay;

public sealed class BayBrowseTests
{
    private const string Folder = "mass0:/X";

    private static readonly BayVerdict Free = new(BayPathClass.Free, string.Empty);

    // A PATH_BROWSE reply as ps2/src/browse.c writes it: the header, the table, then each entry padded to 4 bytes.
    private static byte[] BrowseReply(
        int total, int leftOut, (byte Class, byte Reason) newFile, (byte Class, byte Reason) newFolder, string[] table,
        params (uint Flags, uint Size, uint Modified, string Wire)[] entries)
    {
        var bytes = new List<byte>(new byte[BayWire.BrowseHeaderBytes]);
        var header = bytes.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)total);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)entries.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)leftOut);
        header[12] = newFile.Class;
        header[13] = newFile.Reason;
        header[14] = newFolder.Class;
        header[15] = newFolder.Reason;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)table.Length);
        bytes = [.. header];
        foreach (var reason in table)
        {
            var field = new byte[BayWire.PathReasonBytes];
            Encoding.UTF8.GetBytes(reason).CopyTo(field, 0);
            bytes.AddRange(field);
        }

        foreach (var (flags, size, modified, wire) in entries)
        {
            var entry = new byte[(BayWire.BrowseEntryFixedBytes + wire.Length + 3) & ~3];
            BinaryPrimitives.WriteUInt32LittleEndian(entry, flags);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), size);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), modified);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(12), (ushort)wire.Length);
            Encoding.ASCII.GetBytes(wire).CopyTo(entry, BayWire.BrowseEntryFixedBytes);
            bytes.AddRange(entry);
        }

        return [.. bytes];
    }

    private static uint Flags(bool folder, BayPathClass pathClass, int reason, bool keeps = false, ushort mode = 0) =>
        (folder ? BayWire.BrowseFlagFolder : 0) | ((uint)pathClass << BayWire.BrowseClassShift) | ((uint)reason << BayWire.BrowseReasonShift)
        | (keeps ? BayWire.BrowseFlagKeepsBak : 0) | ((uint)mode << BayWire.BrowseModeShift);

    [Fact]
    public void ABrowseReplyIsReadAsLoadoutBayWritesIt()
    {
        var reply = BrowseReply(
            7,
            2,
            (1, 1),
            (1, 1),
            ["Loadout asks before it changes a memory card.", "A launcher reads its settings from this file."],
            (Flags(true, BayPathClass.Confirm, 1, mode: 0x8427), 0, 0, "BASLUS-21005KH2S00"),
            (Flags(false, BayPathClass.Confirm, 2, keeps: true), 3000, 849098096, "FREEMCB.CNF"),
            (Flags(false, BayPathClass.Free, 0), 0xFFFFFFFF, 0, "Pok%C3%A9mon%5B1%5D.iso"));

        var page = BayWire.ReadPathBrowse(reply);

        Assert.Equal(7, page.Total);
        Assert.Equal(2, page.LeftOut);
        Assert.Equal(new BayVerdict(BayPathClass.Confirm, "Loadout asks before it changes a memory card."), page.NewFile);
        Assert.Equal(page.NewFile, page.NewFolder);
        Assert.Equal(3, page.Entries.Count);
        var save = page.Entries[0];
        Assert.True(save.IsFolder);
        Assert.Equal("BASLUS-21005KH2S00", save.Name);
        Assert.Equal((ushort)0x8427, save.Mode);
        Assert.Null(save.Modified);
        Assert.False(save.KeptAsBak);
        var settings = page.Entries[1];
        Assert.Equal(new BayVerdict(BayPathClass.Confirm, "A launcher reads its settings from this file."), settings.Verdict);
        Assert.True(settings.KeptAsBak);
        Assert.Equal(3000u, settings.Size);
        Assert.Equal(BayWire.PathEpoch.AddSeconds(849098096), settings.Modified);
        var odd = page.Entries[2];
        Assert.Equal("Pok\u00C3\u00A9mon[1].iso", odd.Name);
        Assert.Equal("Pok\u00E9mon[1].iso", BayWire.NameText(odd.Name));
        Assert.Equal("Pok%C3%A9mon%5B1%5D.iso", odd.Wire);
        Assert.Equal(Free, odd.Verdict);
        Assert.Equal(0xFFFFFFFFu, odd.Size);
    }

    [Fact]
    public void ABrowseReplyOfTheWrongFormIsRefused()
    {
        string[] table = ["A reason."];
        // A reason index past the table, a class past Never, a name's length past the reply, an empty reason in the table,
        // more entries than the total, bytes after the last entry, and a name that isn't a wire name.
        byte[][] wrong =
        [
            BrowseReply(1, 0, (0, 0), (0, 0), table, (Flags(false, BayPathClass.Confirm, 2), 1, 0, "a")),
            BrowseReply(1, 0, (0, 0), (0, 0), table, ((3u << BayWire.BrowseClassShift), 1, 0, "a")),
            BrowseReply(1, 0, (0, 2), (0, 0), table, (0, 1, 0, "a")),
            BrowseReply(1, 0, (0, 0), (0, 0), [string.Empty], (0, 1, 0, "a")),
            BrowseReply(0, 0, (0, 0), (0, 0), table, (0, 1, 0, "a")),
            [.. BrowseReply(1, 0, (0, 0), (0, 0), table, (0, 1, 0, "a")), 0, 0, 0, 0],
            BrowseReply(1, 0, (0, 0), (0, 0), table, (0, 1, 0, "a%ZZ")),
            BrowseReply(1, 0, (0, 0), (0, 0), table, (0, 1, 0, "a%2Fb")),
        ];
        var cut = BrowseReply(1, 0, (0, 0), (0, 0), table, (0, 1, 0, "abcdef"));

        foreach (var reply in wrong.Append(cut[..^4]))
        {
            Assert.Throws<InvalidDataException>(() => BayWire.ReadPathBrowse(reply));
        }
    }

    [Fact]
    public void TheClassesRequestIsWrittenAsLoadoutBayReadsItAndHoldsWhatFits()
    {
        (string, bool)[] items = [("New", true), ("New/BOOT.ELF", false), ("a%5Bb.txt", false)];

        var request = BayWire.WritePathClassesRequest("hdd0:+OPL/APPS", items, 0, out var taken);

        Assert.Equal(3, taken);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(request));
        Assert.Equal("hdd0:+OPL/APPS", BayWire.NulText(request.AsSpan(4, BayWire.PathFieldBytes)));
        Assert.Equal("New/\0New/BOOT.ELF\0a%5Bb.txt\0", Encoding.ASCII.GetString(request.AsSpan(BayWire.PathFieldsBytes)));

        // As many as a request holds: the rest go in the next one.
        var many = Enumerable.Range(0, 4000).Select(i => ("Folder/" + i.ToString("D20", System.Globalization.CultureInfo.InvariantCulture), false)).ToArray();
        var first = BayWire.WritePathClassesRequest("mass0:/", many, 0, out var firstTaken);
        var second = BayWire.WritePathClassesRequest("mass0:/", many, firstTaken, out var secondTaken);
        Assert.True(first.Length <= BayWire.MaxRequestBytes && second.Length <= BayWire.MaxRequestBytes);
        Assert.True(first.Length + 28 > BayWire.MaxRequestBytes);
        Assert.Equal(4000, firstTaken + secondTaken);
        Assert.StartsWith("Folder/" + firstTaken.ToString("D20", System.Globalization.CultureInfo.InvariantCulture) + "\0", Encoding.ASCII.GetString(second.AsSpan(BayWire.PathFieldsBytes)), StringComparison.Ordinal);

        foreach (var bad in new[] { string.Empty, "/a", "a//b", "a/", "Pok\u00E9mon" })
        {
            Assert.Throws<ArgumentException>(() => BayWire.WritePathClassesRequest("mass0:/", [(bad, false)], 0, out _));
        }
    }

    [Fact]
    public void AClassesReplyIsReadInOrder()
    {
        var reply = new byte[BayWire.ClassesHeaderBytes + BayWire.PathReasonBytes + 12];
        BinaryPrimitives.WriteUInt32LittleEndian(reply, 3);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(4), 1);
        Encoding.UTF8.GetBytes("Loadout Bay keeps itself here.").CopyTo(reply, BayWire.ClassesHeaderBytes);
        var values = reply.AsSpan(BayWire.ClassesHeaderBytes + BayWire.PathReasonBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(values, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(values[4..], 2 | (1 << 8));
        BinaryPrimitives.WriteUInt32LittleEndian(values[8..], 0);

        Assert.Equal([Free, new BayVerdict(BayPathClass.Never, "Loadout Bay keeps itself here."), Free], BayWire.ReadPathClasses(reply));

        BinaryPrimitives.WriteUInt32LittleEndian(values[8..], 1 | (2 << 8));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathClasses(reply));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathClasses(reply.AsSpan(0, reply.Length - 4)));
    }

    // A Loadout Bay whose PATH_BROWSE carries the stick's mark, as BrowseAsync reads it only from such a one.
    private static FakeLoadoutBay MarkingBay() => new(version: LoadoutBayClient.StickMarkBayVersion);

    // A Loadout Bay whose stick holds the folder X with these files.
    private static FakeLoadoutBay BayWithFolder(int files)
    {
        var bay = MarkingBay();
        bay.PathFolders.Add(Folder);
        for (var i = 0; i < files; i++)
        {
            bay.PathFiles[Folder + "/f" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)] = new byte[i % 7];
        }

        return bay;
    }

    [Fact]
    public async Task AFolderIsReadWholeAcrossItsPages()
    {
        using var bay = BayWithFolder(600);
        bay.PathFolders.Add(Folder + "/Sub");
        bay.PathFiles[Folder + "/bad "] = [1];
        bay.Verdicts = path => path switch
        {
            Folder + "/*" => new BayVerdict(BayPathClass.Confirm, "Loadout couldn't read the launcher's settings, so this file might start the PS2."),
            Folder + "/*/" => Free,
            Folder + "/Sub/" => new BayVerdict(BayPathClass.Never, "Loadout Bay keeps itself here."),
            Folder + "/f0003" => new BayVerdict(BayPathClass.Confirm, "The PS2's start-up menu starts this file."),
            _ => Free,
        };
        bay.KeepsAsBak = path => path == Folder + "/f0003";
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var browse = await client.BrowseAsync(Folder);

        Assert.Equal(601, browse.Entries.Count);
        Assert.Equal(2, bay.Commands.Count(command => command == BayWire.CommandPathBrowse));
        Assert.Equal(1, browse.LeftOut);
        Assert.Equal(BayPathClass.Confirm, browse.NewFile.Class);
        Assert.Equal(Free, browse.NewFolder);
        Assert.Equal(new BayVerdict(BayPathClass.Never, "Loadout Bay keeps itself here."), browse.Entries.Single(entry => entry.Name == "Sub").Verdict);
        var launched = browse.Entries.Single(entry => entry.Name == "f0003");
        Assert.Equal(new BayVerdict(BayPathClass.Confirm, "The PS2's start-up menu starts this file."), launched.Verdict);
        Assert.True(launched.KeptAsBak);
        Assert.Equal(3u, launched.Size);
        Assert.Equal(600, browse.Entries.Count(entry => !entry.IsFolder));
        Assert.Equal(browse.Entries.Count, browse.Entries.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task APageEndsWhereItsTableHasNoIndexLeftAndTheNextGoesOn()
    {
        using var bay = BayWithFolder(40);
        bay.Verdicts = path => path.StartsWith(Folder + "/f", StringComparison.Ordinal)
            ? new BayVerdict(BayPathClass.Confirm, "Reason " + path[^4..] + ".")
            : Free;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var browse = await client.BrowseAsync(Folder);

        Assert.Equal(40, browse.Entries.Count);
        Assert.Equal(3, bay.Commands.Count(command => command == BayWire.CommandPathBrowse));
        Assert.All(browse.Entries, entry => Assert.Equal("Reason " + entry.Name[^4..] + ".", entry.Verdict.Reason));
    }

    [Fact]
    public async Task AFolderThatChangesBetweenPagesIsReadAgainNotJoined()
    {
        using var bay = BayWithFolder(600);
        var browses = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && ++browses == 2)
            {
                bay.PathFiles[Folder + "/new"] = [1];
            }
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.BrowseAsync(Folder));

        Assert.Equal("The files in X changed while they were listed. Try again.", error.Message);
        Assert.False(error.NeedsNewerBay);
    }

    [Fact]
    public async Task AFolderWhoseNamesLeftOutChangeBetweenPagesIsReadAgainNotJoined()
    {
        // A name no path can carry, added between the pages: the total stays, the names left out don't.
        using var bay = BayWithFolder(600);
        var browses = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && ++browses == 2)
            {
                bay.PathFiles[Folder + "/bad "] = [1];
            }
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.BrowseAsync(Folder));

        Assert.Equal("The files in X changed while they were listed. Try again.", error.Message);
        Assert.Equal(2, browses);
    }

    [Fact]
    public async Task PagesThatBringMoreEntriesThanTheTotalAreNotJoined()
    {
        // A Loadout Bay that sends the second page from ten entries before the one asked: 512 and 98 make more than 600.
        using var bay = BayWithFolder(600);
        bay.BrowseFrom = first => first == 0 ? 0 : first - 10;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.BrowseAsync(Folder));

        Assert.Equal("The files in X changed while they were listed. Try again.", error.Message);
        Assert.Equal(2, bay.Commands.Count(command => command == BayWire.CommandPathBrowse));
    }

    [Fact]
    public async Task AClassesReplyThatAnswersMorePathsThanWereSentIsRefused()
    {
        using var bay = BayWithFolder(0);
        bay.ClassesExtra = 1;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ClassifyPathsAsync(Folder, [("a.txt", false), ("b.txt", false)]));

        Assert.Equal("Loadout Bay's answer about a copy's classes has the wrong form.", error.Message);
        Assert.Single(bay.ClassesRequests);
    }

    [Fact]
    public async Task ALoadoutBayWithoutTheCommandsNeedsANewerOne()
    {
        using var bay = BayWithFolder(3);
        bay.KnowsBrowse = false;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var browse = await Assert.ThrowsAsync<LoadoutBayException>(() => client.BrowseAsync(Folder));
        var classes = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ClassifyPathsAsync(Folder, [("a.txt", false)]));

        Assert.True(browse.NeedsNewerBay);
        Assert.True(classes.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotImplemented, browse.Status);
    }

    [Fact]
    public async Task ABrowseOfNothingThereSaysSo()
    {
        using var bay = BayWithFolder(0);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.BrowseAsync("mass0:/Gone"));

        Assert.Equal(BayWire.StatusNotFound, error.Status);
        Assert.Contains("nothing at Gone", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheClassesOfACopysItemsComeInOrderOverAsManyRepliesAsTheyNeed()
    {
        using var bay = BayWithFolder(0);
        bay.ClassesAnswered = 3;
        bay.Verdicts = path => path.EndsWith('/')
            ? new BayVerdict(BayPathClass.Confirm, "Folder " + path + ".")
            : path.EndsWith(".ELF", StringComparison.Ordinal) ? new BayVerdict(BayPathClass.Never, "Never " + path + ".") : Free;
        (string, bool)[] items = [("A", true), ("A/x.ELF", false), ("A/y.txt", false), ("B", true), ("B/z.ELF", false), ("c.txt", false), ("d%5Be%5D.txt", false)];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var verdicts = await client.ClassifyPathsAsync(Folder, items);

        Assert.Equal(
            [
                new BayVerdict(BayPathClass.Confirm, "Folder mass0:/X/A/."), new BayVerdict(BayPathClass.Never, "Never mass0:/X/A/x.ELF."), Free,
                new BayVerdict(BayPathClass.Confirm, "Folder mass0:/X/B/."), new BayVerdict(BayPathClass.Never, "Never mass0:/X/B/z.ELF."), Free, Free,
            ],
            verdicts);
        Assert.Equal(3, bay.ClassesRequests.Count);
        Assert.Equal(["A/", "A/x.ELF", "A/y.txt", "B/", "B/z.ELF", "c.txt", "d%5Be%5D.txt"], bay.ClassesRequests[0]);
        Assert.Equal(["B/", "B/z.ELF", "c.txt", "d%5Be%5D.txt"], bay.ClassesRequests[1]);
        Assert.Equal(["d%5Be%5D.txt"], bay.ClassesRequests[2]);
        Assert.Empty(await client.ClassifyPathsAsync(Folder, []));
        Assert.Equal(3, bay.ClassesRequests.Count);
    }

    [Fact]
    public async Task ACopyOfManyItemsIsJudgedInRequestsThatFit()
    {
        using var bay = BayWithFolder(0);
        var items = Enumerable.Range(0, 5000).Select(i => ("Folder/" + i.ToString("D20", System.Globalization.CultureInfo.InvariantCulture), false)).ToArray();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var verdicts = await client.ClassifyPathsAsync(Folder, items);

        Assert.Equal(5000, verdicts.Count);
        // Each item takes 28 bytes of a request: 2349 of them fit beside the folder's 260.
        Assert.Equal(3, bay.ClassesRequests.Count);
        Assert.Equal((BayWire.MaxRequestBytes - BayWire.PathFieldsBytes) / 28, bay.ClassesRequests[0].Count);
        Assert.Equal(5000, bay.ClassesRequests.Sum(request => request.Count));
    }

    [Fact]
    public async Task ABadItemRefusesTheWholeRequest()
    {
        using var bay = BayWithFolder(0);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ClassifyPathsAsync(Folder, [("a.txt", false), ("..", false)]));

        Assert.Equal(BayWire.StatusInvalid, error.Status);
    }

    [Fact]
    public async Task AnEmptyFileIsMadeByItsCommitAlone()
    {
        using var bay = BayWithFolder(0);
        bay.PathFiles[Folder + "/old.txt"] = [1, 2, 3];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.WritePathAsync(Folder + "/empty.txt", ReadOnlyMemory<byte>.Empty, confirmed: false);
        await client.WritePathAsync(Folder + "/old.txt", ReadOnlyMemory<byte>.Empty, confirmed: false);

        Assert.Empty(bay.PathFiles[Folder + "/empty.txt"]);
        Assert.Empty(bay.PathFiles[Folder + "/old.txt"]);
        Assert.Equal([1, 2, 3], bay.PathFiles[Folder + "/old.txt.bak"]);
        Assert.DoesNotContain(BayWire.CommandPathWrite, bay.Commands);
        Assert.Equal(2, bay.Commands.Count(command => command == BayWire.CommandPathCommit));
        Assert.Equal([0u, 0u], bay.PathRequests.Where(request => request.Command == BayWire.CommandPathCommit).Select(request => request.Flags));
    }

    [Fact]
    public async Task AnEmptyFileIsJudgedAsAnyWrite()
    {
        using var bay = BayWithFolder(0);
        bay.Guard = (_, confirmed) => confirmed ? (0, string.Empty) : (BayWire.StatusCancelled, "The PS2's start-up menu starts this file.");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.WritePathAsync(Folder + "/a.elf", ReadOnlyMemory<byte>.Empty, confirmed: false));
        Assert.False(bay.PathFiles.ContainsKey(Folder + "/a.elf"));
        await client.WritePathAsync(Folder + "/a.elf", ReadOnlyMemory<byte>.Empty, confirmed: true);

        Assert.Equal("The PS2's start-up menu starts this file.", refused.Reason);
        Assert.Empty(bay.PathFiles[Folder + "/a.elf"]);
    }

    [Fact]
    public async Task AnEmptyFileToAnOlderLoadoutBayNeedsANewerOneByItsVersion()
    {
        // Such a Loadout Bay answers a commit without a .part -ENOENT, as the new one answers a folder that is gone: the
        // version tells them apart.
        using var old = new FakeLoadoutBay(version: "0.12.0-dev.256") { KnowsBrowse = false };
        old.PathFolders.Add(Folder);
        using var oldClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", old.Port);
        using var current = new FakeLoadoutBay(version: "0.12.0-dev.257");
        current.PathFolders.Add("mass0:/Y");
        using var currentClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", current.Port);

        var tooOld = await Assert.ThrowsAsync<LoadoutBayException>(() => oldClient.WritePathAsync(Folder + "/e.txt", ReadOnlyMemory<byte>.Empty, confirmed: false));
        var gone = await Assert.ThrowsAsync<LoadoutBayException>(() => currentClient.WritePathAsync(Folder + "/e.txt", ReadOnlyMemory<byte>.Empty, confirmed: false));
        var written = await Assert.ThrowsAsync<LoadoutBayException>(() => oldClient.WritePathAsync("mass0:/Gone/e.txt", new byte[] { 1 }, confirmed: false));

        Assert.True(tooOld.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotFound, tooOld.Status);
        Assert.False(gone.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotFound, gone.Status);
        Assert.Contains("nothing at e.txt", gone.Message, StringComparison.Ordinal);
        Assert.False(written.NeedsNewerBay);
    }

    [Fact]
    public async Task AListThatLoadoutBayCouldntReadWholeSaysSo()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(1000, 100)) { ListGamesStatus = BayWire.StatusIo, FileListStatus = BayWire.StatusIo };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var games = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListGamesAsync());
        var files = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListFilesAsync(BayFolder.Art));

        Assert.Equal("Loadout Bay couldn't read the whole list of games on the PS2's hard disk. The PS2's hard disk driver reported an error.", games.Message);
        Assert.Equal("Loadout Bay couldn't read the whole list of files in OPL's ART folder. The PS2's hard disk driver reported an error.", files.Message);
        Assert.Equal(BayWire.StatusIo, games.Status);
        Assert.Equal(BayWire.StatusIo, files.Status);
    }

    // --- The USB stick's mark, PLACE_SPACE and iop_free (since 0.12.0-dev.265) ---

    [Fact]
    public void ABrowseReplyEndsItsHeaderWithTheSticksMark()
    {
        var reply = BrowseReply(1, 0, (0, 0), (0, 0), [], (Flags(false, BayPathClass.Free, 0), 1, 0, "a.txt"));
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(20), 1953124);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(24), 8192);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(28), 0x5A3C1E07);

        var page = BayWire.ReadPathBrowse(reply);
        var off = BayWire.ReadPathBrowse(BrowseReply(1, 0, (0, 0), (0, 0), [], (Flags(false, BayPathClass.Free, 0), 1, 0, "a.txt")));

        Assert.Equal(32, BayWire.BrowseHeaderBytes);
        Assert.Equal(new BayStickMark(1953124, 8192, 0x5A3C1E07), page.Stick);
        Assert.Equal("a.txt", Assert.Single(page.Entries).Name);
        Assert.Null(off.Stick);
    }

    [Fact]
    public async Task BrowsingTheStickGivesItsMark()
    {
        using var bay = MarkingBay();
        bay.PathFolders.Add(Folder);
        bay.PathFiles[Folder + "/a.txt"] = [1];
        bay.PathFolders.Add("hdd0:+OPL/APPS");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var stick = await client.BrowseAsync(Folder);
        var partition = await client.BrowseAsync("hdd0:+OPL/APPS");

        Assert.Equal(bay.StickMark, stick.Stick);
        Assert.Null(partition.Stick);
    }

    [Fact]
    public async Task AStickWhoseSerialIs0StillHasItsMark()
    {
        // A PC's format may write a serial of 0: the stick is told by its clusters too.
        var reply = BrowseReply(1, 0, (0, 0), (0, 0), [], (Flags(false, BayPathClass.Free, 0), 1, 0, "a.txt"));
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(20), 1953124);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(24), 8192);
        using var bay = MarkingBay();
        bay.StickMark = new BayStickMark(1953124, 8192, 0);
        bay.PathFolders.Add(Folder);
        bay.PathFiles[Folder + "/a.txt"] = [1];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var page = BayWire.ReadPathBrowse(reply);
        var browse = await client.BrowseAsync(Folder);

        Assert.Equal(new BayStickMark(1953124, 8192, 0), page.Stick);
        Assert.Equal(new BayStickMark(1953124, 8192, 0), browse.Stick);
    }

    [Fact]
    public async Task ABrowseOfALoadoutBayBeforeTheSticksMarkNeedsANewerOneByItsVersion()
    {
        // Such a Loadout Bay knows PATH_BROWSE, but its header is 20 bytes, not 32: read as 32 it would be read 12 bytes
        // off, so it isn't asked at all.
        using var older = new FakeLoadoutBay(version: "0.12.0-dev.264");
        older.PathFolders.Add(Folder);
        older.PathFiles[Folder + "/a.txt"] = [1];
        using var olderClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", older.Port);
        using var current = MarkingBay();
        current.PathFolders.Add(Folder);
        current.PathFiles[Folder + "/a.txt"] = [1];
        using var currentClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", current.Port);

        var tooOld = await Assert.ThrowsAsync<LoadoutBayException>(() => olderClient.BrowseAsync(Folder));
        var browse = await currentClient.BrowseAsync(Folder);

        Assert.True(tooOld.NeedsNewerBay);
        Assert.Equal("This Loadout Bay is too old to show the PS2's files. Update Loadout Bay.", tooOld.Message);
        Assert.DoesNotContain(BayWire.CommandPathBrowse, older.Commands);
        Assert.Equal("0.12.0-dev.265", LoadoutBayClient.StickMarkBayVersion);
        Assert.Single(browse.Entries);
    }

    [Fact]
    public async Task AStickSwappedBetweenPagesIsAFolderThatChanged()
    {
        using var bay = MarkingBay();
        bay.PathFolders.Add(Folder);
        for (var i = 0; i < 600; i++)
        {
            bay.PathFiles[Folder + "/f" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)] = [1];
        }

        var pages = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && ++pages == 2)
            {
                bay.StickMark = bay.StickMark with { Serial = bay.StickMark.Serial + 1 };
            }
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<BayStickSwappedException>(() => client.BrowseAsync(Folder));

        Assert.Equal(("The USB stick in the PS2 changed while Loadout read it.", Folder), (error.Message, error.Path));
    }

    [Fact]
    public async Task EachChangeOnASwappedStickIsRefusedAsTheSticksOwn()
    {
        using var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion) { StickSwapped = true };
        bay.PathFolders.Add(Folder);
        bay.PathFiles[Folder + "/a.txt"] = [1, 2, 3];
        bay.PathFolders.Add("mc0:/SAVE");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var changes = new Func<Task>[]
        {
            () => client.WritePathAsync(Folder + "/b.txt", new byte[] { 1 }, confirmed: false),
            () => client.WritePathAsync(Folder + "/e.txt", ReadOnlyMemory<byte>.Empty, confirmed: false),
            () => client.MakeFolderAsync(Folder + "/New", confirmed: false),
            () => client.DeletePathAsync(Folder + "/a.txt", confirmed: true),
            () => client.RenamePathAsync(Folder + "/a.txt", Folder + "/c.txt", confirmed: false),
        };
        foreach (var change in changes)
        {
            var error = await Assert.ThrowsAsync<BayStickSwappedException>(change);
            Assert.Equal("The USB stick in the PS2 changed since Loadout read it, so Loadout left it as it was.", error.Message);
            Assert.Equal(BayWire.StatusStale, error.Status);
        }

        Assert.Equal(new byte[] { 1, 2, 3 }, bay.PathFiles[Folder + "/a.txt"]);
        Assert.Single(bay.PathFiles);
        Assert.Equal(2, bay.PathFolders.Count);
        // A read on it is answered, and a memory card's -ESTALE is still the card's.
        Assert.Single((await client.BrowseAsync(Folder)).Entries);
        bay.PathWriteStatus = path => path.StartsWith("mc0:", StringComparison.Ordinal) ? BayWire.StatusStale : 0;
        await Assert.ThrowsAsync<BayCardSwappedException>(() => client.WritePathAsync("mc0:/SAVE/b.bin", new byte[] { 1 }, confirmed: true));
    }

    // A PLACE_SPACE reply as ps2/src/browse.c writes it.
    private static byte[] PlaceReply(ulong total, ulong free, uint unit, uint flags, uint serial)
    {
        var reply = new byte[BayWire.PlaceSpaceReplyBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(reply, total);
        BinaryPrimitives.WriteUInt64LittleEndian(reply.AsSpan(8), free);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(16), unit);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(20), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(24), serial);
        return reply;
    }

    [Fact]
    public void APlaceSpaceReplyIsReadAsLoadoutBayWritesIt()
    {
        Assert.Equal(42u, BayWire.CommandPlaceSpace);
        Assert.Equal(
            new BayPlaceSpace(15_999_991_808, 8_192_000_000, 8192, true, 0x5A3C1E07),
            BayWire.ReadPlaceSpace(PlaceReply(15_999_991_808, 8_192_000_000, 8192, 1, 0x5A3C1E07)));
        Assert.Equal(new BayPlaceSpace(0, 8_192_000, 1024, true, 0), BayWire.ReadPlaceSpace(PlaceReply(0, 8_192_000, 1024, 1, 0)));
        Assert.Equal(new BayPlaceSpace(128L << 20, 0, 0, false, 0), BayWire.ReadPlaceSpace(PlaceReply(128UL << 20, 0, 0, 0, 0)));
        Assert.True(BayWire.ReadPlaceSpace(PlaceReply(10, 5, 1, 0x3, 0)).Opens);
        Assert.False(BayWire.ReadPlaceSpace(PlaceReply(10, 5, 1, 0x2, 0)).Opens);
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPlaceSpace(new byte[31]));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPlaceSpace(new byte[33]));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPlaceSpace(PlaceReply(ulong.MaxValue, 0, 1, 1, 0)));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPlaceSpace(PlaceReply(10, 11, 1, 1, 0)));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPlaceSpace(PlaceReply(10, 5, 0x80000000, 1, 0)));
    }

    [Fact]
    public async Task EachPlacesRoomIsAsked()
    {
        using var bay = new FakeLoadoutBay();
        bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(15_999_991_808, 8_192_000_000, 8192, true, 0x5A3C1E07);
        bay.PlaceSpaces["mc0:/"] = new BayPlaceSpace(0, 8_192_000, 1024, true, 0);
        bay.PlaceSpaces["hdd0:+OPL"] = new BayPlaceSpace(128L << 20, 4L << 20, 8192, true, 0);
        bay.PlaceSpaces["hdd0:+LINUX"] = new BayPlaceSpace(1L << 30, 0, 0, false, 0);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(bay.PlaceSpaces["mass0:/"], await client.GetPlaceSpaceAsync("mass0:/"));
        Assert.Equal(bay.PlaceSpaces["mc0:/"], await client.GetPlaceSpaceAsync("mc0:/"));
        Assert.Equal(bay.PlaceSpaces["hdd0:+OPL"], await client.GetPlaceSpaceAsync("hdd0:+OPL"));
        Assert.False((await client.GetPlaceSpaceAsync("hdd0:+LINUX")).Opens);
        var none = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("mc1:/"));
        var folder = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("mass0:/APPS"));

        Assert.Equal("Loadout Bay found no formatted PS2 memory card in slot 2.", none.Message);
        Assert.Equal(BayWire.StatusInvalid, folder.Status);
        Assert.Equal(
            [(BayWire.CommandPlaceSpace, "mass0:/", 0u), (BayWire.CommandPlaceSpace, "mc0:/", 0u), (BayWire.CommandPlaceSpace, "hdd0:+OPL", 0u)],
            bay.PathRequests.Take(3));
    }

    [Fact]
    public async Task APlaceSpaceThatFailsSaysWhy()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var noStick = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("mass0:/"));
        bay.PlaceSpaceStatus = BayWire.StatusStale;
        var swapped = await Assert.ThrowsAsync<BayStickSwappedException>(() => client.GetPlaceSpaceAsync("mass0:/"));
        bay.PlaceSpaceStatus = BayWire.StatusBusy;
        var busy = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("hdd0:+OPL"));
        bay.PlaceSpaceStatus = 0;
        bay.PlaceSpacePayload = new byte[20];
        var wrong = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("mass0:/"));

        Assert.Equal("Loadout Bay found no USB stick in the PS2.", noStick.Message);
        Assert.Equal("The USB stick in the PS2 changed while Loadout Bay counted its free room.", swapped.Message);
        Assert.Equal("Loadout Bay is installing a game, so +OPL has to wait.", busy.Message);
        Assert.Equal("Loadout Bay's answer about a place's free room has the wrong size.", wrong.Message);
    }

    [Fact]
    public async Task AnOlderBayNeedsANewerOneForPlaceSpace()
    {
        using var older = new FakeLoadoutBay { KnowsPlaceSpace = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", older.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("mass0:/"));

        Assert.True(error.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotImplemented, error.Status);
    }

    [Fact]
    public async Task PlaceSpaceWaitsLongerThanAnyOtherPathReply()
    {
        // The stick's driver may count a big FAT32 stick's FAT first: 2 minutes, not the 30 seconds of every other reply.
        Assert.Equal(TimeSpan.FromMinutes(2), LoadoutBayClient.PlaceSpaceTimeout);
        using var bay = new FakeLoadoutBay { PlaceSpaceDelay = TimeSpan.FromMilliseconds(300) };
        bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(1000, 500, 512, true, 7);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(LoadoutBayClient.PlaceSpaceTimeout, client.PlaceSpaceWait);
        Assert.Equal(500, (await client.GetPlaceSpaceAsync("mass0:/")).Free);
        // Its own wait, not the others': one shorter than the count ends it.
        using var slow = new FakeLoadoutBay { PlaceSpaceDelay = TimeSpan.FromSeconds(5) };
        using var impatient = await LoadoutBayClient.ConnectAsync("127.0.0.1", slow.Port);
        impatient.PlaceSpaceWait = TimeSpan.FromMilliseconds(200);
        var started = System.Diagnostics.Stopwatch.StartNew();
        var timedOut = await Assert.ThrowsAsync<LoadoutBayException>(() => impatient.GetPlaceSpaceAsync("mass0:/"));

        Assert.True(timedOut.TimedOut);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public void ConsoleInfoTellsTheIopsFreeMemory()
    {
        Assert.Equal(368_640L, BayConsoleInfo.Parse("romver=0160EC20020319\nbay=\nbay_started=123\niop_free=368640\n").IopFree);
        Assert.Null(BayConsoleInfo.Parse("romver=0160EC20020319\nbay=\n").IopFree);
        Assert.Null(BayConsoleInfo.Parse("iop_free=\n").IopFree);
        Assert.Null(BayConsoleInfo.Parse("iop_free=-5\n").IopFree);
    }
}
