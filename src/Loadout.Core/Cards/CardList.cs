using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>What the card list shows of the PS2: the frame's states with no read shown (P1, P2, P4, P7), or the page's read.</summary>
public enum Ps2Shown
{
    /// <summary>No read shown (P1, P2): "The PS2" · "Not connected".</summary>
    NotConnected,

    /// <summary>Loadout Bay couldn't be reached, and no read is shown (P4): "Couldn't be reached".</summary>
    Unreachable,

    /// <summary>Loadout Bay took the connection and didn't answer, and no read is shown: "Doesn't answer".</summary>
    Silent,

    /// <summary>A Loadout Bay too old for PS2 Setup (P7) or for this tab alone (M3): "Needs a newer Loadout Bay".</summary>
    NeedsNewerBay,

    /// <summary>The page's read is shown: memory card 1 and 2, and OPL's game cards on the hard disk.</summary>
    Read,
}

/// <summary>What an item of the card list is.</summary>
public enum CardItemKind
{
    /// <summary>"The PS2" while no read is shown.</summary>
    ThePs2,

    /// <summary>Memory card 1 or 2 in the PS2.</summary>
    MemoryCard,

    /// <summary>OPL's game card on the PS2's hard disk.</summary>
    OplOnHdd,

    /// <summary>OPL's or NHDDL's game card on a drive plugged into this PC.</summary>
    OplOnDrive,

    /// <summary>A PCSX2 card.</summary>
    Pcsx2,

    /// <summary>Backups on this PC.</summary>
    Backups,

    /// <summary>A whole-card backup on this PC.</summary>
    WholeCard,
}

/// <summary>
/// OPL's game card as the list has it: its name (its file's, without <c>.bin</c>), its file's size, its contents once read
/// (null before), and whether its folder doesn't list it, as only an open record of a change to it that didn't finish knows
/// of it (C15-3).
/// </summary>
public sealed record OplCardShown(string Name, long Size, CardRead? Read, bool Missing = false)
{
    /// <summary>Its file's time (UTC), as its folder lists it; null when unknown.</summary>
    public DateTime? Modified { get; init; }
}

/// <summary>
/// A drive plugged into this PC: its key (<see cref="Drives.DriveTarget.Key"/>), letter ("X:") and name ("USBSTICK"), the cards
/// in its <c>VMC</c> folder, and the games on it with the card each one's settings name.
/// </summary>
public sealed record DriveShown(string Key, string Letter, string Name, IReadOnlyList<OplCardShown> Cards, IReadOnlyList<CardGame> Games)
{
    /// <summary>The drive's root ("X:\"), which its cards' files are told by (<see cref="DriveCard.FileOn"/>); null when unknown.</summary>
    public string? Root { get; init; }
}

/// <summary>A PCSX2 card: the card, its read once read (null before), and true while it is read.</summary>
public sealed record Pcsx2Shown(Pcsx2Card Card, CardRead? Read, bool Reading);

/// <summary>Everything the card list is built from (<see cref="CardList.Build"/>).</summary>
public sealed record CardListInput
{
    /// <summary>What the list shows of the PS2.</summary>
    public Ps2Shown Ps2 { get; init; }

    /// <summary>With no read shown: a game installs on the PS2, so "The PS2" says that, never that it isn't connected.</summary>
    public bool Installing { get; init; }

    /// <summary>With no read shown: the PS2 changes OPL's partition, and "The PS2" says that.</summary>
    public bool ChangesOpl { get; init; }

    /// <summary>With no read shown: "Going to Bedroom…" or "Connecting to Bedroom" while Loadout goes to another PS2, and "The PS2" says that; or null.</summary>
    public string? Going { get; init; }

    /// <summary>Memory card 1's and 2's reads, with <see cref="Ps2Shown.Read"/>; null for a slot being read.</summary>
    public IReadOnlyList<CardRead?> Slots { get; init; } = [null, null];

    /// <summary>OPL's game cards on the PS2's hard disk, with <see cref="Ps2Shown.Read"/>.</summary>
    public IReadOnlyList<OplCardShown> OplCards { get; init; } = [];

