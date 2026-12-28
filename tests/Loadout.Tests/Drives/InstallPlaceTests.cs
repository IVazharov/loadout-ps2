namespace Loadout.Drives;

public sealed class InstallPlaceTests
{
    private static readonly DriveTarget Stick = new(@"X:\", "STICK", "FAT32", 32_000, 16_000, 0x1234, DriveKind.Usb);
    private static readonly DriveTarget Card = Stick with { Root = @"Y:\", Label = "CARD", VolumeSerial = 0x5678 };
    private static readonly DriveSetup Setup = DriveSetupGuess.For(Stick);

    private static readonly InstallTarget OnStick = InstallTarget.On(Stick, Setup);
    private static readonly InstallTarget OnPs2 = InstallTarget.Ps2("10.0.0.2");

    private readonly InstallPlace _place = new();

    [Fact]
    public async Task AnInstallWhoseQuestionIsOpenKeepsTheOnesThatWaitFromStarting()
    {
        // G-I1: the first ends, the second has the place and asks about its game over 4 GB; the third waits until the second has ended.
        var first = _place.TryTake(OnStick, CancellationToken.None)!;
        var second = _place.TakeAsync(OnStick, null, CancellationToken.None);
        var third = _place.TakeAsync(OnStick, null, CancellationToken.None);

        first.Dispose();
        var asking = await second.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(50);

        Assert.False(third.IsCompleted);
        Assert.Same(asking, _place.Held);
        Assert.Null(_place.TryTake(OnStick, CancellationToken.None));

        asking.Dispose();
        Assert.Same(await third.WaitAsync(TimeSpan.FromSeconds(10)), _place.Held);
    }

    [Fact]
    public async Task ThoseThatWaitGoInTheOrderTheyAsked()
    {
        var held = _place.TryTake(OnPs2, CancellationToken.None)!;
        var waiting = new[] { OnStick, OnPs2, InstallTarget.On(Card, Setup) }.Select(target => _place.TakeAsync(target, null, CancellationToken.None)).ToList();
        Assert.Equal(["STICK (X:)", "the PS2", "CARD (Y:)"], _place.Waiting.Select(target => target.Where));

        foreach (var next in waiting)
        {
            // Nobody gets in between.
            held.Dispose();
            Assert.Null(_place.TryTake(OnPs2, CancellationToken.None));
            held = await next.WaitAsync(TimeSpan.FromSeconds(10));
        }

        held.Dispose();
        Assert.Null(_place.Held);
    }

    [Fact]
    public async Task EachHoldCancelsAndEndsOnlyItsOwnInstall()
    {
        var first = _place.TryTake(OnStick, CancellationToken.None)!;
        var waiting = _place.TakeAsync(OnStick, null, CancellationToken.None);
        first.Dispose();
        var second = await waiting.WaitAsync(TimeSpan.FromSeconds(10));

        // The first is over: whatever it still does, the second goes on.
        first.Cancel();
        first.Dispose();

        Assert.Same(second, _place.Held);
        Assert.False(second.Token.IsCancellationRequested);
        _place.Held!.Cancel();
        Assert.True(second.Token.IsCancellationRequested);
        Assert.False(first.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task OneCancelledAsItWaitsLeavesTheLineAndTheOthersGoOn()
    {
        using var stop = new CancellationTokenSource();
        var held = _place.TryTake(OnStick, CancellationToken.None)!;
        var gone = _place.TakeAsync(OnStick, null, stop.Token);
        var after = _place.TakeAsync(OnPs2, null, CancellationToken.None);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone.WaitAsync(TimeSpan.FromSeconds(10)));
        held.Dispose();

        Assert.Equal("the PS2", (await after.WaitAsync(TimeSpan.FromSeconds(10))).Target.Where);
    }

    [Fact]
    public async Task ACancelFromAnotherThreadIsToldOnTheAskersOwn()
    {
        // A disc copy that meets a weak area cancels the install that waits, from the copier's thread. A button that
        // hears of it there throws, as this listener does, and the copy ended with that error.
        using var window = new OneThread();
        var elsewhere = 0;
        _place.Changed += (_, _) =>
        {
            if (Environment.CurrentManagedThreadId != window.ThreadId)
            {
                Interlocked.Increment(ref elsewhere);
                throw new InvalidOperationException("The calling thread cannot access this object because a different thread owns it.");
            }
        };
        using var stop = new CancellationTokenSource();
        Task<InstallHold>? waiting = null;
        await window.Run(() =>
        {
            _place.TryTake(OnStick, CancellationToken.None);
            waiting = _place.TakeAsync(OnStick, null, stop.Token);
            return Task.CompletedTask;
        });

        // As the copier does it: on its own thread, with whatever that raises coming back to it.
        await Task.Run(stop.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting!.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(_place.Waiting);
        Assert.Equal(0, elsewhere);
    }

    [Fact]
    public async Task TheOneWhoStartedAnInstallCancelsItWhileItRunsToo()
    {
        using var stop = new CancellationTokenSource();
        var hold = await _place.TakeAsync(OnStick, null, stop.Token);

        await stop.CancelAsync();

        Assert.True(hold.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task TheOneWhoStartedAnInstallThatWaitedCancelsItOnceItRunsToo()
    {
        using var stop = new CancellationTokenSource();
        var first = _place.TryTake(OnStick, CancellationToken.None)!;
        var waiting = _place.TakeAsync(OnStick, null, stop.Token);
        first.Dispose();
        var hold = await waiting.WaitAsync(TimeSpan.FromSeconds(10));

        await stop.CancelAsync();

        Assert.True(hold.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task AnErrorInWhatIsToldWhileItWaitsLeavesTheLineAndThePlaceGoesOn()
    {
        var first = _place.TryTake(OnStick, CancellationToken.None)!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _place.TakeAsync(OnStick, () => throw new InvalidOperationException(), CancellationToken.None));

        // Its turn comes just as the error does: it gives the place back.
        await Assert.ThrowsAsync<InvalidOperationException>(() => _place.TakeAsync(
            OnStick,
            () =>
            {
                first.Dispose();
                throw new InvalidOperationException();
            },
            CancellationToken.None));

        Assert.Empty(_place.Waiting);
        Assert.Null(_place.Held);
    }

    [Fact]
    public async Task EveryChangeOfThePlaceAndOfTheLineIsTold()
    {
        var told = new List<string>();
        _place.Changed += (_, _) => told.Add((_place.Held?.Target.Where ?? "free") + " +" + _place.Waiting.Count);
        using var stop = new CancellationTokenSource();

        var first = _place.TryTake(OnStick, CancellationToken.None)!;
        var second = _place.TakeAsync(OnPs2, null, CancellationToken.None);
        var third = _place.TakeAsync(OnStick, null, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => third);
        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(10))).Dispose();

        Assert.Equal(["STICK (X:) +0", "STICK (X:) +1", "STICK (X:) +2", "STICK (X:) +1", "the PS2 +0", "free +0"], told);
    }

    [Fact]
    public void AnInstallStillLookedAtCountsAmongThoseThatWaitOnce()
    {
        var coming = _place.Coming(OnStick);
        var other = _place.Coming(OnStick);
        Assert.Equal(2, _place.Waiting.Count);

        coming.Dispose();
        coming.Dispose();

        Assert.Single(_place.Waiting);
        other.Dispose();
        Assert.Empty(_place.Waiting);
    }

    [Fact]
    public void ADriveIsKnownByItsVolumeNotItsName()
    {
        Assert.True(OnStick.Is(Stick with { Label = "RENAMED" }));
        Assert.False(OnStick.Is(Stick with { VolumeSerial = 0x9999 }));
        Assert.False(OnPs2.Is(Stick));
    }

    [Fact]
    public async Task OneThatWaitsIsToldSoAtOnce()
    {
        var told = 0;
        var held = _place.TryTake(OnStick, CancellationToken.None)!;
        var waiting = _place.TakeAsync(OnStick, () => told++, CancellationToken.None);

        Assert.Equal(1, told);
        held.Dispose();
        await waiting.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ThePlaceSaysEachTimeItChanges()
    {
        var changes = 0;
        _place.Changed += (_, _) => changes++;

        _place.TryTake(OnStick, CancellationToken.None)!.Dispose();

        Assert.Equal(2, changes);
    }

    [Fact]
    public void ADriveThatDroppedOutIsGoneAndNothingGoesElsewhere()
    {
        // G-I2: the picker falls back to the PS2, the install doesn't.
        var (target, gone) = OnStick.Now([Card], _ => Setup);

        Assert.Null(target);
        Assert.Equal("STICK (X:) is no longer there", gone);
    }

    [Theory]
    [InlineData(@"Z:\", 0x1234)]
    [InlineData(@"X:\", 0x9999)]
    public void AnotherLetterOrAnotherDriveUnderItsLetterIsNotIt(string root, uint serial) =>
        Assert.Equal(
            root == Stick.Root ? "STICK (X:) was prepared or changed since, so start it again" : "STICK (X:) is no longer there",
            OnStick.Now([Stick with { Root = root, VolumeSerial = serial }], _ => Setup).Gone);

    [Fact]
    public void TheDriveIsTakenAsItIsNowWithTheRoomAndSetupOfNow()
    {
        var changed = Setup with { Loader = Setup.Loader == DriveLoader.Nhddl ? DriveLoader.Opl : DriveLoader.Nhddl };

        var (target, gone) = OnStick.Now([Card, Stick with { FreeBytes = 5 }], _ => changed);

        Assert.Null(gone);
        Assert.Equal(5, target!.Drive!.FreeBytes);
        Assert.Equal(changed, target.Setup);

        // One forgotten in Settings meanwhile is written as it was picked.
        Assert.Equal(Setup, OnStick.Now([Stick], _ => null).Target!.Setup);
    }

    [Fact]
    public void ADriveThatCantBeReadOrWasNeverSetUpIsSaid()
    {
        Assert.Equal("STICK (X:) can't be used: It is NTFS. The PS2 reads FAT32 and exFAT drives", OnStick.Now([Stick with { FileSystem = "NTFS" }], _ => Setup).Gone);
        Assert.StartsWith("how the PS2 reads STICK (X:) isn't set", InstallTarget.On(Stick, null).Now([Stick], _ => null).Gone, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePs2KeepsItsAddress()
    {
        var (target, gone) = OnPs2.Now([], _ => null);

        Assert.Null(gone);
        Assert.Equal("10.0.0.2", target!.Host);
        Assert.Equal("PS2", target.Marker);
    }

    [Fact]
    public void ADriveStillWrittenToIsNeverSaidToBeSafeToRemove()
    {
        Assert.Equal("Press Eject X:, then take the stick out.", OnStick.Done(stillWritten: false));
        Assert.DoesNotContain("Eject", OnStick.Done(stillWritten: true), StringComparison.Ordinal);
        Assert.Contains("leave STICK (X:) in", OnStick.Done(stillWritten: true), StringComparison.Ordinal);
    }

    // How to play a game on a drive: out of the PC, into the PS2, and what starts it there. Not while the drive has to stay in.
    [Fact]
    public void AfterAnInstallToADriveItSaysHowToPlay()
    {
        InstallTarget With(DriveDevice device, DriveLoader loader) => InstallTarget.On(Stick, DriveSetup.For(Stick, device, loader));

        Assert.Equal("To play: press Eject X:, plug the stick into the PS2, then open OPL.", With(DriveDevice.UsbPort, DriveLoader.Opl).HowToPlay(1));
        Assert.Equal("To play: press Eject X:, plug the stick into the PS2, then open NHDDL.", With(DriveDevice.UsbPort, DriveLoader.Nhddl).HowToPlay(2));
        Assert.Equal("To play: press Eject X:, put it in the PS2, then open OPL or NHDDL.", With(DriveDevice.Mx4sio, DriveLoader.Both).HowToPlay(1));
        Assert.Equal("To play: press Eject X:, put it in the PS2, then open OPL.", With(DriveDevice.InternalHdd, DriveLoader.Opl).HowToPlay(1));
        var card = InstallTarget.On(Stick with { Kind = DriveKind.SdCard }, DriveSetup.For(Stick, DriveDevice.UsbPort, DriveLoader.Opl));
        Assert.Equal("To play: press Eject X:, plug it into the PS2, then open OPL.", card.HowToPlay(1));
        Assert.Equal("Press Eject X:, then take the card out.", card.Done(stillWritten: false));

        // One advice about the stick, in the one sentence that has it, and none while it has to stay in.
        const string News = "A game lacks something.";
        var usb = With(DriveDevice.UsbPort, DriveLoader.Opl);
        Assert.Equal(usb.HowToPlay(1), usb.Finished("", usb.HowToPlay(1)));
        Assert.Equal(News + " " + usb.HowToPlay(1), usb.Finished(News, usb.HowToPlay(1)));
        Assert.Equal(News + " Press Eject X:, then take the stick out.", usb.Finished(News, ""));
        Assert.Equal(usb.Done(stillWritten: true) + " " + News, usb.Finished(News, usb.HowToPlay(1), stillWritten: true));
    }

    // "Then open NHDDL" sent people to the PS2 with a stick that has none. Where OPL reads the drive too, that is what there is to open.
    [Fact]
    public void WithoutNhddlOnTheDriveItIsNotWhatToOpen()
    {
        InstallTarget With(DriveLoader loader, bool lacks = true) => InstallTarget.On(Stick, DriveSetup.For(Stick, DriveDevice.UsbPort, loader)) with { LacksNhddl = lacks };

        const string First = "Before you eject it: Get NHDDL and Neutrino… above, unless your PS2 has them already.";
        Assert.Equal(First, With(DriveLoader.Nhddl).HowToPlay(1));
        Assert.Equal(First, With(DriveLoader.Nhddl).Finished("", First));
        Assert.Equal("Before you eject it: on Install, Get NHDDL and Neutrino…, unless your PS2 has them already.", With(DriveLoader.Nhddl).HowToPlay(1, "on Install, Get NHDDL and Neutrino…"));
        Assert.Equal("To play: press Eject X:, plug the stick into the PS2, then open OPL.", With(DriveLoader.Both).HowToPlay(1));
        Assert.EndsWith("then open NHDDL.", With(DriveLoader.Nhddl, lacks: false).HowToPlay(1), StringComparison.Ordinal);
    }
}
