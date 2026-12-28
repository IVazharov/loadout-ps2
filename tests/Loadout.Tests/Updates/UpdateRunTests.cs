using System.IO.Compression;
using System.Net;
using Loadout.Fakes;

namespace Loadout.Updates;

public sealed class UpdateRunTests : IDisposable
{
    private static readonly AppVersion Next = AppVersion.Parse("0.10.1");

    private readonly string _temp = Directory.CreateTempSubdirectory("loadout-update-run-").FullName;
    private readonly List<UpdateStep> _steps = [];

    private string AppFolder => Path.Combine(_temp, "app");

    private string WorkFolder => Path.Combine(AppFolder, "data", "update");

    private string Exe => File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe"));

    public void Dispose() => TempDirectory.Delete(_temp);

    [Fact]
    public async Task AnUpdateGoesFromTheDownloadToTheNewFiles()
    {
        using var run = new UpdateRun(Installer(new HeldCheck()), () => null);

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(new UpdateResult(UpdateEnd.Replaced), result);
        Assert.Equal([UpdateStep.Downloading, UpdateStep.Checking, UpdateStep.Replacing], _steps);
        Assert.Equal("new exe", Exe);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelOrAClosedWindowWhileTheSignatureIsCheckedReplacesNothing(bool closed)
    {
        var check = new HeldCheck(hold: true);
        var run = new UpdateRun(Installer(check), () => null);
        var running = run.RunAsync(Offer(), _steps.Add, null);
        await check.Asked.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // The window's X disposes the run as soon as it has closed.
        Assert.True(run.Cancel());
        if (closed)
        {
            run.Dispose();
        }

        check.Go.Set();
        var result = await running.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(UpdateEnd.Cancelled, result.End);
        Assert.DoesNotContain(UpdateStep.Replacing, _steps);
        Assert.Equal("old exe", Exe);
        run.Dispose();
    }

    [Fact]
    public async Task ACancelAsTheCheckEndsReplacesNothing()
    {
        // The last moment there is: the check is over, and only what runs is asked again.
        var asked = 0;
        UpdateRun? run = null;
        run = new UpdateRun(Installer(new HeldCheck()), () =>
        {
            if (++asked == 2)
            {
                run!.Cancel();
            }

            return null;
        });

        Assert.Equal(UpdateEnd.Cancelled, (await run.RunAsync(Offer(), _steps.Add, null)).End);
        Assert.Equal("old exe", Exe);
        run.Dispose();
    }

    [Fact]
    public async Task OnceTheFilesAreSwappedACancelSaysNo()
    {
        UpdateRun? run = null;
        var said = true;
        run = new UpdateRun(Installer(new HeldCheck()), () => null);

        var result = await run.RunAsync(Offer(), step => said = step != UpdateStep.Replacing || run!.Cancel(), null);

        Assert.False(said);
        Assert.Equal(UpdateEnd.Replaced, result.End);
        run.Dispose();
    }

    [Fact]
    public async Task WhatRunsStopsAnUpdateBeforeItsDownload()
    {
        using var run = new UpdateRun(Installer(new HeldCheck()), () => "Loadout is backing up a disc. Update when that is done.");

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(new UpdateResult(UpdateEnd.Failed, "Loadout is backing up a disc. Update when that is done."), result);
        Assert.Empty(_steps);
    }

    [Fact]
    public async Task AJobThatBeganDuringTheDownloadStopsItBeforeTheSwap()
    {
        using var run = new UpdateRun(Installer(new HeldCheck()), () => _steps.Contains(UpdateStep.Checking) ? "Loadout is busy." : null);

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(new UpdateResult(UpdateEnd.Failed, "Loadout is busy. Nothing was changed."), result);
        Assert.Equal("old exe", Exe);
    }

    [Fact]
    public async Task AWorkFolderThatCantBeWrittenToEndsTheUpdateAndSaysSo()
    {
        // A file where the folder goes: as a folder without the right to write, it can't be made.
        var installer = Installer(new HeldCheck());
        Directory.CreateDirectory(Path.GetDirectoryName(WorkFolder)!);
        File.WriteAllText(WorkFolder, "in the way");
        using var run = new UpdateRun(installer, () => null);

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(UpdateEnd.Failed, result.End);
        Assert.Contains("could not be saved", result.Why, StringComparison.Ordinal);
        Assert.Null(result.Unexpected);
    }

    [Fact]
    public async Task ADownloadFolderThatRefusesTheFileEndsTheUpdateAndSaysSo()
    {
        // A folder of the download's name: Windows answers the write with "access is denied", which is no IOException.
        Directory.CreateDirectory(Path.Combine(WorkFolder, "download", "Loadout.zip.part"));
        using var run = new UpdateRun(Installer(new HeldCheck()), () => null);

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(UpdateEnd.Failed, result.End);
        Assert.Contains("could not be saved", result.Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnErrorNobodyExpectedEndsTheUpdateToo()
    {
        using var run = new UpdateRun(Installer(new HeldCheck(fails: true)), () => null);

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(UpdateEnd.Failed, result.End);
        Assert.IsType<NotSupportedException>(result.Unexpected);
        Assert.Equal("old exe", Exe);
        Assert.True(run.Cancel());
    }

    [Fact]
    public async Task AnUpdateAfterACancelledOneWaitsUntilThatLetsGoOfItsFiles()
    {
        var check = new HeldCheck(hold: true);
        var installer = Installer(check);
        var first = new UpdateRun(installer, () => null);
        var stopping = first.RunAsync(Offer(), _ => { }, null);
        await check.Asked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        first.Dispose();

        using var second = new UpdateRun(installer, () => null);
        var running = second.RunAsync(Offer(), _steps.Add, null);
        await Task.Delay(100);
        Assert.Empty(_steps);

        check.Go.Set();
        Assert.Equal(UpdateEnd.Cancelled, (await stopping.WaitAsync(TimeSpan.FromSeconds(30))).End);
        Assert.Equal(UpdateEnd.Replaced, (await running.WaitAsync(TimeSpan.FromSeconds(30))).End);
        Assert.Equal("new exe", Exe);
    }

    [Fact]
    public async Task AThirdUpdateStillWaitsForTheFirstWhenTheSecondWasCancelledInLine()
    {
        var check = new HeldCheck(hold: true);
        var installer = Installer(check);
        using var first = new UpdateRun(installer, () => null);
        var checking = first.RunAsync(Offer(), _ => { }, null);
        await check.Asked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using var second = new UpdateRun(installer, () => null);
        var waiting = second.RunAsync(Offer(), _ => { }, null);
        using var third = new UpdateRun(installer, () => null);
        var last = third.RunAsync(Offer(), _steps.Add, null);

        second.Cancel();
        Assert.Equal(UpdateEnd.Cancelled, (await waiting.WaitAsync(TimeSpan.FromSeconds(30))).End);
        await Task.Delay(100);
        Assert.Empty(_steps);

        first.Cancel();
        check.Go.Set();
        await checking.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(UpdateEnd.Replaced, (await last.WaitAsync(TimeSpan.FromSeconds(30))).End);
    }

    [Fact]
    public async Task ACancelStopsADownloadThatStandsStill()
    {
        var body = new StuckStream();
        using var run = new UpdateRun(Installer(new HeldCheck(), body), () => null);
        var running = run.RunAsync(Offer(), _steps.Add, null);
        await body.Reading.Task.WaitAsync(TimeSpan.FromSeconds(30));

        run.Cancel();

        Assert.Equal(UpdateEnd.Cancelled, (await running.WaitAsync(TimeSpan.FromSeconds(30))).End);
        Assert.Equal("old exe", Exe);
    }

    [Fact]
    public async Task ALineThatBreaksInTheMiddleIsNotAFullDisk()
    {
        using var run = new UpdateRun(Installer(new HeldCheck(), new StuckStream { Breaks = true }), () => null);

        var result = await run.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(new UpdateResult(UpdateEnd.Failed, "The download from GitHub broke off. Check that this PC is online and try again."), result);
    }

    [Fact]
    public async Task AfterASwapThatFailedItsWindowCanBeClosed()
    {
        using var run = new UpdateRun(Installer(new HeldCheck()), () => null);
        using (new FileStream(Path.Combine(AppFolder, "LoadoutPS2.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(UpdateEnd.Failed, (await run.RunAsync(Offer(), _steps.Add, null)).End);
        }

        Assert.Contains(UpdateStep.Replacing, _steps);
        Assert.False(run.IsSwapping);
        Assert.True(run.Cancel());
        Assert.Equal("old exe", Exe);
    }

    [Fact]
    public async Task TwoLoadoutsFromOneFolderDontUpdateAtOnce()
    {
        var check = new HeldCheck(hold: true);
        using var first = new UpdateRun(Installer(check), () => null);
        var checking = first.RunAsync(Offer(), _ => { }, null);
        await check.Asked.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // Another process has an installer of its own.
        using var other = new UpdateRun(Installer(new HeldCheck()), () => null);
        var refused = await other.RunAsync(Offer(), _steps.Add, null);

        Assert.Equal(UpdateEnd.Failed, refused.End);
        Assert.Contains("Another Loadout started from this folder", refused.Why, StringComparison.Ordinal);
        check.Go.Set();
        Assert.Equal(UpdateEnd.Replaced, (await checking.WaitAsync(TimeSpan.FromSeconds(30))).End);
    }

    private UpdateInstaller Installer(IExecutableCheck check, Stream? body = null)
    {
        Directory.CreateDirectory(AppFolder);
        File.WriteAllText(Path.Combine(AppFolder, "LoadoutPS2.exe"), "old exe");
        return new UpdateInstaller(new HttpClient(new Handler(body ?? new MemoryStream(Zip()))), "0.10.0", AppFolder, WorkFolder, check);
    }

    private static byte[] Zip()
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("LoadoutPS2.exe").Open());
            writer.Write("new exe");
        }

        return memory.ToArray();
    }

    private static UpdateOffer Offer()
    {
        var download = new ReleaseAsset("Loadout.zip", new Uri("https://example.invalid/Loadout.zip"), 0);
        var release = new PublishedRelease(Next, new Uri("https://example.invalid/v0.10.1"), "notes", [download]);
        return new UpdateOffer(release, download, [release]);
    }

    // An answer whose body never comes, or breaks off, as a line that is cut does.
    private sealed class StuckStream : MemoryStream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Breaks { get; init; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            if (Breaks)
            {
                throw new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    private sealed class HeldCheck(bool hold = false, bool fails = false) : IExecutableCheck
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim Go { get; } = new(!hold);

        public string? Problem(string executable, AppVersion version)
        {
            Asked.TrySetResult();
            Assert.True(Go.Wait(TimeSpan.FromSeconds(30)));
            return fails ? throw new NotSupportedException("no") : null;
        }
    }

    private sealed class Handler(Stream body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body is MemoryStream and not StuckStream ? new MemoryStream(((MemoryStream)body).ToArray()) : body) });
    }
}