    /// <summary>Why it isn't known which partition OPL uses (<see cref="Ps2CardsRead.OplWaits"/>), or null.</summary>
    public string? OplWaits { get; init; }

    /// <summary>The PS2's installed games, with the card each one's OPL settings name, which name OPL's cards.</summary>
    public IReadOnlyList<CardGame> Games { get; init; } = [];

    /// <summary>
    /// The titles of the installed games whose OPL settings couldn't be read (<see cref="CardGames.Unread"/>); null while the
    /// games aren't read. Only with none of them is a card of the hard disk said to be used by no game.
    /// </summary>
    public IReadOnlyList<string>? GamesUnread { get; init; }

    /// <summary>Loadout's title for a disc ID, or null.</summary>
    public Func<DiscId, string?> TitleOf { get; init; } = _ => null;

    /// <summary>The PS2s Loadout knows, which a whole-card backup then says its own of; null for one alone.</summary>
    public SeveralPs2s? Several { get; init; }

    /// <summary>The drives plugged into this PC, in drive letter order.</summary>
    public IReadOnlyList<DriveShown> Drives { get; init; } = [];

    /// <summary>PCSX2's cards; empty when PCSX2's settings aren't found or its card folder holds none.</summary>
    public IReadOnlyList<Pcsx2Shown> Pcsx2 { get; init; } = [];

    /// <summary>True while PCSX2 runs.</summary>
    public bool Pcsx2Running { get; init; }

    /// <summary>How many saves Backups on this PC holds; null while it is read.</summary>
    public int? BackedUpSaves { get; init; }

    /// <summary>Why the saves folder can't be opened (M20), or null.</summary>
    public string? SavesFolderProblem { get; init; }

    /// <summary>The whole-card backups on this PC.</summary>
    public IReadOnlyList<WholeCardRecord> WholeCards { get; init; } = [];

    /// <summary>
    /// The keys of the groups folded (<see cref="CardListGroup.Key"/>); of a group folded until it is opened
    /// (<see cref="CardList.FoldsByDefault"/>), its key while it is open.
    /// </summary>
    public IReadOnlySet<string> Folded { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// What has told OPL's cards on the PS2's hard disk apart since the Connect (<see cref="CardNames.ToldApart"/>), by the card's name.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Apart { get; init; }

    /// <summary>
    /// M22: the card a job changes now, by its item's key, and how far the job is, as the rail says it ("Copying 2 of
    /// 5"), which that item shows in place of its detail; null while none runs.
    /// </summary>
    public (string Key, string Line)? Job { get; init; }
}

/// <summary>
/// An item of the card list: its key (kept for the session, <see cref="CardList"/>'s keys), what it is, its name on the
/// first line and its detail, muted, on the second; <see cref="IsWarn"/> for a detail in AppWarn, <see cref="IsReading"/>
/// while it is read (the small Spinner at its right), a tooltip (OPL's card's file and the games that share it, then the
/// full path of a card on this PC), and that path.
/// </summary>
public sealed record CardListItem(string Key, CardItemKind Kind, string Name, string Detail)
{
    public bool IsWarn { get; init; }

    public bool IsReading { get; init; }

    public string? Tip { get; init; }

    /// <summary>
    /// The full path of the card's file, or of PCSX2's folder card's folder, on this PC: PCSX2's cards, OPL's game cards on a
    /// drive and the whole-card backups, which Show in folder shows. Null for the others, the PS2's memory cards and OPL's
    /// cards on its hard disk among them, and for a drive's card only an open record names, whose file isn't there.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// The end of <see cref="Name"/> that is never cut in the list, the name's start giving way to it (a whole-card backup's day and
    /// time); empty for the others.
    /// </summary>
    public string Ending { get; init; } = string.Empty;
}

/// <summary>
/// A group of the card list: its key, its heading (Text.Label) and tooltip, whether it folds (OPL's game cards' groups) and
/// is folded now, and its items, all of them, also while it is folded.
/// </summary>
public sealed record CardListGroup(string Key, string Heading, string? Tip, bool Folds, bool IsFolded, IReadOnlyList<CardListItem> Items);

/// <summary>
/// The card list of the Memory cards tab: its groups, which show when, the texts of their items,
/// their order, and which card is selected.
/// </summary>
public static class CardList
{
    /// <summary>The group of the PS2's memory cards, which always shows.</summary>
    public const string Ps2Group = "ps2";

