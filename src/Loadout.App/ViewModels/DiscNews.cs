namespace Loadout.App;

/// <summary>What Back up discs says of a disc: how its backup went, its conversion, or its install.</summary>
internal enum DiscNewsKind
{
    Copy,
    Conversion,
    Install,
}

/// <summary>
/// What Back up discs says of one disc, <paramref name="Copy"/> being the name of its copy: as the page's status while that is the last news, and
/// in <paramref name="Short"/>, "Shrek 2 doesn't match Redump", in the line under it while a warning nobody has done anything about yet stands
/// behind other news.
/// </summary>
internal sealed class DiscNews(DiscNewsKind kind, string copy, PageStatus status, string shortly)
{
    public DiscNewsKind Kind { get; } = kind;

    public string Copy { get; set; } = copy;

    public PageStatus Status { get; set; } = status;

    public string Short { get; set; } = shortly;

    /// <summary>Its copy waited for Redump's list and doesn't match it. All of those are one warning, "3 copies don't match Redump", with one status.</summary>
    public bool FoundLater { get; init; }

    /// <summary>Which copies that is about, a line each, where there are several.</summary>
    public string Which { get; set; } = string.Empty;

    /// <summary>The person has done something on the page since: it goes with the next news.</summary>
    public bool IsSeen { get; set; }

    /// <summary>A failed install's words once its disc's copy is done, which it said goes on; null for any other news.</summary>
    public Func<Loadout.Discs.CopyOnPc, string>? Then { get; init; }

    /// <summary>Its status with <paramref name="more"/> said too, before what to do with the drive, which stays last.</summary>
    public void Add(string more)
    {
        var ends = Status.Detail.EndsWith(InsertNext, StringComparison.Ordinal);
        Status = Status with { Detail = (ends ? Status.Detail[..^InsertNext.Length] : Status.Detail) + " " + more + (ends ? InsertNext : string.Empty) };
    }

    /// <summary>With Keep going, the drive is open for the next disc.</summary>
    public const string InsertNext = " Insert the next disc.";
}
