using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Loadout.Apps;

/// <summary>
/// OplElf on made fixtures laid out as ps2-packer lays out OPL (Apps/OplElfFixtures, made by its make-fixtures.py and
/// described there; never a real OPL file, see its SOURCES.txt), on files made odd from them, and, where this PC has
/// them, on real OPL files (<see cref="RealOplFilesFactAttribute"/>).
/// </summary>
public sealed class OplElfTests
{
    internal const string Beta2271 = "v1.2.0-Beta-2271-b3a2199";

    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Apps", "OplElfFixtures");

    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(Fixtures, name));

    [Theory]
    [InlineData("beta-2271.elf", Beta2271, true, true)]
    [InlineData("beta-2169-old-packer.elf", "v1.2.0-Beta-2169-5a3ef8a", false, true)]
    [InlineData("v1.1.0-two-sections.elf", "v1.1.0", false, false)]
    [InlineData("fork-older-stub.elf", "v1.2.0-Beta-1996-b6717a8-dirty", true, false)]
    [InlineData("beta-2271-not-packed.elf", Beta2271, true, true)]
    [InlineData("daily-DB-2203.elf", "v1.2.0-Beta-DB-2203-aa531a8", false, false)]
    public void AnOplFileGivesTheVersionInsideItAndTheStringsOfItsFeatures(string name, string version, bool readsBdmHdd, bool hasBdmIndex)
    {
        // The current stub with exact sizes, a stream that ends before the size the old packer wrote, two sections, the
        // older stub found by the header at its PT_LOAD's start, a file not packed, and a daily build's version.
        Assert.Equal(new OplElfFacts(version, readsBdmHdd, hasBdmIndex), OplElf.Read(Fixture(name)));
    }

    [Theory]
    [InlineData("no-version.elf")]
    [InlineData("two-versions.elf")]
    [InlineData("agent-only.elf")]
    public void AFileWithoutOneVersionStandingTwiceGivesNone(string name)
    {
        // No OPL_VERSION, two different ones, or "OPL/<version>" without the same text standing alone.
        Assert.Null(OplElf.Read(Fixture(name)));
    }

    [Fact]
    public void AFileThatIsCutShortOrNoElfGivesNone()
    {
        var elf = Fixture("beta-2271.elf");

        Assert.Null(OplElf.Read([]));
        Assert.Null(OplElf.Read(elf[..40]));
        Assert.Null(OplElf.Read(elf[..0x80]));
        Assert.Null(OplElf.Read(elf[..200]));
        Assert.Null(OplElf.Read(elf[..^1]));
        Assert.Null(OplElf.Read([.. "MZ"u8, .. elf[2..]]));
        Assert.Null(OplElf.Read(new byte[OplElf.MaxBytes + 1]));
    }

    [Theory]
    [InlineData(0x64, 0u)]
    [InlineData(0x64, 17u)]
    [InlineData(0x68, 0u)]
    [InlineData(0x68, 0x7FFF_FFFFu)]
    [InlineData(0x68, (32u << 20) + 1)]
    [InlineData(0x74, 4u)]
    [InlineData(0x74, 0x7FFF_FFFFu)]
    [InlineData(0x74, 0xFFFF_FFFFu)]
    [InlineData(0x2C, 0xFFFFu)]
    [InlineData(0x1C, 0xFFFF_FF00u)]
    public void AHeaderWhoseCountsOrSizesDontFitGivesNone(int at, uint value)
    {
        // The packed header's section count, a section's sizes, the ELF's program header count and offset.
        var elf = Fixture("beta-2271.elf");
        if (at is 0x2C)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(at), (ushort)value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(at), value);
        }

        Assert.Null(OplElf.Read(elf));
    }

    [Fact]
    public void ASegmentOrAPointerOutsideTheFileGivesNone()
    {
        var elf = Fixture("beta-2271.elf");
        var stub = Stub(elf);

        var past = (byte[])elf.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(past.AsSpan(0x34 + 16), (uint)elf.Length);
        Assert.Null(OplElf.Read(past));

        var pointer = (byte[])elf.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(pointer.AsSpan(stub + 4), 0x0080_0000);
        Assert.Null(OplElf.Read(pointer));
    }

    [Fact]
    public void ADamagedStreamOrItsPropertiesGiveNone()
    {
        var elf = Fixture("beta-2271.elf");

        var properties = (byte[])elf.Clone();
        properties[0x78] = 0xFF;
        Assert.Null(OplElf.Read(properties));

        // Every byte of the stream in turn: whatever it decodes to, never a throw.
        var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan(0x74)) - 5;
        for (var at = 0x7D; at < 0x7D + length; at++)
        {
            var damaged = (byte[])elf.Clone();
            damaged[at] ^= 0x5A;
            Assert.Null(Record.Exception(() => OplElf.Read(damaged)));
        }
    }

    [Theory]
    [InlineData(0x42494C5Au)]
    [InlineData(0x4C4C554Eu)]
    [InlineData(0x314F5A4Cu)]
    [InlineData(0x314FFFFFu)]
    public void APackerOtherThanLzmaGivesNone(uint signature)
    {
        // ZLIB, NULL, LZO and LZ4 stubs: OPL's builds use LZMA, the packer's default.
        var elf = Fixture("beta-2271.elf");
        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(Stub(elf)), signature);

        Assert.Null(OplElf.Read(elf));
    }

    // The stub's signature word, the last "LZMA" in the file.
    private static int Stub(byte[] elf) => elf.AsSpan().LastIndexOf("LZMA"u8);

    [Fact]
    public void OnlyTheFirstTwoHeadersThatLookPackedAreTried()
    {
        // 63 PT_LOADs whose header looks packed, as the older stub's does, but fails once its first section is decoded,
        // then one whose header unpacks: past the first two none is tried, and the PT_LOADs' own bytes hold no version.
        const int Stated = 1 << 20;
        var parts = new[] { Older(Stated, fails: true), Older(Stated, fails: false) };
        var (facts, allocated) = Measured(Made(parts, [.. Enumerable.Repeat(0, 63), 1]));

        Assert.True(allocated < 3 * Stated, "Allocated " + allocated + " bytes.");
        Assert.Null(facts);

        // The second one that looks packed is tried.
        Assert.Equal(new OplElfFacts(Beta2271, true, true), OplElf.Read(Made(parts, [0, 1])));
    }

    [Fact]
    public void TheHeadersTriedShareOneBudgetOfThePs2sMemory()
    {
        // Two headers of 20 MiB each, so each fits the PS2's 32 MiB but not both: the first fails once its section is
        // decoded, and the second isn't decoded.
        const int Stated = 20 << 20;
        var (facts, allocated) = Measured(Made([Older(Stated, fails: true), Older(Stated, fails: false)], [0, 1]));

        Assert.True(allocated < OplElf.MaxBytes, "Allocated " + allocated + " bytes.");
        Assert.Null(facts);

        // Two that fit together: the second is read.
        Assert.Equal(new OplElfFacts(Beta2271, true, true), OplElf.Read(Made([Older(8 << 20, fails: true), Older(8 << 20, fails: false)], [0, 1])));
    }

    [Fact]
    public void AFileStuffedWithVersionsIsLookedAtNoFurtherThanItsSecondOne()
    {
        // Two different versions first, then the first 10,000 times more: no version, and the rest isn't looked at.
        var (facts, allocated) = Measured(NotPacked(Strings([Beta2271, "v1.2.0-Beta-2254-9768fbf", .. Enumerable.Repeat(Beta2271, 10_000)], Beta2271)));

        Assert.Null(facts);
        Assert.True(allocated < 64 << 10, "Allocated " + allocated + " bytes.");
    }

    [Fact]
    public void TheSameVersionManyTimesIsStillRead()
    {
        // "OPL/<version>" 10,000 times and the version standing alone once: read, looking at no more than a few of them.
        var (facts, allocated) = Measured(NotPacked(Strings([.. Enumerable.Repeat(Beta2271, 10_000)], Beta2271)));

        Assert.Equal(new OplElfFacts(Beta2271, true, true), facts);
        Assert.True(allocated < 64 << 10, "Allocated " + allocated + " bytes.");
    }

    // What Read gives for the file and the bytes it allocated on this thread, measured on a second read, after the
    // first has loaded its code.
    private static (OplElfFacts? Facts, long Allocated) Measured(byte[] elf)
    {
        OplElf.Read(elf);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var facts = OplElf.Read(elf);
        return (facts, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // A packed header as the older stub has it at its PT_LOAD's start, with beta-2271.elf's section (its version and both
    // strings) stated as size bytes, which the decoder makes room for; when it fails, a second section of size 0 follows,
    // so the header fails once the first section is decoded.
    private static byte[] Older(int size, bool fails)
    {
        var fixture = Fixture("beta-2271.elf");
        var packed = (int)BinaryPrimitives.ReadUInt32LittleEndian(fixture.AsSpan(0x74));
        var length = (24 + packed + 3) & ~3;
        var header = new byte[length + (fails ? 16 : 0)];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0), 0x0010_0040);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), fails ? 2u : 1u);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)size);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), 0x100);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 0x0010_0000);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)packed);
        fixture.AsSpan(0x78, packed).CopyTo(header.AsSpan(24));
        return header;
    }

    // Bytes as OPL's .rodata holds its version and strings: 64 zeroes (so no header looks packed there), the version
    // standing alone, "OPL/<version>" for each of the agents, and both features' strings.
    private static byte[] Strings(string[] agents, string alone) =>
    [
        .. new byte[64],
        .. System.Text.Encoding.ASCII.GetBytes(alone),
        0,
        .. agents.SelectMany(agent => System.Text.Encoding.ASCII.GetBytes("OPL/" + agent + "\0")),
        .. "\0enable_bdm_hdd\0\0BdmIndex\0"u8,
    ];

    private static byte[] NotPacked(byte[] part) => Made([part], [0]);

    // A 32-bit little-endian ELF with a PT_LOAD for each of the loads, holding the part it names (a part as often as it
    // is named), and an entry of 0, so no stub's signature is looked for.
    private static byte[] Made(byte[][] parts, int[] loads)
    {
        var offsets = new int[parts.Length];
        var end = 0x34 + (loads.Length * 0x20);
        for (var index = 0; index < parts.Length; index++)
        {
            offsets[index] = (end + 15) & ~15;
            end = offsets[index] + parts[index].Length;
        }

        var elf = new byte[end];
        elf[0] = 0x7F;
        "ELF"u8.CopyTo(elf.AsSpan(1));
        elf[4] = 1;
        elf[5] = 1;
        elf[6] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(16), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(18), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(28), 0x34);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(40), 0x34);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(42), 0x20);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(44), (ushort)loads.Length);
        for (var index = 0; index < loads.Length; index++)
        {
            var header = elf.AsSpan(0x34 + (index * 0x20));
            var address = 0x0100_0000u + ((uint)index << 16);
            BinaryPrimitives.WriteUInt32LittleEndian(header, 1);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], (uint)offsets[loads[index]]);
            BinaryPrimitives.WriteUInt32LittleEndian(header[8..], address);
            BinaryPrimitives.WriteUInt32LittleEndian(header[12..], address);
            BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)parts[loads[index]].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)parts[loads[index]].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[24..], 7);
        }

        for (var index = 0; index < parts.Length; index++)
        {
            parts[index].CopyTo(elf, offsets[index]);
        }

        return elf;
    }

    /// <summary>
    /// Real OPL files, read where this PC has them: those in Documents\PS2-Homebrew-Tools and in the folder
    /// LOADOUT_OPL_ELFS names (the downloads of task 16c's research), each told by its SHA-256 as the research lists it.
    /// </summary>
    [RealOplFilesFact]
    public void RealOplFilesGiveTheirVersions()
    {
        foreach (var (path, sha256) in RealOplFilesFactAttribute.Found.Value)
        {
            var known = RealOplFilesFactAttribute.Expected[sha256];
            var facts = OplElf.Read(File.ReadAllBytes(path));
            Assert.Equal(known.Facts, facts);
            Assert.Equal(known.Name, OplVersion.Of(facts)?.Name);
        }
    }
}

