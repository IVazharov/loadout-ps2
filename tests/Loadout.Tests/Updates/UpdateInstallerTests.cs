using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.Versioning;
using Loadout.Fakes;

namespace Loadout.Updates;

public sealed class UpdateInstallerTests : IDisposable
{
    private static readonly AppVersion Next = AppVersion.Parse("0.10.1");

    private readonly string _temp = Directory.CreateTempSubdirectory("loadout-update-").FullName;

    private string AppFolder => Path.Combine(_temp, "app");

    private string WorkFolder => Path.Combine(AppFolder, "data", "update");

    public void Dispose() => TempDirectory.Delete(_temp);

    [Fact]
    public void AReleaseIsUnpackedAndChecked()
    {
        var check = new FakeCheck(null);
        var installer = Installer(check);
        var zip = Zip(("LoadoutPS2.exe", "new exe"), ("README.md", "new readme"));

        var update = installer.Prepare(zip, Next);

        Assert.Equal(Next, update.Version);
        Assert.Equal(["LoadoutPS2.exe", "README.md"], update.Files.Order(StringComparer.Ordinal));
        Assert.Equal(Path.Combine(update.Folder, "LoadoutPS2.exe"), check.Checked);
        Assert.Equal(Next, check.Version);
    }

    [Fact]
    public void ADownloadThatFailsItsCheckChangesNothing()
    {
        var installer = Installer(new FakeCheck("The download is not signed."));
        var zip = Zip(("LoadoutPS2.exe", "new exe"));

        var error = Assert.Throws<UpdateInstallException>(() => installer.Prepare(zip, Next));

        Assert.Equal("The download is not signed. Nothing was changed.", error.Message);
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
    }

