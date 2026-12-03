using Loadout.Drives;
using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

public sealed class DriveSetupStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-setups-").FullName;

    private string Database => Path.Combine(_root, "loadout.sqlite");

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void AnUnknownDriveHasNoSetup()
    {
        var store = new DriveSetupStore(Database);
        Assert.Null(store.Get("volume:1234ABCD"));
        Assert.Empty(store.All());
    }

    [Fact]
    public void ASetupSurvivesReopeningAndASecondSaveReplacesIt()
    {
        var store = new DriveSetupStore(Database);
        store.Save(new DriveSetup("volume:1234ABCD", "SDCARD", 32L << 30, DriveDevice.Mx4sio, DriveLoader.Opl));
        store.Save(new DriveSetup("volume:1234ABCD", "SDCARD", 32L << 30, DriveDevice.Mmce, DriveLoader.Both));

        var setup = new DriveSetupStore(Database).Get("volume:1234ABCD");
        Assert.Equal(new DriveSetup("volume:1234ABCD", "SDCARD", 32L << 30, DriveDevice.Mmce, DriveLoader.Both), setup);
        Assert.Single(store.All());
    }

    [Fact]
    public void AllListsTheDrivesByName()
    {
        var store = new DriveSetupStore(Database);
        store.Save(new DriveSetup("volume:00000002", "usbstick", 16L << 30, DriveDevice.UsbPort, DriveLoader.Opl));
        store.Save(new DriveSetup("volume:00000001", "SDCARD", 32L << 30, DriveDevice.Mx4sio, DriveLoader.Nhddl));
        store.Save(new DriveSetup(@"folder:C:\Temp\stick", "Simulated drive", 16L << 30, DriveDevice.UsbPort, DriveLoader.Both));

        Assert.Equal(["SDCARD", "Simulated drive", "usbstick"], store.All().Select(setup => setup.Name));
    }

    [Fact]
    public void ForgetRemovesOnlyThatDrive()
    {
        var store = new DriveSetupStore(Database);
        store.Save(new DriveSetup("volume:00000001", "A", 1, DriveDevice.UsbPort, DriveLoader.Opl));
        store.Save(new DriveSetup("volume:00000002", "B", 1, DriveDevice.UsbPort, DriveLoader.Opl));

        store.Forget("volume:00000001");

        Assert.Null(store.Get("volume:00000001"));
        Assert.NotNull(store.Get("volume:00000002"));
    }

    [Fact]
    public void ARowANewerVersionWroteIsLeftOutAndLeftAlone()
    {
        var store = new DriveSetupStore(Database);
        store.Save(new DriveSetup("volume:00000001", "A", 1, DriveDevice.UsbPort, DriveLoader.Opl));
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO drive_setups VALUES ('volume:00000002', 'B', 1, 'ilink', 'opl');";
            command.ExecuteNonQuery();
        }

        Assert.Null(store.Get("volume:00000002"));
        Assert.Equal(["A"], store.All().Select(setup => setup.Name));
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM drive_setups;";
            Assert.Equal(2L, (long)command.ExecuteScalar()!);
        }
    }
}
