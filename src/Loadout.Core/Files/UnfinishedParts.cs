using Loadout.Bay;

namespace Loadout.Files;

/// <summary>
/// The <c>.part</c> files of one place that are unfinished copies of Loadout's (<see cref="PcCopies.Unfinished"/>), which go without a
/// copy on this PC: any other is a person's own or another program's.
/// </summary>
public sealed class UnfinishedParts
{
    private const string Part = ".part";

    private readonly HashSet<string> _sending;
    private readonly ILookup<string, long> _left;
    private readonly bool _isCard;

    /// <summary>
    /// <paramref name="sending"/> are the files an open record says Loadout was sending, by their paths in the place, whose
    /// <c>.part</c> is Loadout's whatever its size; <paramref name="left"/> those of changes closed since, each with a size its
    /// <c>.part</c> had. On a memory card, which can't be told from another, those only show (<see cref="Shows"/>).
    /// </summary>
    internal UnfinishedParts(Place place, IEnumerable<string> sending, IEnumerable<(string Inner, long Size)> left)
    {
        var same = FileNames.Same(place);
        _isCard = place.Slot is not null;
        _sending = new(sending.Select(BayWire.UnescapeName), same);
        _left = left.ToLookup(each => BayWire.UnescapeName(each.Inner), each => each.Size, same);
    }

    /// <summary>None: every <c>.part</c> is somebody's.</summary>
    public static UnfinishedParts None { get; } = new(Place.Stick, [], []);

    /// <summary>
    /// Whether the <c>.part</c> at <paramref name="inner"/> (its own path in the place) is one, which goes without a copy;
    /// <paramref name="size"/> is what its folder lists, null for one a listing leaves out.
    /// </summary>
    internal bool Has(string inner, long? size) => Is(inner, size, isLeft: !_isCard);

    /// <summary>
    /// Whether the list calls it one: also one a copy cut in its bytes left on a memory card. Another card may have a file of that name
    /// and size, so there it is only shown: whatever deletes it copies it first (<see cref="Has"/>).
    /// </summary>
    internal bool Shows(string inner, long size) => Is(inner, size, isLeft: true);

    private bool Is(string inner, long? size, bool isLeft)
    {
        var name = BayWire.UnescapeName(inner);
        if (!name.EndsWith(Part, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var file = name[..^Part.Length];
        return _sending.Contains(file) || (isLeft && size is { } listed && _left[file].Contains(listed));
    }

    /// <summary>
    /// The sizes the <c>.part</c> of a send of <paramref name="whole"/> bytes may have, of which <paramref name="arrived"/> were answered as
    /// the PS2 or the place went: with or without the chunk under way. A memory card may have a part of that chunk
    /// (<see cref="BayWire.CardFileCuts"/>). The stick has the size its driver noted last (<see cref="BayWire.StickStretchBytes"/>),
    /// 0 before the first.
    /// </summary>
    internal static IReadOnlyList<long> LeftBy(Place place, long arrived, long whole)
    {
        var next = Math.Min(arrived + BayWire.PathChunkMaxBytes(arrived), whole);
        if (place.Slot is not null)
        {
            return [.. BayWire.CardFileCuts((int)next).Select(cut => (long)cut).Where(cut => cut >= arrived), next];
        }

        var first = BayWire.PathChunkMaxBytes(0);
        var noted = (next - first) / BayWire.StickStretchBytes;
        return place.Kind != PlaceKind.Stick || noted < 1 ? [0, arrived, next]
            : [0, .. new[] { noted - 1, noted }.Where(times => times > 0).Select(times => first + (times * BayWire.StickStretchBytes)), arrived, next];
    }

    /// <summary>Whether a send of a file of <paramref name="whole"/> bytes, cut short, leaves a <c>.part</c> of this size: the end of one of its chunks, or nothing, as the stick's driver may note a file's size only as it is closed.</summary>
    internal static bool IsLeftSize(long size, long whole)
    {
        var first = BayWire.PathChunkMaxBytes(0);
        return size == 0 || size == whole || (size < whole && size >= first && (size - first) % BayWire.PathChunkMaxBytes(first) == 0);
    }
}
