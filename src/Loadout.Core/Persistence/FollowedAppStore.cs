using Loadout.Apps;

namespace Loadout.Persistence;

/// <summary>
/// The GitHub projects Loadout follows on this PC, beside the apps it carries, in the order they were added: MORE APPS
/// offers each on any console it isn't on. A project the user stopped following is kept as stopped, so a copy's
/// <c>loadout.cfg</c> on a PS2 doesn't teach it again (<see cref="Learn"/>) until it is added again.
/// </summary>
public sealed class FollowedAppStore
{
    private readonly string _connectionString;

    public FollowedAppStore(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS followed_apps (
                repository TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
                name TEXT NOT NULL,
                follow TEXT NOT NULL,
                release TEXT NOT NULL DEFAULT '',
                file TEXT NOT NULL DEFAULT '',
                program TEXT NOT NULL DEFAULT '',
                added INTEGER NOT NULL,
                stopped INTEGER NOT NULL DEFAULT 0
            );
            """);
    }

    /// <summary>The projects followed, in the order they were added.</summary>
    public IReadOnlyList<FollowedApp> List()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT repository, name, follow, release, file, program FROM followed_apps WHERE stopped = 0 ORDER BY added, repository;";
        using var reader = command.ExecuteReader();
        var followed = new List<FollowedApp>();
        while (reader.Read())
        {
            if (FollowMode.Parse(reader.GetString(2), reader.GetString(3)) is { } mode)
            {
                followed.Add(new FollowedApp(reader.GetString(0), reader.GetString(1), mode, reader.GetString(4), reader.GetString(5)));
            }
        }

        return followed;
    }

    /// <summary>
    /// Follows a project, or keeps what changed of one followed already (its name, how it follows, its file), in its
    /// place in the order; a project stopped before is followed again, after the others.
    /// </summary>
    public void Follow(FollowedApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        SqliteFile.Upsert(
            _connectionString,
            """
            UPDATE followed_apps
            SET name = $name, follow = $follow, release = $release, file = $file, program = $program,
                added = CASE WHEN stopped = 0 THEN added ELSE (SELECT COALESCE(MAX(added), 0) + 1 FROM followed_apps) END,
                stopped = 0
            WHERE repository = $repository;
            """,
            """
            INSERT INTO followed_apps (repository, name, follow, release, file, program, added)
            VALUES ($repository, $name, $follow, $release, $file, $program, (SELECT COALESCE(MAX(added), 0) + 1 FROM followed_apps));
            """,
            parameters =>
            {
                parameters.AddWithValue("$repository", app.Repository);
                parameters.AddWithValue("$name", app.Name);
                parameters.AddWithValue("$follow", app.Mode.Key);
                parameters.AddWithValue("$release", app.Mode.Tag ?? string.Empty);
                parameters.AddWithValue("$file", app.File);
                parameters.AddWithValue("$program", app.Program);
            });
    }

    /// <summary>Stops following a project on this PC only: MORE APPS no longer lists it, and no PS2 teaches it again. Copies on a PS2 stay as they are.</summary>
    public void Stop(string repository)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE followed_apps SET stopped = 1 WHERE repository = $repository;";
        command.Parameters.AddWithValue("$repository", repository);
        command.ExecuteNonQuery();
    }

    /// <summary>True for a project the user stopped following on this PC.</summary>
    public bool IsStopped(string repository)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT stopped FROM followed_apps WHERE repository = $repository;";
        command.Parameters.AddWithValue("$repository", repository);
        return command.ExecuteScalar() is long stopped && stopped != 0;
    }

    /// <summary>
    /// Follows, without asking, each project a copy's <c>loadout.cfg</c> names that this PC neither follows nor stopped
    /// following (<see cref="FollowedApps.Learned"/>), the first copy of each; gives those learned, for the log.
    /// </summary>
    public IReadOnlyList<FollowedApp> Learn(IEnumerable<PsApp> apps)
    {
        ArgumentNullException.ThrowIfNull(apps);
        var learned = new List<FollowedApp>();
        foreach (var app in apps.Select(FollowedApps.Learned).OfType<FollowedApp>())
        {
            if (learned.Any(other => string.Equals(other.Repository, app.Repository, StringComparison.OrdinalIgnoreCase)) || Knows(app.Repository))
            {
                continue;
            }

            Follow(app);
            learned.Add(app);
        }

        return learned;
    }

    // True for a project followed or stopped on this PC.
    private bool Knows(string repository)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM followed_apps WHERE repository = $repository;";
        command.Parameters.AddWithValue("$repository", repository);
        return command.ExecuteScalar() is not null;
    }
}