    /// <summary>The group of OPL's game cards on the PS2's hard disk.</summary>
    public const string OplGroup = "opl";

    /// <summary>The group of PCSX2's cards.</summary>
    public const string Pcsx2Group = "pcsx2";

    /// <summary>The group of what is on this PC, which always shows.</summary>
    public const string PcGroup = "pc";

    /// <summary>
    /// The folding group of the whole-card backups under ON THIS PC, folded until it is opened, so
    /// <see cref="CardListInput.Folded"/> keeps its key while it is open (<see cref="FoldsByDefault"/>).
    /// </summary>
    public const string WholeCardsGroup = "whole";

    /// <summary>"The PS2"'s key.</summary>
    public const string ThePs2Key = "ps2";

    /// <summary>"Backups on this PC"'s key.</summary>
    public const string BackupsKey = "backups";

    // An OPL card's detail before its contents are read gives its file's size in MB.
    private const double Megabyte = 1024 * 1024;

    /// <summary>The group of OPL's game cards on a drive, by the drive's key.</summary>
    public static string DriveGroup(string driveKey) => "drive|" + driveKey;

    /// <summary>Memory card 1's key (<paramref name="slot"/> 0) or 2's.</summary>
    public static string SlotKey(int slot) => slot is 0 or 1 ? "mc|" + (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        : throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");

    /// <summary>OPL's game card's key on the PS2's hard disk.</summary>
    public static string OplKey(string cardName) => "opl|" + cardName;

    /// <summary>OPL's game card's key on a drive.</summary>
    public static string DriveCardKey(string driveKey, string cardName) => "drive|" + driveKey + "|" + cardName;

    /// <summary>A PCSX2 card's key, by its path.</summary>
    public static string Pcsx2Key(string path) => "pcsx2|" + path;

    /// <summary>A whole-card backup's key, by its file.</summary>
    public static string WholeCardKey(string file) => "whole|" + file;

    /// <summary>
    /// The groups, in order, and their items. "ON THE PS2" always: memory card 1 and 2 with the page's read, even an empty
    /// slot, else "The PS2" saying why there is no read. "OPL'S GAME CARDS · 14" with the page's read and OPL's cards on the
    /// hard disk, folding. One "OPL'S GAME CARDS ON X: (USBSTICK)" for each drive with cards, folding. "PCSX2'S CARDS" with
    /// PCSX2's cards. "ON THIS PC" always: Backups on this PC; then, with any, "WHOLE-CARD BACKUPS · 2", folding and folded until
    /// it is opened, each whole-card backup, newest first. Inside OPL's groups
    /// the cards are sorted by the name shown (<see cref="CardNames.OplCards"/>, by the installed games once they are read).
    /// </summary>
    public static IReadOnlyList<CardListGroup> Build(CardListInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var groups = new List<CardListGroup> { new(Ps2Group, CardTexts.OnThePs2, null, false, false, Ps2Items(input)) };
        if (input.Ps2 == Ps2Shown.Read && input.OplCards.Count > 0)
        {
            groups.Add(new CardListGroup(
                OplGroup,
                CardTexts.OplCardsGroup(input.OplCards.Count),
                CardTexts.OplCardsGroupTip,
                true,
                input.Folded.Contains(OplGroup),
                OplItems(
                    input.OplCards,
                    input.Games,
                    input.TitleOf,
                    CardItemKind.OplOnHdd,
                    OplKey,
                    null,
                    input.GamesUnread is { } unread ? new CardGames(input.Games, unread) : null,
                    input.Apart)));
        }

        foreach (var drive in input.Drives.Where(drive => drive.Cards.Count > 0))
        {
            var key = DriveGroup(drive.Key);
            groups.Add(new CardListGroup(
                key,
                CardTexts.OplDriveGroup(drive.Letter, drive.Name),
                CardTexts.OplDriveGroupTip,
                true,
                input.Folded.Contains(key),
                OplItems(drive.Cards, drive.Games, input.TitleOf, CardItemKind.OplOnDrive, name => DriveCardKey(drive.Key, name), drive.Root, null)));
        }

        // While PCSX2 runs, its group says so once, never each card.
        if (input.Pcsx2.Count > 0)
        {
            var heading = input.Pcsx2Running ? CardTexts.Pcsx2GroupRunning : CardTexts.Pcsx2Group;
            groups.Add(new CardListGroup(Pcsx2Group, heading, null, false, false, [.. input.Pcsx2.Select(shown => Pcsx2Item(shown) with { Path = shown.Card.Path, Tip = shown.Card.Path })]));
        }

        groups.Add(new CardListGroup(PcGroup, CardTexts.OnThisPc, null, false, false, PcItems(input)));

        // The whole-card backups in a group of their own under ON THIS PC, folded until it is opened.
        if (input.WholeCards.Count > 0)
        {
            groups.Add(new CardListGroup(
                WholeCardsGroup,
                CardTexts.WholeCardsGroup(input.WholeCards.Count),
                null,
                true,
                !input.Folded.Contains(WholeCardsGroup),
                WholeCardItems(input.WholeCards, input.Several)));
        }

        // M22: the card a job changes says how far it is, with the small Spinner, until the job ends and it is read again.
        if (input.Job is { } job)
        {
            return
            [
                .. groups.Select(group => group.Items.Any(item => item.Key == job.Key)
                    ? group with { Items = [.. group.Items.Select(item => item.Key == job.Key ? item with { Detail = job.Line, IsWarn = false, IsReading = true } : item)] }
                    : group),
            ];
        }

        return groups;
    }

    /// <summary>
    /// The card "Open Memory cards" selects: the first of OPL's cards on the PS2's hard disk, as
    /// <paramref name="groups"/> list them, that no game uses; none when each is used. Not known (<c>Known</c> false) until the PS2's cards
    /// are listed and its games' settings read.
    /// </summary>
    public static (bool Known, string? Key) FirstUnused(CardListInput input, IReadOnlyList<CardListGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(groups);
        if (input.Ps2 != Ps2Shown.Read || input.GamesUnread is not { } unread)
        {
            return (false, null);
        }

        var games = new CardGames(input.Games, unread);
        var unused = input.OplCards.Where(card => !card.Missing && CardUse.Of(card.Name, games).NoGame).Select(card => OplKey(card.Name)).ToHashSet(StringComparer.Ordinal);
        return (true, groups.FirstOrDefault(group => group.Key == OplGroup)?.Items.Select(item => item.Key).FirstOrDefault(unused.Contains));
    }

    /// <summary>
    /// OPL's game cards on the PS2's hard disk as the list shows them after the page's read: each card OPL's <c>VMC</c> folder
    /// lists (<see cref="Ps2CardsRead.OplCards"/>), keeping what it was found to hold <paramref name="before"/> while its file's
    /// size and time are as they were, else to be read again; then, once each, a card the folder doesn't list (in any case, as
    /// OPL's cards are files) that an <paramref name="open"/> record of a write to OPL's card on this PS2's hard disk names, as
    /// a cut write can leave it deleted (C15-3).
    /// </summary>
    public static IReadOnlyList<OplCardShown> OplCardsOf(Ps2CardsRead cards, IReadOnlyList<CardJobRecord> open, IReadOnlyList<OplCardShown> before)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(before);
        var shown = cards.OplCards
            .Select(card => new OplCardShown(
                card.Name,
                card.Size,
                before.FirstOrDefault(was => !was.Missing && was.Name == card.Name && was.Size == card.Size && was.Modified == card.Modified)?.Read)
            {
                Modified = card.Modified,
            })
            .ToList();
        var listed = cards.OplCards.Select(card => card.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = cards.ConsoleKey + "|";
        foreach (var name in open
            .Where(job => job.Kind == CardJobKind.WriteOplHdd && job.Source.Kind == CardSourceKind.OplOnHdd
                && !string.IsNullOrEmpty(cards.ConsoleKey) && job.Source.Key.StartsWith(own, StringComparison.Ordinal))
            .Select(job => job.CardName)
            .Where(name => listed.Add(name)))
        {
            shown.Add(new OplCardShown(name, 0, null, Missing: true));
        }

        return shown;
    }

    /// <summary>
    /// A drive's cards as the list shows them: each card its <c>VMC</c> folder holds
    /// (<paramref name="files"/>), with what it was found to hold (<paramref name="reads"/>, by name in any case); then, once
    /// each, a card the folder doesn't list (in any case, as a drive's cards are files) that an <paramref name="open"/> record
    /// of a write to a card of the drive with key <paramref name="driveKey"/> names, as its file or its folder is gone: listed
    /// so that its way out can be reached, as OPL's cards on the hard disk are (<see cref="OplCardsOf"/>, C15-3).
    /// </summary>
    public static IReadOnlyList<OplCardShown> DriveCardsOf(
        string driveKey, IReadOnlyList<(string Name, long Size, DateTime Modified)> files, IReadOnlyDictionary<string, CardRead> reads, IReadOnlyList<CardJobRecord> open)
    {
        ArgumentNullException.ThrowIfNull(driveKey);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(open);
        var shown = files.Select(file => new OplCardShown(file.Name, file.Size, reads.GetValueOrDefault(file.Name)) { Modified = file.Modified }).ToList();
        var listed = files.Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = driveKey + "|";
        foreach (var name in open
            .Where(job => job.Kind == CardJobKind.WriteDrive && job.Source.Kind == CardSourceKind.OplOnDrive
                && driveKey.Length > 0 && job.Source.Key.StartsWith(own, StringComparison.Ordinal))
            .Select(job => job.CardName)
            .Where(name => name.Length > 0 && listed.Add(name)))
        {
            shown.Add(new OplCardShown(name, 0, null, Missing: true));
        }

        return shown;
    }

    /// <summary>
    /// The key of the card selected, from the card the user chose (<paramref name="chosen"/>, or the first open's pick) and the
    /// one shown in its place meanwhile (<paramref name="shown"/>): the card chosen whenever it is listed, so one that left the
    /// list for a while (no read shown, a drive taken out, a card taken out) comes back once it is there again; otherwise as
    /// <see cref="Pick(IReadOnlyList{CardListGroup}, string?, IReadOnlyList{CardListGroup})"/> picks from the card shown.
    /// </summary>
    public static string Pick(IReadOnlyList<CardListGroup> groups, string? chosen, string? shown, IReadOnlyList<CardListGroup> before)
    {
        ArgumentNullException.ThrowIfNull(groups);
        return chosen is not null && groups.Any(group => group.Items.Any(item => item.Key == chosen)) ? chosen : Pick(groups, shown ?? chosen, before);
    }

    /// <summary>
    /// The key of the card selected: <paramref name="kept"/> while the list has it. On the tab's first open
    /// (<paramref name="kept"/> null), memory card 1 when connected, else the first card of a drive's or PCSX2's group, else
    /// "The PS2". A card no longer listed gives way to the card now in its place in its group (memory card 1 for "The PS2"
    /// once connected), or, when its group went, to memory card 1 for OPL's cards on the hard disk (the last one deleted), else (a drive taken out) to the next card listed in <paramref name="before"/> that
    /// is still there, else the one before it, else as on the first open.
    /// </summary>
    public static string Pick(IReadOnlyList<CardListGroup> groups, string? kept, IReadOnlyList<CardListGroup> before)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(before);
        var now = groups.SelectMany(group => group.Items).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        if (kept is null)
        {
            return FirstOpen(groups);
        }

        if (now.Contains(kept))
        {
            return kept;
        }

        if (before.FirstOrDefault(group => group.Items.Any(item => item.Key == kept)) is { } was)
        {
            if (groups.FirstOrDefault(group => group.Key == was.Key) is { Items.Count: > 0 } still)
            {
                var at = was.Items.ToList().FindIndex(item => item.Key == kept);
                return still.Items[Math.Min(at, still.Items.Count - 1)].Key;
            }

            // The last of OPL's cards on the hard disk deleted: memory card 1, never a card of another place.
            if (was.Key == OplGroup && now.Contains(SlotKey(0)))
            {
                return SlotKey(0);
            }

            var order = before.SelectMany(group => group.Items).Select(item => item.Key).ToList();
            var place = order.IndexOf(kept);
            if (order.Skip(place + 1).FirstOrDefault(now.Contains) is { } next)
            {
                return next;
            }

            if (order.Take(place).LastOrDefault(now.Contains) is { } earlier)
            {
                return earlier;
            }
        }

        return FirstOpen(groups);
    }

