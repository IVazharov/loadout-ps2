using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Loadout.Bay;

namespace Loadout.Cards;

public sealed class SaveFilesTests
{
    private const string Problem = "Silent Hill 2.max isn't a PS2 save Loadout can read, or it's damaged.";

    private static readonly DateTime NoTime = BayWire.PathEpoch;

    /// <summary>A save of three files, each with times and a mode of its own.</summary>
    private static readonly SaveContent ThreeFiles = Varied(CardFixtureBuilder.Save(
        "BASLUS-99927LOADOUT",
        "Loadout test 27",
        ("icon.sys", 964),
        ("list.ico", 1000),
        ("data.bin", 1025)));

    /// <summary>A save with a name of 30 bytes, and a file of 0 bytes as its last.</summary>
    private static readonly SaveContent EmptyFile = Varied(CardFixtureBuilder.Save(
        "BASLUS-99928LOADOUT",
        "Loadout test 28",
        (CardFixtureBuilder.LongName, 3000),
        ("empty.dat", 0)));

    private static readonly IReadOnlyList<(string Name, SaveContent Save)> Saves = [("three-files", ThreeFiles), ("empty-file", EmptyFile)];

    public static TheoryData<string> EveryFormat => new(SaveFileWriters.Formats);

    [Theory]
    [MemberData(nameof(EveryFormat))]
    public void EveryFormatReadsToTheSameSave(string format)
    {
        foreach (var (name, save) in Saves)
        {
            // As the committed file has it, and as the writer makes it now; the format goes by the bytes, not the name.
            var committed = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Cards", "CardFixtures", "SaveFiles", $"{name}.{format}"));
            foreach (var bytes in new[] { committed, SaveFileWriters.Write(format, save) })
            {
                var read = Reads(bytes);
                Assert.Equal(save.Folder, read.Folder);
                Assert.Equal(save.ContentHash, read.ContentHash);

                // A .max holds no times or modes.
                AssertSame(format == "max" ? WithoutTimesAndModes(save) : save, read);
            }
        }
    }

    [Fact]
    public void AFileIsReadFromThisPcOnlyWhenItsSizeCanBeASave()
    {
        var folder = Directory.CreateTempSubdirectory("loadout-save-files-").FullName;
        try
        {
            // Add from a file… reads each file chosen: a save, by its bytes whatever its name.
            var file = Path.Combine(folder, "Loadout test 27.psu");
            File.WriteAllBytes(file, Psu.Write(ThreeFiles));
            AssertSame(ThreeFiles, SaveFileReader.ReadFile(file).Save!);

            // A file larger than any save is never read into memory: it isn't a save.
            var huge = Path.Combine(folder, "Silent Hill 2.max");
            using (var stream = File.Create(huge))
            {
                stream.SetLength(129L << 20);
            }

            Assert.Equal(new SaveFileRead(null, Problem), SaveFileReader.ReadFile(huge));

            // One that can't be opened says why (wording for the UX review).
            var gone = SaveFileReader.ReadFile(Path.Combine(folder, "Gone.psu"));
            Assert.Null(gone.Save);
            Assert.StartsWith("Loadout can't open Gone.psu: ", gone.Problem, StringComparison.Ordinal);

            // F10: one another program holds names the file, never its folder.
            SaveFileRead held;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                held = SaveFileReader.ReadFile(file);
            }

            Assert.Null(held.Save);
            Assert.StartsWith("Loadout can't open Loadout test 27.psu: ", held.Problem, StringComparison.Ordinal);
            Assert.DoesNotContain(folder, held.Problem, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TempDirectory.Delete(folder);
        }
    }

    [Fact]
    public void PsuWrittenReadsBack()
    {
        foreach (var save in (SaveContent[])[ThreeFiles, EmptyFile, .. CardFixtureBuilder.TheSaves, ThreeFiles with { Files = [] }, OddNames])
        {
            AssertSame(save, Reads(Psu.Write(save)));
        }
    }

    [Fact]
    public void PsuMatchesWlaunchElfsLayout()
    {
        var bytes = Psu.Write(EmptyFile);

        // The folder, ".", "..", a file of 3,000 bytes to a whole 1 KiB, a file of 0 bytes.
        Assert.Equal((5 * 512) + 3072, bytes.Length);
        Assert.Equal(SaveFileWriters.Write("psu", EmptyFile), bytes);
        Assert.Equal("2F-84-00-00-04-00-00-00", BitConverter.ToString(bytes, 0, 8));
        AssertHeader(bytes, 0, EmptyFile.Mode, 4, EmptyFile.Created, EmptyFile.Modified, "BASLUS-99928LOADOUT");
        AssertHeader(bytes, 512, 0x8427, 0, EmptyFile.Created, EmptyFile.Modified, ".");
        AssertHeader(bytes, 1024, 0x8427, 0, EmptyFile.Created, EmptyFile.Modified, "..");
        var (longName, empty) = (EmptyFile.Files[0], EmptyFile.Files[1]);
        AssertHeader(bytes, 1536, longName.Mode, 3000, longName.Created, longName.Modified, CardFixtureBuilder.LongName);
        Assert.Equal(longName.Data, bytes[2048..5048]);
        Assert.Equal(-1, bytes.AsSpan(5048, 72).IndexOfAnyExcept((byte)0xFF));
        AssertHeader(bytes, 5120, empty.Mode, 0, empty.Created, empty.Modified, "empty.dat");

        // 2026-11-27 23:59:58 in UTC is the next day's 08:59:58 in Japan.
        Assert.Equal("00-3A-3B-08-1C-0B-EA-07", BitConverter.ToString(bytes, 24, 8));
    }

