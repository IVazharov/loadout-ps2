namespace Loadout.Cards;

/// <summary>
/// Tester I's I1 (fix round 10b): saves dragged out offer Windows' asynchronous drop (<c>IDataObjectAsyncCapability</c>), so
/// File Explorer copies them on its own thread, its "Replace or Skip Files" question too, and Loadout goes on; the drag's files
/// stay until it says its copy ended, which File Explorer says by the effect it performed, never by <c>EndOperation</c>
/// (Tester K's K1, fix round 11).
/// </summary>
public sealed class AsyncDropTests
{
    [Fact]
    public void ItOffersToBeCopiedOnTheTargetsOwnThread()
    {
        var drop = new AsyncDrop();
        Assert.True(drop.AsyncMode);
        Assert.False(drop.InOperation);
        Assert.False(drop.Started);
        Assert.False(drop.Ended.IsCompleted);
    }

    [Fact]
    public async Task ACopyStartedEndsWhenTheTargetSaysSo()
    {
        var drop = new AsyncDrop();
        drop.Start();
        Assert.True(drop.InOperation);
        Assert.True(drop.Started);
        Assert.False(drop.Ended.IsCompleted);

        drop.End();
        await drop.Ended.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(drop.InOperation);
        Assert.True(drop.Started);

        // Said twice: nothing more.
        drop.End();
    }

    [Fact]
    public async Task FileExplorerSaysItsCopyEndedByTheEffectItPerformed()
    {
        // As a probe of the shell's own drop target showed: StartOperation and "Logical Performed DropEffect" at the drop, the
        // copy on its own thread, then "Logical Performed DropEffect" and "Performed DropEffect" there, and no EndOperation.
        var drop = new AsyncDrop();
        drop.Start();
        drop.SetData("Logical Performed DropEffect");
        drop.SetData("Preferred DropEffect");
        Assert.True(drop.InOperation);
        Assert.False(drop.Ended.IsCompleted);

        drop.SetData(AsyncDrop.PerformedDropEffect);
        await drop.Ended.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(drop.InOperation);

        // Its EndOperation after it changes nothing.
        drop.End();
        Assert.False(drop.InOperation);
    }

    [Fact]
    public async Task TheEffectSetAtTheDropBeforeACopyOfItsOwnIsNoEnd()
    {
        // A target that copies as the drop is made sets the effect then: the ten minutes apply, as for any such target.
        var drop = new AsyncDrop();
        drop.SetData(AsyncDrop.PerformedDropEffect);
        Assert.False(drop.Ended.IsCompleted);

        // One that starts its copy on its own thread after the drag was over (Minor 4 of round 10b's review) is copying then,
        // and its end is an end whenever it comes.
        drop.Start();
        Assert.True(drop.InOperation);
        drop.SetData(AsyncDrop.PerformedDropEffect);
        await drop.Ended.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(drop.InOperation);
    }

    [Fact]
    public void ATargetThatDoesntCopyOnItsOwnThreadStartsNothing()
    {
        // A target that turns it off (SetAsyncMode is the source's, but any may call it) copies as the drop is made.
        var drop = new AsyncDrop { AsyncMode = false };
        Assert.False(drop.AsyncMode);
        Assert.False(drop.Started);
        Assert.False(drop.Ended.IsCompleted);
    }
}