/// <summary>
/// A test that runs only where this PC has real OPL files: any under <see cref="Roots"/> whose SHA-256 the research lists
/// (<see cref="Expected"/>); skipped elsewhere, also where those folders hold none of them.
/// </summary>
public sealed class RealOplFilesFactAttribute : FactAttribute
{
    private const string Beta2271 = OplElfTests.Beta2271;

    /// <summary>
    /// Each listed file's facts, and what Loadout knows from them (a PR build looks like a beta of master, as the research
    /// found), by the first 8 digits of its SHA-256.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (OplElfFacts Facts, string? Name)> Expected = new Dictionary<string, (OplElfFacts Facts, string? Name)>
    {
        ["4b7a8190"] = (new("v1.0.0", false, false), null),
        ["dd6036a0"] = (new("v1.1.0", false, false), "OPL 1.1"),
        ["d6c74465"] = (new("v1.1.0-Beta-DB-2045-7394c75", false, false), null),
        ["de3356b9"] = (new("v1.2.0-Beta-DB-2203-aa531a8", false, false), null),
        ["d4075786"] = (new("v1.2.0-Beta-1996-b6717a8-dirty", true, false), null),
        ["42ee5b03"] = (new("v1.2.0-Beta-2169-5a3ef8a", false, true), "OPL 1.2 beta 2169"),
        ["d3084e9d"] = (new("v1.2.0-Beta-2247-2e5abba", true, true), "OPL 1.2 beta 2247"),
        ["59f6968d"] = (new("v1.2.0-Beta-2254-9768fbf", true, true), "OPL 1.2 beta 2254"),
        ["df5492a4"] = (new(Beta2271, true, true), "OPL 1.2 beta 2271"),
        ["a6d97dd4"] = (new(Beta2271, true, true), "OPL 1.2 beta 2271"),
        ["2aa1bff7"] = (new(Beta2271, true, true), "OPL 1.2 beta 2271"),
        ["0d0cb998"] = (new(Beta2271, true, true), "OPL 1.2 beta 2271"),
        ["ce6055e0"] = (new(Beta2271, true, true), "OPL 1.2 beta 2271"),
        ["44b2a7c0"] = (new(Beta2271, true, true), "OPL 1.2 beta 2271"),
    };

