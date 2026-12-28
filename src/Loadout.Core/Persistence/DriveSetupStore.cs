using Loadout.Drives;
using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

/// <summary>
/// The drives' setups (what the PS2 reads each through, and what starts its games), by the drive's key. A row a newer
/// version wrote with a device or loader this version doesn't know is left out, and left alone.
/// </summary>
public sealed class DriveSetupStore
{
    private readonly string _connectionString;

    public DriveSetupStore(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS drive_setups (
                drive_key TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL,
                total_bytes INTEGER NOT NULL,
                device TEXT NOT NULL,
                loader TEXT NOT NULL
            );
            """);
    }

    /// <summary>Every known drive's setup, by name.</summary>
    public IReadOnlyList<DriveSetup> All()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT drive_key, name, total_bytes, device, loader FROM drive_setups;";
        using var reader = command.ExecuteReader();
        var setups = new List<DriveSetup>();
        while (reader.Read())
        {
            if (Read(reader) is { } setup)
            {
                setups.Add(setup);
            }
        }

        return [.. setups.OrderBy(setup => setup.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(setup => setup.Key, StringComparer.Ordinal)];
    }

    public DriveSetup? Get(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT drive_key, name, total_bytes, device, loader FROM drive_setups WHERE drive_key = $key;";
        command.Parameters.AddWithValue("$key", key);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public void Save(DriveSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (string.IsNullOrEmpty(setup.Key))
        {
            throw new ArgumentException("A drive key is required.", nameof(setup));
        }

        SqliteFile.Upsert(
            _connectionString,
            """
            UPDATE drive_setups SET name = $name, total_bytes = $total, device = $device, loader = $loader
            WHERE drive_key = $key;
            """,
            """
            INSERT INTO drive_setups (drive_key, name, total_bytes, device, loader)
            VALUES ($key, $name, $total, $device, $loader);
            """,
            parameters =>
            {
                parameters.AddWithValue("$key", setup.Key);
                parameters.AddWithValue("$name", setup.Name);
                parameters.AddWithValue("$total", setup.TotalBytes);
                parameters.AddWithValue("$device", DriveSetup.CodeOf(setup.Device));
                parameters.AddWithValue("$loader", DriveSetup.CodeOf(setup.Loader));
            });
    }

    public void Forget(string key)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM drive_setups WHERE drive_key = $key;";
        command.Parameters.AddWithValue("$key", key ?? string.Empty);
        command.ExecuteNonQuery();
    }

    private static DriveSetup? Read(SqliteDataReader reader)
    {
        var device = DriveSetup.DeviceOf(reader.GetString(3));
        var loader = DriveSetup.LoaderOf(reader.GetString(4));
        return device is null || loader is null
            ? null
            : new DriveSetup(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), device.Value, loader.Value);
    }
}
