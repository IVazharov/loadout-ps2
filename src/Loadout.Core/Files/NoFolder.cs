using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// Why the Files tab shows no folder: what stands in place of the list, and why each of the six buttons is off
/// (<see cref="FolderPane.Without"/>).
/// </summary>
public sealed record NoFolder
{
    private NoFolder(string reason) => Reason = reason;

    /// <summary>Why the buttons are off, a sentence.</summary>
    public string Reason { get; }

    /// <summary>The place selected; null before there is one.</summary>
    public Place? Place { get; private init; }

    /// <summary>The folder asked for there, as <see cref="Files.Place.PathOf"/> takes it.</summary>
    public string Inner { get; private init; } = string.Empty;

    /// <summary>The card in place of the list; null while something is read.</summary>
    public SetupCard? Card { get; private init; }

    /// <summary>The line in place of the list, once the read takes 300 ms; empty with a <see cref="Card"/>.</summary>
    public string Text { get; private init; } = string.Empty;

    /// <summary>Why nothing is dropped there, in a drop's own words; null for <see cref="Reason"/>.</summary>
    internal string? DropOff { get; private init; }

    /// <summary>The places are still read, for the first time.</summary>
    public static NoFolder ReadingPlaces { get; } = new(FilesTexts.StillReadsPlaces) { Text = FilesTexts.ReadingPlaces };

    /// <summary>Not connected (F1), or no PS2's address yet.</summary>
    public static NoFolder NotConnected { get; } = With(FilesTexts.NotConnectedCard());

    /// <summary>The same for the PS2 picked, by its name, where Loadout knows several.</summary>
    public static NoFolder PickedNotConnected(string name) =>
        With(FilesTexts.NotConnectedCard() with { Headline = Loadout.Bay.Ps2Texts.IsntConnected(name), Detail = Loadout.Bay.Ps2Texts.StartIt });

    /// <summary>Loadout is on its way to another PS2, which <paramref name="headline"/> and <paramref name="detail"/> say: nothing is to be pressed until it is there.</summary>
    public static NoFolder Going(string headline, string detail) => new(Loadout.Bay.Ps2Texts.GoesToAnother.Headline + ".") { Card = new SetupCard(headline, detail, []) };

    /// <summary>Not read yet, while Loadout Bay installs a game: a Connect would only say so.</summary>
    public static NoFolder Installing { get; } = With(FilesTexts.InstallingCard);

    /// <summary>Not read yet, while the PS2 changes OPL's partition and tells nothing else; <paramref name="readsAgain"/> where the page reads it by itself after that.</summary>
    public static NoFolder ChangesOpl(bool readsAgain) => With(FilesTexts.OplChangesSetup(readsAgain));

    /// <summary>A Loadout Bay without the Files commands (F2); <paramref name="ourVersion"/> is the one Loadout sends.</summary>
    public static NoFolder TooOld(string ourVersion) => With(FilesTexts.TooOldCard(ourVersion));

    /// <summary>The places couldn't be read at all.</summary>
    public static NoFolder PlacesNotRead(LoadoutBayException failure) => With(CardOf(FilesTexts.PlacesNotRead(failure)));

    /// <summary>Another PS2 than the page's answers at its address by now, as <paramref name="news"/> say: nothing of it is read before a Connect.</summary>
    public static NoFolder AnotherPs2(CardNews news) => With(CardOf(news));

    /// <summary>
    /// The place of a row that has a card (no stick, no card, a partition that can't be opened, a damaged list, no hard disk), or whose
    /// folder is read next. For a row that <see cref="PlaceRow.ShowsSomething"/>: the others leave what is shown.
    /// </summary>
    public static NoFolder Of(PlaceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Card is { } card ? With(card) with { Place = row.Place, DropOff = row.Place is { } at ? FolderPane.CardOff(at) : FilesTexts.NotAPlaceForFiles }
            : row.Place is { } place ? Reading(place, string.Empty)
            : ReadingPlaces;
    }

    /// <summary>A folder still being read (F4), from the click on.</summary>
    public static NoFolder Reading(Place place, string inner) =>
        new(FilesTexts.StillReadsFolder) { Place = place, Inner = inner, Text = FilesTexts.ReadingFolder };

    /// <summary>A folder that couldn't be read; its news (<see cref="FilesTexts.FolderNotRead"/>) stay as its card.</summary>
    public static NoFolder NotRead(Place place, string inner, LoadoutBayException failure) =>
        With(CardOf(FilesTexts.FolderNotRead(place, inner, failure))) with { Place = place, Inner = inner };

    /// <summary>
    /// The read was stopped by Cancel: of a folder of <paramref name="place"/>, or of the places before there is one.
    /// </summary>
    public static NoFolder Cancelled(Place? place, string inner) => With(CardOf(FilesTexts.ReadCancelled)) with { Place = place, Inner = inner };

    /// <summary>A place no row shows any more, such as a partition that is gone from the disk.</summary>
    public static NoFolder Gone(Place place) => With(FilesTexts.PlaceGoneCard(place)) with { Place = place };

    private static NoFolder With(SetupCard card) => new(card.Headline + ".") { Card = card };

    private static SetupCard CardOf(CardNews news) => new(news.Headline, news.Detail, [FilesTexts.ConnectAgain]);
}