    [Fact]
    public void PsuGivesAModeThatIsntOneTheUsualOne()
    {
        // As a console that can't give an entry's mode has it.
        var save = ThreeFiles with { Mode = 0, Files = [.. ThreeFiles.Files.Select(file => file with { Mode = 0 })] };

        var read = Reads(Psu.Write(save));

        Assert.Equal(0x8427, read.Mode);
        Assert.All(read.Files, file => Assert.Equal(0x8497, file.Mode));
        Assert.Equal(save.ContentHash, read.ContentHash);
    }

    [Fact]
    public void PsuIsntWrittenForASaveItCantHold()
    {
        void Refuses(SaveContent save) => Assert.Throws<InvalidOperationException>(() => Psu.Write(save));

        Refuses(ThreeFiles with { Folders = [EmptyFile] });
        foreach (var name in new[] { new string('A', 32), "", ".", "..", "A/B", "A\\B", "A\0B", "\u0100" })
        {
            Refuses(ThreeFiles with { Folder = name });
            Refuses(ThreeFiles with { Files = [ThreeFiles.Files[0] with { Name = name }] });
        }

        Refuses(ThreeFiles with { Files = [ThreeFiles.Files[0], ThreeFiles.Files[0]] });
        var half = new SaveFile("half", new byte[(32 << 20) + 1], 0x8497, NoTime, NoTime);
        Refuses(ThreeFiles with { Files = [half, half with { Name = "other" }] });
        Assert.Equal(31, Reads(Psu.Write(ThreeFiles with { Folder = new string('A', 31) })).Folder.Length);
    }

    [Theory]
    [MemberData(nameof(EveryFormat))]
    public void OddNamesRead(string format) => AssertSame(format == "max" ? WithoutTimesAndModes(OddNames) : OddNames, Reads(SaveFileWriters.Write(format, OddNames)));

    [Theory]
    [InlineData("psu")]
    [InlineData("cbs")]
    [InlineData("sps")]
    [InlineData("psv")]
    public void ATimeThatIsntOneReads(string format)
    {
        // The hour 33 of 31 November.
        var bytes = SaveFileWriters.Write(format, ThreeFiles, new SaveFileLie { Checksum = false });
        var place = format switch { "psu" => 8, "cbs" => 0x34, "sps" => bytes.AsSpan().IndexOf("BASLUS-"u8) - 2 + 0x52, _ => 0x68 };
        new byte[] { 0, 0, 0, 33, 31, 11, 0xEA, 7 }.CopyTo(bytes, place);

        Assert.Equal(NoTime, Reads(bytes).Created);
        Assert.Equal(ThreeFiles.Modified, Reads(bytes).Modified);
    }

    /// <summary>
    /// The plan's WlaunchElfsPsuReads (Tester F's F2, final review A's triage 38): the .psu files wLaunchELF made on this PC's
    /// fixture card read as the saves it holds, file for file; nothing to check where those files aren't kept.
    /// </summary>
    [LocalCardFixturesFact(LocalCardFixtures.SaveFiles)]
    public void WlaunchElfsPsuReads()
    {
        foreach (var path in LocalCardFixturesFactAttribute.SaveFiles.Value.Where(path => Path.GetFileName(path).StartsWith("wlaunchelf-", StringComparison.Ordinal)))
        {
            var read = SaveFileReader.Read(Path.GetFileName(path), File.ReadAllBytes(path));
            Assert.True(read is { Save: not null, Problem: null }, $"{Path.GetFileName(path)}: {read.Problem}");
            var own = CardFixtureBuilder.TheSaves.Single(save => save.Folder == read.Save!.Folder);
            Assert.Equal(own.Files.Select(file => file.Name).Order(StringComparer.Ordinal), read.Save!.Files.Select(file => file.Name).Order(StringComparer.Ordinal));
            Assert.Equal(own.ContentHash, read.Save.ContentHash);
        }
    }