    // Memory card 1 when connected, else the first card of a drive's or PCSX2's group, else the first item (The PS2).
    private static string FirstOpen(IReadOnlyList<CardListGroup> groups)
    {
        var items = groups.SelectMany(group => group.Items).ToList();
        return items.FirstOrDefault(item => item.Key == SlotKey(0))?.Key
            ?? items.FirstOrDefault(item => item.Kind is CardItemKind.OplOnDrive or CardItemKind.Pcsx2)?.Key
            ?? items.FirstOrDefault(item => item.Kind == CardItemKind.ThePs2)?.Key
            ?? items[0].Key;
    }

    private static List<CardListItem> Ps2Items(CardListInput input)
    {
        if (input.Ps2 != Ps2Shown.Read)
        {
            var why = input.Installing ? CardTexts.InstallsAGame : input.ChangesOpl ? CardTexts.ChangesOpl : input.Going ?? input.Ps2 switch
            {
                Ps2Shown.Unreachable => CardTexts.CouldntBeReached,
                Ps2Shown.Silent => CardTexts.DoesntAnswer,
                Ps2Shown.NeedsNewerBay => CardTexts.NeedsNewerBay,
                _ => CardTexts.NotConnected,
            };
            return [new CardListItem(ThePs2Key, CardItemKind.ThePs2, CardTexts.ThePs2, why)];
        }

        var items = new List<CardListItem>();
        for (var slot = 0; slot < 2; slot++)
        {
            var read = slot < input.Slots.Count ? input.Slots[slot] : null;
            var name = CardSource.OfSlot(null, slot).Name;
            items.Add(read switch
            {
                null => new CardListItem(SlotKey(slot), CardItemKind.MemoryCard, name, CardTexts.Reading) { IsReading = true },
                { State: CardState.NoCard } => new CardListItem(SlotKey(slot), CardItemKind.MemoryCard, name, CardTexts.NoCard),
                { State: CardState.NotFormatted } => new CardListItem(SlotKey(slot), CardItemKind.MemoryCard, name, CardTexts.NotFormatted),
                { State: CardState.PlayStation } => new CardListItem(SlotKey(slot), CardItemKind.MemoryCard, name, CardTexts.PlayStationCard),
                { State: CardState.CantRead } => new CardListItem(SlotKey(slot), CardItemKind.MemoryCard, name, CardTexts.CantBeRead),
                _ => new CardListItem(
                    SlotKey(slot),
                    CardItemKind.MemoryCard,
                    name,
                    OnlyRead(read, read.FreeKb is { } kb ? CardTexts.MemoryCardFree(kb) : CardTexts.Saves(read.Saves.Count))) { IsWarn = Warns(read) },
            });
        }

        return items;
    }

