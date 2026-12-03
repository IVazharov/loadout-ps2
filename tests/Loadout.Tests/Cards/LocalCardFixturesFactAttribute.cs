using System.Security.Cryptography;

namespace Loadout.Cards;

/// <summary>What a <see cref="LocalCardFixturesFactAttribute"/> test needs of this PC.</summary>
public enum LocalCardFixtures
{
    Cards,
    SaveFiles,
}

/// <summary>
/// A test that runs only where this PC has real memory cards (the .ps2 and .bin files under
/// Documents\Loadout-Card-Fixtures whose SHA-256 stands in the SOURCE.txt beside them, on a line that says "check: ok",
/// "check: multi-install" or "check: only read") or save files (those in its SaveFiles folder, but SOURCE.txt); skipped
/// elsewhere. Real saves are never committed.
/// </summary>
public sealed class LocalCardFixturesFactAttribute : FactAttribute
{
    private static readonly string[] Checks = ["multi-install", "only read", "ok"];

    /// <summary>The cards on this PC, each with what its SOURCE.txt says of its check, looked for once.</summary>
    public static readonly Lazy<IReadOnlyList<(string Path, string Check)>> Found = new(() =>
    [
        .. Cards()
            .Select(path => (Path: path, Check: Says(path)))
            .Where(card => card.Check is not null)
            .Select(card => (card.Path, card.Check!)),
    ]);

    /// <summary>The save files on this PC, looked for once.</summary>
    public static readonly Lazy<IReadOnlyList<string>> SaveFiles = new(() =>
    [
        .. Directory.Exists(Path.Combine(Folder, "SaveFiles"))
            ? Directory.EnumerateFiles(Path.Combine(Folder, "SaveFiles")).Where(path => Path.GetFileName(path) != "SOURCE.txt")
            : [],
    ]);

    public LocalCardFixturesFactAttribute(LocalCardFixtures needs = LocalCardFixtures.Cards)
    {
        if ((needs == LocalCardFixtures.Cards ? Found.Value.Count : SaveFiles.Value.Count) == 0)
        {
            Skip = needs == LocalCardFixtures.Cards
                ? "No memory card a SOURCE.txt names is on this PC (Documents\\Loadout-Card-Fixtures)."
                : "No save file is on this PC (Documents\\Loadout-Card-Fixtures\\SaveFiles).";
        }
    }

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Loadout-Card-Fixtures");

    private static IEnumerable<string> Cards() =>
        Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, "*", new EnumerationOptions { RecurseSubdirectories = true })
                .Where(path => Path.GetExtension(path).ToUpperInvariant() is ".PS2" or ".BIN")
            : [];

    // What the SOURCE.txt beside a card says of its check; null for a card whose SHA-256 it doesn't name, and for one that
    // can't be read now (locked, or gone since it was listed), which discovery skips, so the attribute never fails on this
    // PC's files.
    private static string? Says(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(file));
            var line = File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, "SOURCE.txt"))
                .FirstOrDefault(line => line.Contains(sha256, StringComparison.OrdinalIgnoreCase));
            return Array.Find(Checks, check => line?.Contains($"check: {check}", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
