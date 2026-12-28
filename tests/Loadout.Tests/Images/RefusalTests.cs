namespace Loadout.Images;

/// <summary>What the Install queue says of a file it can't install: plain words in the table, the exact reason for the Logs page.</summary>
public sealed class RefusalTests
{
    private const string NoGame = "Loadout found no PS2 game in this file. It may be incomplete.";

    private static QueuePreviewItem Row(string file, string detail, QueueItemStatus status = QueueItemStatus.Failed) =>
        new() { SourceFile = file, DetectedTitle = "x", Status = status, Detail = detail };

    [Fact]
    public void ARefusedGameSaysCantInstall()
    {
        Assert.Equal("Can't install", Row("x.iso", "y").StatusLabel);
        Assert.Equal("Can't install", Row("x.iso", "y", QueueItemStatus.NeedsMetadataReview).StatusLabel);
        Assert.Equal("Ready", Row("x.iso", "y", QueueItemStatus.Ready).StatusLabel);
        Assert.Equal("Duplicate", Row("x.iso", "y", QueueItemStatus.Duplicate).StatusLabel);
    }

    [Theory]
    [InlineData("a.iso", "ISO9660 primary volume descriptor was not found.", NoGame)]
    [InlineData("a.iso", "ISO9660 logical block size is not 2048.", NoGame)]
    [InlineData("a.iso", "ISO9660 root directory could not be read.", NoGame)]
    [InlineData("a.iso", "Image is truncated or not an integral number of sectors.", NoGame)]
    [InlineData("a.iso", "Image header could not be read.", NoGame)]
    [InlineData("a.bin", "CD sync is present but the mode byte is not MODE1 or MODE2.", NoGame)]
    [InlineData("a.iso", "ISO9660 volume size does not fit the image.", "This file looks incomplete: it ends before the disc does.")]
    [InlineData("a.iso", "DVD9 layer 1 descriptor does not fit the image.", "This file looks incomplete: it ends before the disc does.")]
    [InlineData("a.iso", "Unidentified: SYSTEM.CNF did not contain a disc ID.", "This doesn't look like a PS2 game: it has no PS2 disc ID.")]
    [InlineData("a.iso", "Ambiguous disc ID in SYSTEM.CNF.", "Loadout can't tell which game this is.")]
    [InlineData("a.cue", "CUE sheet has no FILE entry.", "This cue file names no bin file.")]
    [InlineData("a.cue", "CUE references a missing image.", "The bin file this cue file names isn't there.")]
    [InlineData("a.cue", "CUE FILE line could not be parsed: FILE x", "Loadout can't read this cue file.")]
    [InlineData("a.cue", "CUE TRACK line could not be parsed: TRACK x", "Loadout can't read this cue file.")]
    [InlineData("a.cue", "CUE mode does not match the image bytes.", "This cue file doesn't match its bin file.")]
    [InlineData("a.iso", "Path was not found.", "This file isn't there any more.")]
    [InlineData("a.zip", "Unsupported file type.", "Unpack it first, then add the ISO, BIN and CUE, or CHD in it.")]
    [InlineData("a.7Z", "Unsupported file type.", "Unpack it first, then add the ISO, BIN and CUE, or CHD in it.")]
    [InlineData("a.rar", "Unsupported file type.", "Unpack it first, then add the ISO, BIN and CUE, or CHD in it.")]
    [InlineData("a.txt", "Unsupported file type.", "Loadout installs ISO, BIN with CUE, and CHD files.")]
    [InlineData("a", "Unsupported file type.", "Loadout installs ISO, BIN with CUE, and CHD files.")]
    public void TheTableSaysItPlainly(string file, string exact, string said)
    {
        var row = Row(file, exact);

        Assert.Equal(said, row.FriendlyDetail);
        Assert.Equal(exact, row.Detail);
    }

    [Theory]
    [InlineData(ImageLimits.MultipleFiles, "This cue file names several bin files, and Loadout installs games of one.")]
    [InlineData(ImageLimits.NotBinary, "This cue file names a file that isn't a bin file.")]
    [InlineData(ImageLimits.BadMode, "Loadout can't read this kind of disc copy. Copy the disc again, as an ISO, or a BIN and CUE.")]
    [InlineData(ImageLimits.MultiTrack, "This game's disc has audio tracks, and Loadout can't install those yet.")]
    [InlineData(ImageLimits.DataNotAtStart, "The game doesn't begin at the start of its bin file, so Loadout can't install it.")]
    public void ACueLoadoutCantTakeSaysWhy(string exact, string said) => Assert.Equal(said, Row("a.cue", exact).FriendlyDetail);

    // Windows' own words, and what an install said of a game, stay as they are.
    [Theory]
    [InlineData("The process cannot access the file because it is being used by another process.")]
    [InlineData(QueuePreviewItem.IncompleteDetail)]
    public void AnythingElseStaysAsItIs(string detail) => Assert.Equal(detail, Row("a.iso", detail).FriendlyDetail);

    // What the scanner really says of such files, so that its words and the table's stay together.
    [Fact]
    public async Task TheScannersOwnRefusalsAreSaidPlainly()
    {
        var folder = Path.Combine(Path.GetTempPath(), "loadout-refusal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        async Task<QueuePreviewItem> Added(string name, byte[] bytes)
        {
            var path = Path.Combine(folder, name);
            await File.WriteAllBytesAsync(path, bytes);
            return Assert.Single((await DiscScanner.ScanAsync([new ScanInput(path, ScanDepth.File)], null, new DiscScanOptions())).Items);
        }

        try
        {
            var archive = await Added("game.zip", new byte[32]);
            Assert.Equal(("Can't install", "Unpack it first, then add the ISO, BIN and CUE, or CHD in it."), (archive.StatusLabel, archive.FriendlyDetail));
            var empty = await Added("game.iso", new byte[2048 * 20]);
            Assert.Equal(("Can't install", NoGame), (empty.StatusLabel, empty.FriendlyDetail));
            Assert.Contains("ISO9660", empty.Detail, StringComparison.Ordinal);
            var other = await Added("other.iso", DiscImageBuilder.Build("Some Game", systemCnf: null));
            Assert.Equal(("Can't install", "This doesn't look like a PS2 game: it has no PS2 disc ID."), (other.StatusLabel, other.FriendlyDetail));
            var cue = await Added("game.cue", "REM nothing"u8.ToArray());
            Assert.Equal(("Can't install", "This cue file names no bin file."), (cue.StatusLabel, cue.FriendlyDetail));
        }
        finally
        {
            TempDirectory.Delete(folder);
        }
    }
}