    /// <summary>Every save file on this PC reads, and is what its own header and its SOURCE.txt say.</summary>
    [LocalCardFixturesFact(LocalCardFixtures.SaveFiles)]
    public void EverySaveSiteFileReads()
    {
        foreach (var path in LocalCardFixturesFactAttribute.SaveFiles.Value)
        {
            var name = Path.GetFileName(path);
            var bytes = File.ReadAllBytes(path);
            var read = SaveFileReader.Read(name, bytes);
            Assert.True(read is { Save: not null, Problem: null }, $"{name}: {read.Problem}");
            var save = read.Save!;
            Assert.NotEmpty(save.Files);
            if (!name.EndsWith(".PSV", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // As its SOURCE.txt says it was named: by the save's folder, 12 characters, then the rest in hex.
            var member = $"{save.Folder[..12]}{Convert.ToHexString(Encoding.Latin1.GetBytes(save.Folder[12..]))}.PSV";
            var line = Assert.Single(File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, "SOURCE.txt")), line => line.StartsWith($"{name} | ", StringComparison.Ordinal));
            Assert.Contains($" | member: {member} | ", line, StringComparison.Ordinal);

            Assert.Equal(Field(bytes, 0x80), save.Folder);
            Assert.Equal(Time(bytes, 0x68), save.Created);
            Assert.Equal(Time(bytes, 0x70), save.Modified);
            Assert.Equal(0x8427, save.Mode);
            Assert.Equal(Word(bytes, 0x64), save.Files.Count);
            Assert.Equal(Word(bytes, 0x78), save.Files.Count + 2);
            var icon = Assert.Single(save.Files, file => file.Name == "icon.sys");
            Assert.Equal(bytes.AsSpan(Word(bytes, 0x44), Word(bytes, 0x48)).ToArray(), icon.Data);
            var at = 0xA0 + (60 * save.Files.Count);
            for (var i = 0; i < save.Files.Count; i++)
            {
                var entry = 0xA0 + (60 * i);
                var file = save.Files[i];
                Assert.Equal(Field(bytes, entry + 0x18), file.Name);
                Assert.Equal(Time(bytes, entry), file.Created);
                Assert.Equal(Time(bytes, entry + 8), file.Modified);
                Assert.Equal(Word(bytes, entry + 0x14), file.Mode);
                Assert.Equal(Word(bytes, entry + 0x10), file.Data.Length);

                // The files' bytes follow each other to the file's end.
                Assert.Equal(at, Word(bytes, entry + 0x38));
                Assert.Equal(bytes.AsSpan(at, file.Data.Length).ToArray(), file.Data);
                at += file.Data.Length;
            }

            Assert.Equal(bytes.Length, at);
        }
    }

    public static TheoryData<string, string> Lies
    {
        get
        {
            var lies = new TheoryData<string, string>();
            foreach (var format in SaveFileWriters.Formats)
            {
                foreach (var name in new[] { "32 bytes", "no bytes", ".", "..", "A/B", "A\\B" })
                {
                    lies.Add(format, $"folder: {name}");
                    lies.Add(format, $"file: {name}");
                }

                lies.Add(format, "the same name twice");
                lies.Add(format, "a size past the end");
                lies.Add(format, "a size of 4 GB");
                if (format != "cbs")
                {
                    lies.Add(format, "a count over the data");
                    lies.Add(format, "a count of 4 billion");
                }

                if (format != "max")
                {
                    lies.Add(format, "a folder in the save");
                    lies.Add(format, "a folder's mode that isn't one");
                }
            }

            lies.Add("psu", "a count of none");
            lies.Add("sps", "a count of none");
            foreach (var format in SaveFileWriters.Formats.Where(format => format != "cbs"))
            {
                lies.Add(format, "a count under the data");
            }

            return lies;
        }
    }

    [Theory]
    [MemberData(nameof(Lies))]
    public void RefusesFilesThatLie(string format, string lie)
    {
        var (first, last) = (ThreeFiles.Files[0], ThreeFiles.Files[^1]);
        var name = lie.Split(": ")[^1] switch { "32 bytes" => new string('A', 32), "no bytes" => "", var other => other };
        var save = lie switch
        {
            _ when lie.StartsWith("folder: ", StringComparison.Ordinal) => ThreeFiles with { Folder = name },
            _ when lie.StartsWith("file: ", StringComparison.Ordinal) => ThreeFiles with { Files = [first, last with { Name = name }] },
            "the same name twice" => ThreeFiles with { Files = [first, last, first] },
            "a folder in the save" => ThreeFiles with { Files = [first, new SaveFile("folder", [], 0x8427, NoTime, NoTime)] },
            "a folder's mode that isn't one" => ThreeFiles with { Mode = 0x8497 },
            _ => ThreeFiles,
        };
        var what = new SaveFileLie
        {
            LastSize = lie switch { "a size past the end" => 4000, "a size of 4 GB" => uint.MaxValue, _ => null },
            Count = lie switch { "a count over the data" => 4, "a count of 4 billion" => uint.MaxValue - 2, "a count of none" => uint.MaxValue, "a count under the data" => 2, _ => null },
        };

        // The same save without the lie reads, so the lie is why it doesn't; .cbs takes the usual mode for one that isn't.
        Reads(SaveFileWriters.Write(format, ThreeFiles));
        var bytes = SaveFileWriters.Write(format, save, what);
        if (format == "cbs" && lie == "a folder's mode that isn't one")
        {
            Assert.Equal(0x8427, Reads(bytes).Mode);
            return;
        }

        Refused(bytes);
    }