    // OPL's cards of a group, each named as the list names it, two of one name by their regions, sorted by that name; its file in
    // its tooltip, over the games that share it, and on a drive (root, null for the PS2's hard disk) its file's
    // full path. A card known to be used by no game (users, the hard disk's alone, null while that isn't known) says so and what
    // is on it, muted, and in its tooltip what would use it again.
    private static List<CardListItem> OplItems(
        IReadOnlyList<OplCardShown> cards,
        IReadOnlyList<CardGame> games,
        Func<DiscId, string?> titleOf,
        CardItemKind kind,
        Func<string, string> keyOf,
        string? root,
        CardGames? users,
        IReadOnlyDictionary<string, string>? apart = null)
    {
        var names = CardNames.OplCards([.. cards.Select(card => card.Name)], games, titleOf, apart);
        return
        [
            .. cards
                .Select((card, at) =>
                {
                    var (name, tip) = names[at];
                    var use = CardUse.Of(card.Name, users);
                    if (use.NoGame && !card.Missing)
                    {
                        var unused = CardTexts.OplUnusedTip(use, card.Read is { State: CardState.Ready, Saves.Count: > 0 });
                        return new CardListItem(keyOf(card.Name), kind, name, CardTexts.OplUnused(OplHolds(card))) { Tip = CardTexts.OplCardTip(card.Name, unused) };
                    }

                    var path = root is null || card.Missing ? null : DriveCard.FileOn(root, card.Name);
                    var item = new CardListItem(keyOf(card.Name), kind, name, OplDetail(card)) { Path = path, Tip = CardTexts.TipWithPath(CardTexts.OplCardTip(card.Name, tip), path) };
                    return card.Missing ? item with { IsWarn = true } : item with { IsWarn = card.Read is not null && Warns(card.Read) };
                })
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Key, StringComparer.Ordinal),
        ];
    }

