using System.Text.RegularExpressions;

namespace Loadout.Docs;

/// <summary>
/// Keeps the README and the pages under docs/ true to the app: what Loadout downloads, the labels they name, and the files they link to.
/// A failure here means they need the same change the code got.
/// </summary>
public partial class ReadmeTests
{
    // Bold phrases in the README that aren't Loadout's own labels: its parts' names, the PS2's requirements, OPL's menu.
    private static readonly string[] NotLabels =
    [
        "Loadout for PS2",
        "Loadout Bay for PS2",
        "Settings → HDD Device Start Mode",
        "Settings → Applications Start Mode",
        "Cover Art",
        "Settings → BDM Start Mode",
        "Save Changes",
    ];

    private static readonly string[] Counts = ["no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];

    private static readonly string Root = FindRoot();

    private static readonly string Readme = File.ReadAllText(Path.Combine(Root, "README.md"));

    // The pages under docs/ that hold what the README's long parts used to: their labels, links and phrases are guarded like the README's.
    private static readonly string[] DocsPages =
    [
        "docs/memory-cards.md", "docs/apps.md", "docs/ps2-setup.md", "docs/installed-games.md", "docs/requirements.md", "docs/get-started.md", "docs/back-up-discs.md",
        "docs/install-games.md", "docs/downloads.md",
    ];

    private static readonly string DownloadsPage = File.ReadAllText(Path.Combine(Root, "docs", "downloads.md")).ReplaceLineEndings("\n");

    private static readonly string MemoryCardsPage = File.ReadAllText(Path.Combine(Root, "docs", "memory-cards.md"));

    // The README and the docs pages as (name, text) pairs.
    private static IEnumerable<(string Name, string Text)> Pages() =>
        DocsPages.Select(page => (page, File.ReadAllText(Path.Combine(Root, page)))).Prepend(("README.md", Readme));

    [Fact]
    public void EveryPlaceLoadoutDownloadsFromIsInWhatLoadoutDownloads()
    {
        var section = DownloadsPage;
        var sources = Directory.EnumerateFiles(Path.Combine(Root, "src", "Loadout.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .SelectMany(path => File.ReadLines(path).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)))
            .SelectMany(line => WebAddress().Matches(line).Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();

        Assert.NotEmpty(sources);
        foreach (var source in sources)
        {
            var named = NamedBy(new Uri(source));
            Assert.True(section.Contains(named, StringComparison.Ordinal), $"Loadout downloads from {source}, but docs/downloads.md doesn't name \"{named}\".");
        }
    }

    [Fact]
    public void WhatLoadoutDownloadsCountsItsItems()
    {
        var section = DownloadsPage[..DownloadsPage.IndexOf("\n## ", StringComparison.Ordinal)];
        var items = section.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal));
        var said = Regex.Match(section, @"goes online for (\w+) things only");

        Assert.True(said.Success, "docs/downloads.md no longer says how many things Loadout goes online for.");
        Assert.Equal(Counts[items], said.Groups[1].Value);
    }

    [Fact]
    public void WhatLoadoutDownloadsNamesTheAppsCheckedAgainstASha256LoadoutCarries()
    {
        var section = DownloadsPage;
        var pinned = Loadout.Apps.KnownApps.All.Where(app => app.Pinned is not null).ToList();

        Assert.NotEmpty(pinned);
        Assert.Contains("the SHA-256 Loadout carries", section, StringComparison.Ordinal);
        Assert.DoesNotContain("takes none that GitHub gives no SHA-256 for", section, StringComparison.Ordinal);
        foreach (var app in pinned)
        {
            Assert.True(section.Contains(app.Title, StringComparison.Ordinal), $"Loadout carries the SHA-256 of {app.Title}'s file, but docs/downloads.md doesn't name {app.Title}.");
        }
    }

    [Fact]
    public void EveryLabelTheReadmeNamesIsInTheApp()
    {
        // The Apps page's labels that depend on what is on the PS2, such as "Put on the hard disk…", are in Core's AppsPage;
        // the plain words OPL's settings tab names the start modes with, such as "USB games", in Core's OplForm; Settings'
        // rows of the saves backups, such as "Automatic backups", and the Memory cards tab's buttons, links and menu items,
        // such as "Copy to…", in Core's CardTexts, which the window shows; the Files tab's in its FolderActions, PlaceMenu and FilesTexts;
        // the button that looks for the PS2 in BaySearch, Forget… beside a PS2 in Ps2Texts; the links that put Loadout Bay on a USB stick in BayStickTexts.
        var app = Directory.EnumerateFiles(Path.Combine(Root, "src", "Loadout.App"), "*.*", SearchOption.AllDirectories)
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Apps", "AppsPage.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Setup", "OplForm.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Cards", "CardTexts.Backups.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Cards", "CardTexts.Tab.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Cards", "CardTexts.DeleteCard.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Bay", "BaySearch.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Bay", "BayStickTexts.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Bay", "Ps2Texts.Controls.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Files", "FolderActions.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Files", "PlaceMenu.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Files", "FilesTexts.Jobs.cs"))

            // Change size…, Finish and Leave it.
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Files", "FilesTexts.OplPane.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Files", "FilesTexts.OplRun.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Files", "FilesTexts.Panes.cs"))

            // Find a game, Change title… and Show its saves.
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Library", "GamesTexts.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Images", "InstallTexts.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Cards", "CardTexts.OtherPages.cs"))
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Core", "LogFile.cs"))

            // Change picture… and its window.
            .Append(Path.Combine(Root, "src", "Loadout.Core", "Artwork", "OwnPictureTexts.cs"))
            .Where(path => !IsBuildOutput(path) && (path.EndsWith(".xaml", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal)))
            .SelectMany(path => Quoted().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value.Replace("_", string.Empty, StringComparison.Ordinal)))
            .ToHashSet(StringComparer.Ordinal);

        // Its partition's name is the PS2's.
        app.Add(Loadout.Files.FilesTexts.SwitchOplLink("+OPL", back: true));

        foreach (var (name, text) in Pages())
        {
            foreach (var label in Bold().Matches(text).Select(m => m.Groups[1].Value).Distinct().Except(NotLabels))
            {
                Assert.True(app.Contains(label) || app.Contains(label + "…"), $"{name} names **{label}**, but the app has no such label.");
            }
        }
    }

    [Fact]
    public void TheMemoryCardsPageNamesSettingsRowsOfTheSavesBackups()
    {
        // docs/memory-cards.md names Settings' two rows, as the window labels them, and what the automatic backups keep.
        Assert.Contains("**" + Loadout.Cards.CardTexts.SavesBackupsRow + "**", MemoryCardsPage, StringComparison.Ordinal);
        Assert.Contains("**" + Loadout.Cards.CardTexts.AutoBackupsRow + "**", MemoryCardsPage, StringComparison.Ordinal);
        Assert.Contains("the newest 5 versions of each save, one file each, and its first", MemoryCardsPage, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMemoryCardsPageNamesTheMemoryCardsActions()
    {
        // docs/memory-cards.md names what the Memory cards tab does, as the tab labels it: Back up the whole card, Copy
        // to…, its box that moves the saves, Add from a file… and Backups on this PC.
        static string Plain(string label) => label.Replace("_", string.Empty, StringComparison.Ordinal);
        var box = Plain(Loadout.Cards.CardTexts.DeleteAfterBox(2, "memory card 1"));
        Assert.Contains("**" + Plain(Loadout.Cards.CardTexts.BackUpWholeCardItem) + "**", MemoryCardsPage, StringComparison.Ordinal);
        Assert.Contains("**" + Plain(Loadout.Cards.CardTexts.CopyToButton) + "**", MemoryCardsPage, StringComparison.Ordinal);
        Assert.Contains("\"" + box[..box.IndexOf(" (", StringComparison.Ordinal)] + "\"", MemoryCardsPage, StringComparison.Ordinal);
        Assert.Contains("**" + Plain(Loadout.Cards.CardTexts.AddButton) + "**", MemoryCardsPage, StringComparison.Ordinal);
        Assert.Contains(Loadout.Cards.CardTexts.BackupsOnThisPc, MemoryCardsPage, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReadmeLinksToEveryDocsPage()
    {
        foreach (var page in DocsPages)
        {
            Assert.Contains("](" + page + ")", Readme, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryFileTheReadmeLinksToIsThere()
    {
        // The README's links are relative to the repository's root, the docs pages' to their own folder.
        foreach (var (name, text) in Pages())
        {
            var folder = Path.GetDirectoryName(Path.Combine(Root, name))!;
            foreach (var link in LocalLink().Matches(text).Select(m => m.Groups[1].Value))
            {
                var path = link.Split('#')[0];
                Assert.True(File.Exists(Path.Combine(folder, path)), $"{name} links to {link}, which is not in the repository.");
            }
        }
    }

    // How the README names a source: a GitHub repository by owner/name, Loadout's own releases as GitHub's, anything else by host.
    private static string NamedBy(Uri source)
    {
        var parts = source.AbsolutePath.Trim('/').Split('/');
        return source.Host switch
        {
            "api.github.com" => "releases from GitHub",
            "github.com" or "raw.githubusercontent.com" => parts[0] + "/" + parts[1],
            _ => source.Host,
        };
    }

    private static string Section(string heading)
    {
        var start = Readme.IndexOf("## " + heading, StringComparison.Ordinal);
        Assert.True(start >= 0, $"README has no \"{heading}\" section.");
        var end = Readme.IndexOf("\n## ", start + 3, StringComparison.Ordinal);
        return Readme[start..(end < 0 ? Readme.Length : end)].Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    // The README's steps, and each of them on its page; the first start on the PS2 begins with the stick that Loadout writes, on Installed Games' card and,
    // for another PS2, in Settings, and with one download.
    [Fact]
    public void TheFirstStartIsByTheStickLoadoutWrites()
    {
        static List<string> Steps(string section) => [.. section.Split('\n').Where(line => line.Length > 1 && char.IsDigit(line[0]) && line[1] == '.')];
        string Page(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path])).ReplaceLineEndings("\n");
        var (link, inSettings) = ("**" + Loadout.Bay.BayStickTexts.Link + "**", "**" + Loadout.Bay.BayStickTexts.SettingsLink + "**");
        var getStarted = Page("docs", "get-started.md");
        var (inShort, all) = (Steps(Section("Get started")), Steps(getStarted[..getStarted.IndexOf("\n### ", StringComparison.Ordinal)]));

        Assert.Equal((7, 8), (inShort.Count, all.Count));

        // OPL's list of the hard disk is off until it is turned on, and makes the partition the rest needs.
        Assert.Contains("HDD Device Start Mode", inShort[0], StringComparison.Ordinal);
        Assert.Contains("HDD Device Start Mode", all[0], StringComparison.Ordinal);
        Assert.Contains("win-x64.zip", inShort[1], StringComparison.Ordinal);
        Assert.Contains("win-x64.zip", all[1], StringComparison.Ordinal);
        Assert.Contains(link, inShort[2], StringComparison.Ordinal);
        Assert.Contains(link, all[2], StringComparison.Ordinal);

        // The link on Installed Games goes once a PS2 has connected.
        Assert.Contains(inSettings, all[2], StringComparison.Ordinal);
        Assert.Contains("You need only the first.", DownloadsPage, StringComparison.Ordinal);
        foreach (var page in new[] { Page("docs", "installed-games.md"), Page("ps2", "README.md") })
        {
            Assert.Contains(link, page, StringComparison.Ordinal);
            Assert.Contains(inSettings, page, StringComparison.Ordinal);
        }
    }

    // What the README is for: what Loadout does, what it needs, how to start. The rest is on the pages it links to.
    [Fact]
    public void TheReadmeIsShort()
    {
        var words = Readme.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        Assert.True(words <= 1400, $"The README has {words} words. Put the details on a page under docs/ and link to it.");
    }

    // A link to a heading on another page, or on its own, leads to one that is there.
    [Fact]
    public void EveryHeadingThePagesLinkToIsThere()
    {
        foreach (var (name, text) in Pages())
        {
            var folder = Path.GetDirectoryName(Path.Combine(Root, name))!;
            foreach (var link in HeadingLink().Matches(text).Select(m => (Page: m.Groups[1].Value, Heading: m.Groups[2].Value)))
            {
                var page = link.Page.Length == 0 ? text : File.ReadAllText(Path.Combine(folder, link.Page));
                var headings = page.Split('\n').Where(line => line.StartsWith('#')).Select(line => Anchor(line.TrimStart('#').Trim())).ToList();
                Assert.True(headings.Contains(link.Heading), $"{name} links to {link.Page}#{link.Heading}, but no heading there has that name.");
            }
        }
    }

    // GitHub's anchor of a heading: small letters, spaces as hyphens, other signs left out.
    private static string Anchor(string heading) =>
        string.Concat(heading.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Replace(' ', '-');

    // "How to get started" on Installed Games opens the README there.
    [Fact]
    public void TheAppsLinkToGetStartedIsAHeading()
    {
        var about = File.ReadAllText(Path.Combine(Root, "src", "Loadout.App", "ViewModels", "AboutViewModel.cs"));

        Assert.Contains("GetStartedUrl = RepositoryUrl + \"#get-started\";", about, StringComparison.Ordinal);
        Assert.Contains("\n## Get started\r\n", Readme.ReplaceLineEndings("\r\n"), StringComparison.Ordinal);
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Loadout.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository's root (Loadout.slnx) was not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex("\"(https?://[^\"]+)\"")]
    private static partial Regex WebAddress();

    [GeneratedRegex("\"([^\"\\r\\n]*)\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"\]\((?!https?:|#)([^)\s]+)\)")]
    private static partial Regex LocalLink();

    [GeneratedRegex(@"\]\((?!https?:)([^)\s#]*)#([^)\s]+)\)")]
    private static partial Regex HeadingLink();
}
