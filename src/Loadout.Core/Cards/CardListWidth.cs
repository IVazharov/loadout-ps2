using System.Globalization;

namespace Loadout.Cards;

/// <summary>
/// The width of the Memory cards tab's card list, which a splitter beside it drags wider or narrower and the window's layout
/// keeps between runs (the UX review's Top 3): within <see cref="Min"/> and <see cref="Max"/>, <see cref="Default"/> when
/// none is kept or the kept one isn't a number.
/// </summary>
public static class CardListWidth
{
    /// <summary>The key it is kept under with the window's layout.</summary>
    public const string Key = "cards.listWidth";

    /// <summary>The list's width before it was ever dragged, the spec's.</summary>
    public const double Default = 248;

    /// <summary>The narrowest: a card's name and its short detail still show.</summary>
    public const double Min = 200;

    /// <summary>The widest, so the card's side keeps its toolbar on one line.</summary>
    public const double Max = 520;

    /// <summary>The narrowest the card's side beside the list goes, however wide the list is (the fix 6 review's M3).</summary>
    public const double CardSideMin = 360;

    /// <summary>How far one press of Left or Right moves the splitter with the keyboard on it (the fix 6 review's M3).</summary>
    public const double KeyStep = 16;

    /// <summary>A width kept as text, within the bounds; the default for none or one that isn't a number.</summary>
    public static double Parse(string? kept) =>
        double.TryParse(kept, NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && !double.IsNaN(width) ? Clamp(width) : Default;

    /// <summary>A width within the bounds.</summary>
    public static double Clamp(double width) => Math.Clamp(width, Min, Max);

    /// <summary>A width as it is kept: "300.5".</summary>
    public static string Format(double width) => Clamp(width).ToString("0.##", CultureInfo.InvariantCulture);
}
