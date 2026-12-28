using System.Net;
using System.Windows.Threading;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Images;
using Loadout.Metadata;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.App;

/// <summary>
/// The whole app without its window: the real <see cref="MainViewModel"/> and every page of it, made as MainWindow makes them, with this
/// folder's database, drives that are folders in it, and questions that the test answers. Made and used on the window's thread.
/// </summary>
internal sealed class TestApp : IDisposable
{
    public TestApp(params DriveTarget[] drives)
        : this(null, drives)
    {
    }

    /// <param name="before">What the app finds as it starts, such as settings or a saved list, by the database's path.</param>
    public TestApp(Action<TestApp>? before, params DriveTarget[] drives)
    {
        Assert.True(Ui.IsHere, "The app is made on the window's thread.");
        Drives = new FakeDrives([.. drives]);
        SettingsStore = new AppSettingsStore(Database);
        SettingsStore.Save(AppSettings.Defaults with
        {
            CheckForUpdates = false,
            BackupFolder = Made("Backups"),
            InstallPage = new InstallOptions(SendArtwork: false),
            BackupPage = new InstallOptions(SendArtwork: false),
            BackupFormats = new BackupFormats(DvdAsChd: false),
        });
        SetupStore = new DriveSetupStore(Database);
        SaveStore = new SaveBackupStore(Database);
        SetupCopies = new SetupCopyStore(Database);
        SavedList = new InstalledGameListStore(Database);
        before?.Invoke(this);

        var http = new HttpClient(Net);
        var cache = new ArtworkCache(Made("Artwork"));
        var titles = new DiscTitleCache(Database);
        var jobs = new CardJobs(SaveStore, Folder);
        SaveBackups = new SaveBackups(SaveStore, jobs, () => SettingsStore.Load().SavesFolderOrDefault(), disc => titles.KnownTitle(disc.Canonical), TimeProvider.System);
        Main = new MainViewModel(
            SettingsStore,
            SavedList,
            cache,
            new ArtworkDownloader(new Artworks(this), cache),
            Log,
            question => Asked(question, Confirm(question)),
            question => Asked(question, Choose(question)),
            question => Asked(question, AskText(question)),
            new Titles(this),
            () => BundledBay,
            new GitHubReleaseFeed(http, "0.0.0"),
            new RedumpDatCache(http, Folder, "0.0.0"),
            Drives,
            null,
            key => SavedTarget = key,
            SetupStore,
            (drive, initial, _) => AskSetup(drive, initial),
            action => Dispatcher.CurrentDispatcher.BeginInvoke(action, DispatcherPriority.Background),
            new NhddlSource(ct => Nhddl.Latest(ct), (release, ct) => Nhddl.Download(release, ct)),
            new LoaderFileStore(Database),
            question => Asked(question, Answer(question)),
            (request, step) => Prepare(request, step),
            true,
            Drives,
            new AppSource(
                (_, _) => throw new GitHubDownloadException("There is no GitHub in these tests."),
                (_, _) => throw new GitHubDownloadException("There is no GitHub in these tests."),
                (_, _) => throw new GitHubDownloadException("There is no GitHub in these tests."),
                (_, _, _, _) => throw new GitHubDownloadException("There is no GitHub in these tests.")),
            _ => null,
            new FollowedAppStore(Database),
            SetupCopies,
            new FilesStore(Database),
            SaveBackups,
            SaveStore,
            jobs,
            disc => titles.KnownTitle(disc.Canonical),
            titles.KeepOfRemoved,
            new UiStateStore(Database),
            new IconCache(Path.Combine(Folder, "card-icons")),
            Disks,
            Discs);
        AsyncRelayCommand.Unexpected = Unexpected.Add;
        BackupRecycler.TakesForTests = path =>
        {
            Recycled.Add(Path.GetFileName(path));
            File.Delete(path);
        };
        Watch = new Watch().On(Main);
    }

