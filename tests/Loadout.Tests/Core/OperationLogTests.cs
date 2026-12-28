namespace Loadout.Core;

public sealed class OperationLogTests
{
    [Fact]
    public void AddOnceSkipsALineTheNewestOneAlreadySays()
    {
        // One event two places report in turn (a save cut short found by one Connect, its status logged by the page that
        // shows it) shows once; the same line after another one shows again.
        var log = new OperationLog();
        log.AddOnce("OPL's settings on memory card 1 weren't saved whole. The PS2 went off.");
        log.AddOnce("OPL's settings on memory card 1 weren't saved whole. The PS2 went off.");
        Assert.Single(log.Recent);

        log.Add("Saved conf_opl.cfg on memory card 1.");
        log.AddOnce("OPL's settings on memory card 1 weren't saved whole. The PS2 went off.");
        Assert.Equal(3, log.Recent.Count);

        // Add itself never skips.
        log.Add("Saved conf_opl.cfg on memory card 1.");
        log.Add("Saved conf_opl.cfg on memory card 1.");
        Assert.Equal(5, log.Recent.Count);
    }

    [Fact]
    public void AddOnceFromManyThreadsAtOnceAddsTheLineOnce()
    {
        for (var round = 0; round < 200; round++)
        {
            var log = new OperationLog();
            using var start = new Barrier(8);
            var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
            {
                start.SignalAndWait();
                log.AddOnce("OPL's settings on memory card 1 were saved whole.");
            })).ToList();
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());
            Assert.Single(log.Recent);
        }
    }
}