    [Theory]
    [InlineData("loadoutps2.exe")]
    [InlineData("LoadoutPS2.exe")]
    [InlineData("readme.md")]
    [InlineData("README.md")]
    public void ASecondEntryForAReleasesOwnFileIsRefusedBeforeAnythingIsUnpacked(string name)
    {
        var installer = Installer(new FakeCheck(null));
        var zip = Zip(("LoadoutPS2.exe", "new exe"), ("README.md", "new readme"), (name, "x"));

        var error = Assert.Throws<UpdateInstallException>(() => installer.Prepare(zip, Next));

        Assert.Equal("The download holds " + name + " twice. Nothing was changed.", error.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(WorkFolder, "staging")));
    }

    [Fact]
    public void WhateverElseALaterReleaseHoldsIsLeftOutWhateverItsName()
    {
        // Never unpacked anywhere, so neither a folder nor a way out of it matters: 0.12.0 must be able to update to any later release.
        var installer = Installer(new FakeCheck(null));

        var update = installer.Prepare(
            Zip(("licences/", ""), ("licences/a.txt", "x"), ("licences/README.md", "x"), ("../x.dll", "x"), ("C:\\x.dll", "x"), ("..", "x"), ("Guide.pdf", "x"), ("Guide.pdf", "x"),
                ("a.txt\r\nLoadout Bay was removed", "x"), (new string('n', 300), "x"), ("LoadoutPS2.exe", "new exe"), ("README.md", "new readme")),
            Next);
        installer.Apply(update);

        Assert.Equal(["LoadoutPS2.exe", "README.md"], update.Files.Order(StringComparer.Ordinal));
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
        Assert.Equal("new readme", File.ReadAllText(Path.Combine(AppFolder, "README.md")));
        Assert.Empty(Directory.GetFiles(_temp, "*.dll", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_temp, "a.txt", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetDirectories(_temp, "licences", SearchOption.AllDirectories));
        Assert.False(File.Exists(@"C:\x.dll"));

        // One line each on Logs, whatever is in the name, and none endless.
        var told = Installer(new FakeCheck(null), AppFolder).TakeLeftOut();
        Assert.Equal(["licences/", "licences/a.txt", "licences/README.md", "../x.dll", @"C:\x.dll", "..", "Guide.pdf", "a.txt??Loadout Bay was removed", new string('n', 99) + "…"], told);
    }

    [Fact]
    public void AFileALaterReleaseAddsIsLeftOutAndNeverLiesBesideTheProgram()
    {
        // Only the program is signed, and Windows may load a DLL from the folder of the program it starts: so nothing else of the zip is
        // there as the signature is checked, nor in Loadout's folder afterwards. What an earlier try left behind isn't either.
        var check = new FakeCheck(null);
        var installer = Installer(check);
        Directory.CreateDirectory(Path.Combine(WorkFolder, "staging"));
        File.WriteAllText(Path.Combine(WorkFolder, "staging", "version.dll"), "old try");
        string[] beside = [];
        check.Asked = executable => beside = [.. Directory.GetFileSystemEntries(Path.GetDirectoryName(executable)!).Select(entry => Path.GetFileName(entry)!).Order(StringComparer.Ordinal)];

        var update = installer.Prepare(Zip(("version.dll", "x"), ("LoadoutPS2.exe", "new exe"), ("Guide.pdf", "x"), ("README.md", "new readme"), ("LoadoutPS2.exe.old", "x")), Next);
        installer.Apply(update);

        Assert.Equal(["LoadoutPS2.exe", "README.md"], beside);
        Assert.Equal(["LoadoutPS2.exe", "README.md"], update.Files.Order(StringComparer.Ordinal));
        Assert.Equal(["version.dll", "Guide.pdf", "LoadoutPS2.exe.old"], update.LeftOut);
        Assert.Empty(Directory.GetFiles(_temp, "version.dll", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_temp, "Guide.pdf", SearchOption.AllDirectories));
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));

        // This Loadout's own old program, not the zip's file of that name.
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe.old")));
    }

    [Fact]
    public void TheNewLoadoutHearsOnceWhatWasLeftOut()
    {
        var installer = Installer(new FakeCheck(null));
        installer.Apply(installer.Prepare(Zip(("LoadoutPS2.exe", "new exe"), ("Guide.pdf", "x")), Next));
        var restarted = Installer(new FakeCheck(null), AppFolder);

        Assert.True(restarted.CleanUp());

        Assert.Equal(["Guide.pdf"], restarted.TakeLeftOut());
        Assert.Empty(restarted.TakeLeftOut());

        // An update with nothing left out says nothing.
        installer.Apply(installer.Prepare(Zip(("LoadoutPS2.exe", "newer exe"), ("README.md", "x")), Next));
        Assert.Empty(restarted.TakeLeftOut());
    }

    [Fact]
    public void AProgramUnderAnotherSpellingOfItsNameIsNone()
    {
        var installer = Installer(new FakeCheck(null));

        foreach (var name in new[] { "loadoutps2.exe", "app/LoadoutPS2.exe" })
        {
            Assert.Contains("has no LoadoutPS2.exe", Assert.Throws<UpdateInstallException>(() => installer.Prepare(Zip((name, "x"), ("README.md", "x")), Next)).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheReleaseWorkflowPutsExactlyTheFilesAnUpdateTakesInTheZip()
    {
        // A file added there is left out by every Loadout that updates and doesn't know its name: UpdateInstaller.ReleaseFiles says so.
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Loadout.slnx")))
        {
            folder = folder.Parent;
        }

        var lines = File.ReadAllLines(Path.Combine(folder.FullName, ".github", "workflows", "release.yml")).Select(line => line.Trim()).ToList();

        Assert.Equal(["LoadoutPS2.exe", "README.md"], UpdateInstaller.ReleaseFiles);
        Assert.Contains("$exe = 'publish/LoadoutPS2.exe'", lines);
        Assert.Equal(["Copy-Item $exe, README.md app/"], lines.Where(line => line.Contains("Copy-Item", StringComparison.Ordinal) && line.Contains("app/", StringComparison.Ordinal)));
        Assert.Contains("Compress-Archive -Path app/* -DestinationPath $zip", lines);
    }

    [Fact]
    public async Task AnotherLoadoutsStartLeavesTheFilesOfAnUpdateUnderWay()
    {
        var installer = Installer(new FakeCheck(null));
        var other = Installer(new FakeCheck(null), AppFolder);
        using (await installer.TakeWorkFolderAsync(CancellationToken.None))
        {
            var update = installer.Prepare(Zip(("LoadoutPS2.exe", "new exe"), ("README.md", "new readme")), Next);

            Assert.False(other.CleanUp());

            Assert.True(File.Exists(Path.Combine(update.Folder, "LoadoutPS2.exe")));
        }

        Assert.True(other.CleanUp());
        Assert.False(Directory.Exists(Path.Combine(WorkFolder, "staging")));
    }

    [Fact]
    public void AZipWithoutTheExecutableIsRefused()
    {
        var installer = Installer(new FakeCheck(null));

        var error = Assert.Throws<UpdateInstallException>(() => installer.Prepare(Zip(("README.md", "x")), Next));

        Assert.Contains("LoadoutPS2.exe", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplySwapsTheFilesKeepsTheOldOnesAndCleanUpRemovesThem()
    {
        var installer = Installer(new FakeCheck(null));
        var update = installer.Prepare(Zip(("LoadoutPS2.exe", "new exe"), ("README.md", "new readme")), Next);

        installer.Apply(update);

        Assert.Equal("new exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
        Assert.Equal("new readme", File.ReadAllText(Path.Combine(AppFolder, "README.md")));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe.old")));
        Assert.Equal("old readme", File.ReadAllText(Path.Combine(AppFolder, "README.md.old")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(AppFolder, "data", "loadout.sqlite")));

        Assert.True(installer.CleanUp());

        Assert.False(File.Exists(Path.Combine(AppFolder, "LoadoutPS2.exe.old")));
        Assert.False(File.Exists(Path.Combine(AppFolder, "README.md.old")));
        Assert.False(Directory.Exists(update.Folder));
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(AppFolder, "data", "loadout.sqlite")));
    }

    [Fact]
    public void ASwapThatFailsPartWayPutsBackWhatItChanged()
    {
        var installer = Installer(new FakeCheck(null));
        var update = installer.Prepare(Zip(("LoadoutPS2.exe", "new exe"), ("README.md", "new readme")), Next);

        // The program is open in a way that it can't be moved aside, after the readme was swapped.
        using (new FileStream(Path.Combine(AppFolder, "LoadoutPS2.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Assert.Throws<UpdateInstallException>(() => installer.Apply(update));
            Assert.Contains("unchanged", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal("old exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
        Assert.Equal("old readme", File.ReadAllText(Path.Combine(AppFolder, "README.md")));
        Assert.Empty(Directory.GetFiles(AppFolder, "*.old"));
    }

    [Fact]
    public void AFolderLoadoutCanWriteToIsSeenAsSo()
    {
        Assert.True(Installer(new FakeCheck(null)).CanWriteAppFolder());
        Assert.Empty(Directory.GetFiles(AppFolder, "*.tmp"));
    }

    [Fact]
    public async Task TheDownloadIsSavedWithItsProgress()
    {
        var body = new byte[200_000];
        Random.Shared.NextBytes(body);
        var installer = Installer(new FakeCheck(null), new Handler(HttpStatusCode.OK, body));
        var seen = new List<long>();

        var zip = await installer.DownloadAsync(Offer(body.Length), new SyncProgress(seen.Add), CancellationToken.None);

        Assert.Equal(body, await File.ReadAllBytesAsync(zip));
        Assert.Equal(body.Length, seen[^1]);
        Assert.False(File.Exists(zip + ".part"));
    }

    [Theory]
    [InlineData(150_000, "ended early")]
    [InlineData(250_000, "larger")]
    public async Task ADownloadOfTheWrongSizeIsRefused(int size, string said)
    {
        var installer = Installer(new FakeCheck(null), new Handler(HttpStatusCode.OK, new byte[size]));

        var error = await Assert.ThrowsAsync<UpdateInstallException>(() => installer.DownloadAsync(Offer(200_000), null, CancellationToken.None));

        Assert.Contains(said, error.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.Combine(WorkFolder, "download")));
    }

    [Fact]
    public async Task AFailedDownloadSaysSo()
    {
        var installer = Installer(new FakeCheck(null), new Handler(HttpStatusCode.NotFound, []));

        var error = await Assert.ThrowsAsync<UpdateInstallException>(() => installer.DownloadAsync(Offer(10), null, CancellationToken.None));

        Assert.Contains("404", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CleanUpRemovesTheOldFilesWhenTheAppFolderEndsWithASeparator()
    {
        // The app passes AppContext.BaseDirectory, which ends with a separator: until 0.11.2 every update kept its .old files.
        Installer(new FakeCheck(null));
        var installer = Installer(new FakeCheck(null), AppFolder + Path.DirectorySeparatorChar);
        installer.Apply(installer.Prepare(Zip(("LoadoutPS2.exe", "new exe"), ("README.md", "new readme")), Next));
        var restarted = Installer(new FakeCheck(null), AppFolder + Path.DirectorySeparatorChar);

        Assert.True(restarted.CleanUp());

        Assert.False(File.Exists(Path.Combine(AppFolder, "LoadoutPS2.exe.old")));
        Assert.False(File.Exists(Path.Combine(AppFolder, "README.md.old")));
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
    }

    [Fact]
    public void CleanUpRemovesTheOldFilesEarlierUpdatesLeftWithoutAList()
    {
        var installer = Installer(new FakeCheck(null));
        File.WriteAllText(Path.Combine(AppFolder, "LoadoutPS2.exe.old"), "0.10.0");
        File.WriteAllText(Path.Combine(AppFolder, "README.md.old"), "0.10.0");
        File.WriteAllText(Path.Combine(AppFolder, "notes.txt.old"), "the user's");

        Assert.True(installer.CleanUp());

        Assert.False(File.Exists(Path.Combine(AppFolder, "LoadoutPS2.exe.old")));
        Assert.False(File.Exists(Path.Combine(AppFolder, "README.md.old")));
        Assert.True(File.Exists(Path.Combine(AppFolder, "notes.txt.old")));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(AppFolder, "LoadoutPS2.exe")));
    }

    private UpdateInstaller Installer(IExecutableCheck check, string appFolder) =>
        new(new HttpClient(new Handler(HttpStatusCode.OK, [])), "0.10.0", appFolder, WorkFolder, check);

    private UpdateInstaller Installer(IExecutableCheck check, HttpMessageHandler? handler = null)
    {
        Directory.CreateDirectory(Path.Combine(AppFolder, "data"));
        if (!File.Exists(Path.Combine(AppFolder, "LoadoutPS2.exe")))
        {
            File.WriteAllText(Path.Combine(AppFolder, "LoadoutPS2.exe"), "old exe");
            File.WriteAllText(Path.Combine(AppFolder, "README.md"), "old readme");
            File.WriteAllText(Path.Combine(AppFolder, "data", "loadout.sqlite"), "keep");
        }

        return new UpdateInstaller(new HttpClient(handler ?? new Handler(HttpStatusCode.OK, [])), "0.10.0", AppFolder, WorkFolder, check);
    }

    private string Zip(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(_temp, "release-" + Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(text);
        }

        return path;
    }

    private static UpdateOffer Offer(long size)
    {
        var download = new ReleaseAsset("Loadout-PS2-0.10.1-win-x64.zip", new Uri("https://example.invalid/Loadout-PS2-0.10.1-win-x64.zip"), size);
        var release = new PublishedRelease(Next, new Uri("https://example.invalid/v0.10.1"), "notes", [download]);
        return new UpdateOffer(release, download, [release]);
    }

    private sealed class FakeCheck(string? problem) : IExecutableCheck
    {
        public string? Checked { get; private set; }

        public AppVersion? Version { get; private set; }

        public Action<string>? Asked { get; set; }

        public string? Problem(string executable, AppVersion version)
        {
            Asked?.Invoke(executable);
            Checked = executable;
            Version = version;
            return problem;
        }
    }

    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private sealed class Handler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
    }
}

[SupportedOSPlatform("windows")]
public sealed class SignedExecutableCheckTests : IDisposable
{
    // .NET's own library, signed by Microsoft: a real signature to check against.
    private static readonly string Signed = typeof(object).Assembly.Location;

    private readonly string _temp = Directory.CreateTempSubdirectory("loadout-update-").FullName;

    public void Dispose() => TempDirectory.Delete(_temp);

    // Who signed .NET's library: ".NET" now, "Microsoft Corporation" in older runtimes.
    private static string SignerOf(string file)
    {
#pragma warning disable SYSLIB0057
        using var certificate = new System.Security.Cryptography.X509Certificates.X509Certificate2(
            System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
        return certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, forIssuer: false);
    }

    [Fact]
    public void AFileSignedBySomeoneElseIsRefused()
    {
        var problem = new SignedExecutableCheck().Problem(Signed, AppVersion.Parse("0.10.1"));

        Assert.Equal("The download is signed by " + SignerOf(Signed) + ", not by Open Source Developer Ivan Vazharov.", problem);
    }

    [Fact]
    public void TheRightSignerAndVersionPass()
    {
        var version = AppVersion.Parse(FileVersionInfo.GetVersionInfo(Signed).ProductVersion!);

        var check = new SignedExecutableCheck(SignerOf(Signed));

        Assert.Null(check.Problem(Signed, version));
        Assert.StartsWith("The download is version ", check.Problem(Signed, AppVersion.Parse("0.10.1")), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnsignedFileIsRefused()
    {
        var file = Path.Combine(_temp, "LoadoutPS2.exe");
        File.WriteAllBytes(file, new byte[4096]);

        Assert.Equal("The download is not signed.", new SignedExecutableCheck().Problem(file, AppVersion.Parse("0.10.1")));
    }

    [Fact]
    public void AFileChangedAfterSigningIsRefused()
    {
        var file = Path.Combine(_temp, "changed.dll");
        var bytes = File.ReadAllBytes(Signed);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(file, bytes);

        Assert.Equal("The download was changed after it was signed.", new SignedExecutableCheck().Problem(file, AppVersion.Parse("0.10.1")));
    }
}