    [Theory]
    [MemberData(nameof(EveryFormat))]
    public void RefusesAFileCutShort(string format)
    {
        // Every length under the whole file's. Only the padding after a .psu's last file, the 4 bytes of an .sps's or .xps's
        // checksum may be gone; a .max without the zeros after its stream has a wrong checksum.
        var bytes = SaveFileWriters.Write(format, ThreeFiles);
        var needed = format switch { "psu" => bytes.Length - 1023, "sps" or "xps" => bytes.Length - 4, _ => bytes.Length };
        Reads(bytes.AsSpan(0, needed));
        for (var length = 0; length < needed; length++)
        {
            Refused(bytes.AsSpan(0, length));
        }
    }

    [Theory]
    [MemberData(nameof(EveryFormat))]
    public void RefusesAnotherMagic(string format)
    {
        var bytes = SaveFileWriters.Write(format, ThreeFiles, new SaveFileLie { Checksum = false });
        var (from, length) = format switch { "psu" => (512 + 64, 1), "max" => (0, 12), "cbs" => (0, 4), "sps" or "xps" => (0, 17), _ => (0, 4) };
        for (var at = from; at < from + length; at++)
        {
            var changed = (byte[])bytes.Clone();
            changed[at] ^= 0x20;
            Refused(changed);
        }
    }

    [Fact]
    public void RefusesWhatIsntASave()
    {
        Refused([]);
        var random = new Random(27);
        for (var i = 0; i < 300; i++)
        {
            var bytes = new byte[random.Next(6000)];
            random.NextBytes(bytes);
            Refused(bytes);
        }

        // A PS3's copy of a PS1 save, a PS Vita's game dump and a Microsoft .xps.
        var ps1 = SaveFileWriters.Write("psv", ThreeFiles);
        ps1[0x3C] = 1;
        Refused(ps1);
        Refused([.. "PSV\0"u8, .. new byte[4000]]);
        Refused([.. "PK\u0003\u0004"u8, .. new byte[4000]]);
    }

    [Fact]
    public void RefusesStreamsThatGiveMoreThan64Mb()
    {
        Refused(SaveFileWriters.Max("BASLUS-99927LOADOUT", 1, [], checksum: true, size: (64 << 20) + 1));
        Refused(SaveFileWriters.Max("BASLUS-99927LOADOUT", 1, [], checksum: true, size: uint.MaxValue));

        // A stream that ends long before the size it gives.
        Refused(SaveFileWriters.Max("BASLUS-99927LOADOUT", 1, new byte[1000], checksum: true, size: 60 << 20));

        var most = new SaveFile("data.bin", new byte[(64 << 20) - 64], 0x8497, NoTime, NoTime);
        var content = SaveFileWriters.CbsContent(ThreeFiles with { Files = [most] }, new SaveFileLie());
        Assert.Equal(64 << 20, content.Length);
        Assert.Equal(most.Data.Length, Reads(SaveFileWriters.Cbs(ThreeFiles, content)).Bytes);
        Refused(SaveFileWriters.Cbs(ThreeFiles, [.. content, 0]));
    }

    [Fact]
    public void RefusesAMaxWhoseBitsChanged()
    {
        // With its CRC-32, whatever bit it is.
        var bytes = SaveFileWriters.Write("max", ThreeFiles);
        for (var at = 12; at < bytes.Length; at += 7)
        {
            var changed = (byte[])bytes.Clone();
            changed[at] ^= 0x10;
            Refused(changed);
        }

        // Without it, LZARI itself can't tell, but the first file's size is wrong, and so are the files that follow.
        var withoutChecksum = SaveFileWriters.Write("max", ThreeFiles, new SaveFileLie { Checksum = false });
        Reads(withoutChecksum);
        withoutChecksum[0x5C] ^= 0x10;
        Refused(withoutChecksum);

        // No checksum is not the same as a wrong one.
        bytes.AsSpan(12, 4).Clear();
        Reads(bytes);
        bytes[12] = 1;
        Refused(bytes);
    }

    [Fact]
    public void RefusesACbsWithAnotherState()
    {
        var state = CbsFile.InitialState.ToArray();
        (state[3], state[200]) = (state[200], state[3]);
        Refused(SaveFileWriters.Write("cbs", ThreeFiles, new SaveFileLie { State = state }));

        var one = CbsFile.InitialState.ToArray();
        one[0] ^= 1;
        Refused(SaveFileWriters.Write("cbs", ThreeFiles, new SaveFileLie { State = one }));

        // Its stream's own checksum (Adler-32) is its last 4 bytes.
        var bytes = SaveFileWriters.Write("cbs", ThreeFiles);
        bytes[^1] ^= 1;
        Refused(bytes);
    }