    // What is on an OPL card, for one no game uses: its saves, as its heading counts them, nothing at all, or its size while it
    // isn't read, and for one whose check fails and that lists no save, as it may hold some.
    private static string OplHolds(OplCardShown card) => card.Read switch
    {
        null => OplDetail(card),
        { State: not CardState.Ready } => CardTexts.OplItem(null),
        { Saves.Count: 0, Problem: not null } => OplSize(card),
        { Saves.Count: 0 } read => CardTexts.OplHoldsNone(files: !read.IsEmpty),
        { } read => CardTexts.Saves(read.Saves.Count),
    };

    private static string OplDetail(OplCardShown card) =>
        card.Missing ? CardTexts.ChangeDidntFinish
        : card.Read is not { } read ? OplSize(card)
        : read.Unlisted ? OnlyRead(read, OplSize(card))
        : read.State == CardState.Ready && read.FreeKb is { } kb ? OnlyRead(read, CardTexts.OplItem(kb))
        : CardTexts.OplItem(null);

    private static string OplSize(OplCardShown card) => CardTexts.OplItemUnread((int)Math.Round(card.Size / Megabyte, MidpointRounding.AwayFromZero));

    // A PCSX2 card's item, short, its state first: its place ("Slot 1", "Folder · slot 2", none for
    // a card file not in a slot) before its room, a state before its slot ("Not formatted · slot 2"); never that PCSX2 runs,
    // which its group says.
    private static CardListItem Pcsx2Item(Pcsx2Shown shown)
    {
        var card = shown.Card;
        var key = Pcsx2Key(card.Path);
        var place = CardTexts.Pcsx2ListPlace(card.SlotText);
        var slot = CardTexts.Pcsx2ListSlot(card.SlotText);
        if (shown.Reading)
        {
            return new CardListItem(key, CardItemKind.Pcsx2, card.Name, CardTexts.Reading) { IsReading = true };
        }

        if (shown.Read is not { } read)
        {
            return new CardListItem(key, CardItemKind.Pcsx2, card.Name, CardTexts.ListDetail(place));
        }

        // A card in its slot PCSX2 holds while it runs, or was saving to as Loadout read it (G1): one name for
        // both, as Copy to…'s picker says it.
        if (read.InUse || read.ForNow)
        {
            return new CardListItem(key, CardItemKind.Pcsx2, card.Name, CardTexts.ListDetail(slot, CardTexts.Pcsx2UsingIt));
        }

        // A card PCSX2 hasn't formatted yet: a folder card, or a card file of erased bytes (G15).
        if (read.State == CardState.NotFormatted)
        {
            return new CardListItem(key, CardItemKind.Pcsx2, card.Name, CardTexts.ListDetail(CardTexts.NotFormatted, slot));
        }

        if (read.State != CardState.Ready)
        {
            return new CardListItem(key, CardItemKind.Pcsx2, card.Name, CardTexts.ListDetail(CardTexts.CantBeRead, slot));
        }

        // A folder card holding more than one game sees: what it holds in all, never "Full".
        if (read.OnThisPcKb is { } all)
        {
            return new CardListItem(key, CardItemKind.Pcsx2, card.Name, OnlyRead(read, CardTexts.ListDetail(place, CardTexts.Kb(all) + " used")));
        }

        return new CardListItem(key, CardItemKind.Pcsx2, card.Name, OnlyRead(read, CardTexts.ListDetail(place, read.FreeKb is { } kb ? CardTexts.MemoryCardFree(kb) : null)))
        {
            IsWarn = read.FreeKb is not null && Warns(read),
        };
    }

