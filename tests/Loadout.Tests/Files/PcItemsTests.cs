using System.Diagnostics;
using Loadout.Cards;
using Loadout.Fakes;

namespace Loadout.Files;

/// <summary>What is added on this PC, walked whole (<see cref="PcItems.Walk"/>).</summary>
public sealed class PcItemsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-pcitems-").FullName;
    private readonly List<string> _links = [];

    public void Dispose()
    {
        // The links first, so that nothing is deleted through one.
        _links.ForEach(link => Directory.Delete(link));
        TempDirectory.Delete(_root);
    }

    private string Put(string relative, int length = 3)
    {
        var file = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[length]);
        return file;
    }

    // Walked with a time limit: a walk that follows a loop would never end.
    private static async Task<PcItems> WalkAsync(params string[] paths) =>
        await Task.Run(() => PcItems.Walk(paths, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token)).WaitAsync(TimeSpan.FromSeconds(30));

    // A folder's path from what was added, a folder's with a \ at its end.
    private static string[] Shown(PcItems items) =>
        [.. items.Items.Select(item => Above(items, item.Parent) + item.Name + (item.IsFolder ? "\\" : string.Empty)).Order(StringComparer.Ordinal)];

    private static string Above(PcItems items, int parent) => parent < 0 ? string.Empty : Above(items, items.Items[parent].Parent) + items.Items[parent].Name + "\\";

    private void MakeLink(string link, string target)
    {
        // A junction needs no rights.
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        Assert.True(made.WaitForExit(20_000));
        Assert.True(Directory.Exists(link));
        _links.Add(link);
    }

    [Fact]
    public async Task AFolderIsWalkedWholeWithSizesAndTimes()
    {
        var elf = Put("BOOT.ELF", 1000);
        File.SetLastWriteTimeUtc(elf, new DateTime(2026, 11, 26, 9, 15, 0, DateTimeKind.Utc));
        Put("CFG\\a.cfg", 0);
        Put("CFG\\deep\\b.cfg", 7);
        Directory.CreateDirectory(Path.Combine(_root, "CFG", "empty"));

        var items = await WalkAsync(elf, Path.Combine(_root, "CFG"));

        Assert.Empty(items.LeftOut);
        Assert.Equal(["BOOT.ELF", "CFG\\", "CFG\\a.cfg", "CFG\\deep\\", "CFG\\deep\\b.cfg", "CFG\\empty\\"], Shown(items));
        Assert.Equal(new PcItem(-1, elf, "BOOT.ELF", false, 1000, new DateTime(2026, 11, 26, 9, 15, 0, DateTimeKind.Utc)), items.Items.Single(item => item.Name == "BOOT.ELF"));
        Assert.Equal([0L, 7L], items.Items.Where(item => item.Name.EndsWith(".cfg", StringComparison.Ordinal)).Select(item => item.Size).Order());
        Assert.All(items.Items.Select((item, at) => (item, at)), each => Assert.True(each.item.Parent < each.at));
        Assert.All(items.Items, item => Assert.True(Path.Exists(item.Path)));
    }

    [Fact]
    public async Task ALinkToAFolderIsntFollowedNotEvenBackToItsOwnParent()
    {
        Put("CFG\\a.cfg");
        MakeLink(Path.Combine(_root, "CFG", "Backup"), Path.Combine(_root, "CFG"));
        MakeLink(Path.Combine(_root, "Other"), Path.Combine(_root, "CFG"));

        var items = await WalkAsync(Path.Combine(_root, "CFG"), Path.Combine(_root, "Other"));

        Assert.Equal(["CFG\\", "CFG\\a.cfg"], Shown(items));
        Assert.Equal(
            [new PcLeftOut(-1, "Other", "It is a link to another folder."), new PcLeftOut(0, "Backup", "It is a link to another folder.")],
            items.LeftOut.OrderBy(item => item.Parent));
    }

    [Fact]
    public async Task AFileThatIsOnlyALinkHasTheSizeOfWhatItLeadsTo()
    {
        var file = Put("real.bin", 1234);
        var link = Path.Combine(_root, "link.bin");
        try
        {
            File.CreateSymbolicLink(link, file);
        }
        catch (IOException)
        {
            // Windows without developer mode lets only an administrator make one.
            return;
        }

        Assert.Equal((1234L, false), (await WalkAsync(link)).Items.Select(item => (item.Size, item.IsFolder)).Single());

        File.Delete(file);
        Assert.Equal([new PcLeftOut(-1, "link.bin", "It isn't there any more.")], (await WalkAsync(link)).LeftOut);
    }

    [Fact]
    public async Task WhatCantBeReadIsNamedAndTheRestGoesOn()
    {
        var file = Put("a.bin");

        var items = await WalkAsync(Path.Combine(_root, "gone.bin"), file);

        Assert.Equal(["a.bin"], Shown(items));
        Assert.Equal([new PcLeftOut(-1, "gone.bin", "It isn't there any more.")], items.LeftOut);
    }

    [Fact]
    public async Task OneAddedTwiceIsOne()
    {
        var file = Put("a.bin");

        Assert.Equal(["a.bin"], Shown(await WalkAsync(file, file.ToUpperInvariant().Replace("A.BIN", "a.bin", StringComparison.Ordinal))));
    }

    // Windows takes a dot or a space off a name's end, unless the path is in its extended form.
    [Theory]
    [InlineData("Foo.")]
    [InlineData("Foo ")]
    public async Task ANameEndingInADotOrASpaceIsItself(string name)
    {
        Put("Foo\\wrong.bin");
        var odd = Path.Combine(_root, name);
        Directory.CreateDirectory(@"\\?\" + odd + "\\deep");
        try
        {
            File.WriteAllBytes(@"\\?\" + odd + "\\deep\\right.bin", new byte[7]);

            var items = await WalkAsync(odd);

            Assert.Empty(items.LeftOut);
            Assert.Equal([name + "\\", name + "\\deep\\", name + "\\deep\\right.bin"], Shown(items));
            Assert.Equal(7, items.Items[^1].Size);

            // One that isn't there is no other.
            Directory.Delete(@"\\?\" + odd, recursive: true);
            Assert.Equal(name, (await WalkAsync(odd)).LeftOut.Single().Name);
            Assert.Equal(["Foo\\", "Foo\\wrong.bin"], Shown(await WalkAsync(Path.Combine(_root, "x", "..", "Foo"))));
        }
        finally
        {
            if (Directory.Exists(@"\\?\" + odd))
            {
                Directory.Delete(@"\\?\" + odd, recursive: true);
            }
        }
    }

    // Below a folder that was dropped too, beside its neighbour or alone, at any depth.
    [Theory]
    [InlineData("Foo.", true)]
    [InlineData("Foo.", false)]
    [InlineData("Foo ", true)]
    [InlineData("Foo ", false)]
    [InlineData("Foo. .", true)]
    public async Task AFolderBelowWhoseNameEndsInADotOrASpaceIsItself(string name, bool beside)
    {
        var top = Path.Combine(_root, "top");
        var odd = @"\\?\" + top + "\\" + name;
        Directory.CreateDirectory(odd + "\\" + name);
        Directory.CreateDirectory(odd + "\\sub");
        try
        {
            if (beside)
            {
                Put("top\\Foo\\sub\\wrong.bin", 3);
                Put("top\\Foo\\right.bin", 4);
            }

            File.WriteAllBytes(odd + "\\right.bin", new byte[7]);
            File.WriteAllBytes(odd + "\\" + name + "\\deep.bin", new byte[8]);
            File.WriteAllBytes(odd + "\\sub\\its.bin", new byte[9]);

            var items = await WalkAsync(top);

            Assert.Empty(items.LeftOut);
            var its = "top\\" + name + "\\";
            string[] own = ["top\\", its, its + "right.bin", its + name + "\\", its + name + "\\deep.bin", its + "sub\\", its + "sub\\its.bin"];
            string[] neighbours = beside ? ["top\\Foo\\", "top\\Foo\\right.bin", "top\\Foo\\sub\\", "top\\Foo\\sub\\wrong.bin"] : [];
            Assert.Equal(own.Concat(neighbours).Order(StringComparer.Ordinal), Shown(items));

            // What is opened later is the file listed.
            Assert.All(items.Items.Where(item => !item.IsFolder), item => Assert.Equal(item.Size, new FileInfo(PcFile.Extended(item.Path)).Length));
            Assert.Equal(7, items.Items.Single(item => item.Name == "right.bin" && items.Items[item.Parent].Name == name).Size);
        }
        finally
        {
            Directory.Delete(odd, recursive: true);
        }
    }

    [Fact]
    public async Task APathPastTheOldLimitOfWindowsIsWalked()
    {
        var deep = string.Join('\\', Enumerable.Repeat(new string('d', 60), 6));
        Put(deep + "\\a.bin", 5);

        var items = await WalkAsync(Path.Combine(_root, new string('d', 60)));

        Assert.Empty(items.LeftOut);
        Assert.Equal(5, items.Items.Single(item => !item.IsFolder).Size);
    }

    [Fact]
    public void ACancelStopsTheWalkInAFolder()
    {
        for (var i = 0; i < 5; i++)
        {
            Put("CFG\\" + i + "\\x.bin");
        }

        using var cancel = new CancellationTokenSource();
        var told = new Hears(news =>
        {
            Assert.Equal((CardNewsKind.Busy, "Counting what's in CFG"), (news.Kind, news.Headline));
            cancel.Cancel();
        });

        Assert.Throws<OperationCanceledException>(() => PcItems.Walk([Path.Combine(_root, "CFG")], cancel.Token, told));
    }

    [Fact]
    public void WindowsReasonIsInWords()
    {
        Assert.Equal("Windows doesn't let Loadout open it.", FilesTexts.NotRead(new UnauthorizedAccessException(@"Access to the path 'C:\x' is denied.")));
        Assert.Equal("Another program has it open.", FilesTexts.NotRead(new IOException(@"The process cannot access the file 'C:\x'.", unchecked((int)0x80070020))));
        // ERROR_FILE_CORRUPT: Windows' own words, without the path .NET puts in them.
        var odd = FilesTexts.NotRead(new IOException(@"C:\x", unchecked((int)0x80070570)));
        Assert.StartsWith("Windows couldn't read it: ", odd, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\x", odd, StringComparison.Ordinal);
    }

    private sealed class Hears(Action<CardNews> hear) : IProgress<CardNews>
    {
        public void Report(CardNews value) => hear(value);
    }
}
