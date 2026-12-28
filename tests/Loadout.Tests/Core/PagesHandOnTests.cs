using System.Text.RegularExpressions;
using Loadout.Bay;

namespace Loadout.Core;

/// <summary>
/// What the App's pages and its window must hand on to each other, by their source, where no test of Loadout.App.Tests holds it by what it does.
/// Each of these compiles when it is lost, and then a check is silently gone.
/// </summary>
public sealed partial class PagesHandOnTests
{
    [Fact]
    public void TheWindowAsksTheAppsOneListBeforeItUpdatesOrCloses()
    {
        // The window itself is in no test: what it hands on is.
        var window = Source("Views", "MainWindow.xaml.cs");
        Has(Method(window, "private void ShowUpdate("), "            model.UpdateWaits,\n");
        Has(Method(window, "protected override void OnClosing("), "model.CloseWarning() is { } warning");
        Has(window, "DiskLook.Windows,");
    }

    // "Leave PS2 Setup?" is left with a yes alone, and Send to PS2 goes to the PS2 its games are of.
    [Fact]
    public void WhatPs2SetupAndArtworkAreHanded()
    {
        var main = Page("MainViewModel.cs");
        Has(main, "setup.LeaveQuestion() is { } leave && !_confirm(leave)");
        Has(main, "() => (IReadOnlyList<Loadout.Drives.DriveGame>?)DriveGames?.Games ?? [], () => Installed.Listed)");

        // The PS2 its games were read from as Send was pressed, or the window for a picture opened, not as the turn comes or the question is answered.
        var artwork = Page("ArtworkViewModel.cs");
        Has(artwork, "var (host, ps2) = (_hostFor().Trim(), _ps2());");
        Has(artwork, "CountReplacedAsync(host, games, _cache, ps2: ps2,");
        Has(artwork, "cancellationToken: work.Token, ps2: ps2);");
        Has(Page("ArtworkViewModel.Pictures.cs"), "var (drive, ps2, host, to) = (_drive(), _ps2(), _hostFor().Trim(), TargetKey);");
    }

    // A page's own read of another PS2 drops what was changed for the last one, with a word, on whichever way it came to read.
    [Fact]
    public void ChangesForAnotherPs2AreDroppedWithAWord()
    {
        var setup = Page("SetupViewModel.cs");
        var read = Method(setup, "private async Task<string?> ReadAsync(");
        var asks = read.IndexOf("_madeFor?.Other(ListedPs2.Of(host, read.Info))", StringComparison.Ordinal);
        Assert.InRange(asks, 1, read.IndexOf("Show(read, drop || other is not null, cards, connect);", StringComparison.Ordinal));
        Has(read, "SetupTexts.ChangesForAnotherPs2(");

        // Each tab that had some keeps the word, whichever is shown.
        Has(read, "_news[i] = unsaved[i] ? Status : _news[i];");
        Has(Method(setup, "private void Show(SetupSnapshot read, bool drop"), "_madeFor = ListedPs2.Of(read.Host, read.Info);");

        // Another page that leads here for its own PS2 connects as a person does, who is asked about them first.
        Has(setup, "ConnectsTo(ps2))) && ConnectAgain();");
        Has(Method(setup, "internal bool ConnectAgain("), "ConnectCommand.Execute(null);");
        Has(Method(setup, "private async Task ConnectAsync(bool looks)"), "if (drop && !Confirm(AsQuestion(SetupTexts.ReadAgain(OplChanges, MenuChanges))))");

        // The restore of a cut save has news of its own after that read, which says it too.
        var restore = Method(setup, "private async Task RestoreCutShortAsync(");
        Has(restore, "dropped = await ReadAsync(host, drop: false);");
        Assert.Equal(4, Regex.Count(restore, @"PageStatus\.\w+\(\w+(\.\w+)?, Then\("));
    }

    // A game's modes are read as they are saved: only from the PS2 the list is of.
    [Fact]
    public void AGamesModesAreReadFromTheListsPs2()
    {
        var read = Method(Page("InstalledGamesViewModel.cs"), "private async Task ReadSettingsAsync(");
        Has(read, "var host = _hostFor().Trim();");
        Has(read, "BayGameChanges.ReadSettingsAsync(ListRead(), host, game)");
    }