    private static List<CardListItem> PcItems(CardListInput input) =>
    [
        input.SavesFolderProblem is not null ? new CardListItem(BackupsKey, CardItemKind.Backups, CardTexts.BackupsOnThisPc, CardTexts.CantBeRead)
            : input.BackedUpSaves is { } saves ? new CardListItem(BackupsKey, CardItemKind.Backups, CardTexts.BackupsOnThisPc, CardTexts.BackupsItem(saves, input.WholeCards.Count))
            : new CardListItem(BackupsKey, CardItemKind.Backups, CardTexts.BackupsOnThisPc, CardTexts.Reading) { IsReading = true },
    ];

    // The whole-card backups, newest first.
    private static List<CardListItem> WholeCardItems(IReadOnlyList<WholeCardRecord> cards, SeveralPs2s? several)
    {
        var endings = WholeCardEndings(cards);
        return
        [
            .. cards
                .OrderByDescending(card => card.Made)
                .Select(card => new CardListItem(
                    WholeCardKey(card.File),
                    CardItemKind.WholeCard,
                    card.CardName + endings[card],
                    CardTexts.WholeCardItemDetail(card.SavesShown, card.Source.Ps2Of(several))) { Path = card.File, Tip = card.File, Ending = endings[card] }),
        ];
    }

