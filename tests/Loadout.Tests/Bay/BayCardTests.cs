using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Loadout.Fakes;

namespace Loadout.Bay;

public sealed class BayCardTests
{
    [Fact]
    public async Task CardInfoReadsBothSlots()
    {
        using var bay = new FakeLoadoutBay
        {
            CardSlots = [new BayCardSlot(BayCardKind.Ps2, 3412, 0, false), new BayCardSlot(BayCardKind.None, 0, 0, false)],
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var slots = await client.GetCardInfoAsync();

        Assert.Equal([new BayCardSlot(BayCardKind.Ps2, 3412, 0, false), new BayCardSlot(BayCardKind.None, 0, 0, false)], slots);
        Assert.Contains(BayWire.CommandCardInfo, bay.Commands);
    }

    [Fact]
    public void CardInfoReplyGivesEachSlotsKindRoomSizeAndSwapSign()
    {
        var payload = new byte[BayWire.CardInfoReplyBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, 2);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12), 0xFFFFFFFE);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20), 7200);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(24), 8192);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28), BayWire.CardFlagSwapped);

        // Flag bits a newer Loadout Bay may add are left alone.
        Assert.Equal(
            [new BayCardSlot(BayCardKind.Ps2Unformatted, 0, 0, false), new BayCardSlot(BayCardKind.Ps2, 7200, 8192, true)],
            BayWire.ReadCardInfo(payload));

        // A kind this Loadout doesn't know is a card it can't use.
        BinaryPrimitives.WriteUInt32LittleEndian(payload, 9);
        Assert.Equal(BayCardKind.Other, BayWire.ReadCardInfo(payload)[0].Kind);

        Assert.Throws<InvalidDataException>(() => BayWire.ReadCardInfo(payload.AsSpan(0, 31)));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 0x80000000);
        Assert.Throws<InvalidDataException>(() => BayWire.ReadCardInfo(payload));
    }

    [Fact]
    public async Task FormatSendsTheSlotAndTheYes()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.FormatCardAsync(1, confirmed: true);

        Assert.Equal([(BayWire.PathFlagConfirmed, 1u)], bay.CardFormats);
    }

    [Fact]
    public async Task FormatTakesOnlyTheTwoSlots()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.FormatCardAsync(2, confirmed: true));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.FormatCardAsync(-1, confirmed: true));
        Assert.Empty(bay.CardFormats);
    }

    [Fact]
    public async Task FormatRefusedCarriesTheReason()
    {
        using var bay = new FakeLoadoutBay { FormatStatus = (BayWire.StatusAccessDenied, "FreeMcBoot starts the PS2 from this card.") };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var refusal = await Assert.ThrowsAsync<BayGuardException>(() => client.FormatCardAsync(0, confirmed: true));

        Assert.Equal(BayPathClass.Never, refusal.Class);
        Assert.Equal("FreeMcBoot starts the PS2 from this card.", refusal.Reason);
        Assert.Equal(BayWire.StatusAccessDenied, refusal.Status);
        Assert.Contains("memory card 1", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FormatWithoutTheYesIsAskedFor()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var refusal = await Assert.ThrowsAsync<BayGuardException>(() => client.FormatCardAsync(1, confirmed: false));

        Assert.Equal(BayPathClass.Confirm, refusal.Class);
        Assert.Equal("Loadout asks before it changes a memory card.", refusal.Reason);
        Assert.Equal([(0u, 1u)], bay.CardFormats);
    }

    [Fact]
    public async Task ASwappedCardThrowsBayCardSwapped()
    {
        using var bay = new FakeLoadoutBay { PathWriteStatus = _ => BayWire.StatusStale };
        bay.PathFolders.UnionWith(["mc1:", "mc1:/X"]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var write = await Assert.ThrowsAsync<BayCardSwappedException>(() => client.WritePathAsync("mc1:/X/Y", new byte[] { 1 }, confirmed: true));

        Assert.Equal(BayWire.StatusStale, write.Status);
        Assert.Contains("Memory card 2", write.Message, StringComparison.Ordinal);
        Assert.False(bay.PathFiles.ContainsKey("mc1:/X/Y"));

        bay.FormatStatus = (BayWire.StatusStale, string.Empty);
        var format = await Assert.ThrowsAsync<BayCardSwappedException>(() => client.FormatCardAsync(0, confirmed: true));
        Assert.Contains("Memory card 1", format.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewCardFileSendsBit1AndNoPartDelete()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc1:", "mc1:/BASLUS-21005KH2S00"]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var content = new byte[BayWire.PathFirstChunkMaxBytes + 1000];
        content[^1] = 7;
        var sent = new List<long>();

        await client.WriteNewCardFileAsync("mc1:/BASLUS-21005KH2S00/icon.sys", content, confirmed: true, new Reporter(sent.Add), CancellationToken.None);

        var requests = bay.PathRequests.Where(request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit).ToList();
        Assert.Equal(3, requests.Count);
        Assert.All(requests, request => Assert.Equal(BayWire.PathFlagConfirmed | BayWire.PathFlagNewCardFile, request.Flags));
        Assert.Equal(BayWire.CommandPathCommit, requests[^1].Command);
        Assert.Equal(content, bay.PathFiles["mc1:/BASLUS-21005KH2S00/icon.sys"]);
        Assert.False(bay.PathFiles.ContainsKey("mc1:/BASLUS-21005KH2S00/icon.sys.part"));
        Assert.Equal(["mc1:/BASLUS-21005KH2S00/icon.sys"], bay.NewCardFiles);
        Assert.Equal([(long)BayWire.PathFirstChunkMaxBytes, content.Length], sent);

        // A cancel between chunks deletes the name itself, whose chunks went straight to it: there is no .part.
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WriteNewCardFileAsync(
            "mc1:/BASLUS-21005KH2S00/DATA", content, confirmed: true, new Reporter(_ => cancel.Cancel()), cancel.Token));

        Assert.Equal(["mc1:/BASLUS-21005KH2S00/DATA"], bay.PathDeletes);
        Assert.False(bay.PathFiles.ContainsKey("mc1:/BASLUS-21005KH2S00/DATA"));
        Assert.Equal(0u, bay.PathRequests.Single(request => request.Command == BayWire.CommandPathDelete).Flags);
    }

    [Fact]
    public async Task NewCardFileIsRefusedWhereAFileIsAndOffACard()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc0:", "mc0:/BASLUS-21005KH2S00", "hdd0:+OPL"]);
        bay.PathFiles["mc0:/BASLUS-21005KH2S00/icon.sys"] = [1, 2, 3];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var there = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync(
            "mc0:/BASLUS-21005KH2S00/icon.sys", new byte[] { 9 }, confirmed: true, null, CancellationToken.None));
        Assert.Equal(BayWire.StatusExists, there.Status);
        Assert.Equal(new byte[] { 1, 2, 3 }, bay.PathFiles["mc0:/BASLUS-21005KH2S00/icon.sys"]);

        // Only on a memory card: nothing is sent for another device.
        var requests = bay.Commands.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => client.WriteNewCardFileAsync(
            "hdd0:+OPL/x", new byte[] { 9 }, confirmed: true, null, CancellationToken.None));
        Assert.Equal(requests, bay.Commands.Count);

        // A file of 0 bytes is made by its commit alone.
        await client.WriteNewCardFileAsync("mc0:/BASLUS-21005KH2S00/EMPTY", ReadOnlyMemory<byte>.Empty, confirmed: true, null, CancellationToken.None);
        Assert.Empty(bay.PathFiles["mc0:/BASLUS-21005KH2S00/EMPTY"]);
    }

    [Fact]
    public async Task NewCardFileNameTooLongSaysTheCardsLimit()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc0:", "mc0:/BASLUS-21005KH2S00"]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var tooLong = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync(
            "mc0:/BASLUS-21005KH2S00/" + new string('A', 32), new byte[] { 1 }, confirmed: true, null, CancellationToken.None));

        Assert.Equal(BayWire.StatusNameTooLong, tooLong.Status);
        Assert.Contains("at most 31 letters", tooLong.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("26", tooLong.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OddNamesAreMadeOnAMemoryCardOnly()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc0:", "mc0:/BASLUS-21005KH2S00", "hdd0:+OPL", "mass0:"]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        // A save's own names, with bytes outside the segment rules: a file with the new card file flag, a folder on a card.
        await client.WriteNewCardFileAsync(
            "mc0:/BASLUS-21005KH2S00/Funk%27s%20Goin%27%20On.x", new byte[] { 1, 2 }, confirmed: true, null, CancellationToken.None);
        await client.MakeFolderAsync("mc0:/BASLUS-97198YAOTWTD%21", confirmed: true);

        Assert.Equal(new byte[] { 1, 2 }, bay.PathFiles["mc0:/BASLUS-21005KH2S00/Funk%27s%20Goin%27%20On.x"]);
        Assert.Contains("mc0:/BASLUS-97198YAOTWTD%21", bay.PathFolders);
        var listed = (await client.ListPathAsync("mc0:/BASLUS-21005KH2S00", allNames: true)).Single();
        Assert.Equal("Funk's Goin' On.x", listed.Name);
        Assert.Equal("Funk%27s Goin%27 On.x", listed.Wire);

        // Elsewhere, and without the flag, a name Loadout Bay makes keeps today's rules; on a card at most 31 bytes.
        var plain = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.WritePathAsync("mc0:/BASLUS-21005KH2S00/A%21", new byte[] { 1 }, confirmed: true));
        var disk = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakeFolderAsync("hdd0:+OPL/A%21", confirmed: true));
        var stick = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakeFolderAsync("mass0:/A%21", confirmed: true));
        var longer = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.MakeFolderAsync("mc0:/ABCDEFGHIJKLMNOPQRSTUVWXYZ012%21%21%21", confirmed: true));

        Assert.Equal(BayWire.StatusInvalid, plain.Status);
        Assert.Equal(BayWire.StatusInvalid, disk.Status);
        Assert.Equal(BayWire.StatusInvalid, stick.Status);
        Assert.Equal(BayWire.StatusNameTooLong, longer.Status);
        Assert.DoesNotContain("hdd0:+OPL/A%21", bay.PathFolders);
        Assert.False(bay.PathFiles.ContainsKey("mc0:/BASLUS-21005KH2S00/A%21"));
    }

    [Fact]
    public async Task NamesEndingInADotOrASpaceAreAMemoryCardsOnly()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc0:", "mc0:/BASLUS-20062GTA30000", "hdd0:+OPL", "mass0:"]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        // GTA III's own names for its save files: written, listed, read, given their info, renamed away and deleted.
        string[] names = ["1 'THE EXCHANGE'...", "2 'SILENCE THE SNEAK'...", "4 'GRAND THEFT AERO'..."];
        foreach (var name in names)
        {
            await client.WriteNewCardFileAsync(
                "mc0:/BASLUS-20062GTA30000/" + BayWire.EscapeName(name), new byte[] { 1, 2 }, confirmed: true, null, CancellationToken.None);
        }

        await client.MakeFolderAsync("mc0:/BASLUS-20062X. ", confirmed: true);
        var listed = await client.ListPathAsync("mc0:/BASLUS-20062GTA30000", allNames: true);
        Assert.Equal(names, listed.Select(entry => entry.Name));
        Assert.All(listed, entry => Assert.True(entry.OddName));
        Assert.Contains("mc0:/BASLUS-20062X. ", bay.PathFolders);
        var first = "mc0:/BASLUS-20062GTA30000/" + listed[0].Wire;
        Assert.Equal(new byte[] { 1, 2 }, await client.ReadPathAsync(first));
        await client.SetPathInfoAsync(first, null, null, 0x0007, confirmed: true, CancellationToken.None);
        await client.RenamePathAsync(first, "mc0:/BASLUS-20062GTA30000/1", confirmed: true);
        await client.DeletePathAsync("mc0:/BASLUS-20062GTA30000/" + listed[1].Wire, confirmed: true);
        Assert.Equal(
            ["mc0:/BASLUS-20062GTA30000/1", "mc0:/BASLUS-20062GTA30000/4 %27GRAND THEFT AERO%27..."],
            bay.PathFiles.Keys.Order(StringComparer.Ordinal));

        // Loadout Bay makes no such name without the flag, nor as a rename's new one, and none on another device.
        var plain = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.WritePathAsync("mc0:/BASLUS-20062GTA30000/A.", new byte[] { 1 }, confirmed: true));
        var renamed = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.RenamePathAsync("mc0:/BASLUS-20062GTA30000/1", "mc0:/BASLUS-20062GTA30000/1.", confirmed: true));
        Assert.Equal(BayWire.StatusInvalid, plain.Status);
        Assert.Equal(BayWire.StatusInvalid, renamed.Status);
        await Assert.ThrowsAsync<ArgumentException>(() => client.MakeFolderAsync("hdd0:+OPL/A.", confirmed: true));
        await Assert.ThrowsAsync<ArgumentException>(() => client.MakeFolderAsync("mass0:/A ", confirmed: true));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DeletePathAsync("mass0:/RESCUE.ELF.", confirmed: true));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DeletePathAsync("mc0:/BASLUS-20062GTA30000/..", confirmed: true));

        // Nor, on a card, a name of nothing but dots and spaces, which would be "." or "..", or no name, if the card's driver
        // dropped what a name ends in.
        await Assert.ThrowsAsync<ArgumentException>(() => client.MakeFolderAsync("mc0:/BASLUS-20062GTA30000/...", confirmed: true));
        await Assert.ThrowsAsync<ArgumentException>(
            () => client.WriteNewCardFileAsync("mc0:/BASLUS-20062GTA30000/. ", new byte[] { 1 }, confirmed: true, null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DeletePathAsync("mc0:/.. /BAEXEC-SYSTEM/osdmain.elf", confirmed: true));
    }

    [Fact]
    public async Task SetPathInfoSendsTimesAndPermissionBitsOnly()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc1:", "mc1:/BASLUS-21005KH2S00"]);
        bay.PathFiles["mc1:/BASLUS-21005KH2S00/icon.sys"] = [1];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var created = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

        await client.SetPathInfoAsync("mc1:/BASLUS-21005KH2S00/icon.sys", created, null, 0x8427, confirmed: true, CancellationToken.None);
        await client.SetPathInfoAsync(
            "mc1:/BASLUS-21005KH2S00", null, created.AddSeconds(1).ToLocalTime(), 0x0000, confirmed: false, CancellationToken.None);

        Assert.Equal(
            [
                ("mc1:/BASLUS-21005KH2S00/icon.sys", BayWire.PathFlagConfirmed, 849103500u, 0u, 0x0007u),
                ("mc1:/BASLUS-21005KH2S00", 0u, 0u, 849103501u, 0u),
            ],
            bay.PathInfos);
        Assert.Equal(BayWire.CommandPathSetInfo, bay.Commands[^1]);
    }

    [Fact]
    public async Task SetPathInfoNeedsANewerBayFromAnOlderOne()
    {
        using var bay = new FakeLoadoutBay { KnowsCardWrites = false };
        bay.PathFolders.UnionWith(["mc1:", "mc1:/X"]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var older = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SetPathInfoAsync(
            "mc1:/X", null, null, 0x0007, confirmed: true, CancellationToken.None));

        Assert.True(older.NeedsNewerBay);
        Assert.Contains("Update Loadout Bay", older.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListPathGivesCardModes()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc1:", "mc1:/BASLUS-21005KH2S00"]);
        bay.PathFiles["mc1:/BASLUS-21005KH2S00/icon.sys"] = [1];
        bay.PathModes["mc1:/BASLUS-21005KH2S00"] = 0x8427;
        bay.PathModes["mc1:/BASLUS-21005KH2S00/icon.sys"] = 0xA41F;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var root = await client.ListPathAsync("mc1:/");
        var save = await client.ListPathAsync("mc1:/BASLUS-21005KH2S00");

        Assert.Equal(0x8427, root.Single().Mode);
        Assert.True(root.Single().IsFolder);
        Assert.Equal(0xA41F, save.Single().Mode);
        Assert.False(save.Single().IsFolder);
        Assert.Equal(1u, save.Single().Size);
    }

    [Fact]
    public void ListPathReadsTheModeFromTheFlagsUpperHalf()
    {
        var payload = new byte[8 + BayWire.PathEntryBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 1);
        "icon.sys"u8.CopyTo(payload.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8 + BayWire.PathNameBytes), 0x84170000);

        var entry = BayWire.ReadPathPage(payload).Entries.Single();

        Assert.Equal(0x8417, entry.Mode);
        Assert.False(entry.IsFolder);
        Assert.False(entry.OddName);
    }

    [Fact]
    public void ConsoleInfoKeepsOnlyTheIdsHash()
    {
        const string id = "0123456789ABCDEF";
        var info = BayConsoleInfo.Parse("romver=0160EC20020319\nbay=\nconsole_id=" + id + "\nbay_started=123\n");

        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant(), info.ConsoleKey);
        Assert.Equal("2125b2c332b1113aae9bfc5e9f7e3b4c91d828cb942c2df1eeb02502eccae9e9", info.ConsoleKey);
        Assert.Equal("123", info.BayStarted);
        Assert.DoesNotContain(id, info.ToString(), StringComparison.OrdinalIgnoreCase);
        foreach (var property in typeof(BayConsoleInfo).GetProperties())
        {
            Assert.DoesNotContain(id, property.GetValue(info)?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var field in typeof(BayConsoleInfo).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            Assert.DoesNotContain(id, field.GetValue(info)?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        var older = BayConsoleInfo.Parse("romver=0160EC20020319\nbay=\n");
        Assert.Null(older.ConsoleKey);
        Assert.Null(older.BayStarted);
        var empty = BayConsoleInfo.Parse("console_id=\nbay_started=\n");
        Assert.Null(empty.ConsoleKey);
        Assert.Null(empty.BayStarted);
    }

    [Fact]
    public async Task OlderBayAnswersCardInfoNotImplemented()
    {
        using var bay = new FakeLoadoutBay { KnowsCards = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var info = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetCardInfoAsync());
        var format = await Assert.ThrowsAsync<LoadoutBayException>(() => client.FormatCardAsync(1, confirmed: true));

        Assert.True(info.NeedsNewerBay);
        Assert.True(format.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotImplemented, info.Status);
        Assert.Contains("Update Loadout Bay", info.Message, StringComparison.Ordinal);
        Assert.Empty(bay.CardFormats);
    }

    /// <summary>Hands each value on as it comes, on the caller's thread.</summary>
    private sealed class Reporter(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