    [Fact]
    public void RefusesAnSpsWhoseBytesChanged()
    {
        var bytes = SaveFileWriters.Write("sps", ThreeFiles);
        var changed = (byte[])bytes.Clone();
        changed[^100] ^= 1;
        Refused(changed);

        // No checksum is not the same as a wrong one, and other bytes after the body are no checksum.
        changed.AsSpan(changed.Length - 4).Clear();
        Reads(changed);
        Reads(changed.AsSpan(0, changed.Length - 4));
        Reads([.. changed, 1]);
        bytes[^1] ^= 1;
        Refused(bytes);
        Reads([.. bytes, 1]);
    }

    /// <summary>Whatever bytes change, a file reads or it doesn't: nothing is thrown.</summary>
    [Theory]
    [MemberData(nameof(EveryFormat))]
    public void ChangedBytesNeverThrow(string format)
    {
        var bytes = SaveFileWriters.Write(format, ThreeFiles, new SaveFileLie { Checksum = false });
        var random = new Random(27);
        for (var i = 0; i < 2000; i++)
        {
            ReadsOrDoesnt(Changed(bytes, random));
        }
    }

    /// <summary>The same for what is in a packed stream, which a change of the packed bytes hardly ever reaches.</summary>
    [Theory]
    [InlineData("max")]
    [InlineData("cbs")]
    public void ChangedContentNeverThrows(string format)
    {
        var lie = new SaveFileLie();
        var content = format == "max" ? SaveFileWriters.MaxContent(ThreeFiles, lie) : SaveFileWriters.CbsContent(ThreeFiles, lie);
        var random = new Random(27);
        for (var i = 0; i < 1000; i++)
        {
            // Every fourth is random bytes.
            var changed = Changed(content, random);
            if (i % 4 == 0)
            {
                random.NextBytes(changed);
            }

            ReadsOrDoesnt(format == "max" ? SaveFileWriters.Max(ThreeFiles.Folder, (uint)random.Next(1, 5), changed) : SaveFileWriters.Cbs(ThreeFiles, changed));
        }
    }

    /// <summary>A file's start and then random bytes: the header of another save's file, or only its magic.</summary>
    [Theory]
    [MemberData(nameof(EveryFormat))]
    public void RandomBytesNeverThrow(string format)
    {
        var bytes = SaveFileWriters.Write(format, ThreeFiles, new SaveFileLie { Checksum = false });
        var random = new Random(27);
        for (var i = 0; i < 4000; i++)
        {
            var rest = new byte[random.Next(3000)];
            random.NextBytes(rest);
            ReadsOrDoesnt([.. bytes[..random.Next(4, i % 2 == 0 ? 400 : bytes.Length)], .. rest]);
        }
    }

    [Fact]
    public void EveryZlibHeaderOfACbsReadsOrIsRefused()
    {
        // The body's first two bytes, through RC4: 0x78 0xDA here.
        var bytes = SaveFileWriters.Write("cbs", ThreeFiles);
        var header = CbsFile.Decrypt(bytes.AsSpan(0x128, 2));
        Assert.Equal([0x78, 0xDA], header);
        var reads = new List<string>();
        for (var value = 0; value <= ushort.MaxValue; value++)
        {
            var changed = (byte[])bytes.Clone();
            changed[0x128] ^= (byte)(header[0] ^ (value >> 8));
            changed[0x129] ^= (byte)(header[1] ^ value);
            if (ReadsOrDoesnt(changed).Save is { } save)
            {
                AssertSame(ThreeFiles, save);
                reads.Add($"{value:X4}");
            }
        }

        // Deflate with a window of 32 KB, down to 4 KB for these 3 KB of files, and without a preset dictionary.
        Assert.Contains("78DA", reads);
        Assert.Contains("7801", reads);
        Assert.DoesNotContain("78BB", reads);
        Assert.All(reads, value => Assert.Equal('8', value[1]));
        Assert.All(reads, value => Assert.Equal(0, Convert.ToInt32(value, 16) % 31));
        Assert.All(reads, value => Assert.Equal(0, Convert.ToInt32(value, 16) & 0x20));
    }

