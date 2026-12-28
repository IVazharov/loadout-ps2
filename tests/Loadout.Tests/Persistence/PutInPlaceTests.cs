namespace Loadout.Persistence;

public sealed class PutInPlaceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-in-place-").FullName;

    private string Made => Path.Combine(_folder, "game.new");

    private string There => Path.Combine(_folder, "game.map");

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_folder))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        TempDirectory.Delete(_folder);
    }

    /// <summary>Has a file open for a moment, as a reader or a virus scanner does, which keeps it from being replaced or moved; done as it lets go.</summary>
    internal static Task Hold(string path)
    {
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Task.Delay(250).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
    }

    // Either file may be the one that is held: the old one by a reader, the new one by a virus scanner.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileHeldForAMomentIsWaitedFor(bool theNewOne)
    {
        File.WriteAllText(There, "old");
        File.WriteAllText(Made, "new");
        var done = Hold(theNewOne ? Made : There);

        PutInPlace.Move(Made, There);

        await done;
        Assert.Equal("new", File.ReadAllText(There));
        Assert.False(File.Exists(Made));
    }

    // A refusal that stays is told as Windows gave it, and nothing is lost: a mark, a file held for good, a part of one locked.
    [Theory]
    [InlineData("read-only")]
    [InlineData("the old one open")]
    [InlineData("the new one open")]
    public void ARefusalThatStaysIsTold(string by)
    {
        File.WriteAllText(There, "old");
        File.WriteAllText(Made, "new");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using (by == "read-only" ? null : new FileStream(by == "the old one open" ? There : Made, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            if (by == "read-only")
            {
                File.SetAttributes(There, FileAttributes.ReadOnly);
            }

            // Windows says "access denied" of a file another program has open too, which sounds like the folder's permissions: that one is told as what it is.
            var refused = Assert.ThrowsAny<Exception>(() => PutInPlace.Move(Made, There));
            Assert.Equal(by == "read-only", refused is UnauthorizedAccessException);
            Assert.True(by == "read-only" || refused is IOException { HResult: unchecked((int)0x80070020) }, refused.ToString());
        }

        Assert.InRange(watch.ElapsedMilliseconds, 1900, 10_000);
        Assert.Equal(("old", "new"), (File.ReadAllText(There), File.ReadAllText(Made)));
    }

    // Part of a file locked, as a network drive's server has it.
    [Fact]
    public void ALockIsWaitedForToo()
    {
        Assert.True(PutInPlace.IsHeld(new IOException("locked") { HResult = unchecked((int)0x80070021) }));
        Assert.True(PutInPlace.IsHeld(new IOException("in use") { HResult = unchecked((int)0x80070020) }));
        Assert.False(PutInPlace.IsHeld(new IOException("full") { HResult = unchecked((int)0x80070070) }));
    }

    // What no wait mends isn't waited for.
    [Fact]
    public void WhatNoWaitMendsIsToldAtOnce()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<FileNotFoundException>(() => PutInPlace.Move(Made, There));

        // Only over a file it stands for.
        File.WriteAllText(There, "old");
        File.WriteAllText(Made, "new");
        Assert.ThrowsAny<IOException>(() => PutInPlace.Move(Made, There, replace: false));

        Assert.True(watch.ElapsedMilliseconds < 1500, watch.Elapsed.ToString());
        Assert.Equal(("old", "new"), (File.ReadAllText(There), File.ReadAllText(Made)));
    }
}