    /// <summary>This app's own folder, in the tests' folder.</summary>
    public string Folder { get; } = Directory.CreateDirectory(Path.Combine(Ui.Folder, "app-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public string Database => Path.Combine(Folder, "loadout.sqlite");

    public MainViewModel Main { get; }

    public Watch Watch { get; }

    public OperationLog Log { get; } = new();

    public FakeDrives Drives { get; }

    public AppSettingsStore SettingsStore { get; }

    public DriveSetupStore SetupStore { get; }

    public SaveBackupStore SaveStore { get; }

    public SaveBackups SaveBackups { get; }

    public SetupCopyStore SetupCopies { get; }

    public InstalledGameListStore SavedList { get; }

    /// <summary>A picture the artwork website has, null for none, as at first; one that throws is a PC without the internet.</summary>
    public Func<DiscId, OplArtKind, byte[]?> Artwork { get; set; } = (_, _) => null;

    /// <summary>The PC's disc drive: one of the tests', empty until a disc is put in.</summary>
    public FakeDiscs Discs { get; } = new();

    public string? SavedTarget { get; private set; }

    public byte[]? BundledBay { get; set; }

    /// <summary>Every question asked, in order.</summary>
    public List<Question> Questions { get; } = [];

    /// <summary>The names of the files Loadout sent to the Recycle Bin: the user's own gets none of them.</summary>
    public List<string> Recycled { get; } = [];

    /// <summary>A look-up of a game's title waits for it.</summary>
    public Task TitlesWait { get; set; } = Task.CompletedTask;

    /// <summary>What a command met that no page handled: with any, the test fails as it ends.</summary>
    public List<Exception> Unexpected { get; } = [];

    public NoNet Net { get; } = new();

    // The answers. A question nobody expected is cancelled, and is in Questions.
    public Func<Question, bool> Confirm { get; set; } = _ => false;

    public Func<Question, int?> Choose { get; set; } = _ => null;

    public Func<Question, string?> AskText { get; set; } = _ => null;

    /// <summary>"This is another PS2": Add it, by the name offered.</summary>
    public static string? AddsIt(Question question) => question.Title == Loadout.Bay.Ps2Texts.AddTitle ? question.Text!.Initial : null;

    public Func<Question, QuestionAnswer?> Answer { get; set; } = _ => null;

    public Func<DriveTarget, DriveSetup, DriveSetup?> AskSetup { get; set; } = (_, setup) => setup;

    /// <summary>What Prepare for PS2 does once it may: nothing real, ever.</summary>
    public Func<PrepareRequest, IProgress<string>, Task<PrepareResult>> Prepare { get; set; } =
        (_, _) => Task.FromResult(new PrepareResult(null, "Not in this test.", true));

    public (Func<CancellationToken, Task<NhddlRelease>> Latest, Func<NhddlRelease, CancellationToken, Task<NhddlPackage>> Download) Nhddl { get; set; } =
        (_ => throw new GitHubDownloadException("There is no GitHub in these tests."), (_, _) => throw new GitHubDownloadException("There is no GitHub in these tests."));

    /// <summary>The disk each drive is on, by its letter: its own, unless the test says otherwise.</summary>
    public Dictionary<string, int> DiskNumbers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a disk holds, as Prepare looks: the drives with its number, unless the test says otherwise.</summary>
    public Func<int, DiskContents?>? Contents { get; set; }

    private DiskLook Disks => new(
        DiskOf,
        disk => Contents is { } given ? given(disk) : new DiskContents(
            32L << 30,
            512,
            [new DiskPartition(1 << 20, 31L << 30, "exFAT")],
            [.. Drives.Find().Where(drive => DiskOf(drive.Letter) == disk).Select(drive => new DiskVolume(1 << 20, 31L << 30, drive.Label, drive.VolumeSerial, true, [drive.Root]))],
            []));

    private int? DiskOf(string letter) =>
        DiskNumbers.TryGetValue(letter, out var disk) ? disk : 100 + Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(letter) % 100_000);

    /// <summary>A drive that is a folder of the tests', to Loadout a USB stick.</summary>
    public static DriveTarget Drive(string label, uint serial, string fileSystem = "exFAT", long free = 20L << 30)
    {
        var root = Directory.CreateDirectory(Path.Combine(Ui.Folder, "drives", label + "-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        return new DriveTarget(root + "\\", label, fileSystem, 32L << 30, free, serial, DriveKind.Usb);
    }

    /// <summary>A small game's disc, as an image of whole sectors.</summary>
    public static byte[] Disc(string id, int extraSectors = 0) => DiscImageBuilder.Build("GAME", "BOOT2 = cdrom0:\\" + id + ";1\r\nVER = 1.00\r\n", extraSectors: extraSectors);

    /// <summary>A game ready to install, from an image in this app's folder.</summary>
    public QueuePreviewItem Game(string id, string title, long? bytes = null)
    {
        var file = Path.Combine(Made("Images"), id + ".iso");
        File.WriteAllBytes(file, Disc(id));
        var scan = DiscScanner.ScanAsync([new ScanInput(file, ScanDepth.File)], null, new DiscScanOptions()).GetAwaiter().GetResult();
        var item = Assert.Single(scan.Items) with { DetectedTitle = title, NeedsName = false };
        Assert.Equal(QueueItemStatus.Ready, item.Status);
        return bytes is { } size ? item with { Layer0Sectors = (uint)(size / 2048) } : item;
    }

    /// <summary>A game on a drive already, named as OPL lists it.</summary>
    public static string GameOn(DriveTarget drive, string id, string title)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(drive.Root, "DVD")).FullName, id + "." + title + ".iso");
        File.WriteAllBytes(file, Disc(id));
        return file;
    }