    [Theory]
    [InlineData("41", "01000000ca80")]
    [InlineData("505332", "03000000be8ec980")]
    [InlineData("616263616263616263616263616263616263616263", "15000000b0a8c1dc25f0")]
    [InlineData("8 times: Loadout test 27 ", "80000000c1bf27e0fb09b5ed132ff2209fe90ba89bbf9828")]
    public void LzariDecodesKnownStreams(string text, string stream)
    {
        var plain = text.StartsWith("8 times: ", StringComparison.Ordinal)
            ? Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(text[9..], 8)))
            : Convert.FromHexString(text);

        Assert.Equal(plain, Lzari.Decode(Convert.FromHexString(stream)));
        Assert.Equal(stream, Convert.ToHexStringLower(LzariEncoder.Encode(plain)));
    }

    [Fact]
    public void LzariDecodesWhatItsEncoderWrites()
    {
        var all = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
        var encoded = LzariEncoder.Encode(all);
        Assert.Equal(285, encoded.Length);
        Assert.StartsWith("00010000fffea9d6602eaf0a38b4b574122b9f7d6600a724", Convert.ToHexStringLower(encoded), StringComparison.Ordinal);
        Assert.Equal(all, Lzari.Decode(encoded));

        encoded = LzariEncoder.Encode(new byte[1000]);
        Assert.Equal(37, encoded.Length);
        Assert.StartsWith("e8030000ff2fa97f873fffffffffffffffffffffffffffff", Convert.ToHexStringLower(encoded), StringComparison.Ordinal);
        Assert.Equal(new byte[1000], Lzari.Decode(encoded));

        Assert.Empty(Lzari.Decode([0, 0, 0, 0]));

        // Long enough for the frequencies to be halved, with far matches, and with spaces, which the buffer starts with.
        var random = new Random(27);
        var longText = new byte[200_000];
        random.NextBytes(longText.AsSpan(0, 60_000));
        for (var i = 60_000; i < longText.Length; i++)
        {
            longText[i] = random.Next(8) == 0 ? (byte)random.Next(32, 64) : longText[i - random.Next(1, 4096)];
        }

        longText.AsSpan(0, 100).Fill((byte)' ');
        Assert.Equal(longText, Lzari.Decode(LzariEncoder.Encode(longText)));
    }

    [Fact]
    public void LzariStopsAtTheSizeItsStreamGives()
    {
        // The last match runs past the size, as only a file that lies has it.
        var stream = LzariEncoder.Encode(new byte[1000]);
        BinaryPrimitives.WriteUInt32LittleEndian(stream, 990);
        Assert.Equal(new byte[990], Lzari.Decode(stream));

        // More than 8 bytes past its end is a stream cut short.
        Assert.Throws<InvalidDataException>(() => Lzari.Decode(LzariEncoder.Encode(CardFixtureBuilder.TheSaves[0].Files[1].Data).AsSpan(0, 100)));
        Assert.Throws<InvalidDataException>(() => Lzari.Decode([1, 0, 0]));
    }

    [Fact]
    public void CodeBreakersStateIsWhole()
    {
        var state = CbsFile.InitialState;

        Assert.Equal("1a4e9bdac392481979cf240d02079f368bba2c89b1abf47cd5c9060e265f93ec", Convert.ToHexStringLower(SHA256.HashData(state)));
        Assert.Equal(Enumerable.Range(0, 256), state.ToArray().Select(value => (int)value).Order());

        // What it gives for zeros.
        var stream = CbsFile.Decrypt(new byte[272]);
        Assert.Equal("cf4618615bf1add0c7193d9c6d5859be", Convert.ToHexStringLower(stream.AsSpan(0, 16)));
        Assert.Equal("405e79c8d890204b14e495cc9f3e76b8", Convert.ToHexStringLower(stream.AsSpan(256)));
    }

    [Fact]
    public void SharkPortsChecksumIsAsOthersCountIt()
    {
        foreach (var (text, sum) in new[] { ("", 0u), ("A", 0x41u), ("AB", 0x00840041u), ("SharkPortSave", 0x0DE078E3u) })
        {
            Assert.Equal(sum, SharkPortFile.Checksum(Encoding.ASCII.GetBytes(text)));
            Assert.Equal(sum, SaveFileWriters.SharkPortChecksum(Encoding.ASCII.GetBytes(text)));
        }
    }

    [Theory]
    [InlineData(0x8427u, 0u, 0x8427)]
    [InlineData(0xA427u, 0x8427u, 0xA427)]
    [InlineData(0u, 0x842Fu, 0x842F)]
    [InlineData(0x8497u, 0x8427u, 0x8427)]
    [InlineData(0u, 0u, 0x8427)]
    [InlineData(0xFFFFu, 0x1234u, 0x8427)]
    public void CbsFoldersModeIsTheOneThatIsAFolders(uint at48, uint at4C, int mode)
    {
        var bytes = SaveFileWriters.Write("cbs", ThreeFiles);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x48), at48);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x4C), at4C);

        Assert.Equal(mode, Reads(bytes).Mode);
    }

    [Fact]
    public void CbsHeadersOfOtherLengthsRead()
    {
        var bytes = SaveFileWriters.Write("cbs", ThreeFiles);
        foreach (var length in new[] { 0x5C, 0x7C, 0x400 })
        {
            byte[] other = [.. bytes[..0x5C], .. new byte[length - 0x5C], .. bytes[0x128..]];
            BinaryPrimitives.WriteInt32LittleEndian(other.AsSpan(8), length);
            AssertSame(ThreeFiles, Reads(other));
        }

        foreach (var length in new[] { 0u, 0x5Bu, (uint)bytes.Length, uint.MaxValue })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), length);
            Refused(bytes);
        }
    }

    [Fact]
    public void BytesAfterAStreamsLastFileMustBeZeros()
    {
        var content = SaveFileWriters.CbsContent(ThreeFiles, new SaveFileLie());
        AssertSame(ThreeFiles, Reads(SaveFileWriters.Cbs(ThreeFiles, [.. content, .. new byte[63]])));
        Refused(SaveFileWriters.Cbs(ThreeFiles, [.. content, .. new byte[62], 1]));

        // A .max's padding after the last file may be missing, or more.
        content = SaveFileWriters.MaxContent(ThreeFiles, new SaveFileLie());
        var end = content.AsSpan().LastIndexOfAnyExcept((byte)0) + 1;
        foreach (var other in (byte[][])[content[..end], [.. content, .. new byte[40]]])
        {
            AssertSame(WithoutTimesAndModes(ThreeFiles), Reads(SaveFileWriters.Max(ThreeFiles.Folder, 3, other)));
        }

        Refused(SaveFileWriters.Max(ThreeFiles.Folder, 3, [.. content, 1]));
    }

    [Fact]
    public void BytesAfterAMaxOrCbsStreamAreLeft()
    {
        var max = SaveFileWriters.Write("max", ThreeFiles, new SaveFileLie { Checksum = false });
        AssertSame(WithoutTimesAndModes(ThreeFiles), Reads(max.AsSpan(0, max.Length - 68)));
        AssertSame(WithoutTimesAndModes(ThreeFiles), Reads([.. max, 1, 2, 3]));
        AssertSame(ThreeFiles, Reads([.. SaveFileWriters.Write("cbs", ThreeFiles), 1, 2, 3, 4, 5]));
    }

    [Fact]
    public void PsuEntriesAsOtherToolsWriteThemRead()
    {
        // EMS's leaves what the card had in "." and "..", and its padding is whatever was there.
        var bytes = SaveFileWriters.Write("psu", ThreeFiles);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(512 + 4), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(512 + 16), 0x123);
        bytes.AsSpan(bytes.Length - 1000).Fill(0xCD);
        bytes.AsSpan(512 + 64 + 32, 400).Fill(0xCD);
        AssertSame(ThreeFiles, Reads(bytes));

        // More padding after it, but nothing else.
        foreach (var padding in new byte[] { 0, 0xFF, 0xCD })
        {
            AssertSame(ThreeFiles, Reads([.. bytes, .. Enumerable.Repeat(padding, 1024)]));
        }
    }

    [Theory]
    [InlineData("psu")]
    [InlineData("psv")]
    public void ACountThatIsntItsFilesIsRefused(string format)
    {
        // The .psv's folder has a count of its own.
        var (at, own) = format == "psu" ? (4, 4) : (0x64, 0x78);
        var bytes = SaveFileWriters.Write(format, ThreeFiles);
        for (var count = -2; count < 8; count++)
        {
            foreach (var both in new[] { true, false })
            {
                var changed = (byte[])bytes.Clone();
                BinaryPrimitives.WriteInt32LittleEndian(changed.AsSpan(at), format == "psu" ? count + 2 : count);
                if (both)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(changed.AsSpan(own), count + 2);
                }

                if (count == 3)
                {
                    AssertSame(ThreeFiles, Reads(changed));
                    continue;
                }

                Refused(changed);

                // With the last file cut short, or gone but for its entry's start.
                Refused(changed.AsSpan(0, changed.Length - 1100));
                Refused(changed.AsSpan(0, format == "psu" ? 4608 + 100 : 0xA0 + 120 + 30));
            }
        }

        // The folder's count alone.
        if (format == "psv")
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(own), 4);
            Refused(bytes);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(own), 6);
            Refused(bytes);
        }
    }

    [Theory]
    [InlineData("psu")]
    [InlineData("psv")]
    public void BytesAfterTheLastFileMustBePadding(string format)
    {
        var bytes = SaveFileWriters.Write(format, ThreeFiles);
        var random = new Random(27);
        foreach (var length in new[] { 1, 3, 512, 1024, 5000 })
        {
            AssertSame(ThreeFiles, Reads([.. bytes, .. new byte[length]]));
            var junk = new byte[length];
            random.NextBytes(junk);
            junk[^1] = 0x97;
            Refused([.. bytes, .. junk]);
            Refused([.. bytes, .. new byte[length - 1], 1]);
        }

        // Another save after it, and the last file's entry again.
        Refused([.. bytes, .. bytes]);
        Refused([.. bytes, .. format == "psu" ? bytes[^2560..] : bytes[(0xA0 + 120)..(0xA0 + 180)]]);
    }

    [Fact]
    public void PsvDataIsWhereItsEntriesSay()
    {
        // Not one after another, and a file of 0 bytes at the file's end.
        var bytes = SaveFileWriters.Write("psv", EmptyFile);
        byte[] moved = [.. bytes, .. EmptyFile.Files[0].Data];
        BinaryPrimitives.WriteInt32LittleEndian(moved.AsSpan(0xA0 + 0x38), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(moved.AsSpan(0xA0 + 60 + 0x38), moved.Length);
        Refused(moved); // what was there is no file's
        moved.AsSpan(0xA0 + 120, 3000).Clear();
        AssertSame(EmptyFile, Reads(moved));

        BinaryPrimitives.WriteInt32LittleEndian(moved.AsSpan(0xA0 + 60 + 0x38), moved.Length + 1);
        Refused(moved);
        BinaryPrimitives.WriteInt32LittleEndian(moved.AsSpan(0xA0 + 0x38), bytes.Length + 1);
        Refused(moved);

        // Many files that share their bytes hold more than the file has.
        var shared = SaveFileWriters.Write("psv", ThreeFiles);
        foreach (var index in new[] { 0, 1, 2 })
        {
            BinaryPrimitives.WriteInt32LittleEndian(shared.AsSpan(0xA0 + (60 * index) + 0x10), shared.Length / 2);
            BinaryPrimitives.WriteInt32LittleEndian(shared.AsSpan(0xA0 + (60 * index) + 0x38), 0);
        }

        Refused(shared);
    }

    private static SaveContent OddNames { get; } = Varied(CardFixtureBuilder.Save(
        "BASLUS-97198YAOTWTD!",
        "Loadout test 29",
        ("Funk's Goin' On.x", 10),
        ("BESLES-50288C<", 20),
        ("a:b?c*\"|>", 30),
        ("\u0083\u0089\u0083\u00D0 [1]", 40),
        ("\u0001\u007F", 50)));

    // Times and modes of their own, each file's different from its folder's.
    private static SaveContent Varied(SaveContent save) => save with
    {
        Mode = 0x842F,
        Created = new DateTime(2004, 2, 29, 23, 1, 2, DateTimeKind.Utc),
        Modified = new DateTime(2026, 11, 27, 23, 59, 58, DateTimeKind.Utc),
        Files =
        [
            .. save.Files.Select((file, index) => file with
            {
                Mode = new ushort[] { 0x8497, 0x8417, 0x8415 }[index % 3],
                Created = new DateTime(2003, 12, 31, 14, 59, 50 + index, DateTimeKind.Utc),
                Modified = new DateTime(2026, 1 + index, 2, 3, 4, 5, DateTimeKind.Utc),
            }),
        ],
    };

    private static SaveContent WithoutTimesAndModes(SaveContent save) => save with
    {
        Mode = 0x8427,
        Created = NoTime,
        Modified = NoTime,
        Files = [.. save.Files.Select(file => file with { Mode = 0x8497, Created = NoTime, Modified = NoTime })],
    };

    private static SaveContent Reads(ReadOnlySpan<byte> bytes)
    {
        var read = SaveFileReader.Read("Silent Hill 2.max", bytes);
        Assert.Null(read.Problem);
        Assert.NotNull(read.Save);
        return read.Save;
    }

    private static SaveFileRead ReadsOrDoesnt(ReadOnlySpan<byte> bytes)
    {
        var read = SaveFileReader.Read("Silent Hill 2.max", bytes);
        Assert.True(read is { Save: null, Problem: Problem } or { Save: not null, Problem: null });
        return read;
    }

    // One to three bytes changed.
    private static byte[] Changed(byte[] bytes, Random random)
    {
        var changed = (byte[])bytes.Clone();
        for (var changes = random.Next(1, 4); changes > 0; changes--)
        {
            changed[random.Next(changed.Length)] = random.Next(3) switch { 0 => 0, 1 => 0xFF, _ => (byte)random.Next(256) };
        }

        return changed;
    }

    private static void Refused(ReadOnlySpan<byte> bytes) => Assert.Equal(new SaveFileRead(null, Problem), SaveFileReader.Read("Silent Hill 2.max", bytes));

    private static void AssertHeader(byte[] bytes, int at, ushort mode, uint length, DateTime created, DateTime modified, string name)
    {
        Assert.Equal(mode, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)));
        Assert.Equal(length, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4)));
        Assert.Equal(created, Time(bytes, at + 8));
        Assert.Equal(new byte[8], bytes[(at + 16)..(at + 24)]);
        Assert.Equal(modified, Time(bytes, at + 24));
        Assert.Equal(new byte[32], bytes[(at + 32)..(at + 64)]);
        Assert.Equal(name, Field(bytes, at + 64));
        Assert.Equal(-1, bytes.AsSpan(at + 64 + name.Length, 448 - name.Length).IndexOfAnyExcept((byte)0));
    }

    private static int Word(byte[] bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));

    private static string Field(byte[] bytes, int at) => Encoding.Latin1.GetString(bytes, at, 32).Split('\0')[0];

    private static DateTime Time(byte[] bytes, int at) =>
        new DateTime(BitConverter.ToUInt16(bytes, at + 6), bytes[at + 5], bytes[at + 4], bytes[at + 3], bytes[at + 2], bytes[at + 1], DateTimeKind.Utc).AddHours(-9);

    private static void AssertSame(SaveContent expected, SaveContent actual)
    {
        Assert.Equal(expected with { Files = [] }, actual with { Files = [] });
        Assert.Equal(expected.Files.Select(file => file with { Data = [] }), actual.Files.Select(file => file with { Data = [] }));
        Assert.All(expected.Files.Zip(actual.Files), pair => Assert.Equal(pair.First.Data, pair.Second.Data));
        Assert.Equal(DateTimeKind.Utc, actual.Modified.Kind);
    }
}
