using System.Text.RegularExpressions;

namespace Loadout.Core;

/// <summary>
/// Names a page, a button or a document had before stay nowhere, so nobody is sent to a button that isn't there: not in the app, its documents
/// or the notes in its code, which the next text is copied from. What is released keeps the names it had.
/// </summary>
public sealed partial class OldNamesTests
{
    private static readonly string[] Kinds = [".cs", ".xaml", ".md", ".txt", ".c", ".h", ".ps1", ".py", ".yml", ".csproj", ".props"];

    private static readonly string[] Folders = ["src", "tests", "tools", "docs", "ps2", ".github"];

    [Fact]
    public void NothingSaysTheOldNameOfFindThePs2()
    {
        var said = new List<string>();
        var read = 0;
        foreach (var (name, text) in Texts())
        {
            read++;
            said.AddRange(OldButton().Matches(text).Select(match => name + ": " + Around(text, match.Index)));
        }

        Assert.InRange(read, 500, 5000);
        Assert.Empty(said);
    }

    // "Backup" is what a backup is called and a picker's label; as the page's name it stood with its key, or as "the … page".
    [Fact]
    public void NothingSaysTheOldNameOfBackUpDiscs()
    {
        Assert.Empty(Texts().SelectMany(file => OldPage().Matches(file.Text).Select(match => file.Name + ": " + Around(file.Text, match.Index))));
        Assert.Contains("open **Back up discs** (Ctrl+3)", File.ReadAllText(Path.Combine(Root(), "docs", "back-up-discs.md")), StringComparison.Ordinal);
    }

    // The looks themselves: they see the name over a line's end too, and leave the code's own names alone. Put together, as this file is read as well.
    [Theory]
    [InlineData("press Find", " Bay.", true)]
    [InlineData("press **Find", " Bay**", true)]
    [InlineData("/// the page's Find", "\r\n    /// Bay, as", true)]
    [InlineData("Find", "Bay" + "Command", false)]
    [InlineData("Loadout finds", " Bay", false)]
    public void TheOldButtonIsSeen(string start, string end, bool seen) => Assert.Equal(seen, OldButton().IsMatch(start + end));

    [Theory]
    [InlineData("open **Backup", "** (Ctrl+3)", true)]
    [InlineData("the Backup", " page", true)]
    [InlineData("Backup", " folder", false)]
    [InlineData("its **Backup", "** picker", false)]
    public void TheOldPageIsSeen(string start, string end, bool seen) => Assert.Equal(seen, OldPage().IsMatch(start + end));

    // Every text of the repository, this PC's builds and others' code aside; of the changelog, what isn't released yet.
    private static IEnumerable<(string Name, string Text)> Texts()
    {
        var root = Root();
        foreach (var path in Directory.EnumerateFiles(root)
            .Concat(Folders.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))))
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!Kinds.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || name.Split('/').Any(part => part is "bin" or "obj" or "build" or "third_party"))
            {
                continue;
            }

            var text = File.ReadAllText(path);
            yield return (name, name == "CHANGELOG.md" ? Unreleased(text) : text);
        }
    }

    private static string Unreleased(string changelog)
    {
        var released = Released().Match(changelog);
        Assert.True(released.Success, "No released part in the changelog.");
        return changelog[..released.Index];
    }

    private static string Around(string text, int at) => text[Math.Max(0, at - 40)..Math.Min(text.Length, at + 40)].ReplaceLineEndings(" ");

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Loadout.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("The repository's root was not found.");
    }

    [GeneratedRegex(@"\bFind(?:\s|//+)+Bay\b")]
    private static partial Regex OldButton();

    [GeneratedRegex(@"\bBackup(?:\*\*)? (?:\(Ctrl|page\b)")]
    private static partial Regex OldPage();

    [GeneratedRegex(@"^## \d", RegexOptions.Multiline)]
    private static partial Regex Released();
}
