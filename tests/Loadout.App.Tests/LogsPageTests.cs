using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>The Logs page's Save as a file… and Copy all.</summary>
public sealed class LogsPageTests
{
    [Fact]
    public Task ThePageIsSavedAsAFileAndSaysWhere() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var logs = app.Main.Logs;
        app.Log.Add("Added 3 images.");
        Microsoft.Win32.SaveFileDialog? asked = null;
        var file = Path.Combine(UserFolders.Documents, "Loadout log " + Guid.NewGuid().ToString("N") + ".txt");
        logs.ShowDialog = dialog =>
        {
            asked = dialog;
            Assert.Matches(@"^Loadout log \d{4}-\d{2}-\d{2} \d{2}\.\d{2}\.txt$", dialog.FileName);
            Assert.Equal(UserFolders.Documents, dialog.InitialDirectory);
            Assert.Equal("Text files (*.txt)|*.txt", dialog.Filter);
            dialog.FileName = file;
            return true;
        };

        app.Main.SelectedPage = app.Main.Pages[7];
        Assert.False(logs.HasNote);
        logs.SaveCommand.Execute(null);

        Assert.NotNull(asked);
        var text = File.ReadAllText(file);
        Assert.StartsWith("Loadout " + ProductInfo.Version + ", Loadout Bay not connected yet, Windows 1", text, StringComparison.Ordinal);
        Assert.Matches(@"\r\n\d{2}:\d{2}:\d{2}  Added 3 images\.\r\n", text);
        Assert.Equal(("Saved in Documents.", true, false), (logs.Note, logs.CanShowSaved, logs.NoteIsProblem));

        // The copy is the same text.
        Assert.Contains("  Added 3 images." + Environment.NewLine, logs.CopyAll(), StringComparison.Ordinal);
        Assert.StartsWith("Loadout " + ProductInfo.Version, logs.CopyAll(), StringComparison.Ordinal);
        app.Main.SelectedPage = app.Main.Pages[8];
        Assert.False(logs.HasNote);
        Assert.Matches(@"^\d{2}:\d{2}:\d{2}  Added 3 images\.$", LogsViewModel.Copy(logs.Lines));
    });

    // Copy all reads from the oldest line on; three lines copied by Ctrl+C were turned round.
    [Fact]
    public Task SomeLinesAreCopiedInTheOrderCopyAllHas() => Ui.Run(() =>
    {
        var log = new OperationLog();
        var logs = new LogsViewModel(log);
        log.Add("First.");
        log.Add("Second.");
        log.Add("Third.");
        Assert.Equal("Third.", logs.Lines[0].Line.Text);
        Assert.Matches(@"^\S+  First\.\r\n\S+  Second\.\r\n\S+  Third\.$", LogsViewModel.Copy(logs.Lines));
        var all = logs.CopyAll();
        Assert.True(all.IndexOf("First.", StringComparison.Ordinal) < all.IndexOf("Third.", StringComparison.Ordinal));
    });

    [Fact]
    public Task AnEmptyPageHasNothingToSaveAndAFolderThatCantBeWrittenSaysWhy() => Ui.Run(() =>
    {
        var log = new OperationLog();
        var logs = new LogsViewModel(log) { ShowDialog = _ => throw new InvalidOperationException("Nothing to ask for.") };
        Assert.False(logs.CanSave);
        logs.SaveCommand.Execute(null);

        log.Add("Added 3 images.");
        Assert.True(logs.CanSave);
        logs.ShowDialog = _ => false;
        logs.SaveCommand.Execute(null);
        Assert.False(logs.HasNote);

        logs.ShowDialog = dialog =>
        {
            dialog.FileName = Path.Combine(Ui.Folder, "gone", "log.txt");
            return true;
        };
        logs.SaveCommand.Execute(null);
        Assert.StartsWith("Not saved. ", logs.Note, StringComparison.Ordinal);
        Assert.True(logs.NoteIsProblem);
        Assert.False(logs.CanShowSaved);
        Assert.Single(logs.Lines);
    });

    [Fact]
    public Task WhatAWholeVisitWritesHoldsNeitherTheConsolesIdNorTheUsersName() => Ui.Run(async () =>
    {
        // Every folder of these tests lies in the user's own, so each line and error about one of them would name the user.
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        foreach (var page in app.Main.Pages)
        {
            app.Main.SelectedPage = page;
            await Ui.Until(() => app.Main.BayTurn.Holder is null && !app.Main.Apps.IsBusy && app.Main.Setup.IsIdle);
        }

        app.Main.Settings.SetBackupFolder(Path.Combine(app.Folder, "Discs"));
        await Ps2Tests.Queue(app, "SLUS_200.09");
        app.Main.Install.Add([app.Folder]);
        await Ui.Until(() => app.Main.Install.CanInstall);
        ErrorLog.Write("Test", new IOException("The file '" + Path.Combine(app.Folder, "a.iso") + "' is in use."));

        var text = app.Main.Logs.CopyAll();
        Assert.Contains("Loadout Bay " + ProductInfo.Version, text, StringComparison.Ordinal);
        Assert.Contains(host, text, StringComparison.Ordinal);
        Assert.Contains(@"%USERPROFILE%\", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Unexpected errors since Loadout started: none", text, StringComparison.Ordinal);
        Assert.Contains("' is in use.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0123456789ABCDEF", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(app.Main.Installed.ConsoleKey!, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(UserFolders.Profile, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"(?i)(?<![\p{L}\p{N}])" + System.Text.RegularExpressions.Regex.Escape(Environment.UserName) + @"(?![\p{L}\p{N}])", text);

        // The lines themselves carry neither, so a page that showed them would not tell either.
        Assert.All(app.Log.Recent, line => Assert.DoesNotContain(app.Main.Installed.ConsoleKey!, line, StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public Task OnlyTheNewestErrorsAreKept() => Ui.Run(() =>
    {
        var before = ErrorLog.SinceStart.Count;
        for (var i = 0; i < 25; i++)
        {
            ErrorLog.Write("Many", new InvalidOperationException("Error " + i + " of many."));
        }

        var (count, newest) = ErrorLog.SinceStart;
        Assert.Equal(before + 25, count);
        Assert.Equal(20, newest.Count);
        Assert.Contains("Error 5 of many.", newest[0], StringComparison.Ordinal);
        Assert.Contains("Error 24 of many.", newest[^1], StringComparison.Ordinal);
    });
}