    // An unfinished file that Connect leaves in OPL's partition is told.
    [Fact]
    public void AnUnfinishedFileThatStaysIsLogged()
    {
        var clears = Method(Page("InstalledGamesViewModel.cs"), "private async Task ClearLeftoversAsync(");
        Has(clears, "leftovers.Where(file => file.Stays)");
        Has(clears, "_log.Add(file.StaysLine);");
    }

    // Installed Games' "Put Loadout Bay on the hard disk…" is off while a job of PS2 Setup's tabs runs, as the Apps page refuses it then, and on
    // again once that ends.
    [Fact]
    public void PuttingLoadoutBayOnTheHardDiskWaitsForPs2SetupsJobs()
    {
        var main = Page("MainViewModel.cs");
        Has(main, "Installed.PutBayWaits = () => Loadout.Setup.SetupBusy.PutBayWaits(InstallsOnPs2(), Apps.IsBusy && !Installed.IsPuttingBay, Setup.MemoryCards.JobUsesBay || Setup.Files.JobRuns);");
        Assert.Matches(@"nameof\(SetupViewModel\.IsBusy\) or nameof\(SetupViewModel\.CancelTip\)\)\s+\{\s+Apps\.BayBusyChanged\(\);\s+Installed\.BayBusyChanged\(\);", main);
        Assert.Matches("ToolTip=\"\\{Binding PutBayTip\\}\"\\s+ToolTipService.ShowOnDisabled=\"True\"\\s+IsEnabled=\"\\{Binding CanPutBay\\}\"", Source("Views", "MainWindow.xaml"));
    }

    // Install's table starts with what a person looks for; the others are a right-click on a heading away, or in the rows' own menu.
    [Fact]
    public void InstallsTableStartsWithSixColumns()
    {
        var page = Source("Views", "MainWindow.xaml");
        var queue = page[page.IndexOf("AutomationProperties.Name=\"Install queue\"", StringComparison.Ordinal)..];
        queue = queue[..queue.IndexOf("</GridView>", StringComparison.Ordinal)];
        var columns = Regex.Matches(queue, "<GridViewColumn Header=\"(?<name>[^\"]+)\"(?<rest>[^>]*)>");
        string[] Named(bool hidden) => [.. columns.Where(column => column.Groups["rest"].Value.Contains("TableColumns.HiddenAtFirst=\"True\"", StringComparison.Ordinal) == hidden).Select(column => column.Groups["name"].Value)];
        Assert.Equal(["File", "Disc ID", "Title", "Size", "Status", "Detail"], Named(hidden: false));
        Assert.Equal(["Media", "Installation", "Duplicate"], Named(hidden: true));
        Assert.Equal(3, Regex.Count(queue, "TableColumns\\.Optional=\"True\""));
        Has(Page("InstallViewModel.cs"), "new ScanInput(dialog.FolderName, ScanDepth.DirectoryRecursive)");
    }

    [Fact]
    public void TheFilesTabsCardSaysThatAGameInstalls()
    {
        var setup = Page("SetupViewModel.cs");
        Has(setup, "_files.ShowNoRead(_installing() ? Loadout.Files.NoFolder.Installing :");
        Has(Method(setup, "public void BayBusyChanged()"), "FilesWithoutRead();");
    }

    [Fact]
    public void WhatRunsNamesTheFoldersItWritesTo()
    {
        // Apps copies a start-up menu to this PC before it adds Loadout Bay to it: a stick with that folder on it stays in.
        var runs = Page("MainViewModel.Running.cs");
        var apps = runs[runs.IndexOf("JobKind.Apps =>", StringComparison.Ordinal)..runs.IndexOf("JobKind.InstalledGames =>", StringComparison.Ordinal)];
        Has(apps, "Setup.CopiesRoot())");
        Assert.DoesNotContain("OnPs2", apps, StringComparison.Ordinal);
        Has(Page("AppsViewModel.cs"), "_copies, CopiesRoot(),");
    }

