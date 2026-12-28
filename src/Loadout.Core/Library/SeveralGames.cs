using System.Globalization;
using Loadout.Bay;

namespace Loadout.Library;

/// <summary>
/// What is changed in the OPL settings of several games at once: the modes in <paramref name="Touched"/>, on or off as
/// <paramref name="Modes"/> has them, and the transfer, null where each game keeps its own. Everything else stays as each game has it.
/// </summary>
public sealed record SettingsChange(byte Touched, byte Modes, int? Dma)
{
    public static SettingsChange None { get; } = new(0, 0, null);

    public bool IsNone => Touched == 0 && Dma is null;

    /// <summary>A game's modes with this change: each mode it doesn't touch as the game has it.</summary>
    public byte ModesOver(byte modes) => (byte)((modes & ~Touched) | (Modes & Touched));

    /// <summary>The change in words, for the question and the result: "Mode 3 on, mode 6 off, transfer UDMA 4".</summary>
    public string Text
    {
        get
        {
            var said = Enumerable.Range(0, 8)
                .Where(bit => (Touched & (1 << bit)) != 0)
                .Select(bit => "mode " + (bit + 1).ToString(CultureInfo.InvariantCulture) + ((Modes & (1 << bit)) != 0 ? " on" : " off"));
            var all = string.Join(", ", Dma is { } dma ? said.Append("transfer " + OplGameSettings.DmaLabels[dma]) : said);
            return all.Length == 0 ? all : char.ToUpperInvariant(all[0]) + all[1..];
        }
    }
}

/// <summary>
/// How a change of several games' settings went: each game changed, with what its file says now; each that wasn't, with the reason; and, when the
/// rest weren't reached, why (<paramref name="Stopped"/>).
/// </summary>
public sealed record SettingsChanged<TGame>(
    IReadOnlyList<(TGame Game, OplModes Now)> Done, IReadOnlyList<(TGame Game, string Reason)> Failed, Exception? Stopped);

/// <summary>What is known of the OPL settings of the games selected together, null for one whose settings aren't known: what they share, and where they differ.</summary>
public sealed class SeveralSettings(IReadOnlyList<OplModes?> games)
{
    private readonly OplModes[] _known = [.. games.OfType<OplModes>()];

    private int Unknown => games.Count - _known.Length;

    /// <summary>Whether a mode, 1 in bit 0, is on in all of them (true) or in none (false); null where they differ, or one isn't known.</summary>
    public bool? Mode(int bit) => Unknown > 0 || _known.Length == 0 ? null : On(bit) is var on && on == _known.Length ? true : on == 0 ? false : null;

    /// <summary>What a box's tooltip says after the mode's name where <see cref="Mode"/> is null: "On in 4 of 12 games. Not known for 1."; else empty.</summary>
    public string ModeTip(int bit) => Mode(bit) is not null ? string.Empty
        : _known.Length == 0 ? NoneKnown
        : (On(bit) == 0 ? "Off in " + Of(_known.Length) : "On in " + Of(On(bit))) + "." + UnknownTip;

    /// <summary>The transfer they all have, <see cref="OplGameSettings.DmaLabels"/>'s index; null where they differ, or one isn't known.</summary>
    public int? Dma => Unknown == 0 && _known.Select(game => game.Dma).Distinct().ToArray() is [var one] ? one : null;

    /// <summary>What the closed Transfer box says where <see cref="Dma"/> is null: that they differ, or aren't known.</summary>
    public string DmaPlaceholder => Dma is not null ? string.Empty : _known.Select(game => game.Dma).Distinct().Count() > 1 ? "Mixed" : "Not known";

    /// <summary>Its tooltip's sentence there: "UDMA 4 in 8 of 12 games, MDMA 2 in 4."; else empty.</summary>
    public string DmaTip => Dma is not null ? string.Empty
        : _known.Length == 0 ? NoneKnown
        : string.Join(", ", _known.GroupBy(game => game.Dma).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key)
            .Select((group, at) => OplGameSettings.DmaLabels[group.Key] + " in " + (at == 0 ? Of(group.Count()) : Number(group.Count())))) + "." + UnknownTip;

    private const string NoneKnown = "Not known for these games.";

    private string UnknownTip => Unknown == 0 ? string.Empty : " Not known for " + Number(Unknown) + ".";

    private int On(int bit) => _known.Count(game => (game.Modes & (1 << bit)) != 0);

    private string Of(int some) => Number(some) + " of " + GamesTexts.Count(games.Count);

    private static string Number(int count) => count.ToString("N0", CultureInfo.InvariantCulture);
}
