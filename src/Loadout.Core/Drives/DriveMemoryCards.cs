using System.Globalization;
using System.Text;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Vmc;

namespace Loadout.Drives;

/// <summary>What giving a game a memory card on a drive does.</summary>
public enum DriveCardState
{
    /// <summary>A new card is made in VMC and named in the game's settings.</summary>
    New,

    /// <summary>A card of that name is already on the drive: it is named in the settings, with its saves.</summary>
    OnDrive,

    /// <summary>The game's settings already name a card that is on the drive (or NHDDL's names one elsewhere): kept.</summary>
    Named,

    /// <summary>OPL's settings name a card whose file isn't on the drive: a new card of that name is made.</summary>
    Missing,
}

/// <summary>One game's card on a drive, as <see cref="DriveMemoryCards.Plan"/> sees it.</summary>
public sealed record DriveCardPlan(DriveGame Game, string Card, DriveCardState State);

/// <summary>A card given: what to tell, the card's fragments (runs) and the bytes written.</summary>
public sealed record DriveCardResult(string Note, int Runs, long Bytes)
{
    /// <summary>True when the card couldn't be made, which <see cref="Note"/> says with why.</summary>
    public bool Failed => Why is not null;

    /// <summary>That reason alone; null for a card that was made.</summary>
    public string? Why { get; init; }
}

/// <summary>
/// Memory cards for games on a drive, one per game in <c>VMC\</c> (named as OPL names it, so OPL's groups share one),
/// named in OPL's <c>CFG\&lt;startup&gt;.cfg</c> for OPL and in <c>nhddl\&lt;game&gt;.yaml</c> for NHDDL; with both
/// loaders the two name the same card, so a save made in either is there in the other. NHDDL reads no split or ZSO game,
/// so those get no NHDDL settings; a memory card device (MMCE) keeps a card per game itself, so it gets none.
/// </summary>
public static class DriveMemoryCards
{
    /// <summary>True when cards are made for games on a drive read through this device.</summary>
    public static bool GivesCards(DriveSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return setup.Device != DriveDevice.Mmce;
    }

    /// <summary>What <see cref="Give"/> would do for a game; null when it has no disc ID or the device keeps its own cards.</summary>
    public static DriveCardPlan? Plan(string root, DriveSetup setup, DriveGame game)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(game);
        if (!GivesCards(setup) || !DiscId.TryParse(game.DiscId, out var discId))
        {
            return null;
        }

        var (namedByOpl, namedForNhddl, forOpl, forNhddl) = Named(root, setup, discId, game.NhddlFileName);
        if (!forOpl && !forNhddl)
        {
            // A split or ZSO game on a drive set up for NHDDL alone: NHDDL can't start it, so it takes no card.
            return null;
        }

