namespace Loadout.Persistence;

/// <summary>
/// Small JSON values the window keeps between runs, such as <c>table.installed</c> for a table's
/// column order and widths. Callers ignore failures: losing a layout only costs a re-fit.
/// </summary>
public sealed class UiStateStore
{
    private readonly string _connectionString;

    public UiStateStore(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            "CREATE TABLE IF NOT EXISTS ui_state (key TEXT NOT NULL PRIMARY KEY, value TEXT NOT NULL);");
    }

    /// <summary>Null when nothing is stored under the key.</summary>
    public string? Get(string key)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM ui_state WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>Every key that begins with <paramref name="prefix"/>, with its value.</summary>
    public IReadOnlyDictionary<string, string> All(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, value FROM ui_state WHERE substr(key, 1, length($prefix)) = $prefix;";
        command.Parameters.AddWithValue("$prefix", prefix);
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            found[reader.GetString(0)] = reader.GetString(1);
        }

        return found;
    }

    public void Set(string key, string value) =>
        SqliteFile.Upsert(
            _connectionString,
            "UPDATE ui_state SET value = $value WHERE key = $key;",
            "INSERT INTO ui_state (key, value) VALUES ($key, $value);",
            parameters =>
            {
                parameters.AddWithValue("$key", key);
                parameters.AddWithValue("$value", value);
            });

    public void Delete(string key)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ui_state WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
    }
}
