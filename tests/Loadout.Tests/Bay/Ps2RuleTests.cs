using System.Net;

namespace Loadout.Bay;

/// <summary>Loadout never goes to another PS2 than the one picked without a yes: what a Connect does with the PS2 that answers.</summary>
public sealed class Ps2RuleTests
{
    private static KnownPs2 Known(string key, bool forgotten = false) =>
        new(key, "192.168.1.50", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "PS2 " + key, forgotten);

    [Theory]
    // With none known, or none picked and the one that answers known, it is the one meant: a database from before asks nothing.
    [InlineData(null, "a", "", Ps2Meeting.GoOn)]
    [InlineData(null, "a", "a", Ps2Meeting.GoOn)]
    [InlineData(null, "b", "a b", Ps2Meeting.GoOn)]
    [InlineData("", "b", "a b", Ps2Meeting.GoOn)]
    // One forgotten was met: it comes back unasked. With all of them forgotten it is as on a first start.
    [InlineData(null, "b", "a -b", Ps2Meeting.GoOn)]
    [InlineData(null, "c", "-a -b", Ps2Meeting.GoOn)]
    [InlineData(null, "b", "a", Ps2Meeting.Unmet)]
    [InlineData(null, "c", "a b", Ps2Meeting.Unmet)]
    [InlineData("a", "a", "a", Ps2Meeting.GoOn)]
    [InlineData("a", "A", "a b", Ps2Meeting.GoOn)]
    [InlineData("a", "b", "a b", Ps2Meeting.NotThePicked)]
    [InlineData("a", "b", "a", Ps2Meeting.NotThePicked)]
    [InlineData("a", "b", "", Ps2Meeting.NotThePicked)]
    // One that gives no key works by its address.
    [InlineData("a", null, "a b", Ps2Meeting.GoOn)]
    [InlineData("a", "", "a", Ps2Meeting.GoOn)]
    [InlineData(null, null, "a", Ps2Meeting.GoOn)]
    public void OnlyThePickedOneOrOneMeantIsGoneOnWith(string? picked, string? answers, string known, Ps2Meeting expected) =>
        Assert.Equal(expected, Ps2Rule.Meets(picked, answers, Parse(known)));

    [Theory]
    [InlineData("", "a b", Ps2FoundKind.None, null)]
    [InlineData("a", "a b", Ps2FoundKind.Picked, "a")]
    [InlineData("b a c", "a b", Ps2FoundKind.Picked, "a")]
    [InlineData("b", "a b", Ps2FoundKind.Known, "b")]
    [InlineData("b", "a -b", Ps2FoundKind.Known, "b")]
    [InlineData("c", "a b", Ps2FoundKind.Unmet, "c")]
    [InlineData("?", "a b", Ps2FoundKind.Untold, "?")]
    [InlineData("b c", "a b", Ps2FoundKind.Several, null)]
    [InlineData("? b", "a b", Ps2FoundKind.Several, null)]
    public void OfThoseFoundThePickedOneIsTakenUnaskedAndNoOther(string found, string known, Ps2FoundKind kind, string? key)
    {
        var bays = found.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select((name, at) => new AnsweringPs2(new FoundBay(IPAddress.Parse("192.168.1." + (at + 60)), "0.12.0", 4, true), name == "?" ? null : name))
            .ToList();

        var (result, one) = Ps2Rule.Finds("a", bays, Parse(known));

        Assert.Equal(kind, result);
        Assert.Equal(key, one is null ? null : one.Key ?? "?");
    }

    private static List<KnownPs2> Parse(string known) =>
        [.. known.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(key => Known(key.TrimStart('-'), key[0] == '-'))];
}
