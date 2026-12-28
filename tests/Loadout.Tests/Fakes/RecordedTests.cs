namespace Loadout.Fakes;

/// <summary>What a fake wrote down, read by a test while the fake still adds to it.</summary>
public sealed class RecordedTests
{
    // A page connects again by itself, so a command may come while a test reads the list: it reads those there were.
    [Fact]
    public void WhatWasRecordedIsReadWhileMoreComes()
    {
        using var bay = new FakeLoadoutBay();
        bay.Commands.Add(1);
        bay.Commands.Add(2);

        var read = new List<uint>();
        foreach (var command in bay.Commands)
        {
            bay.Commands.Add(command + 10);
            read.Add(command);
        }

        Assert.Equal([1u, 2u], read);
        Assert.Equal([1u, 2u, 11u, 12u], bay.Commands);
    }
}
