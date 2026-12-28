using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Loadout.Bay;
using Loadout.Setup;
using Loadout.Updates;

namespace Loadout.Cards;

/// <summary>
/// The PS2's memory cards as <see cref="Ps2CardReader.ReadAsync"/> read them: CARD_INFO's slots (null when it failed), each
/// slot's card (memory card 1, then 2), OPL's cards in its <c>VMC</c> folder on the hard disk (each name without
/// <c>.bin</c>, its size and time), and the console's key (<see cref="BayConsoleInfo.ConsoleKey"/>).
/// </summary>
public sealed record Ps2CardsRead(
    IReadOnlyList<BayCardSlot>? Slots,
    IReadOnlyList<CardRead> Cards,
    IReadOnlyList<(string Name, long Size, DateTime? Modified)> OplCards,
    string? ConsoleKey)
{
    /// <summary>
    /// True when OPL's <c>VMC</c> folder was listed, or isn't there, so a card <see cref="OplCards"/> doesn't have isn't on the PS2;
    /// false without OPL's partition, and when the listing failed.
    /// </summary>
    public bool OplListed { get; init; }

    /// <summary>
    /// Why it isn't known which partition OPL uses, and so whether these are its cards; null where it is, or where nothing names another partition
    /// (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>).
    /// </summary>
    public string? OplWaits { get; init; }
}

/// <summary>
/// Reads the PS2's memory cards, and OPL's cards on its hard disk, through Loadout Bay. A name is tested
/// (<see cref="BayWire.IsPath"/>) before any request carries it, so a name Loadout Bay can't take is that save's
/// <see cref="SaveRow.Problem"/>, never an exception and never a request; Loadout Bay's refusal of one read is that card's or
/// save's problem too, and only a lost connection (or one out of step) fails a read. Every method first refuses a Loadout Bay
/// older than <see cref="MinBayVersion"/> (<see cref="LoadoutBayException.NeedsNewerBay"/>, the tab's M3), sending nothing.
/// </summary>
public static class Ps2CardReader
{
    /// <summary>The oldest Loadout Bay the Memory cards tab reads the PS2's cards with: the first that makes odd names on a card.</summary>
    public const string MinBayVersion = "0.12.0-dev.137";

    private const string IconSysName = "icon.sys";

    private const string CardFileExtension = ".bin";

    // How deep a save's folders are listed for its room, from the card's root (a save being level 1), as McListing reads a card.
    private const int MostLevels = 64;

    // The most folders inside one save that are listed, for its room and again for its tree: far past any save's, but an end where
    // a damaged card's folders lead back to themselves, two ways at each level (H-M4).
    private const int MostFolders = 256;

    private static readonly string[] Roots = ["mc0:/", "mc1:/"];

    // The listing of each OPL card a connection read, for that card's icons: OPL doesn't run while Loadout Bay does, so the
    // card changes only by a write of Loadout's own, which takes a connection of its own.
    private static readonly ConditionalWeakTable<LoadoutBayClient, Dictionary<string, McListing>> Listings = new();

    /// <summary>True for a Loadout Bay older than <see cref="MinBayVersion"/>.</summary>
    public static bool TooOld(BayHello hello) => BayVersions.IsOlder(hello, MinBayVersion);

    /// <summary>
    /// OPL's <c>VMC</c> folder on the hard disk: in its partition's root when the name starts with <c>+</c>
    /// (<c>hdd0:+OPL/VMC</c>), else in its <c>OPL</c> folder (<c>hdd0:__common/OPL/VMC</c>); null without the partition.
    /// </summary>
    public static string? VmcFolderOf(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return SetupReader.HardDiskOplFolder(info) is { } folder ? folder + "/VMC" : null;
    }

    /// <summary>
    /// The PS2's memory cards and OPL's cards, for the page's one read: CARD_INFO, then each slot's top folder and each save's
    /// folder listed with all names, and every save's <c>icon.sys</c> read whole, whatever its size; then OPL's <c>VMC</c>
    /// folder listed (its names, sizes and times). A slot CARD_INFO says has no PS2 card isn't listed; when CARD_INFO fails
    /// with a status, or answers in another form, <see cref="Ps2CardsRead.Slots"/> is null and each slot is told by its own
    /// listing: one that answers no card (-ENODEV) has none, one that fails otherwise can't be read, the other slot as it is.
    /// A top folder's listing that meets the card driver's "another card" (-ESTALE) is listed once more, as reading is never
    /// refused after it; a second gives <see cref="CardTexts.SwappedWhileRead"/>, as does a save's listing that meets it. A
    /// save holding a name Loadout Bay can't take still has its <c>icon.sys</c> read for its title.
    /// With <paramref name="ps2"/> (the PS2's setup) each card has its facts (<see cref="CardFacts.OfPs2Slot"/>), with each
    /// top folder's KB and, for a top folder Core's rules don't lock, the guard's Never from PATH_TREE with its reason
    /// (<see cref="CardFacts.GuardNever"/>; a Confirm isn't one, as every change on a card asks); without it, no facts.
    /// </summary>
    public static async Task<Ps2CardsRead> ReadAsync(LoadoutBayClient bay, BayConsoleInfo info, SetupSnapshot? ps2, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        ThrowIfTooOld(bay);
        var slots = await LookAsync(bay, ct).ConfigureAwait(false);
        var cards = new List<CardRead>();
        for (var slot = 0; slot < Roots.Length; slot++)
        {
            cards.Add(await ReadSlotAsync(bay, slot, slots?[slot], ps2, ct).ConfigureAwait(false));
        }

        var (opl, listed) = await OplCardsAsync(bay, info, ct).ConfigureAwait(false);
        return new Ps2CardsRead(slots, cards, opl, info.ConsoleKey) { OplListed = listed, OplWaits = await bay.WhyOplWaitsAsync(cancellationToken: ct).ConfigureAwait(false) };
    }