    [Fact]
    public void EveryCopyOnThisPcGoesToTheFolderSettingsHasNow()
    {
        // Asked for at each copy, never once at the start: a change in Settings counts from the next one on.
        var main = Page("MainViewModel.cs");
        Has(main, "string FilesFolderNow() => settingsStore.Load().FilesFolderOrDefault();");
        Has(main, "string SettingsCopies() => Loadout.Setup.SetupCopies.RootIn(FilesFolderNow());");
        Assert.DoesNotContain("RootIn(Settings.FilesFolder)", Page("MainViewModel.Running.cs"), StringComparison.Ordinal);
        Has(Method(Page("SettingsViewModel.cs"), "private void ChangeFilesFolder("), "Loadout.Files.FilesFolder.WhyNot(change.Folder) is { } why");
        Assert.Equal(2, Regex.Count(main, @"PcCopies = pcCopies,\s+CopiesRoot = SettingsCopies\b"));
        Has(main, "FilesFolder = FilesFolderNow,");
        Has(main, "new Loadout.Files.PcCopies(FilesFolderNow, filesStore,");
        Has(main, "Settings.FilesFolderIsUsed = () => Setup.IsBusy || Apps.IsBusy;");
        Has(main, "Settings.FilesFolderChanged += (_, before) => Setup.Files.FilesFolderChanged(before);");
        Has(Page("SetupViewModel.cs"), "read, request, Copies, CopiesRoot(),");
        Has(Method(Page("SetupViewModel.cs"), "public QuestionLink? CopyLink("), "SetupRestore.FolderLink(version, CopiesRoot())");

        // The row in Settings, off with its reason.
        Assert.Matches("ToolTip=\"\\{Binding FilesFolderTip\\}\"\\s+ToolTipService.ShowOnDisabled=\"True\"\\s+IsEnabled=\"\\{Binding CanChangeFilesFolder\\}\"", Source("Views", "MainWindow.xaml"));
    }