    /// <summary>
    /// True for a group folded until it is opened, the whole-card backups': <see cref="CardListInput.Folded"/>
    /// keeps its key while it is open, so a new list starts with it folded.
    /// </summary>
    public static bool FoldsByDefault(string groupKey) => groupKey == WholeCardsGroup;

    // G11: what each whole-card backup's title has after its card's name, no title shared: the day; of those of one card and day the
    // time too, then to the second, and those still alike counted from the second made (" (2)"), the files' names ordering a tie. With
    // the time the year goes, unless the card has a backup of another year, as the list is narrow and the time is what tells them
    // apart; the heading's line has it.
    private static Dictionary<WholeCardRecord, string> WholeCardEndings(IReadOnlyList<WholeCardRecord> cards)
    {
        var endings = cards.ToDictionary(card => card, card => CardTexts.WholeCardEnding(card.Made, false, false, true), (IEqualityComparer<WholeCardRecord>)ReferenceEqualityComparer.Instance);
        var oneYear = cards.GroupBy(card => card.CardName, StringComparer.Ordinal).Where(group => group.Select(card => card.Made.ToLocalTime().Year).Distinct().Count() == 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        List<List<WholeCardRecord>> Alike() => [.. cards.GroupBy(card => card.CardName + endings[card], StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.ToList())];

        foreach (var toTheSecond in new[] { false, true })
        {
            foreach (var card in Alike().SelectMany(group => group))
            {
                endings[card] = CardTexts.WholeCardEnding(card.Made, true, toTheSecond, !oneYear.Contains(card.CardName));
            }
        }

        foreach (var alike in Alike())
        {
            var count = 0;
            foreach (var card in alike.OrderBy(card => card.Made).ThenBy(card => card.File, StringComparer.OrdinalIgnoreCase))
            {
                endings[card] = ++count == 1 ? endings[card] : CardTexts.WholeCardItemCounted(endings[card], count);
            }
        }

        return endings;
    }

    // " · only read" after the detail of a card Loadout only reads for a reason of its own (a multi-install before the gate,
    // a check that failed, a change that didn't finish); PCSX2 running says so itself.
    private static string OnlyRead(CardRead read, string detail) =>
        read.ReadOnlyReason is { } reason && reason != CardTexts.Pcsx2Running ? CardTexts.OnlyRead(detail) : detail;

    // A free room below 100 KB, and a full card, show in AppWarn.
    private static bool Warns(CardRead read) => read.State == CardState.Ready && read.FreeKb is { } kb && CardTexts.FreeWarns(kb);
}
