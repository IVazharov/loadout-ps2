using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Loadout.Bay;
using Loadout.Vmc;

namespace Loadout.Cards;

public sealed class McImageTests
{
    private const string Save1 = CardFixtureBuilder.Save1;
    private const string Save2 = CardFixtureBuilder.Save2;
    private const string Save3 = CardFixtureBuilder.Save3;
    private const string LongName = CardFixtureBuilder.LongName;

    private static readonly DateTimeOffset Now = new(2026, 10, 30, 6, 15, 42, TimeSpan.Zero);

    private static readonly McCheckResult Whole = new(Ok: true, Problem: null, MultiInstall: false, CutWrite: false);

    [Fact]
    public void ReadsPcsx2sEmptyCard()
    {
        var card = McImage.Open(CardFixtureBuilder.Empty);

        Assert.Equal(8, card.Megabytes);
        Assert.True(card.HasEcc);
        Assert.Empty(card.List(""));
        Assert.Equal(8000, card.FreeKb); // Loadout Bay's CARD_INFO for this card
        Assert.Equal(8000, card.TotalKb);
        Assert.Equal(Whole, card.Check);
        Assert.Empty(card.ReadAll().Folders);
        Assert.Empty(card.ReadAll().RootFiles);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsPcsx2sCardWithSaves(bool ecc)
    {
        var card = McImage.Open(ecc ? CardFixtureBuilder.Saves : CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));

        Assert.Equal(8, card.Megabytes);
        Assert.Equal(ecc, card.HasEcc);
        Assert.Equal(7974, card.FreeKb); // Loadout Bay's CARD_INFO for this card
        Assert.Equal(8000, card.TotalKb);
        Assert.Equal(Whole, card.Check);

        var saves = CardFixtureBuilder.TheSaves;
        Assert.Equal(saves.Select(save => new McEntry(save.Folder, true, 0x8427, 0, save.Created, save.Modified)), card.List(""));
        foreach (var save in saves)
        {
            Assert.Equal(
                save.Files.Select(file => new McEntry(file.Name, false, 0x8417, file.Data.Length, file.Created, file.Modified)),
                card.List(save.Folder));
            Assert.All(save.Files, file => Assert.Equal(file.Data, card.ReadFile($"{save.Folder}/{file.Name}")));

            var read = card.ReadSave(save.Folder);
            Assert.Equal(save.ContentHash, read.ContentHash);
            AssertSame(save, read);
        }

        var all = card.ReadAll();
        Assert.Equal(saves.Select(save => save.ContentHash), all.Folders.Select(save => save.ContentHash));
        Assert.Empty(all.RootFiles);
        Assert.All(card.List(""), entry => Assert.Equal(DateTimeKind.Utc, entry.Created.Kind));
    }

    [Theory]
    [InlineData(8, 8000)]
    [InlineData(16, 16000)]
    [InlineData(32, 32000)]
    [InlineData(64, 65000)]
    public void ReadsVmcImagesOfEverySize(int megabytes, int totalKb)
    {
        var card = McImage.Open(VmcImage.Create(megabytes, Now));

        Assert.Equal(megabytes, card.Megabytes);
        Assert.False(card.HasEcc);
        Assert.Equal(Whole, card.Check);
        Assert.Empty(card.List(""));

        // As MCMAN counts room: the first clusters / 1000 * 1000 + 1, with the root's own among them.
        Assert.Equal(totalKb, card.TotalKb);
        Assert.Equal(totalKb, card.FreeKb);
    }

    [Fact]
    public void EccMatchesPcsx2()
    {
        var card = CardFixtureBuilder.Saves;
        var written = 0;
        var spare = new byte[16];
        for (var at = 0; at < card.Length; at += 528)
        {
            // PCSX2 puts a checksum of its own in the first 8 bytes of the card's second page when it closes the file, and
            // leaves the page's ECC as it was: here an erased-looking page's.
            var page = card.AsSpan(at, 512);
            var kept = card.AsSpan(at + 512, 16);
            if (at == 528)
            {
                Assert.False(McEcc.Matches(page, kept));
                page[..8].Fill(0xFF);
            }

            Assert.True(McEcc.Matches(page, kept));
            if (kept[15] == 0xFF)
            {
                // An erased page: its spare bytes are erased with it, so it holds no ECC.
                Assert.Equal(-1, page.IndexOfAnyExcept((byte)0xFF));
                Assert.Equal(-1, kept.IndexOfAnyExcept((byte)0xFF));
                continue;
            }

            McEcc.Compute(page, spare);
            Assert.Equal(kept.ToArray(), spare);
            written++;
        }

        Assert.Equal(160, written);
    }

    [Fact]
    public void EccTellsAChangedByte()
    {
        var page = CardFixtureBuilder.Saves.AsSpan(0, 512).ToArray();
        var spare = CardFixtureBuilder.Saves.AsSpan(512, 16).ToArray();
        page[300] ^= 1;
        Assert.False(McEcc.Matches(page, spare));

        // An erased page's spare bytes hold for nothing else.
        Assert.False(McEcc.Matches(page, Enumerable.Repeat((byte)0xFF, 16).ToArray()));
    }

    [Fact]
    public void RefusesWhatIsntACard()
    {
        const int Mb = 1024 * 1024;
        foreach (var size in new[] { 0, (8 * Mb) - 1, (8 * Mb) + 512, 4 * Mb, 128 * Mb, 4 * Mb / 512 * 528 })
        {
            Assert.Throws<McFormatException>(() => McImage.Open(new byte[size]));
        }

        Assert.Throws<McFormatException>(() => McImage.Open(new byte[8 * Mb])); // no superblock
        Assert.Throws<McFormatException>(() => McImage.Open(CardFixtureBuilder.Saves[..^1]));
        Assert.Throws<McFormatException>(() => McImage.Open(VmcImage.Create(16, Now)[..(8 * Mb)])); // a 16 MB card cut to 8
    }

