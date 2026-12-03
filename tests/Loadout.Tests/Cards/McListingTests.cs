using System.Diagnostics;
using System.Globalization;
using Loadout.Vmc;

namespace Loadout.Cards;

public sealed class McListingTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 6, 15, 42, TimeSpan.Zero);

    public static TheoryData<string> Cards =>
    [
        "empty",
        "saves",
        "empty without ECC",
        "saves without ECC",
        "a folder in a save",
        "8",
        "16",
        "32",
        "64",
        .. Enum.GetNames<Damage>().Where(name => name != nameof(Damage.BadSuperblock)),
    ];

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ListingFromOffsetsMatchesTheWholeRead(string name)
    {
        var bytes = name switch
        {
            "empty" => CardFixtureBuilder.Empty,
            "saves" => CardFixtureBuilder.Saves,
            "empty without ECC" => CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty),
            "saves without ECC" => CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves),
            "a folder in a save" => Nested(),
            "8" or "16" or "32" or "64" => VmcImage.Create(int.Parse(name, CultureInfo.InvariantCulture), Now),
            _ => CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Enum.Parse<Damage>(name)),
        };
        var whole = McImage.Open(bytes);
        var listing = await McListing.ReadAsync(new CountingSource(bytes), CancellationToken.None);

        Assert.Equal(whole.FreeKb, listing.FreeKb);
        Assert.Equal(whole.TotalKb, listing.TotalKb);
        Assert.Equal(whole.Check, listing.Check);
        var folders = new Queue<string>([""]);
        while (folders.TryDequeue(out var folder))
        {
            Assert.Equal(whole.List(folder), listing.List(folder));
            foreach (var inside in whole.List(folder).Where(entry => entry.IsFolder))
            {
                folders.Enqueue(folder.Length == 0 ? inside.Name : $"{folder}/{inside.Name}");
            }
        }
    }

    /// <summary>Of a folder's chain only what its entries need is read, however long it goes on.</summary>
    [Fact]
    public async Task AFolderWithALongChainReadsLittle()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.SetFat((int)card.Chain(card.Find(CardFixtureBuilder.Save1).First)[^1], 0x80000000 | 200);
        card.SetFat((int)card.Chain(0)[^1], 0x80000000 | 4000);
        for (var i = 200; i < 7200; i++)
        {
            card.SetFat(i, 0x80000000 | (uint)(i + 1));
        }

        card.SetFat(3999, 0xFFFFFFFF);
        card.SetFat(7200, 0xFFFFFFFF);
        var source = new CountingSource(card.Image);
        var listing = await McListing.ReadAsync(source, CancellationToken.None);

        Assert.False(listing.Check.Ok);
        Assert.Equal(3, listing.List("").Count);
        Assert.Equal(2, listing.List(CardFixtureBuilder.Save1).Count);
        Assert.InRange(source.BytesRead, 1, 64 * 1024);
    }

    /// <summary>A tangled card's clusters are read once each.</summary>
    [Fact]
    public async Task ATangledCardIsReadOnce()
    {
        var image = CardFixtureBuilder.Tangle(8000, folders: true, loops: false);
        var source = new CountingSource(image);
        var listing = await McListing.ReadAsync(source, CancellationToken.None);

        Assert.False(listing.Check.Ok);
        Assert.Equal(15998, listing.List("D").Count);
        Assert.InRange(source.BytesRead, 1, image.Length + (64 * 1024));
    }

    /// <summary>A multi-install's uninstall file is looked for once in each folder, however many entries name it.</summary>
    [Fact]
    public async Task ManySharedFoldersAreLookedAtOnce()
    {
        var image = CardFixtureBuilder.ManySharedFolders(VmcImage.Create(64, Now), 32_000);
        var listing = await McListing.ReadAsync(new CountingSource(image), CancellationToken.None);
        var watch = Stopwatch.StartNew();
        var check = McCheck.Of(listing);

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        Assert.Equal(listing.Check, check);
        Assert.False(check.Ok);
        Assert.Equal(63_998, listing.List("").Count);
        Assert.Equal(63_998, listing.List("SYS-CONF").Count);
    }

    /// <summary>The listing looks at the ECC of the pages it reads, so a bit in a save's data is left to the whole read.</summary>
    [Theory]
    [InlineData("entry", false)]
    [InlineData("FAT", false)]
    [InlineData("superblock", false)]
    [InlineData("data", true)]
    public async Task ListingLooksAtTheEccOfWhatItReads(string place, bool ok)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var entry = card.Find($"{CardFixtureBuilder.Save1}/list.ico");
        var page = place switch
        {
            "entry" => (entry.Cluster * 2) + (entry.Offset / 512),
            "FAT" => 9 * 2,
            "superblock" => 0,
            _ => (card.AllocOffset + (int)entry.First) * 2,
        };
        card.Flip(page, 512, 0);
        var listing = await McListing.ReadAsync(new CountingSource(card.Image), CancellationToken.None);

        Assert.Equal(ok, listing.Check.Ok);
        Assert.Equal(ok ? null : "A page is damaged: its error-correcting bytes don't match.", listing.Check.Problem);
        Assert.Equal(3, listing.List("").Count);
        Assert.False(McImage.Open(card.Image).Check.Ok);
    }

    [Fact]
    public async Task AFolderInASaveListsAndItsFileReads()
    {
        var listing = await McListing.ReadAsync(new CountingSource(Nested()), CancellationToken.None);

        Assert.True(listing.Check.Ok);
        Assert.True(listing.List(CardFixtureBuilder.Save3)[^1] is { Name: "SUB", IsFolder: true });
        Assert.Equal(["nested.bin"], listing.List($"{CardFixtureBuilder.Save3}/SUB").Select(entry => entry.Name));
        Assert.Equal([1, 2, 3], await listing.ReadFileAsync($"{CardFixtureBuilder.Save3}/SUB/nested.bin", CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ListingReadsLittle(bool ecc)
    {
        var source = new CountingSource(ecc ? CardFixtureBuilder.Saves : CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        var listing = await McListing.ReadAsync(source, CancellationToken.None);

        Assert.Equal(3, listing.List("").Count);
        Assert.InRange(source.BytesRead, 1, 64 * 1024);
        Assert.InRange(source.Reads, 1, 12); // each is a round trip to the PS2
    }

    [Fact]
    public async Task ListingReadsAFileAtItsChain()
    {
        // Files of two clusters, none and three: the bytes McImage gives, read from their clusters alone.
        var whole = McImage.Open(CardFixtureBuilder.Saves);
        var source = new CountingSource(CardFixtureBuilder.Saves);
        var listing = await McListing.ReadAsync(source, CancellationToken.None);
        foreach (var (path, clusters) in new[]
        {
            ($"{CardFixtureBuilder.Save1}/data.bin", 2),
            ($"{CardFixtureBuilder.Save2}/empty.dat", 0),
            ($"{CardFixtureBuilder.Save2}/{CardFixtureBuilder.LongName}", 3),
        })
        {
            var before = source.BytesRead;
            Assert.Equal(whole.ReadFile(path), await listing.ReadFileAsync(path, CancellationToken.None));
            Assert.Equal(clusters * 1056, source.BytesRead - before);
        }

        await Assert.ThrowsAsync<FileNotFoundException>(() => listing.ReadFileAsync($"{CardFixtureBuilder.Save1}/icon.sys", CancellationToken.None));
        var damaged = await McListing.ReadAsync(new CountingSource(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.SizeDisagrees)), CancellationToken.None);
        await Assert.ThrowsAsync<McFormatException>(() => damaged.ReadFileAsync($"{CardFixtureBuilder.Save1}/list.ico", CancellationToken.None));
    }

    [Fact]
    public async Task AFileWhoseClustersArentNeighboursReads()
    {
        // f3.bin's second cluster moved before its first: to the one the first save's deleted list.ico had.
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var freed = card.Find($"{CardFixtureBuilder.Save1}/list.ico").First;
        card.Delete($"{CardFixtureBuilder.Save1}/list.ico");
        var first = card.Find($"{CardFixtureBuilder.Save3}/f3.bin").First;
        var second = card.Chain(first)[1];
        card.Write(card.AllocOffset + (int)freed, 0, card.Read(card.AllocOffset + (int)second, 0, 512).ToArray());
        card.Write(card.AllocOffset + (int)freed, 512, card.Read(card.AllocOffset + (int)second, 512, 512).ToArray());
        card.SetFat((int)first, 0x80000000 | freed);
        card.SetFat((int)freed, 0xFFFFFFFF);
        card.SetFat((int)second, 0x7FFFFFFF);
        var listing = await McListing.ReadAsync(new CountingSource(card.Image), CancellationToken.None);

        Assert.True(listing.Check.Ok);
        var expected = CardFixtureBuilder.TheSaves[2].Files[2].Data;
        Assert.Equal(expected, await listing.ReadFileAsync($"{CardFixtureBuilder.Save3}/f3.bin", CancellationToken.None));
        Assert.Equal(expected, McImage.Open(card.Image).ReadFile($"{CardFixtureBuilder.Save3}/f3.bin"));
    }

    [Fact]
    public async Task WhatIsntACardIsRefused()
    {
        var small = new CountingSource(new byte[4 * 1024 * 1024]);
        await Assert.ThrowsAsync<McFormatException>(() => McListing.ReadAsync(small, CancellationToken.None));
        Assert.Equal(0, small.Reads);
        var bad = new CountingSource(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.BadSuperblock));
        await Assert.ThrowsAsync<McFormatException>(() => McListing.ReadAsync(bad, CancellationToken.None));

        // A file that gives fewer bytes than it has.
        await Assert.ThrowsAsync<McFormatException>(() => McListing.ReadAsync(new CountingSource(CardFixtureBuilder.Saves, gives: 50_000), CancellationToken.None));
    }

    private static byte[] Nested()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.AddFolder(CardFixtureBuilder.Save3, "SUB", "nested.bin", [1, 2, 3]);
        return card.Image;
    }

    private sealed class CountingSource(byte[] file, int? gives = null) : IMcSource
    {
        public long BytesRead { get; private set; }

        public int Reads { get; private set; }

        public long Length => file.Length;

        public async Task<byte[]> ReadAsync(long offset, int length, CancellationToken ct)
        {
            await Task.Yield();
            Reads++;
            BytesRead += length;
            var end = Math.Min(gives ?? file.Length, offset + length);
            return offset >= end ? [] : file[(int)offset..(int)end];
        }
    }
}
