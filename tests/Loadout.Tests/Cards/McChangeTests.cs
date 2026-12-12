using System.Buffers.Binary;
using System.Text;
using Loadout.Vmc;

namespace Loadout.Cards;

public sealed class McChangeTests
{
    private const string Save1 = CardFixtureBuilder.Save1;
    private const string Save2 = CardFixtureBuilder.Save2;
    private const string Save3 = CardFixtureBuilder.Save3;
    private const string LongName = CardFixtureBuilder.LongName;

    // The cards the tests run on: MCMAN's 8 MB card as PCSX2 keeps it (with ECC), the same as OPL keeps a card (without), and a
    // 64 MB card with ECC.
    private const string Ecc8 = "8 MB";
    private const string Plain8 = "8 MB without ECC";
    private const string Ecc64 = "64 MB";

    // The first cluster that files use on 8 MB, and where MCMAN's backup blocks start.
    private const int AllocOffset = 41;
    private const int BackupBlocks = 1022 * 8;

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 7, 30, 15, TimeSpan.Zero);

    private static readonly McCheckResult Whole = new(Ok: true, Problem: null, MultiInstall: false, CutWrite: false);

    private static readonly IReadOnlyList<SaveContent> TheSaves = CardFixtureBuilder.TheSaves;

    // A megabyte of a pattern, which the big saves' files share.
    private static readonly byte[] Megabyte = [.. Enumerable.Range(0, 1024 * 1024).Select(k => (byte)(k * 13))];

    private static readonly Lazy<byte[]> Empty64 = new(() => CardFixtureBuilder.WithEcc(VmcImage.Create(64, Now)));
    private static readonly Lazy<byte[]> Saves64 = new(() => McChange.Apply(Empty64.Value, Writes(TheSaves)).Image);

    public static TheoryData<string> Cards => new() { Ecc8, Plain8, Ecc64 };

    public static TheoryData<string> EccCards => new() { Ecc8, Ecc64 };

    [Theory]
    [MemberData(nameof(Cards))]
    public void WriteSaveReadsBackTheSame(string kind)
    {
        var card = SavesCard(kind);
        var save = Fourth();
        var result = McChange.Apply(card, [new WriteSave(save)]);
        var read = McImage.Open(result.Image);

        Assert.Equal(Whole, read.Check);
        AssertSame(save, read.ReadSave(save.Folder));
        Assert.Equal([Save1, Save2, Save3, save.Folder], read.List("").Select(entry => entry.Name));
        Assert.All(TheSaves, written => AssertSame(written, read.ReadSave(written.Folder)));

        // Its folder's 4 clusters of entries and its files' 8; the root's fourth save has room in its last cluster.
        Assert.Equal(McImage.Open(card).FreeKb - 12, read.FreeKb);

        // On an empty card, whose root takes a cluster for it.
        var empty = McImage.Open(McChange.Apply(EmptyCard(kind), [new WriteSave(save)]).Image);
        Assert.Equal(Whole, empty.Check);
        AssertSame(save, empty.ReadSave(save.Folder));
        Assert.Equal(McImage.Open(EmptyCard(kind)).FreeKb - 13, empty.FreeKb);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void UntouchedEntriesStayByteForByte(string kind)
    {
        var card = SavesCard(kind);
        var save = Fourth();
        var result = McChange.Apply(card, [new DeleteSave(Save2), new WriteSave(save)]).Image;
        var (before, after) = (new CardEditor(card), new CardEditor(result));

        // The clusters of the change: the deleted save's, the written one's (which took its slot in the root's second
        // cluster), and the FAT's.
        var changed = new HashSet<int>([.. ClustersOf(card, Save2), .. ClustersOf(result, save.Folder), before.AllocOffset + (int)before.Chain(0)[1]]);
        var stride = Stride(card) * 2;
        var differ = Enumerable.Range(0, card.Length / stride)
            .Where(cluster => cluster is < 8 || cluster >= before.AllocOffset)
            .Where(cluster => !changed.Contains(cluster) && !card.AsSpan(cluster * stride, stride).SequenceEqual(result.AsSpan(cluster * stride, stride)));
        Assert.Empty(differ);
        var clusters = BinaryPrimitives.ReadInt32LittleEndian(before.Read(0, 56, 4));
        Assert.DoesNotContain(Enumerable.Range(0, clusters), index => !changed.Contains(before.AllocOffset + index) && before.Fat(index) != after.Fat(index));
        Assert.True(changed.Count > 10);
    }

    [Fact]
    public void WritesAsMcmanDoes()
    {
        var result = McChange.Apply(CardFixtureBuilder.Empty, Writes(TheSaves)).Image;

        AssertWrittenAsMcman(CardFixtureBuilder.Saves, result, sameFormat: true);
        Assert.True(CardFixtureBuilder.Empty.AsSpan(0, 528).SequenceEqual(result.AsSpan(0, 528))); // the superblock's page, and its ECC
    }

    [Fact]
    public void FreeRoomAsThePs2CountsIt()
    {
        Assert.Equal(8000, McImage.Open(CardFixtureBuilder.Empty).FreeKb);

        // What CARD_INFO gave for the two cards: the saves' 5, 5 and 14 clusters, and the root's two new ones.
        var result = McChange.Apply(CardFixtureBuilder.Empty, Writes(TheSaves)).Image;
        Assert.Equal(7974, McImage.Open(result).FreeKb);
        Assert.Equal(7974, McImage.Open(McChange.Apply(CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty), Writes(TheSaves)).Image).FreeKb);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void DeleteFreesOnlyItsOwnClusters(string kind)
    {
        var card = SavesCard(kind);
        var result = McChange.Apply(card, [new DeleteSave(Save2)]).Image;

        // As MCMAN deletes: its files' entries and its own marked deleted, names and first clusters kept, and their chains'
        // FAT entries with bit 31 cleared, links kept.
        var expected = new CardEditor(card);
        expected.Delete(Save2);
        Assert.True(expected.Image.AsSpan().SequenceEqual(result));
        var read = McImage.Open(result);
        Assert.Equal(Whole, read.Check);
        Assert.Equal(McImage.Open(card).FreeKb + 5, read.FreeKb);
        Assert.Equal([Save1, Save3], read.List("").Select(entry => entry.Name));
    }

    /// <summary>A cluster two entries use, as a FreeMcBoot multi-install's, is freed only when neither does.</summary>
    [Fact]
    public void DeleteNeverFreesAClusterAnotherEntryUses()
    {
        // An ordinary save on a multi-install card: its own clusters only, and the shared ones as they were.
        var multi = CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.MultiInstall);
        var result = McChange.Apply(multi, [new DeleteSave(Save3)]).Image;
        var expected = new CardEditor(multi);
        expected.Delete(Save3);
        Assert.True(expected.Image.AsSpan().SequenceEqual(result));
        Assert.Equal(Whole with { MultiInstall = true }, McImage.Open(result).Check);
        AssertSame(McImage.Open(multi).ReadSave("BAEXEC-SYSTEM"), McImage.Open(result).ReadSave("BAEXEC-SYSTEM"));
        AssertSame(McImage.Open(multi).ReadSave("BIEXEC-SYSTEM"), McImage.Open(result).ReadSave("BIEXEC-SYSTEM"));
    }

    /// <summary>
    /// T9-E: a folder whose clusters, or those of anything in it, another entry also uses, as a FreeMcBoot multi-install's
    /// folders and files share theirs, is never deleted: the shared folder's "." would name a slot the next save takes, and
    /// the other folder would lose what is in it. Nothing changes.
    /// </summary>
    [Fact]
    public void DeletingAFolderThatSharesClustersIsRefused()
    {
        // The two system-update folders that share their entries.
        var multi = CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.MultiInstall);
        var before = (byte[])multi.Clone();
        foreach (var folder in new[] { "BAEXEC-SYSTEM", "BIEXEC-SYSTEM" })
        {
            Assert.Throws<McChangeException>(() => McChange.Apply(multi, [new DeleteSave(folder)]));
            Assert.Throws<McChangeException>(() => McChange.Apply(multi, [new DeleteSave(Save3), new DeleteSave(folder)]));
        }

        Assert.True(before.AsSpan().SequenceEqual(multi));

        // BOOT, with a file it shares with a system-update folder, and a system-update folder that shares a file, as
        // FreeMcBoot's installer writes them.
        var boot = new CardEditor(multi);
        boot.Rename(Save3, "BOOT");
        boot.Share("BIEXEC-SYSTEM/data.bin", "BOOT/f1.bin");
        Assert.Equal(Whole with { MultiInstall = true }, McImage.Open(boot.Image).Check);
        var bootBefore = (byte[])boot.Image.Clone();
        Assert.Throws<McChangeException>(() => McChange.Apply(boot.Image, [new DeleteSave("BOOT")]));
        Assert.True(bootBefore.AsSpan().SequenceEqual(boot.Image));

        var files = new CardEditor(CardFixtureBuilder.Saves);
        files.Rename(Save1, "BIEXEC-SYSTEM");
        files.Rename(Save2, "BCEXEC-SYSTEM");
        files.Share("BIEXEC-SYSTEM/data.bin", $"BCEXEC-SYSTEM/{LongName}");
        Assert.True(McImage.Open(files.Image).Check.MultiInstall);
        Assert.Throws<McChangeException>(() => McChange.Apply(files.Image, [new DeleteSave("BCEXEC-SYSTEM")]));
        Assert.Throws<McChangeException>(() => McChange.Apply(files.Image, [new DeleteSave("BIEXEC-SYSTEM")]));

        // A save beside them still goes, its own clusters only.
        var save = McImage.Open(McChange.Apply(files.Image, [new DeleteSave(Save3)]).Image);
        Assert.True(save.Check.Ok);
        Assert.Equal(McImage.Open(files.Image).FreeKb + 14, save.FreeKb);
        Assert.Equal(TheSaves[0].Files[1].Data, save.ReadFile("BIEXEC-SYSTEM/data.bin"));
        Assert.Equal(TheSaves[0].Files[1].Data, save.ReadFile($"BCEXEC-SYSTEM/{LongName}"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeleteFreesTheChainsOfFoldersInside(bool ecc)
    {
        var nested = Nested();
        var built = McChange.BuildPs2(new CardContents([TheSaves[0], nested], []), Now);
        var image = ecc ? built : CardFixtureBuilder.WithoutEcc(built);
        var result = McChange.Apply(image, [new DeleteSave(nested.Folder)]).Image;
        var read = McImage.Open(result);

        Assert.Equal(Whole, read.Check);
        Assert.Equal([TheSaves[0].Folder], read.List("").Select(entry => entry.Name));
        Assert.Equal(McImage.Open(McChange.BuildPs2(new CardContents([TheSaves[0]], []), Now)).FreeKb, read.FreeKb);

        // Every entry in it, at every level, is marked deleted, as MCMAN deletes a folder's files first.
        var (before, after) = (new CardEditor(image), new CardEditor(result));
        foreach (var path in new[] { "f1.bin", "A", "A/g.bin", "A/B", "A/B/deep.bin", "C" })
        {
            var entry = before.Find($"{nested.Folder}/{path}");
            Assert.Equal(before.Mode(entry) & 0x7FFF, after.Mode(entry));
        }

        // Alone on its card: the root keeps the cluster its entry took, as MCMAN's folders never shrink.
        var alone = McChange.BuildPs2(new CardContents([nested], []), Now);
        Assert.Equal(8000 - 1, McImage.Open(McChange.Apply(alone, [new DeleteSave(nested.Folder)]).Image).FreeKb);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void ReplaceIsDeleteThenWrite(string kind)
    {
        var card = SavesCard(kind);
        var replacement = CardFixtureBuilder.Save(Save2, "Loadout test 2b", ("new.bin", 5000));
        var read = McImage.Open(McChange.Apply(card, [new DeleteSave(Save2), new WriteSave(replacement)]).Image);

        Assert.Equal(Whole, read.Check);
        Assert.Equal([Save1, Save2, Save3], read.List("").Select(entry => entry.Name)); // in the slot it had
        AssertSame(replacement, read.ReadSave(Save2));
        Assert.Equal(McImage.Open(card).FreeKb + 5 - 7, read.FreeKb);

        // Without the delete, the folder is there already.
        Assert.Throws<McChangeException>(() => McChange.Apply(card, [new WriteSave(replacement)]));
        Assert.Throws<McChangeException>(() => McChange.Apply(card, [new DeleteSave(Save2), new WriteSave(replacement), new WriteSave(replacement)]));
    }

    /// <summary>A deleted slot of the root is taken before it grows; its length and clusters never shrink.</summary>
    [Theory]
    [MemberData(nameof(Cards))]
    public void ADeletedSlotIsTakenBeforeTheRootGrows(string kind)
    {
        var card = SavesCard(kind);
        var save = Fourth();
        var result = McChange.Apply(card, [new DeleteSave(Save1), new DeleteSave(Save3), new WriteSave(save)]).Image;
        var (read, after) = (McImage.Open(result), new CardEditor(result));

        Assert.Equal(Whole, read.Check);
        Assert.Equal([save.Folder, Save2], read.List("").Select(entry => entry.Name));
        Assert.Equal(5u, BinaryPrimitives.ReadUInt32LittleEndian(after.Read(after.AllocOffset, 4, 4)));
        Assert.Equal([0u, 1u, 12u], after.Chain(0));
        Assert.Equal(McImage.Open(card).FreeKb + 5 + 14 - 12, read.FreeKb);
    }

    /// <summary>MCMAN leaves a folder one cluster longer than its entries need at times: a new slot takes it first.</summary>
    [Fact]
    public void TheRootsSpareClusterIsTakenFirst()
    {
        var card = new CardEditor(CardFixtureBuilder.Empty);
        card.SetFat(0, 0x80000000 | 1);
        card.SetFat(1, 0xFFFFFFFF);
        Assert.Equal(Whole, McImage.Open(card.Image).Check);
        Assert.Equal(7999, McImage.Open(card.Image).FreeKb);

        var result = McChange.Apply(card.Image, [new WriteSave(TheSaves[0])]).Image;
        var after = new CardEditor(result);
        Assert.Equal(7999 - 5, McImage.Open(result).FreeKb); // its own 5 clusters, none for its slot
        Assert.Equal((card.AllocOffset + 1, 0), (after.Find(Save1).Cluster, after.Find(Save1).Offset));
        Assert.Equal(2u, after.Find(Save1).First);
        Assert.Equal([0u, 1u], after.Chain(0));
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void DoesntFitRefusesAndChangesNothing(string kind)
    {
        var card = SavesCard(kind);
        var copy = (byte[])card.Clone();
        var free = McImage.Open(card).FreeKb;

        // The root has room for a fourth entry in its last cluster: a save takes only its own.
        Assert.Throws<McChangeException>(() => McChange.Apply(card, [new WriteSave(Big("BASLUS-99906LOADOUT6", free + 1))]));
        Assert.True(copy.AsSpan().SequenceEqual(card));

        // Also when an op before it was made, on the working copy.
        Assert.Throws<McChangeException>(() => McChange.Apply(card, [new DeleteSave(Save1), new WriteSave(Big("BASLUS-99906LOADOUT6", free + 5 + 1))]));
        Assert.True(copy.AsSpan().SequenceEqual(card));

        var fits = McImage.Open(McChange.Apply(card, [new DeleteSave(Save1), new WriteSave(Big("BASLUS-99906LOADOUT6", free + 5))]).Image);
        Assert.Equal(0, fits.FreeKb);
        Assert.True(fits.Check.Ok);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void TakesNoClusterPastMcmansLimit(string kind)
    {
        var card = EmptyCard(kind);
        var before = new CardEditor(card);
        var limit = BinaryPrimitives.ReadInt32LittleEndian(before.Read(0, 368, 4));
        var clusters = BinaryPrimitives.ReadInt32LittleEndian(before.Read(0, 56, 4));
        Assert.Equal(kind == Ecc64 ? 65001 : 8001, limit);

        // The root takes one cluster for the save's entry.
        var result = McChange.Apply(card, [new WriteSave(Big("BASLUS-99907LOADOUT7", McImage.Open(card).FreeKb - 1))]).Image;
        var after = new CardEditor(result);
        Assert.Equal(0, McImage.Open(result).FreeKb);
        Assert.DoesNotContain(Enumerable.Range(0, limit), index => (after.Fat(index) & 0x80000000) == 0);
        Assert.DoesNotContain(Enumerable.Range(limit, clusters - limit), index => after.Fat(index) != before.Fat(index));
        Assert.Throws<McChangeException>(() => McChange.Apply(result, [new WriteSave(new SaveContent("BASLUS-99908LOADOUT8", 0x8427, default, default, []))]));
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void RefusesASaveWithAFolderInside(string kind)
    {
        var save = TheSaves[2] with { Folders = [CardFixtureBuilder.Save("SUB", "Loadout test 9", ("x.bin", 10))] };
        Assert.Throws<McChangeException>(() => McChange.Apply(EmptyCard(kind), [new WriteSave(save)]));
    }

    [Theory]
    [MemberData(nameof(McImageTests.Damages), MemberType = typeof(McImageTests))]
    public void RefusesACardThatFailsItsCheck(Damage kind, bool ecc)
    {
        var image = CardFixtureBuilder.Damaged(ecc ? CardFixtureBuilder.Saves : CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves), kind);
        var copy = (byte[])image.Clone();

        Assert.Throws<McChangeException>(() => McChange.Apply(image, [new WriteSave(Fourth())]));
        Assert.Throws<McChangeException>(() => McChange.Apply(image, [new DeleteSave(Save3)]));
        Assert.Throws<McChangeException>(() => McChange.Apply(image, []));
        Assert.True(copy.AsSpan().SequenceEqual(image));
    }

    [Fact]
    public void DeletingWhatIsntASaveIsRefused()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Delete($"{Save2}/{LongName}");
        card.SetMode(card.Find(Save2), 0x8417); // a file in the root, of its folder's two clusters
        card.SetLength(card.Find(Save2), 2000);

        Assert.True(McImage.Open(card.Image).Check.Ok);
        Assert.Throws<McChangeException>(() => McChange.Apply(card.Image, [new DeleteSave(Save2)]));
        Assert.Throws<McChangeException>(() => McChange.Apply(card.Image, [new DeleteSave("BASLUS-00000")]));
        Assert.Throws<McChangeException>(() => McChange.Apply(card.Image, [new DeleteSave(Save1), new DeleteSave(Save1)]));
        Assert.Throws<McChangeException>(() => McChange.Apply(card.Image, [new WriteSave(TheSaves[1])])); // a file of that name is there
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void FormatGivesAnEmptyCardOfTheSameSize(string kind)
    {
        var card = SavesCard(kind);
        var formatted = McChange.Format(card, Now);
        var read = McImage.Open(formatted);

        Assert.Equal(card.Length, formatted.Length);
        Assert.Equal(kind != Plain8, read.HasEcc);
        Assert.Equal(Whole, read.Check);
        Assert.Empty(read.List(""));
        var empty = kind switch { Ecc8 => CardFixtureBuilder.Empty, Plain8 => VmcImage.Create(8, Now), _ => VmcImage.Create(64, Now) };
        Assert.Equal(McImage.Open(empty).FreeKb, read.FreeKb);
        Assert.Equal(McImage.Open(empty).TotalKb, read.TotalKb);

        // The root's times are the format's.
        var editor = new CardEditor(formatted);
        var root = editor.Read(editor.AllocOffset, 0, 512);
        Assert.Equal(Now.UtcDateTime, McLayout.ReadTime(root[8..]));
        Assert.Equal(Now.UtcDateTime, McLayout.ReadTime(root[24..]));

        // Page 1 as it was (PCSX2's checksum is there in a .ps2), every other page as VmcImage makes it, with ECC when the
        // card has it: an erased page's spare bytes erased too.
        var stride = Stride(card);
        Assert.True(card.AsSpan(stride, stride).SequenceEqual(formatted.AsSpan(stride, stride)));
        var plain = read.HasEcc ? CardFixtureBuilder.WithoutEcc(formatted) : formatted;
        var vmc = VmcImage.Create(read.Megabytes, Now);
        Assert.True(plain.AsSpan(0, 512).SequenceEqual(vmc.AsSpan(0, 512)));
        Assert.True(plain.AsSpan(1024).SequenceEqual(vmc.AsSpan(1024)));
        if (read.HasEcc)
        {
            Assert.DoesNotContain(PagesWithoutTheirEcc(formatted), page => page != 1);
            Assert.True(formatted.AsSpan(528 * 2).SequenceEqual(CardFixtureBuilder.WithEcc(vmc).AsSpan(528 * 2)));
        }
    }

    [Fact]
    public void FormatTakesAnyCardOfACardsSize()
    {
        // One that doesn't read, whose size is a card's, is formatted all the same.
        foreach (var damage in new[] { Damage.BadSuperblock, Damage.CutShort, Damage.ChainLoops })
        {
            var read = McImage.Open(McChange.Format(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, damage), Now));
            Assert.Equal(Whole, read.Check);
            Assert.Equal(8000, read.FreeKb);
        }

        Assert.Throws<McFormatException>(() => McChange.Format(new byte[1000], Now));
    }

    [Theory]
    [MemberData(nameof(EccCards))]
    public void EccIsRecomputedForChangedPages(string kind)
    {
        var card = SavesCard(kind);
        var result = McChange.Apply(card, [new DeleteSave(Save2), new WriteSave(Fourth())]).Image;
        var changed = ChangedPages(card, result);

        // Every page Apply wrote holds MCMAN's ECC; every other keeps its own spare bytes, an erased page's 0xFF, and
        // page 1's as PCSX2 left them.
        Assert.InRange(changed.Count, 20, 40);
        Assert.Empty(changed.Intersect(PagesWithoutTheirEcc(result)));
        Assert.DoesNotContain(1, changed);
        Assert.DoesNotContain(0, changed);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void ChangedRangesCoverEveryChangedByte(string kind)
    {
        var card = SavesCard(kind);
        var result = McChange.Apply(card, [new DeleteSave(Save2), new WriteSave(Fourth()), new DeleteSave(Save3)]);
        var stride = Stride(card);
        var patched = (byte[])card.Clone();
        var end = -1L;
        foreach (var (offset, length) in result.ChangedRanges)
        {
            // Whole pages, in order, apart: neighbours are one range.
            Assert.Equal(0, offset % stride);
            Assert.Equal(0, length % stride);
            Assert.True(length > 0 && offset > end && offset >= 2 * stride);
            result.Image.AsSpan((int)offset, length).CopyTo(patched.AsSpan((int)offset));
            end = offset + length;
        }

        Assert.True(patched.AsSpan().SequenceEqual(result.Image));
        Assert.Equal(ChangedPages(card, result.Image).Count, result.ChangedRanges.Sum(range => range.Length) / stride);
        Assert.Empty(McChange.Apply(card, []).ChangedRanges);
    }

    [Fact]
    public void BuildPs2HoldsEveryFolderAndRootFile()
    {
        var created = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var rootFile = new SaveFile("ROOT.DAT", [.. Megabyte.Take(1500)], 0x8497, created, created.AddDays(1));
        var image = McChange.BuildPs2(new CardContents(TheSaves, [rootFile]), Now);
        var read = McImage.Open(image);

        Assert.Equal(8, read.Megabytes);
        Assert.True(read.HasEcc);
        Assert.Equal(Whole, read.Check);
        var all = read.ReadAll();
        Assert.Equal(TheSaves.Count, all.Folders.Count);
        Assert.All(TheSaves.Zip(all.Folders), pair => AssertSame(pair.First, pair.Second));
        var file = Assert.Single(all.RootFiles);
        Assert.Equal(rootFile with { Data = [] }, file with { Data = [] });
        Assert.Equal(rootFile.Data, file.Data);
        Assert.Equal(7974 - 2, read.FreeKb);

        // Page 1 as PCSX2's empty card has it, the root's times the build's, and every other page erased or with its ECC.
        Assert.True(CardFixtureBuilder.Empty.AsSpan(528, 528).SequenceEqual(image.AsSpan(528, 528)));
        Assert.Equal(Now.UtcDateTime, McLayout.ReadTime(new CardEditor(image).Read(AllocOffset, 8, 8)));
        Assert.Empty(PagesWithoutTheirEcc(image));

        // The saves' clusters as MCMAN made them.
        AssertWrittenAsMcman(CardFixtureBuilder.Saves, McChange.BuildPs2(new CardContents(TheSaves, []), Now), sameFormat: false);
    }

    [Fact]
    public void BuildPs2HoldsFoldersInsideSaves()
    {
        var save = Nested();
        var image = McChange.BuildPs2(new CardContents([TheSaves[1], save], []), Now);
        var read = McImage.Open(image);

        Assert.Equal(Whole, read.Check);
        AssertSame(save, read.ReadSave(save.Folder));
        Assert.Equal(save.ContentHash, read.ReadSave(save.Folder).ContentHash);
        Assert.Equal(8000 - 5 - 15 - 1, read.FreeKb); // the second save's 5 clusters, the nested one's 15, the root's one more

        // "." names the parent's first cluster and this folder's slot in it, ".." is the parent's "."; their times are the
        // folder's creation and the parent's.
        var card = new CardEditor(image);
        var (s, a, b) = (card.Find(save.Folder), card.Find($"{save.Folder}/A"), card.Find($"{save.Folder}/A/B"));
        var root = Dot(card, 0, 0);
        Assert.Equal((0u, 0u), (root.Cluster, root.Slot));
        AssertDots(card, s, 0, SlotIn(card, 0, s), root, save.Created);
        AssertDots(card, a, s.First, SlotIn(card, s.First, a), Dot(card, s.First, 0), save.Folders[0].Created);
        AssertDots(card, b, a.First, SlotIn(card, a.First, b), Dot(card, a.First, 0), save.Folders[0].Folders[0].Created);
    }

    [Theory]
    [InlineData(7999, 8)]
    [InlineData(8000, 16)]
    [InlineData(9 * 1024, 16)]
    [InlineData(16000, 32)]
    [InlineData(64999, 64)]
    public void BuildPs2GrowsWhenItDoesntFit8(int clusters, int megabytes)
    {
        var save = Big("BASLUS-99909LOADOUT9", clusters);
        var read = McImage.Open(McChange.BuildPs2(new CardContents([save], []), Now));

        Assert.Equal(megabytes, read.Megabytes);
        Assert.True(read.HasEcc);
        Assert.Equal(Whole, read.Check);
        Assert.Equal(read.TotalKb - clusters - 1, read.FreeKb);
        AssertSame(save, read.ReadSave(save.Folder));
    }

    [Fact]
    public void BuildPs2RefusesWhatNoCardHolds()
    {
        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([Big("BASLUS-99909LOADOUT9", 65000)], []), Now));
    }

    // Names the card's format holds, as they are: ending in a dot or a space (GTA III's), Shift-JIS bytes, a colon.
    [Theory]
    [InlineData("GTA3SAVE.")]
    [InlineData("SAVE ")]
    [InlineData("\u0082\u00A0\u0083\u005C\u0083\u007C")]
    [InlineData("A:B")]
    [InlineData("\u00FF")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ01234")]
    public void WritesEveryNameTheCardHolds(string name)
    {
        var save = CardFixtureBuilder.Save(name, "Loadout test 27", (name, 100), ("data.bin", 10));
        var read = McImage.Open(McChange.Apply(CardFixtureBuilder.Empty, [new WriteSave(save)]).Image);
        Assert.Equal(Whole, read.Check);
        AssertSame(save, read.ReadSave(name));

        AssertSame(save, McImage.Open(McChange.BuildPs2(new CardContents([save], []), Now)).ReadSave(name));
        Assert.Equal(save.Files[0].Data, McImage.Open(McChange.BuildPs2(new CardContents([], [save.Files[0]]), Now)).ReadFile(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345")]
    [InlineData("a/b")]
    [InlineData("a\0b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("\u0100")]
    public void RefusesANameTheCardCantHold(string name)
    {
        var asFolder = CardFixtureBuilder.Save(name, "Loadout test 27", ("data.bin", 10));
        var asFile = CardFixtureBuilder.Save("BASLUS-99910LOADOUT", "Loadout test 27", (name, 10));
        foreach (var save in new[] { asFolder, asFile })
        {
            Assert.Throws<McChangeException>(() => McChange.Apply(CardFixtureBuilder.Empty, [new WriteSave(save)]));
            Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([save], []), Now));
        }

        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([], [asFile.Files[0] with { Name = name }]), Now));
        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([TheSaves[1] with { Folders = [asFolder] }], []), Now));
    }

    [Fact]
    public void RefusesTwoNamesTheSameInAFolder()
    {
        var twice = CardFixtureBuilder.Save("BASLUS-99911LOADOUT", "Loadout test 27", ("a.bin", 10), ("a.bin", 20));
        Assert.Throws<McChangeException>(() => McChange.Apply(CardFixtureBuilder.Empty, [new WriteSave(twice)]));
        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([twice], []), Now));
        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([TheSaves[0], TheSaves[0]], []), Now));
        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([TheSaves[0]], [TheSaves[1].Files[1] with { Name = Save1 }]), Now));

        // A file and a folder of one name in a save.
        var both = TheSaves[0] with { Folders = [CardFixtureBuilder.Save("list.ico", "Loadout test 27")] };
        Assert.Throws<McChangeException>(() => McChange.BuildPs2(new CardContents([both], []), Now));

        // Names differ by case, as MCMAN compares them.
        var cases = CardFixtureBuilder.Save("BASLUS-99911LOADOUT", "Loadout test 27", ("a.bin", 10), ("A.BIN", 20));
        AssertSame(cases, McImage.Open(McChange.Apply(CardFixtureBuilder.Empty, [new WriteSave(cases)]).Image).ReadSave(cases.Folder));
    }

    private static IReadOnlyList<CardOp> Writes(IEnumerable<SaveContent> saves) => [.. saves.Select(save => new WriteSave(save))];

    private static byte[] EmptyCard(string kind) => kind switch
    {
        Ecc8 => CardFixtureBuilder.Empty,
        Plain8 => CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty),
        _ => (byte[])Empty64.Value.Clone(),
    };

    private static byte[] SavesCard(string kind) => kind switch
    {
        Ecc8 => CardFixtureBuilder.Saves,
        Plain8 => CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves),
        _ => (byte[])Saves64.Value.Clone(),
    };

    private static int Stride(byte[] card) => card.Length % 528 == 0 ? 528 : 512;

    /// <summary>A save of files of all kinds of sizes and modes, a copy-protected folder, and times of its own: 12 clusters.</summary>
    private static SaveContent Fourth()
    {
        var created = new DateTime(2025, 6, 1, 8, 9, 10, DateTimeKind.Utc);
        var modified = new DateTime(2025, 12, 24, 18, 30, 0, DateTimeKind.Utc);
        SaveFile FileOf(string name, int size, ushort mode) => new(name, [.. Megabyte.Skip(size).Take(size)], mode, created, modified);
        return new SaveContent(
            "BASLUS-99904LOADOUT4",
            0x842F,
            created,
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            [FileOf("icon.sys", 964, 0x8497), FileOf("empty", 0, 0x8417), FileOf("one", 1, 0x8497), FileOf("cluster", 1024, 0x8497), FileOf("cluster+1", 1025, 0x8417), FileOf("DATA.", 3000, 0x8497)]);
    }

    /// <summary>A save with folders inside, two levels deep, and one that holds nothing: 15 clusters.</summary>
    private static SaveContent Nested()
    {
        var b = CardFixtureBuilder.Save("B", "Loadout test 27", ("deep.bin", 2500)) with { Created = new DateTime(2026, 6, 6, 6, 6, 6, DateTimeKind.Utc) };
        var a = CardFixtureBuilder.Save("A", "Loadout test 27", ("g.bin", 700)) with { Created = new DateTime(2026, 5, 5, 5, 5, 5, DateTimeKind.Utc), Folders = [b] };
        var c = new SaveContent("C", 0x8427, b.Created, b.Modified, []);
        return CardFixtureBuilder.Save("BASLUS-99905LOADOUT5", "Loadout test 5", ("f1.bin", 100), ("f2.bin", 1500)) with { Folders = [a, c] };
    }

    /// <summary>A save that takes so many clusters, its folder's among them: files of a megabyte, which share their bytes, and the rest.</summary>
    private static SaveContent Big(string folder, int clusters)
    {
        var files = 1;
        while (clusters - ((files + 3) / 2) > files * 1024)
        {
            files++;
        }

        var last = clusters - ((files + 3) / 2) - ((files - 1) * 1024);
        var time = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        return new SaveContent(
            folder,
            0x8427,
            time,
            time,
            [.. Enumerable.Range(0, files).Select(file => new SaveFile($"F{file:D3}.BIN", file < files - 1 ? Megabyte : Megabyte[..(last * 1024)], 0x8497, time, time))]);
    }

    // A folder's clusters and its files', from the card's start.
    private static IEnumerable<int> ClustersOf(byte[] image, string folder)
    {
        var card = new CardEditor(image);
        var files = McImage.Open(image).List(folder).Where(file => file.Size > 0).Select(file => card.Find($"{folder}/{file.Name}").First);
        return card.Chain(card.Find(folder).First).Concat(files.SelectMany(first => card.Chain(first))).Select(cluster => card.AllocOffset + (int)cluster);
    }

    private static List<int> ChangedPages(byte[] before, byte[] after)
    {
        var stride = Stride(before);
        return [.. Enumerable.Range(0, before.Length / stride).Where(page => !before.AsSpan(page * stride, stride).SequenceEqual(after.AsSpan(page * stride, stride)))];
    }

    // The pages of a card with ECC whose spare bytes aren't McEcc's for their data, but erased ones (data and spare all 0xFF).
    private static List<int> PagesWithoutTheirEcc(byte[] image)
    {
        var spare = new byte[16];
        var pages = new List<int>();
        for (var page = 0; page < image.Length / 528; page++)
        {
            var bytes = image.AsSpan(page * 528, 528);
            McEcc.Compute(bytes[..512], spare);
            if (bytes.ContainsAnyExcept((byte)0xFF) && !bytes[512..].SequenceEqual(spare))
            {
                pages.Add(page);
            }
        }

        return pages;
    }

    private static (uint Cluster, uint Slot, DateTime Created) Dot(CardEditor card, uint first, int index)
    {
        var entry = card.Read(card.AllocOffset + (int)first, index * 512, 512);
        Assert.Equal(index == 0 ? "." : "..", Encoding.Latin1.GetString(entry.Slice(64, 32)).TrimEnd('\0'));
        Assert.Equal(entry.Slice(8, 8).ToArray(), entry.Slice(24, 8).ToArray()); // modified is created, and never changes
        return (BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[20..]), McLayout.ReadTime(entry[8..]));
    }

    private static void AssertDots(CardEditor card, (int Cluster, int Offset, uint First, uint Length) folder, uint parent, uint slot, (uint Cluster, uint Slot, DateTime Created) parentDot, DateTime created)
    {
        foreach (var index in new[] { 0, 1 })
        {
            var entry = card.Read(card.AllocOffset + (int)folder.First, index * 512, 512);
            Assert.Equal(0x8427, BinaryPrimitives.ReadUInt16LittleEndian(entry));
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]));
        }

        Assert.Equal((parent, slot, created), Dot(card, folder.First, 0));
        Assert.Equal(parentDot, Dot(card, folder.First, 1));
    }

    // An entry's slot in its folder, by the place CardEditor found it at.
    private static uint SlotIn(CardEditor card, uint folder, (int Cluster, int Offset, uint First, uint Length) entry) =>
        (uint)((card.Chain(folder).ToList().IndexOf((uint)(entry.Cluster - card.AllocOffset)) * 2) + (entry.Offset / 512));

    /// <summary>
    /// Ours has CardFixtureBuilder's three saves as MCMAN wrote them on the PCSX2 card: the same FAT, entries and file data.
    /// Times, the bytes after a file's end, MCMAN's backup blocks, spare bytes (their ECC is tested on its own) and page 1
    /// (PCSX2's checksum) aside. With <paramref name="sameFormat"/> every other byte of the card too; else the root's own two
    /// entries are its format's, but for the root's length.
    /// </summary>
    private static void AssertWrittenAsMcman(byte[] mcman, byte[] ours, bool sameFormat)
    {
        var theirs = new CardEditor(mcman);
        var mine = new CardEditor(ours);
        Assert.Equal(Enumerable.Range(0, 8135).Select(index => theirs.Fat(index)).ToArray(), Enumerable.Range(0, 8135).Select(index => mine.Fat(index)).ToArray());

        var (expected, actual) = (CardFixtureBuilder.WithoutEcc(mcman), ours.Length % 528 == 0 ? CardFixtureBuilder.WithoutEcc(ours) : (byte[])ours.Clone());
        var regions = new List<(int Offset, int Length)>();
        void Mask(int offset, int length)
        {
            expected.AsSpan(offset, length).Clear();
            actual.AsSpan(offset, length).Clear();
        }

        var listing = McImage.Open(mcman);
        foreach (var folder in new[] { "", Save1, Save2, Save3 })
        {
            var (first, length) = folder.Length == 0
                ? (0u, BinaryPrimitives.ReadUInt32LittleEndian(theirs.Read(theirs.AllocOffset, 4, 4)))
                : (theirs.Find(folder).First, theirs.Find(folder).Length);
            var chain = theirs.Chain(first);
            for (var slot = 0; slot < length; slot++)
            {
                var at = ((theirs.AllocOffset + (int)chain[slot / 2]) * 1024) + (slot % 2 * 512);
                Mask(at + 8, 8);
                Mask(at + 24, 8);
                regions.Add(folder.Length > 0 || slot >= 2 || sameFormat ? (at, 512) : (at + 4, slot == 0 ? 4 : 0));
            }

            IEnumerable<McEntry> files = folder.Length == 0 ? [] : listing.List(folder).Where(file => file.Size > 0);
            foreach (var file in files)
            {
                var clusters = theirs.Chain(theirs.Find($"{folder}/{file.Name}").First);
                for (var i = 0; i < clusters.Count; i++)
                {
                    var at = (theirs.AllocOffset + (int)clusters[i]) * 1024;
                    var bytes = (int)Math.Min(1024, file.Size - (i * 1024));
                    Mask(at + bytes, 1024 - bytes);
                    regions.Add((at, bytes));
                }
            }
        }

        if (sameFormat)
        {
            regions = [(0, 512), (1024, (BackupBlocks * 1024) - 1024)];
        }

        foreach (var (offset, length) in regions)
        {
            var differs = expected.AsSpan(offset, length).CommonPrefixLength(actual.AsSpan(offset, length));
            Assert.True(differs == length, $"The byte at {offset + differs} differs.");
        }
    }

    private static void AssertSame(SaveContent expected, SaveContent actual)
    {
        Assert.Equal(expected with { Files = [], Folders = [] }, actual with { Files = [], Folders = [] });
        Assert.Equal(expected.Files.Select(file => file with { Data = [] }), actual.Files.Select(file => file with { Data = [] }));
        Assert.All(expected.Files.Zip(actual.Files), pair => Assert.True(pair.First.Data.AsSpan().SequenceEqual(pair.Second.Data)));
        Assert.Equal(expected.Folders.Count, actual.Folders.Count);
        Assert.All(expected.Folders.Zip(actual.Folders), pair => AssertSame(pair.First, pair.Second));
    }
}
