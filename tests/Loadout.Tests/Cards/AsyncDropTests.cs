namespace Loadout.Cards;

/// <summary>
/// Tester I's I1 (fix round 10b): saves dragged out offer Windows' asynchronous drop (<c>IDataObjectAsyncCapability</c>), so
/// File Explorer copies them on its own thread, its "Replace or Skip Files" question too, and Loadout goes on; the drag's files
/// stay until it says its copy ended.
/// </summary>
public sealed class AsyncDropTests
{
    [Fact]
    public void ItOffersToBeCopiedOnTheTargetsOwnThread()
    {
        var drop = new AsyncDrop();
        Assert.True(drop.AsyncMode);
        Assert.False(drop.InOperation);
        Assert.Null(drop.Copying);
    }

    [Fact]
    public async Task ACopyStartedEndsWhenTheTargetSaysSo()
    {
        var drop = new AsyncDrop();
        drop.Start();
        Assert.True(drop.InOperation);
        var copying = drop.Copying;
        Assert.NotNull(copying);
        Assert.False(copying.IsCompleted);

        drop.End();
        await copying;
        Assert.False(drop.InOperation);

        // Said twice, or by a target that never started: nothing more.
        drop.End();
        new AsyncDrop().End();
    }

    [Fact]
    public void ATargetThatDoesntCopyOnItsOwnThreadStartsNothing()
    {
        // A target that turns it off (SetAsyncMode is the source's, but any may call it) copies as the drop is made.
        var drop = new AsyncDrop { AsyncMode = false };
        Assert.False(drop.AsyncMode);
        Assert.Null(drop.Copying);
    }
}