    /// <summary>
    /// The memory card in <paramref name="slot"/> (0 or 1) alone, as <see cref="ReadAsync"/> reads each slot (CARD_INFO, then
    /// its top folder and saves), without the PS2's setup and so without facts: a card's own read again
    /// (<see cref="RealCard.ReadAsync"/>).
    /// </summary>
    internal static async Task<CardRead> ReadCardAsync(LoadoutBayClient bay, int slot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        ThrowIfTooOld(bay);
        var slots = await LookAsync(bay, ct).ConfigureAwait(false);
        return await ReadSlotAsync(bay, slot, slots?[slot], null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A sign of each slot's card, to tell whether it changed since the last automatic backup, from CARD_INFO and the two top
    /// folders' listings only (nothing is read): a SHA-256 over the top folder's names and times, "" for a slot without a PS2
    /// card that reads, and null for one whose top folder couldn't be listed.
    /// </summary>
    public static async Task<(string? Card1, string? Card2)> SignsAsync(LoadoutBayClient bay, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ThrowIfTooOld(bay);
        var slots = await LookAsync(bay, ct).ConfigureAwait(false);
        return (await SignAsync(bay, 0, slots?[0], ct).ConfigureAwait(false), await SignAsync(bay, 1, slots?[1], ct).ConfigureAwait(false));
    }

    /// <summary>
    /// A save of the memory card in <paramref name="slot"/> (0 or 1) read for a copy: its folder listed with all names, each
    /// file read whole, the folder's mode and time from the top folder's listing. A mode a listing gives as 0 (Loadout Bay
    /// didn't give one) is a save's usual one, 0x8427 for the folder and 0x8497 for a file; a file's created time is its
    /// modified time, as a listing gives no other. A save whose name, or a name in it, Loadout Bay can't take, one with a
    /// folder inside and one Loadout Bay fails to read are its <see cref="SaveRead.Problem"/>, none of them copied in part; a
    /// row the read already found so (<see cref="CardTexts.NameUnread"/>, <see cref="CardTexts.FileNameUnread"/>) sends nothing.
    /// A file that reads less far than it lists, twice (<see cref="ReadFileAsync"/>), fails the save too, with
    /// <see cref="CardTexts.ReadShort"/>: no backup, copy or delete goes by a part of it. What did read is its
    /// <see cref="SaveRead.Part"/>, for the put-right alone.
    /// </summary>
    public static async Task<SaveRead> ReadSaveAsync(LoadoutBayClient bay, int slot, SaveRow row, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(row);
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        ThrowIfTooOld(bay);
        var root = Roots[slot];
        if (PathOf(root, row.Folder) is not { } path)
        {
            return new SaveRead(row.Folder, null, CardTexts.NameUnread);
        }

        // A save its read found holding a name Loadout Bay can't take is only listed: nothing more is asked of it.
        if (row.Problem is CardTexts.NameUnread or CardTexts.FileNameUnread)
        {
            return new SaveRead(row.Folder, null, row.Problem);
        }

        try
        {
            var inside = await bay.ListPathAsync(path, allNames: true, ct).ConfigureAwait(false);
            if (inside.Any(entry => !BayWire.IsPath(path + "/" + entry.Wire)))
            {
                return new SaveRead(row.Folder, null, CardTexts.FileNameUnread);
            }

            if (inside.Any(entry => entry.IsFolder))
            {
                return new SaveRead(row.Folder, null, CardTexts.HoldsFolder);
            }

            var own = (await bay.ListPathAsync(root, allNames: true, ct).ConfigureAwait(false)).FirstOrDefault(entry => entry.IsFolder && entry.Name == row.Folder);
            var files = new List<SaveFile>();
            var whole = true;
            foreach (var file in inside)
            {
                var data = await ReadFileAsync(bay, path + "/" + file.Wire, file.Size, ct).ConfigureAwait(false);
                whole &= data.Length >= file.Size;
                var time = file.Modified ?? BayWire.PathEpoch;
                files.Add(new SaveFile(file.Name, data, file.Mode == 0 ? SaveFileReader.UsualFileMode : file.Mode, time, time));
            }

            var folderTime = own?.Modified ?? row.Modified ?? BayWire.PathEpoch;
            var mode = own is { Mode: not 0 } ? own.Mode : SaveFileReader.UsualFolderMode;
            var save = new SaveContent(row.Folder, mode, folderTime, folderTime, files);
            return whole ? new SaveRead(row.Folder, save, null) : new SaveRead(row.Folder, null, CardTexts.ReadShort(slot)) { Part = save, PartKey = PartKeyOf(save, inside) };
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return new SaveRead(row.Folder, null, ReadProblem(ex, slot)) { Swapped = ex is BayCardSwappedException };
        }
    }

    /// <summary>
    /// OPL's card <paramref name="cardName"/> (without <c>.bin</c>) in <paramref name="vmcFolder"/> (<see cref="VmcFolderOf"/>)
    /// listed without reading it whole: its size from the folder's listing, then its superblock, FAT and folder clusters at
    /// their offsets (<see cref="BayMcSource"/>), at every call, and each save's <c>icon.sys</c> at its clusters; rows, facts
    /// and why it is only read as <see cref="CardImage.Read"/> gives them for the whole card, but no
    /// <see cref="SaveRow.ContentHash"/>, as the saves aren't read. A card that isn't there, isn't a card, or that Loadout Bay
    /// fails to read can't be read. The listing stays with the connection for the card's icons
    /// (<see cref="ReadIconAsync(LoadoutBayClient, string, string, SaveRow, int, IconCache, CancellationToken)"/>).
    /// </summary>
    public static async Task<CardRead> ReadOplCardAsync(LoadoutBayClient bay, string vmcFolder, string cardName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentException.ThrowIfNullOrEmpty(vmcFolder);
        ArgumentException.ThrowIfNullOrEmpty(cardName);
        ThrowIfTooOld(bay);
        if (PathOf(vmcFolder + "/", cardName + CardFileExtension) is not { } path)
        {
            return CardImage.CantRead(CardTexts.NameUnread, null);
        }

        McListing? card;
        try
        {
            card = await ListingAsync(bay, vmcFolder, cardName, path, ct).ConfigureAwait(false);
        }
        catch (McFormatException ex)
        {
            return CardImage.CantRead(ex.Message, null);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return CardImage.CantRead(ex.Message, null);
        }

        if (card is null)
        {
            return CardImage.CantRead(CardTexts.OplFileGone, null);
        }

        // OplHddCard writes a card under a name that FILE_RUNS takes alone.
        var read = await ListedAsync(card, ct).ConfigureAwait(false);
        return await bay.WhyOplWaitsAsync(vmcFolder, ct).ConfigureAwait(false) is { } waits ? read with { ReadOnlyReason = waits, WaitsForOpl = true }
            : BayWire.IsFileName(cardName + CardFileExtension) ? read
            : read with { ReadOnlyReason = read.ReadOnlyReason ?? CardTexts.OplNameOnlyRead };
    }

    /// <summary>The card a save of the memory card in <paramref name="slot"/> keeps its icons under in an <see cref="IconCache"/>.</summary>
    public static string IconCacheKey(int slot) =>
        slot is 0 or 1 ? Roots[slot] : throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");

    /// <summary>
    /// The card a save of OPL's card <paramref name="cardName"/> keeps its icons under in an <see cref="IconCache"/>; null for a
    /// card whose name Loadout Bay can't take.
    /// </summary>
    public static string? IconCacheKey(string vmcFolder, string cardName)
    {
        ArgumentException.ThrowIfNullOrEmpty(vmcFolder);
        ArgumentException.ThrowIfNullOrEmpty(cardName);
        return PathOf(vmcFolder + "/", cardName + CardFileExtension);
    }

    /// <summary>
    /// The list icon of a save on the memory card in <paramref name="slot"/>, drawn as a still of <paramref name="size"/>
    /// pixels (<see cref="IconRenderer"/>) and kept in <paramref name="cache"/> by the icon file's size and time
    /// (<see cref="SaveRowFile.Modified"/>) under <see cref="IconCacheKey(int)"/>, with SAVE DETAILS' still
    /// (<see cref="SaveIcons.Draw"/>), so a kept one is read no more while both are kept; null for a save without one, a name
    /// Loadout Bay can't take, an icon Loadout Bay fails to read or that isn't one.
    /// </summary>
    public static async Task<byte[]?> ReadIconAsync(LoadoutBayClient bay, int slot, SaveRow row, int size, IconCache cache, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(cache);
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        ThrowIfTooOld(bay);
        var root = Roots[slot];
        if (ListIconOf(row) is not { } icon)
        {
            return null;
        }

        if (Kept(root, row, icon, size, cache) is { } kept)
        {
            return kept;
        }

        if (PathOf(root, row.Folder) is not { } folder || PathOf(folder + "/", icon.Name) is not { } path)
        {
            return null;
        }

        try
        {
            return Drawn(await ReadFileAsync(bay, path, icon.Size, ct).ConfigureAwait(false), row, root, icon, size, cache);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The list icon of a save on OPL's card <paramref name="cardName"/>, read at its clusters through the card's listing
    /// (the one <see cref="ReadOplCardAsync"/> read on this connection, else read again), drawn and kept as the memory cards'
    /// are (<see cref="ReadIconAsync(LoadoutBayClient, int, SaveRow, int, IconCache, CancellationToken)"/>), under
    /// <see cref="IconCacheKey(string, string)"/>.
    /// </summary>
    public static async Task<byte[]?> ReadIconAsync(
        LoadoutBayClient bay, string vmcFolder, string cardName, SaveRow row, int size, IconCache cache, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentException.ThrowIfNullOrEmpty(vmcFolder);
        ArgumentException.ThrowIfNullOrEmpty(cardName);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(cache);
        ThrowIfTooOld(bay);
        if (ListIconOf(row) is not { } icon || PathOf(vmcFolder + "/", cardName + CardFileExtension) is not { } path)
        {
            return null;
        }

        if (Kept(path, row, icon, size, cache) is { } kept)
        {
            return kept;
        }

        try
        {
            var card = Remembered(bay, path) ?? await ListingAsync(bay, vmcFolder, cardName, path, ct).ConfigureAwait(false);
            return card is null ? null : Drawn(await card.ReadFileAsync(row.Folder + "/" + icon.Name, ct).ConfigureAwait(false), row, path, icon, size, cache);
        }
        catch (IOException)
        {
            return null;
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return null;
        }
    }

    private static void ThrowIfTooOld(LoadoutBayClient bay)
    {
        if (TooOld(bay.Hello))
        {
            throw new LoadoutBayException("This Loadout Bay is too old to read the PS2's memory cards. Update Loadout Bay.") { NeedsNewerBay = true };
        }
    }

    // A failure that leaves the connection unusable: lost, no answer in time, or a listing that changed under it. A reply of
    // the wrong form (an InvalidDataException) leaves it in step, as Loadout Bay's statuses do.
    internal static bool Lost(LoadoutBayException ex) => ex.Status == 0 && ex.InnerException is not InvalidDataException;

    /// <summary>True for a PS2 that can't be reached, or whose connection was lost, also inside a card's own failure; not for a Loadout Bay too old, nor for another PS2 at the address (<see cref="OtherPs2Exception"/>): both answered.</summary>
    internal static bool DidntAnswer(Exception failure) =>
        (failure as LoadoutBayException ?? failure.InnerException as LoadoutBayException) is { NeedsNewerBay: false } ex and not OtherPs2Exception && Lost(ex);

    // A read's failure as the save list says it: a read that met the card driver's "another card" as a read (the client's
    // -ESTALE text speaks of a change), any other as Loadout Bay's message.
    private static string ReadProblem(LoadoutBayException ex, int slot) => ex is BayCardSwappedException ? CardTexts.SwappedWhileRead(slot) : ex.Message;

    /// <summary>
    /// A file read as its folder lists it, at <paramref name="listed"/> bytes. A read the card's driver fails partway, on an
    /// unreadable page or a dirty contact, comes short with no error (fileXio gives what it had so far, 0 bytes when the first
    /// piece fails): the client asks again at the offset it reached, and a reply that reaches the size listed ends the file with
    /// no request more, so a small file takes one request. One that ends before the size listed, at an empty reply or at a
    /// second short reply in a row (<see cref="BayReadStoppedException"/>, the driver failing at the same place again, its
    /// bytes before that place taken), is made once more, from the file's start, and that one is given. Short again, it isn't
    /// the file, and the caller must not take it for the whole one; a file a cut write left listed past what the card reads
    /// ends so, with no error.
    /// </summary>
    internal static async Task<byte[]> ReadFileAsync(LoadoutBayClient bay, string path, long listed, CancellationToken ct)
    {
        var read = await ReadOnceAsync(bay, path, listed, ct).ConfigureAwait(false);
        return read.Length >= listed ? read : await ReadOnceAsync(bay, path, listed, ct).ConfigureAwait(false);
    }

    // One read of the file at path: to its end, or to where the client stopped it at a second short reply in a row.
    private static async Task<byte[]> ReadOnceAsync(LoadoutBayClient bay, string path, long listed, CancellationToken ct)
    {
        try
        {
            return await bay.ReadPathAsync(path, listed, null, ct).ConfigureAwait(false);
        }
        catch (BayReadStoppedException stopped)
        {
            return stopped.Part;
        }
    }

    /// <summary>
    /// A part of a save that the card reads no further, as the put-right notes it beside its bytes' own hash
    /// (<see cref="SaveBackups.MarkIncomplete(SaveContent, string)"/>): what did read and its folder as listed, each file's name,
    /// size, time and mode, so a game's save over it is never taken for it, whatever the card then gives of that.
    /// </summary>
    internal static string PartKeyOf(SaveContent part, IReadOnlyList<BayPathEntry> inside) => "part:" + part.ContentHash + ":" + ListingOf(inside);

    /// <summary>A save's folder as listed, as the note of one known to be incomplete (<see cref="SaveBackups.MarkIncomplete(SaveContent, string, string)"/>).</summary>
    internal static string ListedKeyOf(string folder, IReadOnlyList<BayPathEntry> inside) => "listed:" + folder + ":" + ListingOf(inside);

    /// <summary>
    /// A save's folder as listed, to tell it unchanged: each file's name, size, time and mode, as the SHA-256 (lower-case hex) of
    /// those in the names' order. The mode tells a game's file from a part where the PS2's clock has stopped: its card driver
    /// marks a file it closed (0x0080), which no part is.
    /// </summary>
    internal static string ListingOf(IReadOnlyList<BayPathEntry> inside) => Convert.ToHexStringLower(SHA256.HashData(Encoding.Latin1.GetBytes(string.Join(
        "\n",
        inside.OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Name}\0{entry.Size}\0{entry.Modified?.Ticks ?? 0}\0{entry.Mode}"))))));

    // A memory card's top folder, listed with all names, and once more when the listing met the card driver's "another card"
    // (-ESTALE): reading is never refused after it, so the second listing reads the card now in the slot.
    internal static async Task<IReadOnlyList<BayPathEntry>> ListTopAsync(LoadoutBayClient bay, int slot, CancellationToken ct)
    {
        try
        {
            return await bay.ListPathAsync(Roots[slot], allNames: true, ct).ConfigureAwait(false);
        }
        catch (BayCardSwappedException)
        {
            return await bay.ListPathAsync(Roots[slot], allNames: true, ct).ConfigureAwait(false);
        }
    }

    // A path to a name (its bytes, one character each) in a folder ending in '/', or null for a name no path may carry.
    internal static string? PathOf(string folder, string name)
    {
        if (name.Length == 0 || name.Any(character => character > '\u00FF'))
        {
            return null;
        }

        var path = folder + BayWire.EscapeName(name);
        return BayWire.IsPath(path) ? path : null;
    }

    // CARD_INFO's slots, or null when it fails with a status or answers in another form.
    private static async Task<IReadOnlyList<BayCardSlot>?> LookAsync(LoadoutBayClient bay, CancellationToken ct)
    {
        try
        {
            return await bay.GetCardInfoAsync(ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return null;
        }
    }

    // A slot's card: none, not formatted or a PlayStation one (a PocketStation too) by CARD_INFO, else its top folder and each
    // save as listed.
    private static async Task<CardRead> ReadSlotAsync(LoadoutBayClient bay, int slot, BayCardSlot? look, SetupSnapshot? ps2, CancellationToken ct)
    {
        switch (look?.Kind)
        {
            case BayCardKind.None:
                return Empty(CardState.NoCard);
            case BayCardKind.Ps2Unformatted:
                return Empty(CardState.NotFormatted);
            case BayCardKind.PlayStation or BayCardKind.Other:
                return Empty(CardState.PlayStation);
        }

        IReadOnlyList<BayPathEntry> top;
        try
        {
            top = await ListTopAsync(bay, slot, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return ex.Status == BayWire.StatusNoDevice ? Empty(CardState.NoCard) : new CardRead(CardState.CantRead, null, null, [], null, null, ReadProblem(ex, slot));
        }

        var rows = new List<SaveRow>();
        var topFolders = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var folder in top.Where(entry => entry.IsFolder))
        {
            // The second folder of one name is never asked for: Loadout Bay would list and read the first (CardImage.SharingName).
            var row = topFolders.ContainsKey(folder.Name)
                ? CardImage.SharingName(folder.Name, folder.Modified, CardTexts.SharesName)
                : await RowAsync(bay, slot, folder, ct).ConfigureAwait(false);
            rows.Add(row);
            topFolders.TryAdd(row.Folder, [.. row.Files.Select(file => file.Name)]);
        }

        var facts = ps2 is null ? null : await FactsAsync(bay, slot, ps2, rows, topFolders, [.. top.Where(entry => !entry.IsFolder).Select(entry => entry.Name)], ct).ConfigureAwait(false);

        // With two folders of one name the card is only read, as a card image is: Loadout Bay deletes by name, after which the name
        // gives the second, whole save, which Loadout would take for what is left of the first, and delete as a half-done change.
        return new CardRead(
            CardState.Ready,
            look is { Kind: BayCardKind.Ps2 } ? look.FreeKb : null,
            null,
            rows,
            facts,
            rows.Exists(row => row.SharesName) ? CardTexts.FilesDontAddUp
                : facts is { MultiInstall: true } && !CardRules.MultiInstallWritable ? CardTexts.MultiInstall
                : null,
            null);
    }

    private static CardRead Empty(CardState state) => new(state, null, null, [], null, null, null);

    // A top folder of a memory card as its row: never a request for a name Loadout Bay can't take; else its listing, and its
    // icon.sys read whole for its title, also in a save holding a name Loadout Bay can't take (only listed, never deleted or
    // copied: nothing more is asked of it). Its KB counts its entries and files, and a folder inside it as the card's driver
    // does (G8: listed for it, FolderRoomAsync).
    private static async Task<SaveRow> RowAsync(LoadoutBayClient bay, int slot, BayPathEntry folder, CancellationToken ct)
    {
        var path = Roots[slot] + folder.Wire;
        if (!BayWire.IsPath(path))
        {
            return new SaveRow(folder.Name, null, 0, folder.Modified, [], CardTexts.NameUnread) { CanDelete = false };
        }

        IReadOnlyList<BayPathEntry> inside;
        try
        {
            inside = await bay.ListPathAsync(path, allNames: true, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return new SaveRow(folder.Name, null, 0, folder.Modified, [], ReadProblem(ex, slot));
        }

        var files = inside.Where(entry => !entry.IsFolder).Select(entry => new SaveRowFile(entry.Name, entry.Size, entry.Modified)).ToList();
        var holdsFolder = inside.Any(entry => entry.IsFolder);
        var kb = Kb([.. inside.Select(entry => (entry.Name, entry.IsFolder ? 0L : entry.Size))]);

        // G8: the folders inside it count as the card's driver counts them, so deleting it frees what its KB says.
        var counted = new Folders();
        foreach (var inner in inside.Where(entry => entry.IsFolder))
        {
            kb = (int)Math.Min(int.MaxValue, kb + await FolderRoomAsync(bay, path + "/" + inner.Wire, 2, counted, ct).ConfigureAwait(false));
        }

        IconSys? sys = null;
        if (files.Find(file => file.Name == IconSysName) is { } icon && BayWire.IsPath(path + "/" + IconSysName))
        {
            try
            {
                sys = IconSys.Parse(await ReadFileAsync(bay, path + "/" + IconSysName, icon.Size, ct).ConfigureAwait(false));
            }
            catch (LoadoutBayException ex) when (!Lost(ex))
            {
                // An icon.sys Loadout Bay fails to read is one Loadout can't read.
            }
        }

        if (inside.Any(entry => !BayWire.IsPath(path + "/" + entry.Wire)))
        {
            return new SaveRow(folder.Name, sys, kb, folder.Modified, files, CardTexts.FileNameUnread) { HoldsFolder = holdsFolder, CanDelete = false };
        }

        // J4: a save with a folder inside keeps its tree as listed, which a whole-card backup must hold to be said to keep it.
        var tree = holdsFolder ? new List<SaveTreeEntry>() : null;
        var listed = tree is null || await TreeAsync(bay, path, string.Empty, inside, 2, tree, new Folders(), ct).ConfigureAwait(false);
        return new SaveRow(folder.Name, sys, kb, folder.Modified, files, holdsFolder ? CardTexts.HoldsFolder : null)
        {
            HoldsFolder = holdsFolder,
            Tree = listed ? tree : null,
            ListedKey = ListedKeyOf(folder.Name, inside),
        };
    }

    // The folders listed inside one save so far.
    private sealed class Folders
    {
        private int _listed;

        public bool More() => _listed++ < MostFolders;
    }

    // A save's tree below path as the card lists it (J4), each entry's path below the save; false when a part of it can't be
    // listed: a folder past MostLevels or MostFolders, a name Loadout Bay can't take, or a listing it fails.
    private static async Task<bool> TreeAsync(
        LoadoutBayClient bay, string path, string below, IReadOnlyList<BayPathEntry> inside, int level, List<SaveTreeEntry> tree, Folders folders, CancellationToken ct)
    {
        foreach (var entry in inside)
        {
            if (!entry.IsFolder)
            {
                tree.Add(new SaveTreeEntry(below + entry.Name, entry.Size));
                continue;
            }

            var inner = path + "/" + entry.Wire;
            tree.Add(new SaveTreeEntry(below + entry.Name + "/", null));
            if (level > MostLevels || !BayWire.IsPath(inner) || !folders.More())
            {
                return false;
            }

            IReadOnlyList<BayPathEntry> listed;
            try
            {
                listed = await bay.ListPathAsync(inner, allNames: true, ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (!Lost(ex))
            {
                return false;
            }

            if (!await TreeAsync(bay, inner, below + entry.Name + "/", listed, level + 1, tree, folders, ct).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    // A folder inside a save as the card's driver counts its room (CardRoom.SaveKb of the save read whole): its entries, "." and
    // ".." among them, its files' clusters and the folders in it, down to MostLevels from the card's root and MostFolders in all. Beyond that, or
    // for a name Loadout Bay can't take or a listing it fails, the folder counts as its entry alone, as before (G8).
    private static async Task<long> FolderRoomAsync(LoadoutBayClient bay, string path, int level, Folders folders, CancellationToken ct)
    {
        if (level > MostLevels || !BayWire.IsPath(path) || !folders.More())
        {
            return 0;
        }

        IReadOnlyList<BayPathEntry> inside;
        try
        {
            inside = await bay.ListPathAsync(path, allNames: true, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return 0;
        }

        var room = McListing.ClustersFor(2L + inside.Count, McLayout.EntriesPerCluster);
        foreach (var entry in inside)
        {
            room += entry.IsFolder
                ? await FolderRoomAsync(bay, path + "/" + entry.Wire, level + 1, folders, ct).ConfigureAwait(false)
                : McListing.ClustersFor(entry.Size, McLayout.ClusterBytes);
        }

        return room;
    }

    // A memory card's facts by the PS2's setup, with each top folder's KB and the guard's Never for each a request may name
    // that Core's rules don't lock.
    private static async Task<CardFacts> FactsAsync(
        LoadoutBayClient bay,
        int slot,
        SetupSnapshot ps2,
        IReadOnlyList<SaveRow> rows,
        IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders,
        IReadOnlyList<string> rootFiles,
        CancellationToken ct)
    {
        var facts = CardFacts.OfPs2Slot(slot, ps2, topFolders, rootFiles);
        var never = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows.Where(row => row.CanDelete && CardRules.Lock(facts, row.Folder).Kind == SaveLockKind.None))
        {
            try
            {
                var count = await bay.CountTreeAsync(Roots[slot] + BayWire.EscapeName(row.Folder), null, ct).ConfigureAwait(false);
                if (count.DeleteClass == BayPathClass.Never)
                {
                    never.TryAdd(row.Folder, count.Reason);
                }
            }
            catch (LoadoutBayException ex) when (!Lost(ex))
            {
                // A folder the guard can't count says nothing more; Loadout Bay still judges each change.
            }
        }

        return facts with
        {
            GuardNever = never,
            FolderKb = rows.DistinctBy(row => row.Folder).ToDictionary(row => row.Folder, row => row.Kb, StringComparer.Ordinal),
        };
    }

    // A slot's sign: "" without a PS2 card that reads, null when its top folder can't be listed.
    private static async Task<string?> SignAsync(LoadoutBayClient bay, int slot, BayCardSlot? look, CancellationToken ct)
    {
        if (look is { Kind: not BayCardKind.Ps2 })
        {
            return string.Empty;
        }

        try
        {
            return Sign(await ListTopAsync(bay, slot, ct).ConfigureAwait(false));
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return ex.Status == BayWire.StatusNoDevice ? string.Empty : null;
        }
    }

    // A SHA-256 over a top folder's names (their bytes) and times, in the names' order.
    private static string Sign(IReadOnlyList<BayPathEntry> top)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var time = new byte[9];
        foreach (var entry in top.OrderBy(entry => entry.Name, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.Latin1.GetBytes(entry.Name));
            BitConverter.TryWriteBytes(time.AsSpan(1), entry.Modified?.Ticks ?? 0);
            hash.AppendData(time);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // OPL's cards in its VMC folder: each .bin file a path can name, escaped too, such as the SLUS_207.45;_0.bin an early Loadout
    // made (only read: CardTexts.OplNameOnlyRead), without its .bin. None without OPL's partition or the
    // folder, and none, with no request, for a partition whose name no path can carry (Loadout Bay's partition finder takes
    // "OPL.", files.c): ReadOplCardAsync then says the card can't be read. With whether that is every card there is.
    internal static async Task<(IReadOnlyList<(string Name, long Size, DateTime? Modified)> Cards, bool Listed)> OplCardsAsync(LoadoutBayClient bay, BayConsoleInfo info, CancellationToken ct)
    {
        if (VmcFolderOf(info) is not { } folder || !BayWire.IsPath(folder))
        {
            return ([], false);
        }

        try
        {
            var entries = await bay.ListPathAsync(folder, allNames: true, ct).ConfigureAwait(false);
            return (
                [
                    .. entries
                        .Where(entry => !entry.IsFolder && entry.Name.Length > CardFileExtension.Length && entry.Name.EndsWith(CardFileExtension, StringComparison.Ordinal)
                            && BayWire.IsPath(folder + "/" + entry.Wire))
                        .Select(entry => (entry.Name[..^CardFileExtension.Length], (long)entry.Size, entry.Modified)),
                ],
                true);
        }
        catch (LoadoutBayException ex) when (!Lost(ex))
        {
            return ([], ex.Status == BayWire.StatusNotFound);
        }
    }

    // OPL's card's listing, read at offsets by its size in its folder's listing, and kept for the connection's icons; null
    // when the folder doesn't list it.
    private static async Task<McListing?> ListingAsync(LoadoutBayClient bay, string vmcFolder, string cardName, string path, CancellationToken ct)
    {
        var file = (await bay.ListPathAsync(vmcFolder, allNames: true, ct).ConfigureAwait(false))
            .FirstOrDefault(entry => !entry.IsFolder && entry.Name == cardName + CardFileExtension);
        if (file is null)
        {
            return null;
        }

        var card = await McListing.ReadAsync(new BayMcSource(bay, path, file.Size), ct).ConfigureAwait(false);
        var kept = Listings.GetValue(bay, _ => new Dictionary<string, McListing>(StringComparer.Ordinal));
        lock (kept)
        {
            kept[path] = card;
        }

        return card;
    }

    private static McListing? Remembered(LoadoutBayClient bay, string path)
    {
        if (!Listings.TryGetValue(bay, out var kept))
        {
            return null;
        }

        lock (kept)
        {
            return kept.GetValueOrDefault(path);
        }
    }

    // OPL's card as listed, as CardImage.Read gives the whole card: each top folder a row, the facts by its own launchers'
    // settings, and why it is only read.
    private static async Task<CardRead> ListedAsync(McListing card, CancellationToken ct)
    {
        var root = card.List(string.Empty);
        var rows = new List<SaveRow>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in root.Where(entry => entry.IsFolder))
        {
            rows.Add(names.Add(folder.Name) ? await OplRowAsync(card, folder, ct).ConfigureAwait(false) : CardImage.SharingName(folder, CardKind.OplOnHdd));
        }

        var topFolders = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            topFolders.TryAdd(row.Folder, [.. row.Files.Select(file => file.Name)]);
        }

        var rootFiles = root.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToList();
        var launcherFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in CardFacts.LauncherFilesOn(topFolders, rootFiles))
        {
            try
            {
                launcherFiles.TryAdd(file, await card.ReadFileAsync(file, ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is IOException || (ex is LoadoutBayException bayFailure && !Lost(bayFailure)))
            {
                // A launcher's settings that don't read whole say nothing.
            }
        }

        var facts = CardFacts.OfImage(CardKind.OplOnHdd, topFolders, rootFiles, launcherFiles, card.Check.MultiInstall) with
        {
            FolderKb = rows.DistinctBy(row => row.Folder).ToDictionary(row => row.Folder, row => row.Kb, StringComparer.Ordinal),
        };
        var readOnly = !card.Check.Ok ? CardTexts.FilesDontAddUp
            : facts.MultiInstall && !CardRules.MultiInstallWritable ? CardTexts.MultiInstall
            : null;
        return new CardRead(CardState.Ready, card.FreeKb, card.TotalKb, rows, facts, readOnly, card.Check.Ok ? null : card.Check.Problem);
    }

    // A top folder of OPL's card as its row, as CardImage's: its icon.sys read at its clusters, and its KB from the listing,
    // or why the save doesn't read whole.
    private static async Task<SaveRow> OplRowAsync(McListing card, McEntry folder, CancellationToken ct)
    {
        IReadOnlyList<McEntry> inside;
        try
        {
            inside = card.List(folder.Name);
        }
        catch (IOException ex)
        {
            return new SaveRow(folder.Name, null, 0, Time(folder.Modified), [], ex.Message);
        }

        var files = inside.Where(entry => !entry.IsFolder).Select(entry => new SaveRowFile(entry.Name, entry.Size, Time(entry.Modified))).ToList();
        var holdsFolder = inside.Any(entry => entry.IsFolder);
        IconSys? sys = null;
        if (files.Exists(file => file.Name == IconSysName))
        {
            try
            {
                sys = IconSys.Parse(await card.ReadFileAsync(folder.Name + "/" + IconSysName, ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is IOException || (ex is LoadoutBayException bayFailure && !Lost(bayFailure)))
            {
                // An icon.sys that doesn't read whole is one Loadout can't read.
            }
        }

        try
        {
            return new SaveRow(folder.Name, sys, Room(card, folder.Name), Time(folder.Modified), files, holdsFolder ? CardTexts.HoldsFolder : null)
            {
                HoldsFolder = holdsFolder,
            };
        }
        catch (IOException ex)
        {
            return new SaveRow(folder.Name, sys, Kb([.. files.Select(file => (file.Name, file.Size))]), Time(folder.Modified), files, ex.Message)
            {
                HoldsFolder = holdsFolder,
            };
        }
    }

    // A save's KB from the listing alone, as the card's driver counts it (CardRoom.SaveKb of the save read whole), and
    // throwing McFormatException as reading it whole would: a folder in it that doesn't read whole or holds more than a card
    // can, or a file with fewer clusters than its size needs.
    private static int Room(McListing card, string folder)
    {
        var save = card.FolderAt(folder);
        McImage.CheckSize(save.Folder!);
        return checked((int)RoomOf(card, save));
    }

    private static long RoomOf(McListing card, McItem folder)
    {
        var items = folder.Folder!.Items;
        var room = McListing.ClustersFor(2 + items.Count, McLayout.EntriesPerCluster);
        foreach (var item in items)
        {
            if (item.Folder is null)
            {
                card.ClustersOf(item);
                room += McListing.ClustersFor(item.Entry.Size, McLayout.ClusterBytes);
            }
            else
            {
                room += RoomOf(card, item);
            }
        }

        return room;
    }

    // The KB of a folder's entries as listed, for a save that doesn't read whole; a damaged card's listing may say more than
    // any card holds.
    private static int Kb(IReadOnlyList<(string Name, long Size)> files)
    {
        try
        {
            return CardRoom.SaveKb(files);
        }
        catch (OverflowException)
        {
            return int.MaxValue;
        }
    }

    private static DateTime? Time(DateTime time) => time == BayWire.PathEpoch ? null : time;

    // The save's list icon among its files, by its icon.sys.
    private static SaveRowFile? ListIconOf(SaveRow row) => SaveIcons.ListIconOf(row);

    // The still kept for an icon, only while SAVE DETAILS' is kept with it, so a still kept before SAVE DETAILS' was drawn
    // is drawn again with it.
    private static byte[]? Kept(string cardKey, SaveRow row, SaveRowFile icon, int size, IconCache cache) =>
        cache.Get(cardKey, row.Folder, icon.Size, icon.Modified, size) is { } kept
        && (size == SaveIcons.DetailsSize || cache.Get(cardKey, row.Folder, icon.Size, icon.Modified, SaveIcons.DetailsSize) is not null)
            ? kept
            : null;

    // An icon file drawn as a still and kept, with SAVE DETAILS' (SaveIcons.Draw), or null for one that isn't an icon.
    private static byte[]? Drawn(byte[] bytes, SaveRow row, string cardKey, SaveRowFile icon, int size, IconCache cache) =>
        SaveIcons.Draw(bytes, row.Sys, cardKey, row.Folder, icon.Size, icon.Modified, size, cache);
}