    /// <summary>Redump's list, as the page gets it: these images match it, and any other of their size doesn't.</summary>
    public void RedumpLists(params byte[][] images)
    {
        var games = images.Select((image, i) =>
            $"<game name=\"Game {i}\"><category>Games</category><rom name=\"Game {i}.iso\" size=\"{image.Length}\" crc=\"00000000\" md5=\"00000000000000000000000000000000\" sha1=\"{Sha1(image)}\"/></game>");
        using var zipped = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(zipped, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        using (var dat = new StreamWriter(zip.CreateEntry("ps2.dat").Open()))
        {
            dat.Write("<?xml version=\"1.0\"?><datafile><header><name>Sony - PlayStation 2</name><version>2026-06-15 03-41-38</version></header>" + string.Concat(games) + "</datafile>");
        }

        var list = zipped.ToArray();
        Net.Answers = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(list) });
        using var read = new MemoryStream(list);
        _redump = RedumpDat.ReadZip(read);
    }

    private RedumpDat? _redump;

    // Redump's list names discs by SHA-1; it is a checksum here, not security.
    private static string Sha1(byte[] data)
    {
        using var sha1 = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA1);
        sha1.AppendData(data);
        return Convert.ToHexStringLower(sha1.GetHashAndReset());
    }

    /// <summary>A disc backed up already, in the backup folder; or half of it, with <paramref name="half"/>.</summary>
    public string Backup(string id, string name, byte[]? of = null, string? folder = null, bool half = false)
    {
        var files = new DiscBackupFiles(folder ?? Made("Backups"), name);
        var image = of ?? Disc(id);
        File.WriteAllBytes(files.Image, image);
        using var reader = new SimulatedDiscDrives(files.Image, []).Open(SimulatedDiscDrives.DriveName);
        var map = DiscCopyMap.New(reader.Sectors, DiscIdentity.Read(reader)!.Format());
        map.Mark(0, half ? reader.Sectors / 2 : reader.Sectors, DiscSectorState.ReadNormally);
        map.Save(files.Map);
        if (half)
        {
            return files.Name;
        }

        DiscBackupLibrary.FinishAsync(files, _redump, null, CancellationToken.None).GetAwaiter().GetResult();
        return files.Name;
    }

    /// <summary>Picks a drive as a person would, with how the PS2 reads it.</summary>
    /// <param name="meanwhile">While something the test began still runs: then nothing is waited for.</param>
    public async Task Pick(DriveTarget drive, DriveLoader loader = DriveLoader.Opl, bool meanwhile = false)
    {
        AskSetup = (_, setup) => setup with { Loader = loader };
        Main.Target.Pick(drive.Key);
        await Ui.Until(() => Main.Target.Drive?.Key == drive.Key);
        await (meanwhile ? Ui.Idle() : Settled());
    }

    /// <summary>
    /// Once nothing runs any more and every drive could be ejected: as it starts, the app looks at the cards of the drives plugged in, and a
    /// test must not take that for what it is about.
    /// </summary>
    public async Task Settled()
    {
        await Ui.Idle();
        await Ui.Until(() => Main.UpdateWaits() is null && Main.Target.Drives.All(drive => Main.Target.Eject!.CanEjectDrive(drive)));
    }

    /// <summary>A folder of this app's, made when it isn't there.</summary>
    public string Made(string name) => Directory.CreateDirectory(Path.Combine(Folder, name)).FullName;

    public void Dispose()
    {
        Main.Dispose();
        AsyncRelayCommand.Unexpected = null;
        Loadout.Bay.Ps2Texts.NameFor = _ => null;
        BackupRecycler.TakesForTests = _ => throw new InvalidOperationException("No app of the tests' runs.");
        Ui.Remove(Folder);
        Assert.Empty(Unexpected);
        Assert.Empty(Watch.Elsewhere);
        Assert.DoesNotContain(Net.Asked, uri => !uri.StartsWith("http://redump.org/", StringComparison.Ordinal));
    }

    private T Asked<T>(Question question, T answer)
    {
        Questions.Add(question);
        return answer;
    }

    /// <summary>The network: none. Whatever asks for it is answered as a PC offline is, and written down.</summary>
    public sealed class NoNet : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        /// <summary>An answer the test gives in place of none.</summary>
        public Func<HttpRequestMessage, Task<HttpResponseMessage>>? Answers { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(request.RequestUri!.AbsoluteUri);
            }

            if (Answers is { } answers)
            {
                return answers(request);
            }

            throw new HttpRequestException("There is no network in these tests.", null, HttpStatusCode.ServiceUnavailable);
        }
    }

    private sealed class Artworks(TestApp app) : IArtworkProvider
    {
        public Task<ArtworkDownload?> DownloadAsync(DiscId discId, OplArtKind kind, CancellationToken cancellationToken) =>
            Task.FromResult(app.Artwork(discId, kind) is { } picture ? new ArtworkDownload("test", picture) : null);
    }

    private sealed class Titles(TestApp app) : IDiscTitleCatalog
    {
        public async Task<DiscTitleLookup> LookupAsync(DiscId discId, CancellationToken cancellationToken)
        {
            await app.TitlesWait;
            return new DiscTitleLookup(discId.Canonical, "Game " + discId.Canonical, Found: true, FromCache: true);
        }
    }
}

