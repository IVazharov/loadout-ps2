using Loadout.Fakes;

namespace Loadout.Drives;

public sealed class DriveGameRenamerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-rename-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void ForNhddlOplNamedGamesTakeTheirRedumpNameElseTheirTitleAndTheirSettingsFollow()
    {
        Put(@"DVD\SLUS_208.18.Bionicle.iso", new byte[4096]);
        Put(@"CD\SLES_502.19.NBA Street.iso", new byte[2048]);
        Put(@"nhddl\SLUS_208.18.Bionicle.yaml", "mc0: /VMC/SLUS_208.18_0.bin\n"u8.ToArray());
        var plan = Plan(DriveLoader.Nhddl, redump: game => game.DiscId == "SLUS-20818" ? "Bionicle (USA)" : null);
        Assert.Equal(2, plan.Count);
        Assert.Contains(new DriveRename(@"DVD\SLUS_208.18.Bionicle.iso", @"DVD\Bionicle (USA).iso", @"nhddl\SLUS_208.18.Bionicle.yaml", @"nhddl\Bionicle (USA).yaml"), plan);
        Assert.Contains(new DriveRename(@"CD\SLES_502.19.NBA Street.iso", @"CD\NBA Street.iso"), plan);

        var result = DriveGameRenamer.Apply(_root, plan);
        Assert.Equal(2, result.Renamed);
        Assert.Empty(result.Problems);
        Assert.True(File.Exists(Path.Combine(_root, @"DVD\Bionicle (USA).iso")));
        Assert.True(File.Exists(Path.Combine(_root, @"nhddl\Bionicle (USA).yaml")));
        Assert.False(File.Exists(Path.Combine(_root, @"DVD\SLUS_208.18.Bionicle.iso")));
        Assert.Equal(["Bionicle (USA)", "NBA Street"], DriveGameScanner.Scan(_root).Select(game => game.Title));
    }

    [Fact]
    public void ForOplPlainNamedGamesTakeOplsFormWithTheirTitleElseTheirNameTidied()
    {
        Put(@"DVD\Need for Speed (Europe).iso", DiscImageBuilder.Build("NFS", "BOOT2 = cdrom0:\\SLES_538.86;1\nVER = 1.00\n", extraSectors: 8));
        Put(@"DVD\Mummy Returns, The (Europe) (En,Fr).iso", DiscImageBuilder.Build("MUMMY", "BOOT2 = cdrom0:\\SLES_505.10;1\n", extraSectors: 8));
        var plan = Plan(DriveLoader.Both, title: game => game.DiscId == "SLES-53886" ? "Need for Speed Most Wanted" : null);
        Assert.Contains(new DriveRename(@"DVD\Need for Speed (Europe).iso", @"DVD\SLES_538.86.Need for Speed Most Wanted.iso"), plan);
        Assert.Contains(new DriveRename(@"DVD\Mummy Returns, The (Europe) (En,Fr).iso", @"DVD\SLES_505.10.The Mummy Returns.iso"), plan);
    }

    [Fact]
    public void GamesAlreadyNamedForTheLoaderSplitGamesAndUnknownDiscsKeepTheirNames()
    {
        Put(@"DVD\SLUS_208.18.Bionicle.iso", new byte[4096]);
        Put(@"DVD\Mystery.iso", new byte[4096]);
        Assert.Empty(Plan(DriveLoader.Opl));

        Put(@"DVD\Plain (USA).iso", DiscImageBuilder.Build("PLAIN", "BOOT2 = cdrom0:\\SLUS_200.01;1\n", extraSectors: 8));
        Put(@"DVD\SLES_123.45.Compressed.zso", new byte[10]);
        var plan = Plan(DriveLoader.Nhddl);
        Assert.Equal([@"DVD\SLUS_208.18.Bionicle.iso"], plan.Select(rename => rename.From));
    }

    [Fact]
    public void ANameAnotherFileHasIsLeftAlone()
    {
        Put(@"DVD\SLUS_208.18.Bionicle.iso", new byte[4096]);
        Put(@"DVD\Bionicle (USA).iso", new byte[4096]);
        Assert.Empty(Plan(DriveLoader.Nhddl, redump: _ => "Bionicle (USA)"));
    }

    [Fact]
    public void ARenameThatFailsIsToldAndTheRestGoOn()
    {
        Put(@"DVD\SLUS_208.18.Bionicle.iso", new byte[4096]);
        Put(@"CD\SLES_502.19.NBA Street.iso", new byte[2048]);
        var plan = Plan(DriveLoader.Nhddl);
        File.Delete(Path.Combine(_root, @"DVD\SLUS_208.18.Bionicle.iso"));
        var result = DriveGameRenamer.Apply(_root, plan);
        Assert.Equal(1, result.Renamed);
        Assert.Single(result.Problems);
        Assert.StartsWith(@"DVD\SLUS_208.18.Bionicle.iso kept its name", result.Problems[0], StringComparison.Ordinal);
    }

    private IReadOnlyList<DriveRename> Plan(DriveLoader loader, Func<DriveGame, string?>? redump = null, Func<DriveGame, string?>? title = null) =>
        DriveGameRenamer.Plan(_root, loader, DriveGameScanner.Scan(_root), redump ?? (_ => null), title ?? (_ => null));

    private void Put(string relative, byte[] bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }
}
