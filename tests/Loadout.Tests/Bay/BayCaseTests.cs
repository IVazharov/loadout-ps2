using Loadout.Files;

namespace Loadout.Bay;

/// <summary>
/// Upper and lower case as each place's driver takes it, in <see cref="FakeLoadoutBay"/> as in Loadout Bay: two files on the
/// hard disk, one on the USB stick.
/// </summary>
public sealed class BayCaseTests
{
    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion);
        bay.PathFolders.UnionWith(["mass0:", "mass0:/APPS", "hdd0:+OPL", "hdd0:+OPL/APPS"]);
        bay.PathFiles["mass0:/APPS/BOOT.ELF"] = [1];
        bay.PathFiles["hdd0:+OPL/APPS/BOOT.ELF"] = [1];
        return bay;
    }

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    private static async Task<int> StatusAsync(Func<Task> change)
    {
        try
        {
            await change();
            return 0;
        }
        catch (LoadoutBayException ex)
        {
            return ex.Status;
        }
    }

    private static string[] OnStick(FakeLoadoutBay bay) =>
        [.. bay.PathFiles.Keys.Where(path => path.StartsWith("mass0:", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task ACopyInAnotherCaseReplacesTheFileThePs2Has()
    {
        foreach (var place in new[] { Place.Stick, Place.Of("hdd0:+OPL")!.Value.Place })
        {
            using var bay = Bay();
            using var client = await ConnectAsync(bay);
            var folder = await FilesReader.ReadFolderAsync(client, place, "APPS", CancellationToken.None);
            var name = new CopyNames(place, folder.Browse.Entries.Select(entry => entry.Name)).For("boot.elf", false);

            await client.WritePathAsync(place.PathOf("APPS/" + name), new byte[] { 2 }, true);

            var after = await FilesReader.ReadFolderAsync(client, place, "APPS", CancellationToken.None);
            Assert.Equal(["BOOT.ELF", "BOOT.ELF.bak"], after.Browse.Entries.Select(entry => entry.Name));
            Assert.Equal(new byte[] { 2 }, bay.PathFiles[place.PathOf("APPS/BOOT.ELF")]);
        }
    }

    [Fact]
    public async Task TheHardDiskKeepsTwoFilesWhereTheStickHasOne()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);

        await client.WritePathAsync("hdd0:+OPL/APPS/boot.elf", new byte[] { 2 }, true);
        Assert.Equal((1, 2), (bay.PathFiles["hdd0:+OPL/APPS/BOOT.ELF"][0], bay.PathFiles["hdd0:+OPL/APPS/boot.elf"][0]));

        await client.WritePathAsync("mass0:/apps/boot.elf", new byte[] { 2 }, true);
        Assert.Equal(["mass0:/APPS/BOOT.ELF", "mass0:/APPS/BOOT.ELF.bak"], OnStick(bay));
        Assert.Equal(new byte[] { 2 }, bay.PathFiles["mass0:/APPS/BOOT.ELF"]);
        await client.DeletePathAsync("mass0:/APPS/boot.elf.BAK", true);
        Assert.Equal(["mass0:/APPS/BOOT.ELF"], OnStick(bay));

        // A new file made in two chunks and its commit, each in a case of its own.
        await client.WritePathAsync("mass0:/APPS/new.bin", new byte[70_000], true);
        await client.DeletePathAsync("mass0:/Apps/New.bin", true);
        await client.DeletePathAsync("mass0:/Apps/Boot.elf", true);
        Assert.Empty(OnStick(bay));
    }

    [Fact]
    public async Task ARenameThatChangesOnlyTheCaseIsTheFilesOwnOnTheStickAlone()
    {
        using var bay = Bay();
        bay.PathFiles["hdd0:+OPL/APPS/boot.elf"] = [2];
        bay.PathFolders.UnionWith(["mass0:/APPS/Save", "mass0:/APPS/Other"]);
        bay.PathFiles["mass0:/APPS/Save/a"] = [3];
        using var client = await ConnectAsync(bay);

        Assert.Equal(BayWire.StatusExists, await StatusAsync(() => client.RenamePathAsync("hdd0:+OPL/APPS/boot.elf", "hdd0:+OPL/APPS/BOOT.ELF", true)));
        Assert.Equal((1, 2), (bay.PathFiles["hdd0:+OPL/APPS/BOOT.ELF"][0], bay.PathFiles["hdd0:+OPL/APPS/boot.elf"][0]));
        Assert.Equal(0, await StatusAsync(() => client.RenamePathAsync("hdd0:+OPL/APPS/boot.elf", "hdd0:+OPL/APPS/Boot.elf", true)));

        Assert.Equal(0, await StatusAsync(() => client.RenamePathAsync("mass0:/APPS/BOOT.ELF", "mass0:/APPS/boot.elf", true)));
        Assert.Equal(["mass0:/APPS/Save/a", "mass0:/APPS/boot.elf"], OnStick(bay));
        Assert.Equal(0, await StatusAsync(() => client.RenamePathAsync("mass0:/APPS/Save", "mass0:/APPS/SAVE", true)));
        Assert.Equal(["mass0:/APPS/SAVE/a", "mass0:/APPS/boot.elf"], OnStick(bay));
        Assert.Equal(BayWire.StatusExists, await StatusAsync(() => client.RenamePathAsync("mass0:/APPS/boot.elf", "mass0:/APPS/other", true)));
    }
}