/// <summary>The drives plugged in, and how Windows ejects one.</summary>
internal sealed class FakeDrives(List<DriveTarget> drives) : IDriveFinder, IDriveEjector
{
    private readonly Lock _gate = new();

    /// <summary>What an eject does, on the thread it runs on.</summary>
    public Func<DriveTarget, DriveEjectResult> Ejects { get; set; } = _ => DriveEjectResult.Failed("Not in this test.");

    /// <summary>How often the drives were read, and how often of that on the window's thread, which stands still for a stick that hangs.</summary>
    public (int All, int OnWindow) Reads { get; private set; }

    public IReadOnlyList<DriveTarget> Find()
    {
        lock (_gate)
        {
            Reads = (Reads.All + 1, Reads.OnWindow + (Ui.IsHere ? 1 : 0));
            return [.. drives];
        }
    }

    /// <summary>Plugs in, pulls out or changes drives.</summary>
    public void Now(params DriveTarget[] now)
    {
        lock (_gate)
        {
            drives.Clear();
            drives.AddRange(now);
        }
    }

    public DriveEjectResult Eject(DriveTarget drive) => Ejects(drive);
}

/// <summary>A disc drive of the tests' own: what is in it, where its disc can't be read, and a hold on the reading.</summary>
internal sealed class FakeDiscs : IDiscDrives
{
    private byte[]? _disc;
    private int _put;

