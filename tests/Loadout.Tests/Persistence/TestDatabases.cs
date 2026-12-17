using System.Runtime.CompilerServices;

namespace Loadout.Persistence;

/// <summary>
/// The tests' databases aren't flushed to the disk: a run makes thousands, and SQLite's flushing was nearly all that a run
/// wrote. Loadout's own keep SQLite's defaults (<see cref="SqliteFile.UnflushedForTests"/>).
/// </summary>
internal static class TestDatabases
{
    [ModuleInitializer]
    internal static void Unflushed() => SqliteFile.UnflushedForTests = true;
}
