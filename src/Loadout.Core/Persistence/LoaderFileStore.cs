using Loadout.Drives;

namespace Loadout.Persistence;

/// <summary>
/// The loader files Loadout put on drives (NHDDL's ELF, Neutrino's), by SHA-256, with their versions: NHDDL's ELF
/// names no version, and a file Loadout didn't put there is replaced only after asking. The ELFs of the apps Loadout
/// downloads for the PS2 (wLaunchELF, OPL) are kept here too, so an app on the PS2 is known by its hash.
/// </summary>
public sealed class LoaderFileStore
{
    private readonly string _connectionString;

    public LoaderFileStore(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS loader_files (
                sha256 TEXT NOT NULL PRIMARY KEY,
                loader TEXT NOT NULL,
                version TEXT NOT NULL
            );
            """);
    }

    public void Remember(string sha256, string loader, LoaderVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        Remember(sha256, loader, version.Text);
    }

    /// <summary>
    /// Remembers a file Loadout downloaded: what it is (a loader, or an app such as <c>wlaunchelf</c>) and its version
    /// as Loadout names it, which for an app's rolling build is the day it was published, such as <c>2026-11-26</c>.
    /// </summary>
    public void Remember(string sha256, string loader, string version)
    {
        ArgumentException.ThrowIfNullOrEmpty(sha256);
        ArgumentException.ThrowIfNullOrEmpty(loader);
        ArgumentException.ThrowIfNullOrEmpty(version);
        SqliteFile.Upsert(
            _connectionString,
            "UPDATE loader_files SET loader = $loader, version = $version WHERE sha256 = $sha256;",
            "INSERT INTO loader_files (sha256, loader, version) VALUES ($sha256, $loader, $version);",
            parameters =>
            {
                parameters.AddWithValue("$sha256", sha256.ToLowerInvariant());
                parameters.AddWithValue("$loader", loader);
                parameters.AddWithValue("$version", version);
            });
    }

    /// <summary>What the file Loadout downloaded with this SHA-256 is, and its version; null when Loadout downloaded none.</summary>
    public (string Loader, string Version)? Find(string sha256)
    {
        if (string.IsNullOrEmpty(sha256))
        {
            return null;
        }

        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT loader, version FROM loader_files WHERE sha256 = $sha256;";
        command.Parameters.AddWithValue("$sha256", sha256.ToLowerInvariant());
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetString(0), reader.GetString(1)) : null;
    }

    /// <summary>The version of the file Loadout put on a drive with this SHA-256, or null when it put none.</summary>
    public LoaderVersion? VersionOf(string sha256)
    {
        if (string.IsNullOrEmpty(sha256))
        {
            return null;
        }

        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM loader_files WHERE sha256 = $sha256;";
        command.Parameters.AddWithValue("$sha256", sha256.ToLowerInvariant());
        return command.ExecuteScalar() is string version ? LoaderVersion.Parse(version) : null;
    }
}
