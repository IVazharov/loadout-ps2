using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Two saves of one folder name on a card (fix round 9c's R3): a card gives a save by its folder's name, so only the first is
/// ever read. The second is listed with why, as nothing of the first's, and every action leaves it out, also alone, so nobody is
/// told that a save is backed up or exported which isn't.
/// </summary>
public sealed class SameFolderNameTests : IDisposable
{
    private const string Host = "127.0.0.1";
    private const string Vmc = "hdd0:+OPL/VMC";
    private const string OplCard = "SLUS_210.05_0";
    private const string Name = CardFixtureBuilder.Save1;
    private const string Why = "Another save on this card has the same folder name, so Loadout can't read this one. Back up the whole card keeps both.";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-same-name-").FullName;
    private readonly StillClock _clock = new(SaveBackupsTests.NextMorning);
    private readonly SaveBackupStore _store;
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    public SameFolderNameTests()
    {
        _store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    private string CardFile => Path.Combine(_root, "Mcd001.ps2");

    private string Out => Directory.CreateDirectory(Path.Combine(_root, "My saves")).FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task TheSecondIsListedWithWhyAndNothingOfTheFirsts()
    {
        var image = TwoOfOneName();
        foreach (var read in new[] { CardImage.Read(image, CardKind.Pcsx2File, null), await OplReadAsync(image) })
        {
            var plain = CardImage.Read(CardFixtureBuilder.Saves, CardKind.Pcsx2File, null);
            Assert.Equal([Name, Name, CardFixtureBuilder.Save3], read.Saves.Select(row => row.Folder));
            var (first, second) = (read.Saves[0], read.Saves[1]);
            Assert.Null(first.Problem);
            Assert.Equal(plain.Saves[0].Files, first.Files);
            Assert.Equal((Why, 0, (IconSys?)null, (string?)null, false, true), (second.Problem, second.Kb, second.Sys, second.ContentHash, second.CanDelete, second.SharesName));
            Assert.Empty(second.Files);
            Assert.Equal(plain.Saves[1].Modified, second.Modified);
            Assert.False(first.SharesName);

            // Such a card is only read, so deleting, replacing or restoring the first stays refused.
            Assert.Equal(CardTexts.FilesDontAddUp, read.ReadOnlyReason);

            // The save list: why, in line 2, and no icon to show.
            var rows = SaveList.OfCard(read, CardKind.Pcsx2File, _ => null);
            Assert.Equal((Why, true, false), (rows[1].Line2, rows[1].Line2IsWarn, rows[1].HasIcon));
            Assert.NotEqual(rows[0].Key, rows[1].Key);
        }

        // A whole-card backup holds both already.
        Assert.Equal("Another save on this card has the same folder name, so Loadout can't read this one.", CardImage.Read(image, CardKind.WholeBackup, null).Saves[1].Problem);
    }

    [Fact]
    public async Task OnAMemoryCardInThePs2TheSecondIsListedSoToo()
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = FakeCard.From(TwoOfOneName());
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var read = (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, CancellationToken.None)).Cards[0];
        var saves = read.Saves;

        // Only read, as a card image is: Loadout Bay deletes by name, after which the name gives the second, whole save, which
        // Loadout would take for what is left of the first (the re-review of fix round 9c's I1).
        Assert.Equal((CardState.Ready, CardTexts.FilesDontAddUp), (read.State, read.ReadOnlyReason));
        Assert.Equal([Name, Name, CardFixtureBuilder.Save3], saves.Select(row => row.Folder));
        Assert.Null(saves[0].Problem);
        Assert.Equal(
            ("Another save on this card has the same folder name, so Loadout can't read this one.", 0, false, true),
            (saves[1].Problem, saves[1].Files.Count, saves[1].CanDelete, saves[1].SharesName));
    }

    [Fact]
    public async Task BackUpTheWholeCardOfAMemoryCardInThePs2SaysWhyItCant()
    {
        // A memory card in the PS2 is read save by save, by name, so its whole-card backup would hold the first twice: it says
        // why, never the error of a card image built with two saves of one name.
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = FakeCard.From(TwoOfOneName());
        CardRead read;
        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            read = (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, CancellationToken.None)).Cards[0];
        }

        var card = new RealCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), 0, SaveBackupsTests.Card1, _jobs, () => read);
        var news = await RunAsync(new BackUpWholeChoice(new CardTarget(card, read, "slot 1", read.ReadOnlyReason, [])));

        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 1 isn't backed up", "Two saves on this card have the same folder name, so Loadout can't back up the whole card."),
            news);
        Assert.Empty(_backups.WholeCards());

        // Format… backs the whole card up first: it says the same, and formats nothing.
        news = await RunAsync(new FormatChoice(new CardTarget(card, read, "slot 1", read.ReadOnlyReason, []), new FormatVerdict(null, [])));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 1 wasn't formatted", "Two saves on this card have the same folder name, so Loadout can't back up the whole card."),
            news);
        Assert.Equal(3, bay.Cards[0]!.Contents().Folders.Count);
        Assert.Empty(_backups.WholeCards());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackUpAndExportLeaveItOutAndSayWhyWhicheverIsChosen(bool both)
    {
        var target = await TargetAsync();
        IReadOnlyList<SaveRow> chosen = both ? [target.Read.Saves[0], target.Read.Saves[1]] : [target.Read.Saves[1]];
        var said = " on PCSX2's Mcd001: " + Why + (both ? " The others are." : string.Empty);

        var news = await RunAsync(new BackUpChoice(target, chosen));
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (news.Kind, news.Headline));
        Assert.EndsWith(said, news.Detail, StringComparison.Ordinal);
        Assert.Equal(both ? 1 : 0, _backups.Totals().Backups);

        news = await RunAsync(new ExportChoice(target, chosen, new ExportPlace(Out, IsFolder: true)));
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be exported"), (news.Kind, news.Headline));
        Assert.EndsWith(said, news.Detail, StringComparison.Ordinal);
        Assert.Equal(both ? 1 : 0, Directory.GetFiles(Out).Length);
        if (both)
        {
            Assert.Equal(CardFixtureBuilder.TheSaves[0].ContentHash, SaveFileReader.ReadFile(Directory.GetFiles(Out)[0]).Save!.ContentHash);
        }
    }

    [Fact]
    public async Task CopyToAndADragLeaveItOut()
    {
        var target = await TargetAsync();
        var second = target.Read.Saves[1];
        File.WriteAllBytes(Path.Combine(_root, "Mcd002.ps2"), CardFixtureBuilder.Empty);
        var other = Card(Path.Combine(_root, "Mcd002.ps2"), "Mcd002");
        var read = await other.ReadAsync(CancellationToken.None);
        var to = new CardTarget(other, read, "Mcd002", read.ReadOnlyReason, []);

        var alone = await CardActions.PlanCopyAsync(new CopyFrom(target, null), [second], [to], null, [], _ => null, null, CancellationToken.None);
        Assert.Null(alone.Choice(0, false));
        Assert.Contains(alone.Question.Items, item => item.Contains(Why.TrimEnd('.'), StringComparison.Ordinal));
        var both = await CardActions.PlanCopyAsync(new CopyFrom(target, null), [target.Read.Saves[0], second], [to], null, [], _ => null, null, CancellationToken.None);
        Assert.Equal([target.Read.Saves[0]], Assert.IsType<CopyChoice>(both.Choice(0, false)).Saves);

        var rows = SaveList.OfCard(target.Read, CardKind.Pcsx2File, _ => null);
        Assert.Equal([rows[0], rows[2]], SaveDrag.Rows(CardItemKind.Pcsx2, rows));
        Assert.Empty(SaveDrag.Rows(CardItemKind.Pcsx2, [rows[1]]));
    }

    [Fact]
    public async Task SaveDetailsTellsItsOwnBackupsNotTheFirsts()
    {
        // The backups from this card under that name are the first's.
        var target = await TargetAsync();
        _backups.BackUp(CardFixtureBuilder.TheSaves[0], target.Card.Source, null);
        var rows = SaveList.OfCard(target.Read, CardKind.Pcsx2File, _ => null);
        var backups = _backups.Of(Name, target.Card.Source);

        Assert.Equal((true, "1 backup on this PC"), Details(rows[0]));
        Assert.Equal((false, "No backup from this card yet."), Details(rows[1]));

        (bool Shows, string Line) Details(SaveListRow row)
        {
            var view = SavePane.Of(new SavePaneInput { Kind = CardItemKind.Pcsx2, Card = target.Card, Read = target.Read, Selected = [row], Backups = backups }).Details;
            return (view.ShowsBackups, view.Lines[^1].Split(',')[0]);
        }
    }

    [Fact]
    public async Task TheAutomaticBackupSaysItWasLeftOutAndStillBacksUpTheFirstOnceItGoesOn()
    {
        const string key = "c0ffee";
        _store.Seen(key, "192.168.77.2", _clock.Now);
        _store.SetAnswer(key, true);
        var image = TwoOfOneName();
        var source = new CardSource(CardSourceKind.OplOnHdd, key + "|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");
        using var wanted = new CancellationTokenSource();

        // Memory card 1 first; a page asks for Loadout Bay as its last save is read, so the run gives way before OPL's card is
        // connected to, its second save told already.
        var kh2 = McChange.Apply(CardFixtureBuilder.Empty, [new WriteSave(SaveBackupsTests.Kh2Save())]).Image;
        var card1 = new ReadCard(CardSource.OfSlot(key, 0), CardKind.Ps2Slot, CardImage.Read(kh2, CardKind.Pcsx2File, null), folder => CardImage.ReadSaves(kh2, [folder])[0]) { Reads = wanted.Cancel };
        var opl = new ReadCard(source, CardKind.OplOnHdd, await OplReadAsync(image), folder => CardImage.ReadSaves(image, [folder])[0]);
        var run = new AutoBackupRun(key, "849098096", "sign1", null);
        Assert.Equal(AutoBackupState.GaveWay, (await GoAsync(wanted.Token)).State);

        var end = await GoAsync(CancellationToken.None);

        Assert.Equal(AutoBackupState.Done, end.State);
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (end.News!.Kind, end.News.Headline));
        Assert.EndsWith(" on OPL's card for Kingdom Hearts II: " + Why + " The others are.", end.News.Detail, StringComparison.Ordinal);
        Assert.Equal(CardFixtureBuilder.TheSaves[0].ContentHash, Assert.Single(_backups.Of(Name, source)).ContentHash);
        Assert.Single(_backups.Of(CardFixtureBuilder.Save3, source));

        Task<AutoBackupEnd> GoAsync(CancellationToken until) =>
            AutoBackup.RunAsync(run, [(card1, card1.Read), (opl, opl.Read)], _backups, _store, _ => null, _clock, new InlineProgress<CardNews>(_ => { }), until, CancellationToken.None);
    }

    // The card with three saves, the second given the first's folder name.
    private static byte[] TwoOfOneName()
    {
        var card = new CardEditor(CardFixtureBuilder.Saves);
        card.Rename(CardFixtureBuilder.Save2, Name);
        return card.Image;
    }

    private static async Task<CardRead> OplReadAsync(byte[] image)
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.PathFolders.UnionWith(["hdd0:+OPL", Vmc]);
        bay.PathFiles[Vmc + "/" + OplCard + ".bin"] = CardFixtureBuilder.WithoutEcc(image);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await Ps2CardReader.ReadOplCardAsync(client, Vmc, OplCard, CancellationToken.None);
    }

    private static ImageFileCard Card(string file, string name) =>
        new(file, new CardSource(CardSourceKind.Pcsx2, file, name, "PCSX2 " + name, "PCSX2's " + name), CardKind.Pcsx2File, () => false, false);

    private async Task<CardTarget> TargetAsync()
    {
        File.WriteAllBytes(CardFile, TwoOfOneName());
        var card = Card(CardFile, "Mcd001");
        var read = await card.ReadAsync(CancellationToken.None);
        return new CardTarget(card, read, "Mcd001", read.ReadOnlyReason, []);
    }

    private Task<CardNews> RunAsync(CardChoice choice) =>
        new CardJobRunner(_backups, _jobs, new OperationLog(), _clock).RunAsync(
            choice, _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), CancellationToken.None);

    /// <summary>A card only read, from its read and its saves by name.</summary>
    private sealed class ReadCard(CardSource source, CardKind kind, CardRead read, Func<string, SaveRead> save) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public CardRead Read { get; } = read;

        public Action? Reads { get; init; }

        public Task<CardRead> ReadAsync(CancellationToken ct) => Task.FromResult(Read);

        public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
        {
            foreach (var folder in folders)
            {
                Reads?.Invoke();
                await eachSave(save(folder));
            }
        }

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
