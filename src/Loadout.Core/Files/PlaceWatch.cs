using Loadout.Bay;

namespace Loadout.Files;

/// <summary>
/// Whether the stick or card in the PS2 is still the one a job is about, asked on the job's own connection: a partition always
/// is. <paramref name="listed"/> are folders of the place the job knows to be there, with how many entries each has.
/// <paramref name="roomKnown"/> says that Loadout Bay gave the stick's free room for this job: it has counted it then, and gives
/// it, with the mark, at once.
/// </summary>
internal sealed class PlaceWatch(
    LoadoutBayClient bay, Place place, PlaceMark mark, IReadOnlyList<(string Path, int Entries)> listed, CancellationToken ct, bool roomKnown = false)
{
    /// <summary>A folder of the stick with up to so many entries is quick to list for each file.</summary>
    public const int SmallFolder = 40;

    // The stick's folders to look at for its mark, the one with the fewest entries first.
    private List<string>? _looks;

    /// <summary>Another stick than the one read before is in the PS2, found by its mark.</summary>
    public static BayStickSwappedException AnotherStick() =>
        new("The USB stick in the PS2 changed since Loadout read it.", BayWire.StatusStale);

    public static BayCardSwappedException AnotherCard() => new("The memory card changed since Loadout read it.", BayWire.StatusStale);

    /// <summary>
    /// Throws <see cref="AnotherStick"/> or <see cref="AnotherCard"/> for another one, and Loadout Bay's own error for none. Of a
    /// card Loadout Bay tells only a swap since the connection began, and that until it ends.
    /// </summary>
    public async Task SameAsync()
    {
        if (place.Kind == PlaceKind.Stick)
        {
            await SameStickAsync().ConfigureAwait(false);
        }
        else if (place.Slot is { } slot)
        {
            var card = (await bay.GetCardInfoAsync(ct).ConfigureAwait(false))[slot];
            if (card.Kind == BayCardKind.None)
            {
                throw new LoadoutBayException("The memory card isn't in the PS2 any more.", BayWire.StatusNoDevice);
            }

            if (card.Swapped)
            {
                throw AnotherCard();
            }
        }
    }

    // The mark comes with a folder's listing: the free room's answer has it too, but its driver may count the whole stick
    // first, which takes minutes or fails on a stick whose files all read. The smallest folder at hand is quick to list; one
    // that doesn't list isn't asked for again.
    // Where no folder at hand is small and the room was counted already, its answer is the quick one: listing 10,000 names takes
    // a minute.
    private async Task SameStickAsync()
    {
        if (roomKnown && listed.All(folder => folder.Entries > SmallFolder))
        {
            var space = await bay.GetPlaceSpaceAsync(place.Root, ct).ConfigureAwait(false);
            if (new PlaceMark(space.Serial, space.Total) != mark)
            {
                throw AnotherStick();
            }

            return;
        }

        _looks ??= await FoldersToLookAtAsync().ConfigureAwait(false);
        while (true)
        {
            try
            {
                var now = await bay.BrowseAsync(_looks[0], ct).ConfigureAwait(false);
                if (PlaceMark.Of(now.Stick) != mark)
                {
                    throw AnotherStick();
                }

                return;
            }
            catch (LoadoutBayException ex) when (_looks.Count > 1 && CopyToPcEnd.StopOf(ex) == CopyStop.None)
            {
                _looks.RemoveAt(0);
            }
        }
    }

    // Those the job listed. Where all of them are big, the stick's top folder is looked at too, as it mostly is small.
    private async Task<List<string>> FoldersToLookAtAsync()
    {
        var folders = listed.ToList();
        var top = Place.Stick.PathOf(string.Empty);
        if (folders.All(folder => folder.Entries > SmallFolder) && folders.All(folder => folder.Path != top))
        {
            try
            {
                folders.Add((top, (await bay.BrowseAsync(top, ct).ConfigureAwait(false)).Entries.Count));
            }
            catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.None)
            {
                // One of the others, then.
            }
        }

        return [.. folders.OrderBy(folder => folder.Entries).Select(folder => folder.Path)];
    }
}
