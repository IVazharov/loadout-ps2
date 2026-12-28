using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>Drops from this PC onto the Files tab, and what closing Loadout says at each step of a job.</summary>
public sealed partial class FilesJobsTests
{
    private const PcDrag OneFile = PcDrag.Files;

    private PlaceRow RowOf(string place) => _files.Places.Single(row => row.Name == place);

    // ---- Where a drop goes ----

    [Fact]
    public Task ADropOnAFoldersRowGoesIntoIt() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        Assert.Equal(new DropAnswer(true, "Copy to APPS"), _files.DragOver("APPS", OneFile));
        var into = _files.DropOn("APPS")!;
        Assert.Equal(new DropInto(Place.Stick, "APPS"), into);
        await _jobs.DropAsync(into, [PcFile("new.txt", 77)]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Contains("APPS", _page.Result.News.Headline + _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(77, _rig.Get(Stick + "APPS/new.txt")!.Length);
        Assert.Null(_rig.Get(Stick + "new.txt"));

        // The folder shown stays, with the row dropped on selected.
        await ReadAgainAsync();
        Assert.Equal(["APPS", "a.txt", "b.txt", "c.txt"], Names);
        Assert.Equal(["APPS"], _files.Selected);
    });

    // Back up discs renames no copy that is among them: each is opened only at its turn, by the name it had.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WhatAJobCopiesFromThisPcIsToldWhileItRuns(bool dropped) => RunAsync(async () =>
    {
        await OpenStickAsync();
        var file = PcFile("new.txt");
        var told = new List<string>();
        void Tell() => told.Add(string.Join('|', _jobs.Sends));
        _connected = _ => Tell();
        _page.Shown = Tell;
        await (dropped ? _jobs.DropAsync(new DropInto(Place.Card(0), string.Empty), [file]) : _jobs.AddAsync(_ => [file]));
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(file, told[^1]);

        // Of a drop from the start, while the folder it goes into is read; what is added is picked only then.
        Assert.True(!dropped || told.TrueForAll(each => each == file), string.Join(" / ", told));
        Assert.Empty(_jobs.Sends);

        told.Clear();
        _files.Select(["a.txt"]);
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.NotEmpty(told);
        Assert.All(told, Assert.Empty);
    });

    [Fact]
    public Task ADropBesideTheRowsOrOnAFileGoesIntoTheFolderShown() => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", inner: "APPS");
        Assert.Equal(new DropInto(Place.Stick, "APPS"), _files.DropOn(null));
        Assert.Equal(new DropInto(Place.Stick, "APPS"), _files.DropOn("BOOT.ELF"));
        await _jobs.DropAsync(_files.DropOn(null)!, [PcFile("new.txt")]);
        await ReadAgainAsync();
        Assert.Equal(["BOOT.ELF", "new.txt"], Names);
        Assert.Equal(["new.txt"], _files.Selected);
    });

    [Fact]
    public Task ADropOnAPlaceGoesToItsTopFolder() => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", inner: "APPS");
        _files.Select(["BOOT.ELF"]);
        Assert.Equal(new DropAnswer(true, "Copy to +MEDIA"), _files.DragOverPlace(RowOf("+MEDIA"), OneFile));
        var rooms = RoomAsked("hdd0:+MEDIA");
        await _jobs.DropAsync(new DropInto(RowOf("+MEDIA").Place!, string.Empty), [PcFile("BOOT.ELF", 77)]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Empty(_page.Asked);
        Assert.Equal(77, _rig.Get("hdd0:+MEDIA/BOOT.ELF")!.Length);
        await ReadAgainAsync();
        Assert.Equal(["BOOT.ELF"], Names);
        Assert.Equal(40, _rig.Get(Stick + "APPS/BOOT.ELF")!.Length);
        Assert.True(RoomAsked("hdd0:+MEDIA") > rooms, "The place's room wasn't read again.");
    });

    // Its question names the place, so a card not looked at yet is never written to unasked.
    [Fact]
    public Task ADropOnAMemoryCardAsksAndNamesIt() => RunAsync(async () =>
    {
        await OpenStickAsync();
        await _jobs.DropAsync(new DropInto(Place.Card(0), string.Empty), [PcFile("new.txt", 77)]);
        Assert.Contains("memory card 1", Assert.Single(_page.Asked).Title, StringComparison.Ordinal);
        Assert.Equal(77, _rig.TheCard.File("new.txt")!.Length);
    });

    // ---- What is there as the drop comes ----

    [Fact]
    public Task AFolderThatIsGoneTakesNoDrop() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var into = _files.DropOn("APPS")!;
        Gone(Stick + "APPS");
        await _jobs.DropAsync(into, [PcFile("new.txt")]);
        Assert.Equal(
            (CardNewsKind.Warn, "Nothing was copied", "APPS on the USB stick isn't there any more."), (_page.Result!.News.Kind, _page.Result.News.Headline, _page.Result.News.Detail));
        Assert.Null(_rig.Get(Stick + "new.txt"));
        await ReadAgainAsync();
        Assert.Equal(["a.txt", "b.txt", "c.txt"], Names);
    });

    private void Gone(string folder)
    {
        foreach (var path in _rig.All(folder + "/").Keys)
        {
            _rig.Remove(path);
        }

        _rig.Bay.PathFolders.Remove(folder);
    }

    // Between the hover and the drop another stick or PS2 may be there, also where the drop is on a row of the places.
    [Theory]
    [InlineData("APPS", "stick", "The USB stick in the PS2 changed since Loadout read it")]
    [InlineData("", "stick", "The USB stick in the PS2 changed since Loadout read it")]
    [InlineData("APPS", "ps2", null)]
    [InlineData("+OPL", "ps2", null)]
    public Task AnotherStickOrPs2GetsNothingOfADrop(string onto, string another, string? headline) => RunAsync(async () =>
    {
        await OpenStickAsync();
        var into = onto == "+OPL" ? new DropInto(RowOf("+OPL").Place!, string.Empty) : onto.Length == 0 ? new DropInto(Place.Stick, string.Empty) : _files.DropOn(onto)!;
        var (stick, disk) = (_rig.All(Stick), _rig.All(Disk));
        if (another == "stick")
        {
            _rig.Rig.PutIn(CopyRig.AnotherStick);
        }
        else
        {
            AnotherPs2();
        }

        await _jobs.DropAsync(into, [PcFile("new.txt")]);
        Assert.Empty(_page.Asked);
        Assert.Equal(CardNewsKind.Warn, _page.Result!.News.Kind);
        Assert.Equal(headline ?? _page.Result.News.Headline, _page.Result.News.Headline);
        Assert.Equal((stick.Count, disk.Count), (_rig.All(Stick).Count, _rig.All(Disk).Count));
    });

    // The stick shown a while ago, another place shown now: its row still means that stick.
    [Fact]
    public Task AnotherStickThanTheOneReadBeforeGetsNoDropOnItsRow() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Open(RowOf("+OPL"));
        await Until(() => _files.ShowsFolder && Quiet);
        _rig.Rig.PutIn(CopyRig.AnotherStick);
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile("new.txt")]);
        Assert.Equal("The USB stick in the PS2 changed since Loadout read it", _page.Result!.News.Headline);
        Assert.Null(_rig.Get(Stick + "new.txt"));
    });

    // Also where it is swapped while its folder is read.
    [Fact]
    public Task AStickSwappedAsTheFolderDroppedOnIsReadGetsNoDrop() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var swapped = false;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (!swapped && command == BayWire.CommandPathBrowse && path == Stick + "APPS")
            {
                swapped = true;
                _rig.Rig.PutIn(CopyRig.AnotherStick);
            }
        };
        await _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("new.txt")]);
        Assert.True(swapped);
        Assert.Empty(_page.Asked);
        Assert.Equal("The USB stick in the PS2 changed since Loadout read it", _page.Result!.News.Headline);
        Assert.Null(_rig.Get(Stick + "APPS/new.txt"));
    });

    // The stick shown is of no matter to a drop on another place.
    [Fact]
    public Task TheStickShownMayGoWhileADropGoesElsewhere() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _rig.Rig.PutIn(CopyRig.AnotherStick);
        await _jobs.DropAsync(new DropInto(RowOf("+MEDIA").Place!, string.Empty), [PcFile("new.txt", 77)]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(77, _rig.Get("hdd0:+MEDIA/new.txt")!.Length);
    });

    [Fact]
    public Task AnotherCardGetsNoDropOnItsFolder() => RunAsync(async () =>
    {
        _rig.TheCard.WithFolder("STUFF");
        await OpenAsync("Memory card 1");
        var into = _files.DropOn("STUFF")!;
        AnotherCard();
        await _jobs.DropAsync(into, [PcFile("new.txt")]);
        Assert.Empty(_page.Asked);
        Assert.Equal("Memory card 1 changed since Loadout read it", _page.Result!.News.Headline);
        Assert.Null(_rig.TheCard.File("STUFF/new.txt"));
    });

    // The question stands a while: the card must still be the one shown, and the folder dropped into as it was read.
    [Theory]
    [InlineData("STUFF/old.txt")]
    [InlineData("NOTE.TXT")]
    public Task AnotherCardAfterTheDropsQuestionGetsNothing(string changed) => RunAsync(async () =>
    {
        _rig.TheCard.WithFolder("STUFF").WithFile("STUFF/old.txt", Made(5, 1));
        await OpenAsync("Memory card 1");
        _page.Answers = _ =>
        {
            _rig.TheCard.Put(changed, Made(9, 2), _rig.Bay.PathClock);
            return FileAnswer.Yes;
        };
        await _jobs.DropAsync(_files.DropOn("STUFF")!, [PcFile("new.txt")]);
        Assert.Single(_page.Asked);
        Assert.Equal("Memory card 1 changed since Loadout read it", _page.Result!.News.Headline);
        Assert.Null(_rig.TheCard.File("STUFF/new.txt"));
    });

    [Fact]
    public Task AStickThatIsOutTakesNoDrop() => RunAsync(async () =>
    {
        await OpenAsync("+OPL");
        var rooms = RoomAsked(Stick);
        _rig.Bay.PathListStatus = path => path.StartsWith("mass0:", StringComparison.Ordinal) ? BayWire.StatusNoDevice : 0;
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile("new.txt")]);
        Assert.Equal((CardNewsKind.Error, "The USB stick isn't in the PS2 any more"), (_page.Result!.News.Kind, _page.Result.News.Headline));

        // Its row still tells of the stick that was there.
        await ReadAgainAsync();
        Assert.True(RoomAsked(Stick) > rooms, "The place's room wasn't read again.");
    });

    [Fact]
    public Task WithoutLoadoutBayADropElsewhereSaysSo() => RunAsync(async () =>
    {
        await OpenAsync("+OPL");
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        await _jobs.DropAsync(new DropInto(Place.Stick, string.Empty), [PcFile("new.txt")]);
        Assert.Equal((CardNewsKind.Error, "Nothing was copied"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        await Until(() => _files.Pane.Card is not null);
    });

    // A folder's row doesn't tell what may go into it: its own listing does, and the job says so in the end.
    [Fact]
    public Task AFolderLoadoutBayNeverWritesIntoSaysWhyAfterTheDrop() => RunAsync(async () =>
    {
        _rig.Bay.Verdicts = path => path.StartsWith("mass0:/APPS/", StringComparison.Ordinal) ? new(BayPathClass.Never, "Loadout Bay keeps this folder.") : new(BayPathClass.Free, string.Empty);
        await OpenStickAsync();
        _page.Answers = _ => null;
        await _jobs.DropAsync(_files.DropOn("APPS")!, [PcFile("new.txt")]);
        var question = Assert.Single(_page.Asked);
        Assert.Contains(question.Items, item => item.Contains("Loadout Bay keeps this folder.", StringComparison.Ordinal));
        Assert.Null(_rig.Get(Stick + "APPS/new.txt"));
    });

    [Fact]
    public Task ACancelBeforeTheFolderIsReadCopiesNothing() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _page.Began = () => _page.Stop!.Cancel();
        await _jobs.DropAsync(_files.DropOn("APPS")!, [PcFile("new.txt")]);
        Assert.Empty(_page.Asked);
        Assert.Null(_rig.Get(Stick + "APPS/new.txt"));
        Assert.Equal("Copy stopped", _page.Result!.News.Headline);
        Assert.Null(_jobs.Runs);
    });

    // ---- The footer while something is dragged ----

    [Fact]
    public Task TheFooterSaysWhereADropGoesOrWhyNot() => RunAsync(async () =>
    {
        _rig.TheCard.WithFolder("BASLUS-1").WithFile("BASLUS-1/icon.sys", Made(964, 1));
        await OpenAsync("Memory card 1", new FilesContext(Context().Setup, CardFactsOf("BASLUS-1"), null));
        var footer = _files.Footer;
        var told = 0;
        _files.ActionsChanged += (_, _) => told++;
        _files.DragOver(null, OneFile);
        _files.DragOver(null, OneFile);
        Assert.Equal((1, "Copy to memory card 1", true), (told, _files.Footer, _files.Drag!.Takes));

        // A save says why before the drop, and the footer keeps it where the button was let go there.
        Assert.False(_files.DragOver("BASLUS-1", OneFile).Takes);
        Assert.StartsWith("Can't copy here: ", _files.Footer, StringComparison.Ordinal);
        var why = _files.Footer;
        _files.DragEnds();
        Assert.Equal((footer, null), (_files.Footer, _files.Drag));
        _files.DragOver("BASLUS-1", OneFile);
        _files.DragEnds(letGo: true);
        Assert.Equal((why, null), (_files.Footer, _files.Drag));
        _files.Select(["NOTE.TXT"]);
        Assert.StartsWith("1 of ", _files.Footer, StringComparison.Ordinal);

        // Let go where it goes: nothing stays.
        _files.DragOver(null, OneFile);
        _files.DragEnds(letGo: true);
        Assert.StartsWith("1 of ", _files.Footer, StringComparison.Ordinal);
    });

    private static CardFacts CardFactsOf(string save) =>
        new(CardKind.Ps2Slot, 0, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [save] = ["icon.sys"] }, [], [], [], [], false);

    [Fact]
    public Task OverTheHeadingNothingIsDropped() => RunAsync(async () =>
    {
        await OpenStickAsync();
        Assert.Equal(new DropAnswer(false, "Can't copy here: drop files onto a partition, a memory card or the USB stick."), _files.DragOverPlace(null, OneFile));
        Assert.Equal(new DropAnswer(false, "Can't copy here: these files are only shortcuts. Drop the files they open instead."), _files.DragOver(null, PcDrag.Shortcuts));
    });

    [Fact]
    public Task WhileAJobRunsOrAQuestionStandsNothingIsDropped() => RunAsync(async () =>
    {
        await OpenStickAsync();
        const string asks = "Answer the question that is open first.";
        Assert.Equal(new DropAnswer(false, asks), _files.DragOver(null, OneFile, asks: true));
        Assert.Equal(new DropAnswer(false, asks), _files.DragOverPlace(RowOf("+OPL"), OneFile, asks: true));
        _files.DragEnds();

        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                goes.Wait(Limit);
            }
        };
        _files.Select(["a.txt"]);
        _files.DragOver(null, OneFile);
        var job = _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Null(_files.Drag);
        Assert.Equal(new DropAnswer(false, CardTexts.WaitForPage), _files.DragOver("APPS", OneFile));
        Assert.Equal(new DropAnswer(false, CardTexts.WaitForPage), _files.DragOverPlace(RowOf("+OPL"), OneFile));

        // The footer says so while it hovers, and goes on saying it once the button is let go.
        Assert.Equal((CardTexts.WaitForPage, true), (_files.Footer, _files.DropRefused));
        _files.DragEnds(letGo: true);
        Assert.Equal((CardTexts.WaitForPage, true), (_files.Footer, _files.DropRefused));

        // A click elsewhere: the word goes, and with it its colour. The same word for a folder that doesn't open now has the usual one.
        _files.Select(["b.txt"]);
        Assert.Equal((false, false), (_files.Footer == CardTexts.WaitForPage, _files.DropRefused));
        _files.Open(string.Empty);
        Assert.Equal((CardTexts.WaitForPage, false), (_files.Footer, _files.DropRefused));
        await _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("new.txt")]);
        Assert.Equal(1, _page.Begins);
        goes.Set();
        await job;
        Assert.Null(_rig.Get(Stick + "APPS/new.txt"));
    });

    [Fact]
    public Task WithoutAFolderThereIsNowhereToDrop() => RunAsync(() =>
    {
        Assert.False(_files.DragOver(null, OneFile).Takes);
        Assert.False(_files.DragOverPlace(null, OneFile).Takes);
        Assert.Null(_files.DropOn(null));
        return Task.CompletedTask;
    });

    // ---- Closing Loadout ----

    // What closing says at each busy line. Nothing is asserted there: an error on the window's thread would end the test host.
    private List<(ClosingWords? Alone, string? All, string? Waits)> Closings()
    {
        var said = new List<(ClosingWords?, string?, string?)>();
        _page.Shown = () => said.Add((_jobs.ClosingAlone, _jobs.Closing, _jobs.ClosingWaits));
        return said;
    }

    // Each of them has this title, and its text stands in the one beside other work too.
    private static List<string> Bodies(List<(ClosingWords? Alone, string? All, string? Waits)> said, string title)
    {
        Assert.NotEmpty(said);
        Assert.All(said, now =>
        {
            Assert.Equal((title, null), (now.Alone?.Title, now.Waits));
            Assert.EndsWith(now.Alone!.Body, now.All, StringComparison.Ordinal);
        });
        return [.. said.Select(now => now.Alone!.Body)];
    }

    [Theory]
    [InlineData(true, "The one being copied is left as it was.")]
    [InlineData(false, "The one being copied isn't kept.")]
    public Task ClosingACopySaysWhatStaysWheneverTheAnswerComes(bool toPs2, string rest) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt", "c.txt"]);
        _rig.Bay.BeforePathRequest = (_, _) => _clock.Advance(TimeSpan.FromSeconds(1));
        var said = Closings();
        await (toPs2 ? _jobs.AddAsync(_ => [PcFile("1.txt"), PcFile("2.txt"), PcFile("3.txt")]) : _jobs.CopyToPcAsync(_ => _rig.Rig.To));
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        var bodies = Bodies(said, "Stop the copy and close Loadout?");

        // The copy goes on under the question, whose text stays as it opened: no count, which would be old by then.
        Assert.Equal(["The copy goes on until you answer. What is copied by then stays. " + rest], bodies.Distinct().Where(body => body != "Nothing is copied yet."));
        Assert.True(bodies.Count(body => body != "Nothing is copied yet.") > 2, "Hardly ever asked.");
        Assert.Null(_jobs.ClosingAlone);
    });

    [Fact]
    public Task ClosingADeleteSaysWhatStaysDeleted() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt", "c.txt"]);
        var said = Closings();
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        var bodies = Bodies(said, "Stop deleting and close Loadout?");
        Assert.Contains("Nothing is deleted yet. Loadout copies the files to this PC first.", bodies);
        Assert.Contains("1 of 3 files is deleted. What it is deleting now may still go. The rest stays on the PS2.", bodies);
        Assert.Contains("2 of 3 files are deleted. What it is deleting now may still go. The rest stays on the PS2.", bodies);
    });

    // What it says holds whenever the answer comes: no new item goes meanwhile. It goes on where Loadout stays open, and ends there where it closes.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ADeleteWaitsWhileClosingAsks(bool closes) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt", "c.txt"]);
        var asks = AsksAsTheFirstGoes();
        var job = _jobs.DeleteAsync();
        await asks;

        // A person thinks for a minute: Loadout Bay, which ends a silent connection after 30 seconds, hears of Loadout.
        var hellos = _rig.Bay.Commands.Count(command => command == BayWire.CommandHello);
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(50);
            _rig.Rig.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        await Until(() => _rig.Bay.Commands.Count(command => command == BayWire.CommandHello) > hellos);
        Assert.False(job.IsCompleted);
        Assert.NotNull(_rig.Get(Stick + "c.txt"));
        if (closes)
        {
            await _jobs.StopAsync();
        }
        else
        {
            _jobs.GoOn();
        }

        await job;
        Assert.Null(_rig.Get(Stick + "a.txt"));
        Assert.Equal(closes, _rig.Get(Stick + "c.txt") is not null);
        Assert.Equal(closes ? CardNewsKind.Warn : CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    [Theory]
    [InlineData("USB stick in the PS2", "a.txt", "on the USB stick")]
    [InlineData("+OPL", "song.mp3", "in +OPL")]
    public Task ClosingWaitsForARename(string place, string file, string where) => RunAsync(async () =>
    {
        await OpenAsync(place);
        _files.Select([file]);
        _page.Answers = _ => Typed("z.txt");
        var waits = new List<string?>();
        _page.Shown = () => waits.Add(_jobs.ClosingWaits);
        await _jobs.RenameAsync();
        Assert.Equal("Loadout is renaming " + where + ". Close it once that is done.", waits[^1]);
        Assert.Null(_jobs.ClosingWaits);
    });

    // A card's file is read whole before its rename, which may take a while: Cancel and closing stop that.
    [Fact]
    public Task TheReadBeforeACardsRenameCanBeStopped() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        _page.Answers = _ => Typed("Z.TXT");
        _rig.Bay.BeforePathRequest = (_, _) => _clock.Advance(TimeSpan.FromSeconds(1));

        // The read doesn't begin before the window has its line, which on a busy PC comes when the rename itself goes.
        var window = SynchronizationContext.Current!;
        _rig.Bay.BeforeCommand = _ => On(window, () => { });
        var lines = new List<(bool CanStop, string? Waits, string Body)>();
        _page.Shown = () => lines.Add((_page.Lines[^1].CanStop, _jobs.ClosingWaits, _page.Lines[^1].News.Detail + "|" + _jobs.ClosingAlone?.Body));
        await _jobs.RenameAsync();
        var read = lines.First(line => line.Body.StartsWith("Reading it first", StringComparison.Ordinal));
        Assert.Equal((true, null), (read.CanStop, read.Waits));
        Assert.EndsWith("|Nothing is renamed yet.", read.Body, StringComparison.Ordinal);
        Assert.Equal((false, "Loadout is renaming on memory card 1. Close it once that is done."), (lines[^1].CanStop, lines[^1].Waits));
    });

    // The change is done: closing has nothing to ask, and only waits for the read after it.
    [Fact]
    public Task WhileThePageReadsAfterAChangeClosingAsksNothing() => RunAsync(async () =>
    {
        _rig.Set(Disk + "conf_opl.cfg", Made(20, 1));
        var setup = Setup.SetupScenes.Snapshot(_rig.Bay.ConsoleInfo, Setup.SetupScenes.FileOf(Disk + "conf_opl.cfg", "x=1"));
        await OpenAsync("+OPL", Context(setup));
        _files.Select(["conf_opl.cfg"]);
        var there = new List<object?>();
        _page.SetupRead = () =>
        {
            there.AddRange([_jobs.Runs, _jobs.Closing, _jobs.ClosingAlone, _jobs.ClosingWaits]);
            return true;
        };
        await _jobs.DeleteAsync();
        Assert.Equal([FilesJobKind.Delete, null, null, null], there);
    });

    // The word a refused drop leaves goes with the job it waits for, also one that changed nothing on the PS2, after which no folder is read again.
    [Fact]
    public Task TheWordToWaitGoesOnceTheJobIsDone() => RunAsync(async () =>
    {
        await OpenStickAsync();
        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                goes.Wait(Limit);
            }
        };
        _files.Select(["a.txt"]);
        var job = _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        _files.DragOver("APPS", OneFile);
        _files.DragEnds(letGo: true);
        Assert.Equal((CardTexts.WaitForPage, true), (_files.Footer, _files.DropRefused));
        goes.Set();
        await job;
        Assert.Equal((false, false), (_files.Footer == CardTexts.WaitForPage, _files.DropRefused));
    });

    // The hard disk's own steps, whose jobs come with its menu: each says what closing waits for.
    [Fact]
    public void AStepOnTheHardDisksListKeepsTheWindowOpen()
    {
        Assert.Equal("Loadout is making +FILES. Close it once that is done.", FilesTexts.MakingPartition("+FILES").NoStop);
        Assert.Equal("Loadout is removing +OPL2. Close it once that is done.", FilesTexts.RemovingPartition("+OPL2").NoStop);
        Assert.Equal("Loadout is repairing the hard disk's list of games. Close it once that is done.", FilesTexts.Repairing.NoStop);
        Assert.Null(FilesTexts.CheckingBeforeRemove("+OPL2").NoStop);
    }

    // ---- The news name the folder they used ----

    [Fact]
    public Task TheNewsNameTheFolderReallyUsed() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Contains(FilesTexts.Shown(_rig.Rig.To), _page.Result!.News.Detail, StringComparison.Ordinal);
        await _jobs.DeleteAsync();
        var kept = Path.GetDirectoryName(_page.Result!.ShowOnPc)!;
        Assert.StartsWith(Path.GetFullPath(_rig.Rig.KeptOn(0)), kept, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("in " + FilesTexts.Shown(kept) + ".", _page.Result.News.Detail, StringComparison.Ordinal);
    });
}