    /// <summary>The listed files on this PC, each with the first 8 digits of its SHA-256, looked for once.</summary>
    public static readonly Lazy<IReadOnlyList<(string Path, string Sha256)>> Found = new(() =>
    [
        .. Roots()
            .SelectMany(root => Directory.EnumerateFiles(root, "*.elf", new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive }))
            .Select(path => (Path: path, Sha256: Sha256(path)))
            .Where(file => file.Sha256 is not null && Expected.ContainsKey(file.Sha256))
            .Select(file => (file.Path, file.Sha256!)),
    ]);

    public RealOplFilesFactAttribute()
    {
        if (Found.Value.Count == 0)
        {
            Skip = "None of the real OPL files the research lists is on this PC (Documents\\PS2-Homebrew-Tools, LOADOUT_OPL_ELFS).";
        }
    }

    /// <summary>The folders that are there: Documents\PS2-Homebrew-Tools, and the one LOADOUT_OPL_ELFS names.</summary>
    public static IEnumerable<string> Roots() =>
        new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS2-Homebrew-Tools"),
            Environment.GetEnvironmentVariable("LOADOUT_OPL_ELFS") ?? string.Empty,
        }.Where(folder => folder.Length > 0 && Directory.Exists(folder));

    // The first 8 digits of a file's SHA-256; null for one that can't be read now (locked, or gone since it was listed),
    // which discovery skips, so the attribute never fails on this PC's files.
    private static string? Sha256(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(file))[..8];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
