using System.Text.RegularExpressions;

namespace Loadout.Core;

/// <summary>
/// One form for numbers and one for dates, in the app as in the README: "4.8 MB", "24 Dec 2026, 22:52". The app is in English, so neither follows the
/// region Windows is set to, where they would be "4,8 MB" and "24 дек 2026". Only names are sorted and compared as the PC's language does.
/// </summary>
public sealed partial class OneFormatTests
{
    // How many lines above a number the string it is in may begin.
    private const int Above = 14;

    [Fact]
    public void NoTextFollowsTheRegionOfThisPc()
    {
        var read = 0;
        Assert.Empty(Sources().SelectMany(file =>
        {
            read++;
            return file.Lines.Where(line => OfThisPc().IsMatch(line)).Select(line => file.Name + ": " + line.Trim());
        }));
        Assert.InRange(read, 300, 3000);
    }

    // An interpolated string takes the PC's own form unless it is told another: string.Create(CultureInfo.InvariantCulture, $"…") does.
    [Fact]
    public void EveryNumberAndDateIsToldItsForm() => Assert.Empty(Sources().SelectMany(file => file.Lines
        .Where((line, at) => Formatted().IsMatch(line) && !file.Lines.Take(at + 1).TakeLast(Above).Any(near => near.Contains("CultureInfo.InvariantCulture", StringComparison.Ordinal)))
        .Select(line => file.Name + ": " + line.Trim())));

    [Theory]
    [InlineData("text.ToString(\"0.0\", CultureInfo.CurrentCulture)", true)]
    [InlineData("rows.Sort(StringComparer.CurrentCultureIgnoreCase)", false)]
    [InlineData("string.Equals(a, b, StringComparison.CurrentCulture)", false)]
    public void WhatFollowsThePcIsSeen(string line, bool seen) => Assert.Equal(seen, OfThisPc().IsMatch(line));

    [Theory]
    [InlineData("$\"{size:0.0} GB\"", true)]
    [InlineData("$\"{made:d MMM yyyy}\"", true)]
    [InlineData("count.ToString(\"N0\")", true)]
    [InlineData("Guid.NewGuid().ToString(\"N\")", false)]
    [InlineData("$\"{share * 100:0}%\"", false)]
    [InlineData("$\"{files.Name}\"", false)]
    public void AFormWithoutItsRegionIsSeen(string line, bool seen) => Assert.Equal(seen, Formatted().IsMatch(line));

    private static IEnumerable<(string Name, string[] Lines)> Sources()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var slash = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(slash + "obj" + slash, StringComparison.Ordinal) && !path.Contains(slash + "bin" + slash, StringComparison.Ordinal))
            .Select(path => (Path.GetFileName(path), File.ReadAllLines(path)));
    }

    [GeneratedRegex(@"(?<!StringCompar(er|ison)\.)Current(UI)?Culture")]
    private static partial Regex OfThisPc();

    [GeneratedRegex(@"\{[^{}""]*:(N\d|0\.[0#]+|#[^}""]*|d MMM[^}""]*|[tTgGfFdD]|HH[^}""]*|yyyy[^}""]*|P\d?)\}|\.ToString\(""(?!N""\))[^""]+""\)")]
    private static partial Regex Formatted();
}