        var card = namedByOpl ?? OplVmcGroups.CardName(discId);
        var there = File.Exists(CardPath(root, card));
        var state = (!forOpl || namedByOpl is not null) && (!forNhddl || namedForNhddl is not null)
            ? forOpl && !there ? DriveCardState.Missing : DriveCardState.Named
            : there ? DriveCardState.OnDrive : DriveCardState.New;
        return new DriveCardPlan(game, state == DriveCardState.Named && !forOpl ? namedForNhddl! : card, state);
    }

    /// <summary>
    /// Gives the game a card of <paramref name="sizeMb"/> MB, or names the one already there; a card a game's settings
    /// already name is kept. <paramref name="gameFileName"/> is the game's file for NHDDL's settings, or null for a game
    /// NHDDL can't read.
    /// </summary>
    public static DriveCardResult Give(string root, DriveSetup setup, DiscId discId, string? gameFileName, int sizeMb, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!GivesCards(setup))
        {
            return new DriveCardResult(" No memory card was made: the memory card device keeps one for each game itself.", 0, 0);
        }

        var settingsPath = Path.Combine(root, "CFG", OplGameSettings.FileName(discId));
        var argumentsPath = Path.Combine(root, NhddlGameSettings.Folder, NhddlGameSettings.FileName(gameFileName ?? string.Empty));
        try
        {
            var settings = setup.Loader != DriveLoader.Nhddl ? DriveGameChanges.SettingsToChange(settingsPath) : OplGameSettings.Empty;
            var (namedByOpl, namedForNhddl, forOpl, forNhddl) = Named(root, setup, discId, gameFileName);
            if (!forOpl && !forNhddl)
            {
                return new DriveCardResult(" No memory card was made: NHDDL can't start a split or ZSO game.", 0, 0);
            }

            var arguments = forNhddl && File.Exists(argumentsPath) ? File.ReadAllBytes(argumentsPath) : [];
            var allNamed = (!forOpl || namedByOpl is not null) && (!forNhddl || namedForNhddl is not null);
            if (allNamed && (!forOpl || File.Exists(CardPath(root, namedByOpl!))))
            {
                return new DriveCardResult(
                    forOpl
                        ? " Its settings already name memory card " + namedByOpl + ", which was kept."
                        : " Its NHDDL settings already name memory card " + namedForNhddl + ", which was kept.",
                    0,
                    0);
            }

            // NHDDL takes the card OPL's settings already name; a card they name that isn't there is made.
            var cardName = namedByOpl ?? OplVmcGroups.CardName(discId);
            var cardPath = CardPath(root, cardName);
            string note;
            long bytes = 0;
            if (File.Exists(cardPath))
            {
                note = " It uses memory card VMC\\" + cardName + ".bin, already on the drive, with its saves.";
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cardPath)!);
                DriveFileWriter.WriteWhole(cardPath, VmcImage.Create(sizeMb, now));
                bytes = (long)sizeMb << 20;
                note = string.Create(CultureInfo.InvariantCulture, $" It got memory card VMC\\{cardName}.bin ({sizeMb} MB)")
                    + (namedByOpl is not null ? ", which its settings named." : ".");
            }

            if (forOpl && namedByOpl is null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
                DriveFileWriter.WriteWhole(settingsPath, settings.WithMemoryCard(cardName));
            }

            if (forNhddl && namedForNhddl is null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(argumentsPath)!);
                DriveFileWriter.WriteWhole(argumentsPath, NhddlGameSettings.WithMemoryCard(arguments, cardName));
            }
            else if (forNhddl)
            {
                note += " Its NHDDL settings already name memory card " + namedForNhddl + ", which was kept.";
            }

            return new DriveCardResult(note, DriveFileWriter.Runs(cardPath) ?? 1, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DriveCardResult(" Its memory card could not be made: " + ex.Message.TrimEnd(), 0, 0) { Why = ex.Message.TrimEnd() };
        }
    }

    /// <summary>
    /// Each game on the drive (<see cref="DriveGameScanner.Scan"/>), by title, and the card its settings name: OPL's
    /// <c>CFG\&lt;game&gt;.cfg</c>, else NHDDL's <c>nhddl\&lt;game&gt;.yaml</c> (a card in <c>VMC</c> by its name, as OPL names
    /// it; one elsewhere as the settings give it; a line NHDDL has turned off names none); null when neither names one, or
    /// their file can't be read.
    /// </summary>
    public static IReadOnlyList<(DriveGame Game, string? Card)> NamedCards(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return [.. DriveGameScanner.Scan(root).Select(game => (game, ByOpl(root, game) ?? ForNhddl(root, game)))];
    }

    // The card OPL's settings for the game name.
    private static string? ByOpl(string root, DriveGame game)
    {
        if (!DiscId.TryParse(game.DiscId, out var discId))
        {
            return null;
        }

        var settings = ReadIfThere(Path.Combine(root, "CFG", OplGameSettings.FileName(discId)));
        return settings is null ? null : OplGameSettings.Parse(settings).MemoryCard;
    }

    // The card NHDDL's settings for the game name, in a line that is on: /VMC/<name>.bin as its name.
    private static string? ForNhddl(string root, DriveGame game)
    {
        if (game.NhddlFileName is not { } file || ReadIfThere(Path.Combine(root, NhddlGameSettings.Folder, NhddlGameSettings.FileName(file))) is not { } bytes)
        {
            return null;
        }

        const string Folder = "/VMC/";
        const string Extension = ".bin";
        var card = NhddlGameSettings.MemoryCardOn(Encoding.UTF8.GetString(bytes));
        if (string.IsNullOrEmpty(card))
        {
            return null;
        }

        var inVmc = card.Length > Folder.Length + Extension.Length
            && card.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)
            && card.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            && card.IndexOf('/', Folder.Length) < 0;
        return inVmc ? card[Folder.Length..^Extension.Length] : card;
    }

    private static byte[]? ReadIfThere(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string CardPath(string root, string card) => Path.Combine(root, "VMC", card + ".bin");

    // The cards the game's OPL and NHDDL settings name, and which of the two loaders it is set up for.
    private static (string? CardByOpl, string? CardForNhddl, bool ForOpl, bool ForNhddl) Named(string root, DriveSetup setup, DiscId discId, string? gameFileName)
    {
        var forOpl = setup.Loader != DriveLoader.Nhddl;
        var forNhddl = setup.Loader != DriveLoader.Opl && gameFileName is not null;
        var settingsPath = Path.Combine(root, "CFG", OplGameSettings.FileName(discId));
        var argumentsPath = Path.Combine(root, NhddlGameSettings.Folder, NhddlGameSettings.FileName(gameFileName ?? string.Empty));
        var byOpl = forOpl && File.Exists(settingsPath) ? OplGameSettings.Parse(File.ReadAllBytes(settingsPath)).MemoryCard : null;
        var forNhddlCard = forNhddl && File.Exists(argumentsPath) ? NhddlGameSettings.MemoryCard(Encoding.UTF8.GetString(File.ReadAllBytes(argumentsPath))) : null;
        return (byOpl, forNhddlCard, forOpl, forNhddl);
    }
}