    // Settings' folders one after another under one line, what belongs to the saves next, and the conversions last; DRIVES only with a drive in it.
    // Back up discs keeps in More what is needed now and then, and its right-click menu has everything.
    [Fact]
    public void SettingsAndBackUpDiscsShowWhatIsNeededFirst()
    {
        var window = Source("Views", "MainWindow.xaml");
        void InOrder(string from, string to, params string[] texts)
        {
            var start = window.IndexOf(from, StringComparison.Ordinal);
            var part = window[start..window.IndexOf(to, start, StringComparison.Ordinal)];
            var at = texts.Select(text => part.IndexOf(text, StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(-1, at);
            Assert.Equal(at.Order(), at);
        }

        InOrder(
            "Content=\"{Binding Backups}\"",
            "Content=\"{Binding Appearance}\"",
            "Text=\"Where Loadout keeps its copies on this PC.\"",
            "Text=\"Disc copies\"",
            "CardTexts.SavesBackupsRow}",
            "files:FilesFolder.Row}",
            "CardTexts.AutoBackupsRow}",
            "Text=\"Conversions\"");
        Assert.Matches(@"<StackPanel DataContext=""\{Binding DataContext\.DriveSettings, [^""]*""\s+Visibility=""\{Binding HasRows, Converter=\{StaticResource VisibleWhenTrue\}\}"">", window);
        InOrder(
            "Content=\"Open _folder\"",
            "AutomationProperties.Name=\"Backed-up discs\"",
            "Content=\"D_elete…\"",
            "Content=\"{Binding InstallLabel}\"",
            "Content=\"_More ▾\"",
            "IsEnabled=\"{Binding HasMore}\"",
            "Header=\"Show _report\"",
            "Header=\"Sa_ve report…\"",
            "<Separator />",
            "Header=\"Convert to _CHD\"",
            "Header=\"Convert to IS_O/BIN\"",
            "</c:CommandBarPanel>");
        InOrder(
            "AutomationProperties.Name=\"Backed-up discs\"",
            "</ListView.ContextMenu>",
            "Header=\"Show _report\"",
            "Header=\"Sa_ve report…\"",
            "Header=\"Show in _folder\"",
            "Header=\"Convert to _CHD\"",
            "Header=\"Convert to IS_O/BIN\"",
            "Header=\"{Binding InstallLabel}\"",
            "Header=\"D_elete…\"",
            "Header=\"Select _all\"");
    }

    [Fact]
    public void ClosingGoesByTheOneListAndNeverPastAStepNothingStops()
    {
        var closing = Method(Source("Views", "MainWindow.xaml.cs"), "protected override void OnClosing(");
        string[] order = ["if (cardJob?.Wait is", "if (model.CloseWaits() is", "if (cardJob?.Ask is", "if (model.CloseWarning() is", "if (model.CloseQuestion() is", "model.Setup.Files.JobRuns)", "CloseAfterJobAsync(model)"];
        var at = order.Select(line => closing.IndexOf(line, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, at);
        Assert.Equal(at.Order(), at);

        // A delete takes nothing new while a question stands, and goes on only where the window stays.
        Assert.InRange(closing.IndexOf("model.Setup.Files.Hold();", StringComparison.Ordinal), 1, at[0]);
        Assert.Matches(
            @"\(e\.Cancel, closes, _closesOnceDone\) = \(true, true, true\);\s+_ = CloseAfterJobAsync\(model\);\s+\}\s+if \(e\.Cancel && !closes\)\s+\{\s+model\.Setup\.Files\.GoOn\(\);",
            closing);

        // The X pressed again while that job ends asks nothing: a no would leave a window that closes unasked, whatever runs then.
        Assert.Matches(@"^[^{]*\{\s+if \(_closesOnceDone && !_closeWithoutAsking\)\s+\{[^}]*e\.Cancel = true;\s+base\.OnClosing\(e\);\s+return;\s+\}", closing);
        Has(Page("MainViewModel.Running.cs"), "with { Alone = Setup.Files.ClosingAlone, Wait = Setup.Files.ClosingWaits }");
    }

    [Fact]
    public void ADropIsWorkedOnOnceTheProgramItCameFromHasItsAnswer()
    {
        var drop = Method(Source("Views", "FilesPanel.Drop.cs"), "private void Drag_OnDrop(");
        Assert.Matches(@"Dispatcher\.BeginInvoke\(\(\) =>\s+\{[^}]*Tab\?\.Drop\(into, paths\);\s+\}\);", drop);

        // Over the places and the whole side of the folder, and never while a question stands over the window.
        Assert.Equal(2, Regex.Count(Source("Views", "FilesPanel.xaml"), "AllowDrop=\"True\"\\s+DragEnter=\"Drag_OnOver\"\\s+DragOver=\"Drag_OnOver\"\\s+DragLeave=\"Drag_OnLeave\"\\s+Drop=\"Drag_OnDrop\""));
        Has(Source("Views", "FilesPanel.Drop.cs"), "var asks = ComponentDispatcher.IsThreadModal;");
    }

    [Fact]
    public void InstalledGamesFollowsOplsVmcFolder()
    {
        var list = Method(Page("CardsTabViewModel.Ps2.cs"), "private void List(");
        Assert.Matches(@"if \(cards\.OplListed\)\s+\{[^}]*_services\.OplCardsRead\(cards\.OplCards, ps2\);", list);
        Has(list, "var ps2 = Listed!;");
        Has(Page("CardsTabViewModel.Ps2.cs"), "private ListedPs2? Listed => _host is { } host ? ListedPs2.Of(host, _consoleKey, _snapshot?.Info.OplPartition) : null;");
        Has(Page("MainViewModel.cs"), "(there, ps2) => Installed.CardFilesRead(there, ps2))");
        Has(Page("FilesTabViewModel.Jobs.cs"), "void IFilesPage.CardsChanged() => _setup.MemoryCards.PutRightDone();");
        Has(Page("FilesTabViewModel.Jobs.cs"), "void IFilesPage.AppsChanged() => _setup.AppsTouched();");
    }

    [Fact]
    public void ACardsReadChangesOnlyThatPs2sGamesAndNoTypedTitle()
    {
        var games = Page("InstalledGamesViewModel.cs");
        Has(Method(games, "public void CardFilesRead("), "if (IsConnected && _listed?.Other(ps2) is null)");

        // The game in the editor stays there as its row is made anew, with what was typed.
        var change = Method(games, "private void ReplaceRows(");
        Has(change, "UnsavedEdits());");
        Assert.InRange(change.IndexOf("Games[i] = now;", StringComparison.Ordinal), change.IndexOf("UnsavedEdits()", StringComparison.Ordinal), change.IndexOf("ShowEditsAgain(edits);", StringComparison.Ordinal));
        Has(change, "SelectedGame = now;");

        // A drop that was taken and brought nothing says so.
        Assert.Matches(@"else if \(takes\)\s+\{[^}]*Tab\?\.NothingDropped\(\);", Source("Views", "FilesPanel.Drop.cs"));
    }

    [Fact]
    public void PageRulesOfOneBranchHoldInTheOthersPages()
    {
        // A card whose saves are deleted for good is written to, as with any other delete.
        Has(Method(Page("CardsTabViewModel.Saves.cs"), "private bool WritesTo("), "CardCancelKind.DeleteForGood");

        // Remove says why it is off.
        Assert.Matches("ToolTip=\"\\{Binding RemoveTip\\}\"\\s+ToolTipService.ShowOnDisabled=\"True\"", Source("Views", "MainWindow.xaml"));
    }

    [Fact]
    public void LoadoutNeverTakesTheTestsOwnRecycleBinOrDocuments()
    {
        // Set in Loadout itself, either would delete a person's file for good, or keep their backups where nobody looks.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            Assert.DoesNotMatch(@"(TakesForTests|DocumentsForTests)\s*(\?\?)?=[^=>]", File.ReadAllText(file));
        }
    }

    // Every page's changes go by its own read of the PS2, the partition OPL used then with it (ListedPs2.OplPartition): OplElsewhereTests has each way, and
    // OplTests the pages. A page that made its ListedPs2 without it would write into the partition OPL left, or by an old list's folders into the one OPL
    // uses: so it is made by a name that says which, and each place that goes without it is one of these, with its reason beside it.
    [Fact]
    public void EachPagesChangesKnowWhichPartitionOplUsed()
    {
        var games = Page("InstalledGamesViewModel.cs");
        Has(games, "(_listed, _oplMayBeElsewhere) = (library.Ps2, false);");
        Has(games, "private ListedPs2 ListRead() => _listed ?? ListedPs2.None;");
        Has(Page("AppsViewModel.cs"), "private ListedPs2 Listed => _read is { } read ? ListedPs2.Of(read.Host, read.Info) : ListedPs2.None;");
        var core = Path.Combine(Root(), "src", "Loadout.Core");
        Has(File.ReadAllText(Path.Combine(core, "Setup", "SetupSaver.cs")), "await ListedPs2.Of(read.Host, read.Info).CheckAsync(bay, host, cancellationToken)");
        Has(File.ReadAllText(Path.Combine(core, "Files", "FilesJobs.cs")), "await ListedPs2.Of(host, job.Context.Setup.Info).CheckAsync(bay, host, cancellationToken)");

        Assert.Empty(typeof(ListedPs2).GetConstructors());
        Assert.DoesNotContain(typeof(ListedPs2).GetProperty(nameof(ListedPs2.OplPartition))!.GetAccessors(nonPublic: true), accessor => accessor.ReturnType == typeof(void));
        var src = Path.Combine(Root(), "src");
        string[] without =
        [
            // Only told from another PS2.
            "FilesBrowser.cs", "FilesJobs.cs", "FilesTabViewModel.cs",

            // The connection has it from its page, or each card's own folder says it; the backup writes nothing there.
            "AutoBackupSession.cs", "CardPutRights.cs", "FilesRunner.Partitions.cs", "FilesRunner.cs",

            // The list kept on this PC knows none; an install that waited, and artwork after Loadout's own move, go where OPL is now.
            "InstallTarget.cs", "InstalledGameListStore.cs", "InstalledGamesViewModel.cs",

            // Of several PS2s: the target nothing goes to before a Connect, and the one picked, which nothing was read of yet.
            "InstallTarget.cs", "MainViewModel.Ps2s.cs", "MainViewModel.Ps2s.cs",
        ];
        Assert.Equal(
            without.Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Path.GetFileName(file) != "ListedPs2.cs")
                .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\bWithoutOpl\(").Select(_ => Path.GetFileName(file)))
                .Order(StringComparer.Ordinal));
    }

    // ListedPs2.MayBe takes a PS2 without a key for the one at its address. That is enough to read again, to lead back to a list and to take back that
    // nothing answered (ConnectionIsBack), and for nothing that writes: a connection for a change compares the key, as Installed Games'
    // list does, whatever the other pages take from it.
    [Fact]
    public void NoChangeGoesByAnAddressAlone()
    {
        var src = Path.Combine(Root(), "src");
        Assert.Equal(
            ["AppsViewModel.Ps2s.cs", "GamesReadAgain.cs", "InstalledGamesViewModel.Ps2s.cs", "InstalledGamesViewModel.cs", "OplWay.cs"],
            Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Regex.IsMatch(File.ReadAllText(file), @"\.MayBe\("))
                .Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        Has(Page("InstalledGamesViewModel.cs"), "_oplMayBeElsewhere |= _listed?.MayBe(ps2) == true;");
        Has(File.ReadAllText(Path.Combine(src, "Loadout.Core", "Bay", "ListedPs2.cs")), "if (Other(WithoutOpl(host, now)) is { } other)");
    }

    [Fact]
    public void AChangeToTheHardDiskIsReadAgainByTheGamesPages()
    {
        Has(Page("FilesTabViewModel.Jobs.cs"), "void IFilesPage.DiskChanged(Loadout.Bay.ListedPs2 ps2) => _setup.DiskTouched(ps2);");
        Has(Page("SetupViewModel.cs"), "internal void DiskTouched(ListedPs2 ps2) => DiskChanged?.Invoke(this, ps2);");
        var main = Page("MainViewModel.cs");
        Has(main, "Setup.DiskChanged += (_, ps2) => DiskChanged(ps2);");

        // The Artwork page hears of it too: what it sent may be in a partition that OPL no longer uses (OplTests).
        Assert.Matches(
            @"Installed\.DiskChanged\(ps2\);\s+_gamesAgain\.Changed\(ps2, Installed\.Reached\);\s+ReadDiskAgain\(\);\s+Artwork\.DiskChanged\(ps2\);", Method(main, "private void DiskChanged(ListedPs2 ps2)"));

        // As one of those pages is shown and can connect, and by the one rule of whose list it is (GamesReadAgain): asked only then, as it is asked once.
        var again = Method(main, "private void ReadDiskAgain(");
        Assert.Matches(
            @"if \(!Pages\.Take\(3\)\.Contains\(_selected\) \|\| !Installed\.CanConnect\)\s+\{\s+return;\s+\}\s+if \(_gamesAgain\.Reads\(Installed\.Reached, Setup\.Snapshot is \{ \} read \? ListedPs2\.Of\(read\.Host, read\.Info\) : null, Settings\.Host\)\)\s+\{\s+\(opened \|\| _selected != Pages\[0\] \? Installed\.ReadAgainCommand : Installed\.ReadUnderNewsCommand\)\.Execute",
            again);

        // Also a list that page couldn't read, as before a repair: which PS2 that was comes with the failure of its Connect.
        var games = Page("InstalledGamesViewModel.cs");
        Has(games, "internal ListedPs2? Reached => IsConnected ? _listed : _listNotRead;");
        Assert.Matches(@"SetConnected\(false\);\s+_listNotRead = ex\.ListOf;", Method(games, "private async Task ConnectOnceAsync("));

        // And where the PS2 cleared up a change of OPL's partition, or a Connect found OPL in another one: OplTests runs both.
        Assert.Matches(@"_oplLook\.Settled \+= \(_, ps2\) =>\s+\{[^}]*\bDiskChanged\(ps2\);", main);
        Assert.Matches(
            @"if \(IsOld\(Installed\.Reached, Installed\.ReadInfo\)\)\s+\{\s+DiskChanged\(ps2\);",
            Method(main, "private void ReadOplElsewhere("));
        Assert.Equal((3, 4), (Regex.Count(main, @"ReadDiskAgain\("), Regex.Count(main, @"(?<!\.)\bDiskChanged\((ListedPs2 )?ps2\)")));

        // A memory card in a partition that goes is named by its game, as on Memory cards.
        Has(main, "TitleOf = savedTitle,");
    }

    [Fact]
    public void TheFilesTabsDiskMenusDoWhatTheySay()
    {
        var tab = Page("FilesTabViewModel.cs");
        Assert.DoesNotContain("here yet", tab, StringComparison.Ordinal);
        Has(tab, "new FileCommandItem(command, new RelayCommand(() => Run(command, place.Row.Place)))");
        Has(tab, "FilesTexts.RepairLink => new FilesButton(label, new RelayCommand(Repair)");
        Has(tab, "else if (_files.OffersRepair(news))");
        Has(tab, "Press(_jobs.RepairListAsync())");
        Has(Page("FilesTabViewModel.Actions.cs"), "Press(_jobs.MakePartitionAsync());");
        Assert.Matches(@"case FileCommand\.RemovePartition:\s+RemovePartition\(place\);", Page("FilesTabViewModel.Actions.cs"));
        Has(Page("FilesTabViewModel.Actions.cs"), "Press(_jobs.RemovePartitionAsync(place));");
        Assert.Matches(@"link == Loadout\.Files\.FilesTexts\.RepairLink\)\s+\{\s+Setup\.RepairDiskList\(\);", Page("MainViewModel.cs"));
    }

    // Two rows have Show in Files on a right-click alone: their tooltip says so, and their name for a screen reader.
    [Fact]
    public void ARowWithARightClickMenuSaysSo()
    {
        Assert.Equal("Right-click: Show in Files", Loadout.Cards.CardTexts.ShowInFilesHint);
        Assert.Matches("<DockPanel [^>]*ToolTip=\"\\{Binding ShowInFilesHint\\}\">[^/]*ShowInFilesItem", Source("Views", "OplSettingsPanel.xaml").Replace("<!--", string.Empty, StringComparison.Ordinal));
        Assert.Matches("Text=\"\\{Binding Form\\.Choice\\.Row\\}\"\\s+AutomationProperties\\.Name=\"\\{Binding SettingsFileName\\}\"", Source("Views", "OplSettingsPanel.xaml"));
        Has(Page("OplTabViewModel.cs"), "ShowInFilesHint is { } hint ? form.Choice.Row + \". \" + hint : form.Choice.Row;");
        Assert.Matches("ToolTip=\"\\{x:Static cards:CardTexts\\.ShowInFilesHint\\}\">\\s+<TextBlock", Source("Views", "StartupMenuPanel.xaml"));
        Has(Page("MenuTabViewModel.cs"), "menu.Title + \". \" + Loadout.Cards.CardTexts.ShowInFilesHint");
    }

    // By its Alt and a letter from the list: Esc then gives the keyboard to the button on the Files tab too, as on the other pages. From the heading's
    // own row, by Enter, it goes back to the row.
    [Fact]
    public void AMenuOfTheFilesTabGivesTheKeyboardToItsButton()
    {
        var files = Source("Views", "FilesPanel.xaml.cs");
        Assert.Matches(@"void OpenByButton\(Button button\)\s+\{\s+MainWindow\.FocusToComeBackTo\(button\);\s+OpenMenu\(button\);", files);
        Has(files, "void DiskMenu_OnClick(object sender, RoutedEventArgs e) => OpenByButton((Button)sender);");
        Has(files, "void MenuButton_OnClick(object sender, RoutedEventArgs e) => OpenByButton((Button)sender);");
    }

    [Fact]
    public void ShowInFilesNeverShowsAnotherPs2()
    {
        var show = Method(Page("SetupViewModel.cs"), "internal void ShowInFiles(");
        Assert.InRange(show.IndexOf("ps2?.Other(ListedPs2.Of(read.Host, read.Info)) : null;", StringComparison.Ordinal), 1, show.IndexOf("_files.ShowFile(wirePath)", StringComparison.Ordinal));
        Has(show, "return;");

        // Each tab says which PS2 its file was listed on.
        Has(Page("CardsTabViewModel.Actions.cs"), "_setup.ShowInFiles(onThePs2, ListedPs2.Of(shown.Host, shown.Info));");
        Has(Page("OplTabViewModel.cs"), "_setup.ShowInFiles(file, Loadout.Bay.ListedPs2.Of(shown.Host, shown.Info));");
        Has(Page("MenuTabViewModel.cs"), "_setup.ShowInFiles(file, Loadout.Bay.ListedPs2.Of(shown.Host, shown.Info));");

        // "Open Files" from the list of another PS2 connects again.
        Has(Page("MainViewModel.cs"), "Setup.MustShow(from);");
        Has(Page("SetupViewModel.cs"), "ps2 is not null && IsIdle && !Shows(ps2) && (");
        Has(Page("SetupViewModel.cs"), "private bool Shows(ListedPs2 ps2) => _snapshot is { } read && ps2.Other(ListedPs2.Of(read.Host, read.Info)) is null;");
        foreach (var panel in new[] { "SaveListPanel.xaml", "OplSettingsPanel.xaml", "StartupMenuPanel.xaml" })
        {
            Assert.Matches("ShowInFiles(Item|Command)", Source("Views", panel));
        }
    }

    // Show in Files makes the tab's panel anew, so nobody hears the event of a file asked for: the panel takes it as it is loaded, and a panel that
    // stands takes it at once. The keyboard is on the tab or on the menu's window then, so the rule takes it from anywhere.
    [Fact]
    public void AFileAskedForGetsTheKeyboardAlsoInAPanelMadeAfterIt()
    {
        var show = Method(Page("FilesTabViewModel.cs"), "internal void ShowFile(");
        Assert.InRange(show.IndexOf("_fileAsked = true;", StringComparison.Ordinal), show.IndexOf("if (_files.ShowFile(path))", StringComparison.Ordinal), show.IndexOf("FileAsked?.Invoke(", StringComparison.Ordinal));
        Has(Method(Page("FilesTabViewModel.cs"), "internal bool TakeFileAsked("), "_fileAsked = false;");
        var panel = Source("Views", "FilesPanel.xaml.cs");
        Assert.Matches(@"Loaded \+= \(_, _\) =>\s+\{\s+ShowPlace\(\);\s+TakeFileAsked\(\);", panel);
        Has(panel, "private void OnFileAsked(object? sender, EventArgs e) => TakeFileAsked();");
        Assert.Matches(@"if \(IsLoaded && Tab\?\.TakeFileAsked\(\) == true\)\s+\{\s+_keyboard\.Hold\(KeyboardAfterJob\.AfterFileAsked\);", panel);
    }

    [Fact]
    public void AProgramGoesToTheMenuByTheMenusOwnRules()
    {
        Has(Page("FilesTabViewModel.cs"), "_files.MenuOff = path => (_setup.MenuTab as MenuTabViewModel)?.WhyNotAdd(path);");
        Has(Page("FilesTabViewModel.Actions.cs"), "_setup.AddToStartupMenu(program);");
        var add = Method(Page("MenuTabViewModel.cs"), "internal void AddProgram(");
        Has(add, "WhyNotAdd(wirePath) is not null");
        Assert.InRange(add.IndexOf("session.GuardRefusal(choice) is { } full", StringComparison.Ordinal), 1, add.IndexOf("Edit(session,", StringComparison.Ordinal));
        Assert.DoesNotContain("Save", add, StringComparison.Ordinal);
    }

    // What a page says of a failed connection leaves out the port and Windows' own words, which a report of a fault needs: a line of Logs made
    // of the failure's message alone loses them.
    [Fact]
    public void AFailureOfLoadoutBaysIsWholeOnLogs()
    {
        var sources = Path.Combine(Root(), "src");
        var catches = 0;
        var cut = new List<string>();
        foreach (var path in Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories).Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal)))
        {
            foreach (Match caught in CatchBlock().Matches(File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal)))
            {
                if (!caught.Groups["what"].Value.Contains("LoadoutBayException", StringComparison.Ordinal)
                    && !caught.Groups["what"].Value.Contains("CardPutRightCutException", StringComparison.Ordinal))
                {
                    continue;
                }

                catches++;
                cut.AddRange(Regex.Matches(caught.Groups["does"].Value, @"[lL]og\.Add\([^;]*\b" + caught.Groups["name"].Value + @"\.Message").Select(line => Path.GetFileName(path) + ": " + line.Value));
            }
        }

        Assert.Empty(cut);
        Assert.InRange(catches, 40, 1000);

        // And those that are handed the failure.
        Has(Page("CardsTabViewModel.Jobs.cs"), "\"The PS2's cards couldn't be read: \" + LoadoutBayException.LogTextOf(ex)");
        Has(Method(Page("SetupViewModel.cs"), "private void UpdateBayFailed("), "SetupTexts.UpdateFailedLog(LoadoutBayException.LogTextOf(ex))");
        Has(File.ReadAllText(Path.Combine(sources, "Loadout.Core", "Files", "FilesBrowser.cs")), "\"Loadout couldn't read \" + what + \": \" + LoadoutBayException.LogTextOf(ex)");
        Assert.Matches(@" artwork and OPL settings were not deleted\. "" \+ ex\.Message\)\)\s+\{\s+LogPath = ex\.LogNote,", Page("InstalledGamesViewModel.cs"));
    }

    [GeneratedRegex(@"\n(?<in> *)catch \((?<what>[\w.]+ (?<name>\w+)\)(?:[^\n]*)(?:\n[^\n{]*)*?)\n\k<in>\{\n(?<does>.*?)\n\k<in>\}", RegexOptions.Singleline)]
    private static partial Regex CatchBlock();

    private static void Has(string source, string text) => Assert.Contains(text, source, StringComparison.Ordinal);

    private static string Page(string name) => Source("ViewModels", name);

    private static string Source(string folder, string name) =>
        File.ReadAllText(Path.Combine(Root(), "src", "Loadout.App", folder, name)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        return root.FullName;
    }

    // From its first line to its closing brace, or the end of its one expression.
    private static string Method(string source, string start) => Part(source, start, "\n    }\n", "\n\n");

    private static string Part(string source, string start, string end, string shortEnd)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start + " is gone.");
        var braces = source.IndexOf('\n', from) + 1;
        var body = source[braces..].StartsWith("    {", StringComparison.Ordinal);
        return source[from..source.IndexOf(body ? end : shortEnd, from, StringComparison.Ordinal)];
    }
}