    public const string Name = "S:";

    /// <summary>Whether a read of these sectors fails.</summary>
    public Func<long, int, bool> Fails { get; set; } = (_, _) => false;

    /// <summary>Called before each read, on the copier's thread: it may wait, or throw as a drive that is gone does.</summary>
    public Action<long> Reading { get; set; } = _ => { };

    public int Ejected { get; private set; }

    /// <summary>How many sectors the drive says a disc has, where that isn't how many it has: a disc of several GB without them.</summary>
    public long? SaysSectors { get; set; }

    public DiscCopierSettings? CopierSettings { get; } = new()
    {
        FirstRest = TimeSpan.FromMilliseconds(5),
        ShortestRest = TimeSpan.FromMilliseconds(5),
        LongestRest = TimeSpan.FromMilliseconds(10),
        RestChange = TimeSpan.FromMilliseconds(1),
        RestCheckEvery = TimeSpan.FromMilliseconds(5),
        RestLimit = TimeSpan.FromMilliseconds(50),
        StartWait = TimeSpan.FromMilliseconds(100),
        StallTime = TimeSpan.FromMinutes(1),
        SaveEvery = TimeSpan.FromMilliseconds(50),
    };

    // Windows has no AutoPlay to hold back for it.
    public bool IsSimulated => true;

    public void Put(byte[]? disc)
    {
        _disc = disc;
        _put++;
    }

    public IReadOnlyList<string> List() => [Name];

    public string Fingerprint(string drive) => _disc is null ? string.Empty : "disc " + _put;

    public DiscInDrive? Look(string drive)
    {
        if (_disc is null)
        {
            return null;
        }

        using var reader = new Reader(this, _disc, held: false);
        return new DiscInDrive(Name, DiscMedia.Dvd, SaysSectors ?? reader.Sectors, 1, 0, "GAME", DiscIdentity.Read(reader));
    }

    public IDiscReader Open(string drive) => _disc is { } disc ? new Reader(this, disc, held: true) : throw new IOException("There is no disc in " + drive + ".");

    public bool TryEject(string drive)
    {
        Ejected++;
        return true;
    }

    private sealed class Reader(FakeDiscs discs, byte[] disc, bool held) : IDiscReader
    {
        public string Name => FakeDiscs.Name;

        public long Sectors => disc.Length / DiscSectors.Size;

        public DiscMedia Media => DiscMedia.Dvd;

        public int Layers => 1;

        public long Layer0Sectors => 0;

        public int CopySectorSize => DiscSectors.Size;

        public bool TryReadForCopy(long sector, Span<byte> destination, out string? failure) => TryRead(sector, destination, out failure);

        public bool TryRead(long sector, Span<byte> destination, out string? failure)
        {
            if (held)
            {
                discs.Reading(sector);
            }

            var count = destination.Length / DiscSectors.Size;
            if (held && discs.Fails(sector, count))
            {
                failure = "Data error (cyclic redundancy check).";
                return false;
            }

            disc.AsSpan((int)sector * DiscSectors.Size, destination.Length).CopyTo(destination);
            failure = null;
            return true;
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>A game's data that comes only once the test lets it: an install that runs for as long as the test needs.</summary>
internal sealed class HeldGame(byte[] image) : Stream
{
    private readonly ManualResetEventSlim _go = new();
    private readonly MemoryStream _inner = new(image);

    /// <summary>Set once the install reads it: it runs, and writes.</summary>
    public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _inner.Length;

    public override long Position
    {
        get => _inner.Position;
        set => _inner.Position = value;
    }

    public void LetGo() => _go.Set();

    public override int Read(byte[] buffer, int offset, int count)
    {
        Reading.TrySetResult();
        Assert.True(_go.Wait(TimeSpan.FromSeconds(50)), "Nobody let the game go.");
        return _inner.Read(buffer, offset, count);
    }

    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    // A cancel frees whatever waits here, as it does a real read.
    protected override void Dispose(bool disposing)
    {
        _go.Set();
        base.Dispose(disposing);
    }
}