    // The page length, pages per cluster and per block, the clusters, the first that files use and how many, the root, the
    // card's kind.
    [Theory]
    [InlineData(40)]
    [InlineData(42)]
    [InlineData(44)]
    [InlineData(48)]
    [InlineData(52)]
    [InlineData(56)]
    [InlineData(60)]
    [InlineData(336)]
    public void RefusesASuperblockWithABadField(int offset)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Write(0, offset, offset == 336 ? [1] : new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });
        Assert.Throws<McFormatException>(() => McImage.Open(card.Image));
    }

    public static TheoryData<Damage, bool> Damages
    {
        get
        {
            var kinds = new TheoryData<Damage, bool>();
            foreach (var kind in Enum.GetValues<Damage>().Where(kind => kind != Damage.MultiInstall))
            {
                kinds.Add(kind, true);
                kinds.Add(kind, false);
            }

            return kinds;
        }
    }

    [Theory]
    [MemberData(nameof(Damages))]
    public void DamagedCardsAreOnlyRead(Damage kind, bool ecc)
    {
        var image = CardFixtureBuilder.Damaged(ecc ? CardFixtureBuilder.Saves : CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves), kind);
        if (kind == Damage.BadSuperblock)
        {
            Assert.Throws<McFormatException>(() => McImage.Open(image));
            return;
        }

        var card = McImage.Open(image);
        Assert.False(card.Check.Ok);
        Assert.False(string.IsNullOrEmpty(card.Check.Problem));
        Assert.False(card.Check.MultiInstall);
        Assert.InRange(card.FreeKb, 0, card.TotalKb);

        // What still reads does, with a save the damage didn't reach as it was.
        var read = ReadWhatReads(card);
        Assert.Contains(Save1, card.List("").Select(entry => entry.Name));
        var untouched = CardFixtureBuilder.TheSaves[kind == Damage.CutShort ? 0 : 2];
        Assert.All(untouched.Files, file => Assert.Equal(file.Data, read[$"{untouched.Folder}/{file.Name}"]));
    }

    [Theory]
    [InlineData(Damage.CutShort, "A write to the card was cut short.")] // its backup blocks are zeros too
    [InlineData(Damage.ChainLoops, "A file's or folder's clusters don't end.")]
    [InlineData(Damage.ClusterInTwoChains, "A cluster is in two files or folders.")]
    [InlineData(Damage.SizeDisagrees, "A file's size and its clusters don't agree.")]
    [InlineData(Damage.FreeCountWrong, "The free clusters don't add up.")]
    [InlineData(Damage.CutWriteInBackupBlock, "A write to the card was cut short.")]
    [InlineData(Damage.DeletedEntryMidFolder, "The free clusters don't add up.")]
    [InlineData(Damage.NoDotEntries, "A folder doesn't start with its own two entries.")]
    [InlineData(Damage.SharedBetweenSaves, "A cluster is in two files or folders.")]
    public void EachDamageIsTold(Damage kind, string problem)
    {
        Assert.Equal(problem, McImage.Open(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, kind)).Check.Problem);
    }

    /// <summary>
    /// MCMAN marks its second backup block's first page before it fills the first block, and its second page after; whatever
    /// form the mark has, anything there is a write cut short.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(512)]
    [InlineData(300)]
    public void ABackupBlockThatMarksACutWriteIsTold(int offset)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Write(card.BackupBlock2 * 8, offset, [6, 0, 0, 0x80]);
        var read = McImage.Open(card.Image);

        Assert.Equal(new McCheckResult(Ok: false, "A write to the card was cut short.", MultiInstall: false, CutWrite: true), read.Check);
        AssertSame(CardFixtureBuilder.TheSaves[0], read.ReadSave(Save1));
    }

    [Fact]
    public void AFileThatDoesntReadWholeIsRefused()
    {
        var read = McImage.Open(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.SizeDisagrees));
        Assert.Equal(5000, read.List(Save1)[0].Size);
        Assert.Throws<McFormatException>(() => read.ReadFile($"{Save1}/list.ico"));
        Assert.Throws<McFormatException>(() => read.ReadSave(Save1));
        Assert.Throws<McFormatException>(() => read.ReadAll());
        AssertSame(CardFixtureBuilder.TheSaves[1], read.ReadSave(Save2));

        // A size no card could hold takes no memory for it.
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.SetLength(card.Find($"{Save1}/list.ico"), 0xFFFFFFFF);
        Assert.Throws<McFormatException>(() => McImage.Open(card.Image).ReadFile($"{Save1}/list.ico"));
    }

    [Fact]
    public void WhatIsntThereIsntFound()
    {
        var card = McImage.Open(CardFixtureBuilder.Saves);

        Assert.Throws<DirectoryNotFoundException>(() => card.List("BASLUS-00000"));
        Assert.Throws<DirectoryNotFoundException>(() => card.List($"{Save1}/list.ico"));
        Assert.Throws<DirectoryNotFoundException>(() => card.ReadSave("BASLUS-00000"));
        Assert.Throws<FileNotFoundException>(() => card.ReadFile($"{Save1}/icon.sys"));
        Assert.Throws<FileNotFoundException>(() => card.ReadFile(Save1));
    }

    [Theory]
    [InlineData(Damage.MultiInstall)]
    [InlineData(Damage.SharedBetweenSaves)]
    public void SharedFoldersListTheSameFiles(Damage kind)
    {
        var card = McImage.Open(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, kind));
        var folders = card.List("");

        Assert.Equal(card.List(folders[0].Name), card.List(folders[1].Name));
        Assert.Equal(["list.ico", "data.bin"], card.List(folders[1].Name).Select(file => file.Name));
    }

    [Fact]
    public void SharedClustersOutsideFreeMcBootsFoldersFailTheCheck()
    {
        Assert.False(McImage.Open(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.SharedBetweenSaves)).Check.Ok);

        // One of FreeMcBoot's folders and one that isn't, in either order.
        foreach (var (first, second) in new[] { ("BIEXEC-SYSTEM", Save2), (Save1, "BIEXEC-SYSTEM"), ("BIEXEC-SYSTEM", "BIEXECSYSTEM") })
        {
            var card = Renamed(first, second);
            card.Share($"{first}/list.ico", $"{second}/{LongName}");
            var check = McImage.Open(card.Image).Check;
            Assert.False(check.Ok);
            Assert.False(string.IsNullOrEmpty(check.Problem));
            Assert.False(check.MultiInstall);
        }

        // In FreeMcBoot's folders too, a chain that only runs into another's is no multi-install.
        var runsInto = Renamed("BIEXEC-SYSTEM", "BAEXEC-SYSTEM");
        var longName = runsInto.Chain(runsInto.Find($"BAEXEC-SYSTEM/{LongName}").First);
        var data = runsInto.Chain(runsInto.Find("BIEXEC-SYSTEM/data.bin").First);
        runsInto.SetFat((int)data[1], 0x7FFFFFFF);
        runsInto.SetFat((int)data[0], 0x80000000 | longName[2]);
        Assert.False(McImage.Open(runsInto.Image).Check.Ok);
    }

    [Fact]
    public void SharedClustersInsideThemAreAMultiInstall()
    {
        var multiInstall = Whole with { MultiInstall = true };
        var card = McImage.Open(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.MultiInstall));
        Assert.Equal(multiInstall, card.Check);
        AssertSame(CardFixtureBuilder.TheSaves[2], card.ReadSave(Save3));

        // As FreeMcBoot's installer makes one: a file's entry in one region's folder has the first cluster and size of
        // another's.
        var files = Renamed("BIEXEC-SYSTEM", "BCEXEC-SYSTEM");
        files.Share("BIEXEC-SYSTEM/data.bin", $"BCEXEC-SYSTEM/{LongName}");
        files.Rename("BIEXEC-SYSTEM/data.bin", "osd130.elf");
        files.Rename($"BCEXEC-SYSTEM/{LongName}", "osdmain.elf");
        var read = McImage.Open(files.Image);
        Assert.Equal(multiInstall, read.Check);
        Assert.Equal(CardFixtureBuilder.TheSaves[0].Files[1].Data, read.ReadFile("BCEXEC-SYSTEM/osdmain.elf"));
    }

    [Theory]
    [InlineData("SYS-CONF", "FMCBUINST.dat", true)]
    [InlineData("SYS-CONF", "uninstall.dat", true)]
    [InlineData("SYS-CONF", "FREEMCB.CNF", false)]
    [InlineData("BOOT", "uninstall.dat", false)]
    public void FreeMcBootsUninstallFileMarksAMultiInstall(string folder, string file, bool multiInstall)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Rename(Save1, folder);
        card.Rename($"{folder}/data.bin", file);

        Assert.Equal(Whole with { MultiInstall = multiInstall }, McImage.Open(card.Image).Check);
    }

    /// <summary>Entries the PS2's card driver never makes, or takes otherwise than Loadout: the card lists, and is only read.</summary>
    [Theory]
    [InlineData("save named twice", "Two entries of a folder have the same name.")]
    [InlineData("file named twice", "Two entries of a folder have the same name.")]
    [InlineData("own entry later", "A folder has an entry that isn't one.")]
    [InlineData("parent entry later", "A folder has an entry that isn't one.")]
    [InlineData("slash in a file's name", "A folder has an entry that isn't one.")]
    [InlineData("slash in a save's name", "A folder has an entry that isn't one.")]
    [InlineData("neither file nor folder", "A folder has an entry that isn't one.")]
    [InlineData("both file and folder", "A folder has an entry that isn't one.")]
    [InlineData("no name", "A folder has an entry that isn't one.")]
    [InlineData("root elsewhere", "The root folder isn't where a card keeps it.")]
    public void OddEntriesAreOnlyRead(string kind, string problem)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var empty = card.Find($"{Save2}/empty.dat"); // a file of 0 bytes: no cluster tells it's gone
        switch (kind)
        {
            case "save named twice":
                card.Rename(Save2, Save1);
                break;
            case "file named twice":
                card.Rename($"{Save3}/f2.bin", "f1.bin");
                break;
            case "own entry later":
                card.Rename($"{Save2}/empty.dat", ".");
                break;
            case "parent entry later":
                card.Rename($"{Save2}/empty.dat", "..");
                break;
            case "slash in a file's name":
                card.Rename($"{Save2}/empty.dat", "a/b");
                break;
            case "slash in a save's name":
                card.Rename(Save2, "a/b");
                break;
            case "neither file nor folder":
                card.SetMode(empty, 0x8407);
                break;
            case "both file and folder":
                card.SetMode(empty, 0x8437);
                break;
            case "no name":
                card.Rename($"{Save2}/empty.dat", "");
                break;
            default:
                // The root's first cluster copied to another, which the superblock names.
                card.Write(card.AllocOffset + 200, 0, card.Read(card.AllocOffset, 0, 512).ToArray());
                card.Write(card.AllocOffset + 200, 512, card.Read(card.AllocOffset, 512, 512).ToArray());
                card.SetFat(200, 0x80000000 | 1);
                card.SetFat(0, 0x7FFFFFFF);
                card.Write(0, 60, [200, 0, 0, 0]);
                break;
        }

        var read = McImage.Open(card.Image);
        Assert.Equal(Whole with { Ok = false, Problem = problem }, read.Check);
        Assert.Contains(Save3, read.List("").Select(entry => entry.Name));
        if (kind != "file named twice")
        {
            AssertSame(CardFixtureBuilder.TheSaves[2], read.ReadSave(Save3));
        }

        // An entry left out of the listing leaves no save to read without it.
        if (kind is "own entry later" or "parent entry later" or "slash in a file's name" or "neither file nor folder" or "both file and folder" or "no name")
        {
            Assert.Equal([LongName], read.List(Save2).Select(entry => entry.Name));
            Assert.Throws<McFormatException>(() => read.ReadSave(Save2));
        }
    }

    /// <summary>A folder with files where its own two entries belong lists them, and is only read.</summary>
    [Fact]
    public void AFolderWithoutItsOwnEntriesListsWhatItHas()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var folder = card.AllocOffset + (int)card.Find(Save2).First;
        card.Rename($"{Save2}/empty.dat", "first");
        card.Write(folder, 0, card.Read(card.Find($"{Save2}/first").Cluster, card.Find($"{Save2}/first").Offset, 512).ToArray());
        var read = McImage.Open(card.Image);

        Assert.Equal("A folder doesn't start with its own two entries.", read.Check.Problem);
        Assert.Equal(["first", "first", LongName], read.List(Save2).Select(entry => entry.Name));
        Assert.Throws<McFormatException>(() => read.ReadSave(Save2));
    }

    /// <summary>
    /// Cards made so their folders' or files' entries point into one chain: each cluster is read once, whatever the entries
    /// say, so a card takes no more time and memory than its size.
    /// </summary>
    [Theory]
    [InlineData(2000, true, false)]
    [InlineData(8000, true, false)]
    [InlineData(8000, true, true)]
    [InlineData(8000, false, false)]
    [InlineData(8000, false, true)]
    public void ATangledCardTakesNoMoreThanItsSize(int clusters, bool folders, bool loops)
    {
        var image = CardFixtureBuilder.Tangle(clusters, folders, loops);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var card = McImage.Open(image);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 0, 64 * 1024 * 1024);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.False(card.Check.Ok);
        Assert.Equal(["D"], card.List("").Select(entry => entry.Name));
        Assert.Equal((clusters * 2) - 2, card.List("D").Count);
        if (folders)
        {
            Assert.Throws<McFormatException>(() => card.ReadAll());
        }
        else
        {
            Assert.Equal((clusters * 2) - 2, card.ReadSave("D").Files.Count);
        }
    }

    /// <summary>Entries that give one file again and again hold more than any card: they list, and don't read as a save.</summary>
    [Fact]
    public void ASaveBiggerThanAnyCardIsntRead()
    {
        const int Clusters = 4000;
        var card = new CardEditor(CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty));
        card.SetFat(0, 0x80000000 | 1);
        card.SetFat(1, 0xFFFFFFFF);
        card.SetLength((card.AllocOffset, 0, 0, 0), 3);
        card.WriteEntry(card.AllocOffset + 1, 0, 0x8427, 40, 2, 0, "D");
        for (var i = 0; i < 40; i++)
        {
            card.WriteEntry(card.AllocOffset + 2 + (i / 2), i % 2, i < 2 ? (ushort)0x8427 : (ushort)0x8417, i < 2 ? 0 : Clusters * 1024u, i < 2 ? 0 : 22u, 0, i switch { 0 => ".", 1 => "..", _ => $"F{i}" });
        }

        for (var i = 2; i < 22 + Clusters; i++)
        {
            card.SetFat(i, i is 21 or 21 + Clusters ? 0xFFFFFFFF : 0x80000000 | (uint)(i + 1));
        }

        var read = McImage.Open(card.Image);
        Assert.Equal("A cluster is in two files or folders.", read.Check.Problem);
        Assert.Equal(38, read.List("D").Count);
        Assert.Equal(Clusters * 1024, read.ReadFile("D/F2").Length);
        Assert.Throws<McFormatException>(() => read.ReadSave("D"));
    }

    /// <summary>A bit a page's ECC doesn't tell of: the card lists, and is only read.</summary>
    [Theory]
    [InlineData("data", 100, 3)]
    [InlineData("data", 511, 7)]
    [InlineData("data", 512, 0)] // in the spare bytes: the first code's three, the last one's third
    [InlineData("data", 513, 6)]
    [InlineData("data", 514, 0)]
    [InlineData("data", 523, 5)]
    [InlineData("entry", 4, 0)] // a file's length
    [InlineData("entry", 64, 1)] // its name
    [InlineData("entry", 512, 4)]
    [InlineData("superblock", 400, 0)]
    [InlineData("FAT", 300, 2)]
    [InlineData("free", 9, 1)] // in an erased page
    [InlineData("free", 512, 0)]
    [InlineData("page 1", 200, 0)]
    [InlineData("page 1", 520, 0)]
    public void AFlippedBitIsOnlyRead(string place, int offset, int bit)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var entry = card.Find($"{Save1}/list.ico");
        var page = place switch
        {
            "data" => (card.AllocOffset + (int)entry.First) * 2,
            "entry" => (entry.Cluster * 2) + (entry.Offset / 512),
            "superblock" => 0,
            "FAT" => 9 * 2,
            "free" => 5000 * 2,
            _ => 1,
        };
        card.Flip(page, offset, bit);
        var read = McImage.Open(card.Image);
        Assert.False(read.Check.Ok);
        Assert.False(read.Check.CutWrite);
        Assert.Equal("A page is damaged: its error-correcting bytes don't match.", read.Check.Problem);
        Assert.Equal(3, read.List("").Count);
        AssertSame(CardFixtureBuilder.TheSaves[2], read.ReadSave(Save3));
    }

    /// <summary>PCSX2's checksum is in page 1's first 8 bytes, whatever they are: the rest of the page is looked at.</summary>
    [Fact]
    public void Pcsx2sChecksumIsLeftOut()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        for (var i = 0; i < 8; i++)
        {
            card.Flip(1, i, i);
        }

        Assert.Equal(Whole, McImage.Open(card.Image).Check);
        card.Flip(1, 8, 0);
        Assert.Equal(Whole, McImage.Open(card.Image).Check); // in the same 128 bytes, which one code is for

        // An erased page 1 holds it too.
        card = new CardEditor(CardFixtureBuilder.Saves);
        card.Image.AsSpan(528 + 8, 520).Fill(0xFF);
        Assert.Equal(Whole, McImage.Open(card.Image).Check);
        card.Flip(1, 300, 0);
        Assert.False(McImage.Open(card.Image).Check.Ok);
    }

    /// <summary>The bits of the spare bytes the PS2 gives no meaning, which PCSX2's converter sets at times.</summary>
    [Theory]
    [InlineData(512, 7)]
    [InlineData(512, 3)]
    [InlineData(513, 7)]
    [InlineData(524, 0)]
    public void SpareBitsThatHoldNothingAreLeftOut(int offset, int bit)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Flip((card.AllocOffset + (int)card.Find($"{Save1}/list.ico").First) * 2, offset, bit);
        Assert.Equal(Whole, McImage.Open(card.Image).Check);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void ReadsCardsWithEccOfEverySize(int megabytes)
    {
        var image = CardFixtureBuilder.WithEcc(VmcImage.Create(megabytes, Now));
        var card = McImage.Open(image);

        Assert.True(card.HasEcc);
        Assert.Equal(megabytes, card.Megabytes);
        Assert.Equal(Whole, card.Check);
        Assert.Equal(megabytes * 1024 / 1000 * 1000, card.FreeKb);
        image[^1] = 0;
        Assert.Equal(Whole, McImage.Open(image).Check); // bytes 12 to 15 hold no code
        image[^6] ^= 1;
        Assert.False(McImage.Open(image).Check.Ok);
    }

    /// <summary>A card without ECC, as OPL keeps one, gets the ECC of every page, erased ones too, and nothing is checked.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void WithEccAddsEccToEveryPage(int megabytes)
    {
        var plain = VmcImage.Create(megabytes, Now);
        var image = McImage.WithEcc(plain);

        Assert.Equal(plain.Length / 512 * 528, image.Length);
        Assert.True(CardFixtureBuilder.WithoutEcc(image).AsSpan().SequenceEqual(plain));
        var spare = new byte[16];
        for (var at = 0; at < image.Length; at += 528)
        {
            McEcc.Compute(image.AsSpan(at, 512), spare);
            Assert.True(image.AsSpan(at + 512, 16).SequenceEqual(spare));
        }

        var card = McImage.Open(image);
        Assert.True(card.HasEcc);
        Assert.Equal(megabytes, card.Megabytes);
        Assert.Equal(Whole, card.Check);
        Assert.Equal(8650752, McImage.WithEcc(VmcImage.Create(8, Now)).Length);

        // A damaged card keeps its data; one with ECC comes back byte for byte; a file of another size isn't a card.
        var damaged = CardFixtureBuilder.Damaged(CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves), Damage.ChainLoops);
        Assert.True(CardFixtureBuilder.WithoutEcc(McImage.WithEcc(damaged)).AsSpan().SequenceEqual(damaged));
        Assert.False(McImage.Open(McImage.WithEcc(damaged)).Check.Ok);
        Assert.True(McImage.WithEcc(CardFixtureBuilder.Saves).AsSpan().SequenceEqual(CardFixtureBuilder.Saves));
        Assert.Throws<McFormatException>(() => McImage.WithEcc([1, 2, 3]));
    }

    // A name's bytes one character each: Shift-JIS, also with the second bytes a path on a card can't carry, 0x5C and 0x7C.
    [Theory]
    [InlineData("\u0082\u00A0", "%82%A0")]
    [InlineData("\u0083\u005C", "%83%5C")]
    [InlineData("\u0083\u007C", "%83%7C")]
    public void OddNamesRoundTrip(string name, string wire)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Rename(Save1, name);
        card.Rename($"{name}/list.ico", name);
        var read = McImage.Open(card.Image);

        Assert.Equal(name, read.List("")[0].Name);
        Assert.Equal(name, read.List(name)[0].Name);
        Assert.Equal(name, read.ReadSave(name).Folder);
        Assert.Equal(CardFixtureBuilder.TheSaves[0].Files[0].Data, read.ReadFile($"{name}/{name}"));
        Assert.Equal(wire, BayWire.EscapeName(read.List("")[0].Name));
        Assert.True(read.Check.Ok);
    }

    [Fact]
    public void ANameOf32BytesReads()
    {
        var name = new string('N', 32);
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Rename(Save1, name);

        Assert.Equal(name, McImage.Open(card.Image).List("")[0].Name);
    }

    [Fact]
    public void ZeroByteFileAndEmptyFolderRead()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Delete($"{Save1}/list.ico");
        card.Delete($"{Save1}/data.bin");
        var read = McImage.Open(card.Image);

        Assert.Empty(read.ReadFile($"{Save2}/empty.dat"));
        Assert.Empty(read.ReadSave(Save2).Files[0].Data);
        Assert.Empty(read.List(Save1));
        Assert.Empty(read.ReadSave(Save1).Files);
        Assert.Equal(0, read.ReadSave(Save1).Bytes);
        Assert.Equal(7974 + 3, read.FreeKb);
        Assert.True(read.Check.Ok);
    }

    /// <summary>MCMAN leaves a deleted entry where it is, in the middle of its folder, and the card whole.</summary>
    [Fact]
    public void ADeletedEntryIsLeftOut()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Delete($"{Save3}/f2.bin");
        card.Delete(Save2);
        var read = McImage.Open(card.Image);

        Assert.Equal([Save1, Save3], read.List("").Select(entry => entry.Name));
        Assert.Equal(["f1.bin", "f3.bin", "f4.bin", "f5.bin"], read.ReadSave(Save3).Files.Select(file => file.Name));
        Assert.Equal(7974 + 2 + 2 + 3, read.FreeKb);
        Assert.True(read.Check.Ok);
        Assert.Throws<DirectoryNotFoundException>(() => read.List(Save2));
    }

    [Fact]
    public void AFileInTheRootReads()
    {
        // The second save's folder entry made a file, of its two clusters.
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Delete($"{Save2}/{LongName}");
        var entry = card.Find(Save2);
        card.SetMode(entry, 0x8417);
        card.SetLength(entry, 2000);
        var read = McImage.Open(card.Image);

        Assert.True(read.Check.Ok);
        Assert.Equal(new McEntry(Save2, false, 0x8417, 2000, CardFixtureBuilder.TheSaves[1].Created, CardFixtureBuilder.TheSaves[1].Modified), read.List("")[1]);
        var all = read.ReadAll();
        Assert.Equal([Save1, Save3], all.Folders.Select(save => save.Folder));
        var file = Assert.Single(all.RootFiles);
        Assert.Equal(Save2, file.Name);
        Assert.Equal(2000, file.Data.Length);
        Assert.Equal((byte)'.', file.Data[64]);
        Assert.Equal(file.Data, read.ReadFile(Save2));
    }

    /// <summary>A folder in a save, as homebrew has them: no backup of the save may leave it out.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFolderInASaveReadsWithIt(bool ecc)
    {
        var data = Enumerable.Range(0, 1500).Select(k => (byte)(k * 3)).ToArray();
        var card = new CardEditor(ecc ? CardFixtureBuilder.Saves : CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        card.AddFolder(Save3, "SUB", "nested.bin", data);
        var read = McImage.Open(card.Image);

        Assert.Equal(Whole, read.Check);
        Assert.Equal(7974 - 4, read.FreeKb); // the folder's two clusters of entries and the file's two
        var plain = CardFixtureBuilder.TheSaves[2];
        var nested = new SaveContent("SUB", 0x8427, plain.Created, plain.Modified, [new SaveFile("nested.bin", data, 0x8417, plain.Created, plain.Modified)]);
        Assert.Equal(new McEntry("SUB", true, 0x8427, 0, plain.Created, plain.Modified), read.List(Save3)[^1]);
        Assert.Equal([new McEntry("nested.bin", false, 0x8417, 1500, plain.Created, plain.Modified)], read.List($"{Save3}/SUB"));
        Assert.Equal(data, read.ReadFile($"{Save3}/SUB/nested.bin"));
        Assert.Throws<FileNotFoundException>(() => read.ReadFile($"{Save3}/nested.bin"));
        Assert.Throws<DirectoryNotFoundException>(() => read.List($"{Save3}/OTHER"));
        Assert.Throws<DirectoryNotFoundException>(() => read.List($"{Save3}/SUB/nested.bin"));

        var save = read.ReadSave(Save3);
        AssertSame(plain with { Folders = [nested] }, save);
        AssertSame(plain with { Folders = [nested] }, read.ReadAll().Folders[2]);
        AssertSame(nested, read.ReadSave($"{Save3}/SUB"));
        Assert.Empty(read.ReadSave(Save1).Folders);
        Assert.Equal(10_000 + 1500, save.Bytes);
        Assert.Equal((plain with { Folders = [nested] }).ContentHash, save.ContentHash);
        Assert.NotEqual(plain.ContentHash, save.ContentHash);

        // A byte of the nested file changed: another save.
        data[1499] ^= 1;
        var other = new CardEditor(CardFixtureBuilder.Saves);
        other.AddFolder(Save3, "SUB", "nested.bin", data);
        Assert.NotEqual(save.ContentHash, McImage.Open(other.Image).ReadSave(Save3).ContentHash);
    }

    /// <summary>
    /// Folders in folders past any card's, as a damaged one could have: they list as far as they are read, also where the
    /// deepest hold nothing to miss.
    /// </summary>
    [Theory]
    [InlineData(62, null)]
    [InlineData(63, "A folder doesn't read whole.")]
    [InlineData(100, "A folder doesn't read whole.")]
    public void FoldersInFoldersEnd(int levels, string? problem)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var path = Save3;
        for (var i = 0; i < levels; i++)
        {
            card.AddFolder(path, "D", "f", []);
            path += "/D";
        }

        var read = McImage.Open(card.Image);
        Assert.Equal(Whole with { Ok = problem is null, Problem = problem }, read.Check);
        Assert.Equal(["f", "D"], read.List($"{Save3}/D/D").Select(entry => entry.Name));
        if (problem is null)
        {
            Assert.Equal(10_000, read.ReadSave(Save3).Bytes);
            return;
        }

        Assert.Throws<McFormatException>(() => read.ReadSave(Save3));
        AssertSame(CardFixtureBuilder.TheSaves[0], read.ReadSave(Save1));
        Assert.NotEmpty(ReadWhatReads(read));
    }

    /// <summary>A save isn't read without the files its folder doesn't show.</summary>
    [Theory]
    [InlineData(Damage.CutShort, Save3)]
    [InlineData(Damage.NoDotEntries, Save2)]
    public void AFolderThatDoesntReadWholeIsntASave(Damage kind, string folder)
    {
        var read = McImage.Open(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, kind));
        Assert.Throws<McFormatException>(() => read.ReadSave(folder));
        Assert.Throws<McFormatException>(() => read.ReadAll());

        // More entries than its clusters hold, and an entry that isn't one.
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.SetLength(card.Find(Save3), 9);
        Assert.Throws<McFormatException>(() => McImage.Open(card.Image).ReadSave(Save3));
        card.SetLength(card.Find(Save3), 8);
        Assert.Throws<McFormatException>(() => McImage.Open(card.Image).ReadSave(Save3));
        Assert.Equal("A folder has an entry that isn't one.", McImage.Open(card.Image).Check.Problem);
        Assert.Equal(5, McImage.Open(card.Image).List(Save3).Count);
    }

    /// <summary>A save's folder in itself or in another, or the root in one: it lists as empty there, and the check fails.</summary>
    [Theory]
    [InlineData(Save1)]
    [InlineData(Save3)]
    [InlineData(null)]
    public void AFolderInsideAnotherThatIsItselfIsOnlyRead(string? holds)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var entry = card.Find($"{Save1}/list.ico");
        var (first, length) = holds is null ? (0u, 5u) : (card.Find(holds).First, card.Find(holds).Length);
        card.SetMode(entry, 0x8427);
        card.SetLength(entry, length);
        var field = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(field, first);
        card.Write(entry.Cluster, entry.Offset + 16, field);
        var read = McImage.Open(card.Image);

        Assert.False(read.Check.Ok);
        Assert.Empty(read.List($"{Save1}/list.ico"));
        Assert.Throws<McFormatException>(() => read.ReadSave(Save1));
        AssertSame(CardFixtureBuilder.TheSaves[2], read.ReadSave(Save3));
        Assert.NotEmpty(ReadWhatReads(read));
    }

    /// <summary>
    /// A folder in one of FreeMcBoot's that is itself, or another of FreeMcBoot's: no multi-install has one, as only the
    /// folders in the root can be the same. It lists as empty, so the card is only read.
    /// </summary>
    [Theory]
    [InlineData("SYS-CONF")]
    [InlineData("BOOT")]
    public void AFolderInFreeMcBootsThatIsAnotherOfItsIsOnlyRead(string target)
    {
        var card = Renamed("SYS-CONF", "BOOT");
        var (cluster, offset, _, _) = card.Find("SYS-CONF/list.ico");
        card.Delete("SYS-CONF/list.ico");
        var of = card.Find(target);
        var bytes = card.Read(of.Cluster, of.Offset, 512).ToArray();
        Encoding.Latin1.GetBytes("IN".PadRight(32, '\0')).CopyTo(bytes, 64);
        card.Write(cluster, offset, bytes);
        var read = McImage.Open(card.Image);

        Assert.False(read.Check.Ok);
        Assert.Equal("A folder doesn't read whole.", read.Check.Problem);
        Assert.Empty(read.List("SYS-CONF/IN"));
        Assert.Throws<McFormatException>(() => read.ReadSave("SYS-CONF"));
        Assert.Throws<McFormatException>(() => read.ReadAll());
        AssertSame(CardFixtureBuilder.TheSaves[2], read.ReadSave(Save3));
    }

    /// <summary>
    /// A chain longer than its entry's length, as a cut write leaves one: the sizes don't match their chains, but what there
    /// is reads.
    /// </summary>
    [Theory]
    [InlineData(Save1, 1, null)] // MCMAN leaves a folder so when the card is full as it makes a folder in it
    [InlineData("", 1, null)]
    [InlineData(Save1, 2, "A folder's entries and its clusters don't agree.")]
    [InlineData("", 2, "A folder's entries and its clusters don't agree.")]
    [InlineData($"{Save1}/list.ico", 1, "A file's size and its clusters don't agree.")]
    [InlineData($"{Save1}/list.ico", 2, "A file's size and its clusters don't agree.")]
    [InlineData($"{Save2}/empty.dat", 1, "A file's size and its clusters don't agree.")]
    public void AChainLongerThanItsEntryNeeds(string path, int more, string? problem)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var entry = path.Length == 0 ? default : card.Find(path);
        for (var i = 0; i < more; i++)
        {
            card.SetFat(200 + i, i == more - 1 ? 0xFFFFFFFF : 0x80000000 | (uint)(201 + i));
        }

        if (entry.First == 0xFFFFFFFF)
        {
            card.Write(entry.Cluster, entry.Offset + 16, [200, 0, 0, 0]);
        }
        else
        {
            card.SetFat((int)card.Chain(entry.First)[^1], 0x80000000 | 200);
        }

        var read = McImage.Open(card.Image);
        Assert.Equal(Whole with { Ok = problem is null, Problem = problem }, read.Check);
        Assert.Equal(7974 - more, read.FreeKb);
        Assert.All(CardFixtureBuilder.TheSaves, save => AssertSame(save, read.ReadSave(save.Folder)));
    }

    [Theory]
    [InlineData(0x80000000 | 8150)] // past the clusters files use
    [InlineData(0xFFFFFFFD)] // a bad cluster
    [InlineData(0x7FFFFFFF)] // itself free
    [InlineData(0x80000000 | 300)] // on to a free one
    public void AChainThatDoesntEndIsOnlyRead(uint value)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.SetFat((int)card.Find($"{Save1}/data.bin").First, value);
        var read = McImage.Open(card.Image);

        Assert.False(read.Check.Ok);
        Assert.Equal(1025, read.List(Save1)[1].Size);
        Assert.Throws<McFormatException>(() => read.ReadFile($"{Save1}/data.bin"));
        Assert.Equal(CardFixtureBuilder.TheSaves[0].Files[0].Data, read.ReadFile($"{Save1}/list.ico"));
    }

    /// <summary>A bad block's clusters are marked so in the FAT; MCMAN then counts room to as many good clusters.</summary>
    [Fact]
    public void ABadBlockListIsKept()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Write(0, 208, [20, 0, 0, 0]);
        Assert.Equal("The bad-block list isn't kept.", McImage.Open(card.Image).Check.Problem); // its clusters are free to take

        for (var cluster = 20 * 8; cluster < 21 * 8; cluster++)
        {
            card.SetFat(cluster - card.AllocOffset, 0xFFFFFFFD);
        }

        var read = McImage.Open(card.Image);
        Assert.Equal(Whole, read.Check);
        Assert.Equal(8000, read.TotalKb);
        Assert.Equal(7974, read.FreeKb);

        // Clusters marked bad in a block that isn't listed.
        card.SetFat(200, 0xFFFFFFFD);
        Assert.Equal("The free clusters don't add up.", McImage.Open(card.Image).Check.Problem);
        card.SetFat(200, 0x7FFFFFFF);

        // A file in a bad block: the first save's list.ico is cluster 45, in block 5.
        card.Write(0, 212, [5, 0, 0, 0]);
        Assert.Equal("The bad-block list isn't kept.", McImage.Open(card.Image).Check.Problem);
    }

    // The two backup blocks, and the first cluster that lists where the FAT lies: without it no chain is known.
    [Theory]
    [InlineData(64, 3)]
    [InlineData(68, 3)]
    [InlineData(80, 0)]
    public void APlaceOffTheCardIsOnlyRead(int field, int saves)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Write(0, field, [0x7F, 0x7F, 0x7F, 0x7F]);
        var read = McImage.Open(card.Image);

        Assert.False(read.Check.Ok);
        Assert.Equal(saves, read.List("").Count);
        Assert.Equal(saves == 0, ReadWhatReads(read).Count == 0);
    }

    /// <summary>A time that isn't one reads as the start of the times the PS2 keeps.</summary>
    [Fact]
    public void ATimeThatIsntOneReads()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        var entry = card.Find(Save1);
        card.Write(entry.Cluster, entry.Offset + 8, new byte[8]);
        card.Write(entry.Cluster, entry.Offset + 24, [0, 0, 0, 12, 30, 2, 0xEA, 0x07]); // 30 February 2026
        var read = McImage.Open(card.Image).List("")[0];

        Assert.Equal(BayWire.PathEpoch, read.Created);
        Assert.Equal(BayWire.PathEpoch, read.Modified);
    }

    [Fact]
    public void ContentHashGoesByTheFilesAlone()
    {
        var save = CardFixtureBuilder.Save("A", "Loadout test 27", ("b", 3), ("a", 2));

        // "a", 0, its size and bytes, then "b" the same way.
        var expected = Convert.ToHexStringLower(SHA256.HashData(
            [(byte)'a', 0, 2, 0, 0, 0, 0, 0, 0, 0, 2, 9, (byte)'b', 0, 3, 0, 0, 0, 0, 0, 0, 0, 1, 8, 15]));
        Assert.Equal(expected, save.ContentHash);
        Assert.Equal(5, save.Bytes);
        Assert.Equal(expected, (save with { Folder = "B", Mode = 0, Created = default, Files = [.. save.Files.Reverse()] }).ContentHash);
        Assert.NotEqual(expected, (save with { Files = [save.Files[0]] }).ContentHash);

        // A folder's files go by their paths: "a", "a/b", and a folder with nothing in it as "c/".
        var folder = save with { Folder = "a", Files = [save.Files[0]] };
        var nested = save with { Files = [save.Files[1]], Folders = [new SaveContent("c", 0, default, default, []), folder] };
        expected = Convert.ToHexStringLower(SHA256.HashData(
            [(byte)'a', 0, 2, 0, 0, 0, 0, 0, 0, 0, 2, 9, .. "a/b"u8, 0, 3, 0, 0, 0, 0, 0, 0, 0, 1, 8, 15, .. "c/"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal(expected, nested.ContentHash);
        Assert.Equal(5, nested.Bytes);
    }

    [LocalCardFixturesFact]
    public void ReadsEveryLocalCard()
    {
        foreach (var (path, says) in LocalCardFixturesFactAttribute.Found.Value)
        {
            var card = McImage.Open(File.ReadAllBytes(path));
            var check = card.Check is { Ok: true, MultiInstall: true } ? "multi-install" : card.Check.Ok ? "ok" : "only read";
            Assert.True(says == check, $"{path}: SOURCE.txt says {says}, the check {check} ({card.Check.Problem}).");
            foreach (var folder in card.List("").Where(entry => entry.IsFolder))
            {
                Assert.Equal(card.List(folder.Name).Sum(file => file.Size), card.ReadSave(folder.Name).Files.Sum(file => (long)file.Data.Length));
            }
        }
    }

    private static CardEditor Renamed(string first, string second)
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Rename(Save1, first);
        card.Rename(Save2, second);
        return card;
    }

    // Every file of the card that reads, by its path; one that doesn't throws McFormatException and nothing else.
    private static Dictionary<string, byte[]> ReadWhatReads(McImage card)
    {
        var read = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var folders = new Queue<string>([""]);
        while (folders.TryDequeue(out var folder))
        {
            foreach (var entry in card.List(folder))
            {
                var path = folder.Length == 0 ? entry.Name : $"{folder}/{entry.Name}";
                if (entry.IsFolder)
                {
                    folders.Enqueue(path);
                    continue;
                }

                try
                {
                    read[path] = card.ReadFile(path);
                }
                catch (McFormatException)
                {
                }
            }
        }

        return read;
    }

    private static void AssertSame(SaveContent expected, SaveContent actual)
    {
        Assert.Equal(expected with { Files = [], Folders = [] }, actual with { Files = [], Folders = [] });
        Assert.Equal(expected.Files.Select(file => file with { Data = [] }), actual.Files.Select(file => file with { Data = [] }));
        Assert.All(expected.Files.Zip(actual.Files), pair => Assert.Equal(pair.First.Data, pair.Second.Data));
        Assert.Equal(expected.Folders.Count, actual.Folders.Count);
        Assert.All(expected.Folders.Zip(actual.Folders), pair => AssertSame(pair.First, pair.Second));
    }

    // H-M3: many small saves that name one big chain, which no card holds, are listed without reading it for each.
    [Fact]
    public void ACardWhoseSavesNameOneChainAgainAndAgainIsReadOnlySoFar()
    {
        const int Big = 4 << 20;
        const int Saves = 100;
        SaveContent Named(string name, int bytes) => CardFixtureBuilder.Save(name, name, ("data.bin", bytes));
        var image = McChange.Apply(
            VmcImage.Create(64, new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero)),
            [new WriteSave(Named("BIG", Big)), .. Enumerable.Range(0, Saves).Select(at => new WriteSave(Named("S" + at, 1)))]).Image;
        var card = new CardEditor(image);
        var chain = card.Find("BIG/data.bin").First;
        Span<byte> first = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(first, chain);
        for (var at = 0; at < Saves; at++)
        {
            var file = card.Find("S" + at + "/data.bin");
            card.SetLength(file, Big);
            card.Write(file.Cluster, file.Offset + 16, first);
        }

        var read = CardImage.Read(card.Image, CardKind.Pcsx2File, null);

        Assert.Equal(Saves + 1, read.Saves.Count);
        Assert.NotNull(read.Saves[0].ContentHash);
        Assert.InRange(read.Saves.Count(row => row.ContentHash is not null), 1, 64);
        Assert.All(read.Saves.Where(row => row.ContentHash is null), row => Assert.Equal("The saves on the card say they hold more than a card can.", row.Problem));
    }
}
