using System.Text;
using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>
/// A settings file on the PS2 as PS2 Setup read it, by its path in the PATH commands' form. <see cref="Content"/> is null
/// when the file isn't there; <see cref="Error"/> says why it couldn't be read (Loadout Bay's message), and then
/// <see cref="Content"/> is null too. <see cref="HasBak"/> and <see cref="HasPart"/> say whether the backup Loadout Bay
/// keeps (<c>&lt;name&gt;.bak</c>) and the start of a write (<c>&lt;name&gt;.part</c>) are beside it, as its folder's
/// listing shows them.
/// </summary>
public sealed record SetupFile(string Path, byte[]? Content, bool HasBak, bool HasPart, string? Error)
{
    /// <summary>
    /// How Loadout Bay's guard judges writing the file (PATH_CLASS), there or not; <see cref="BayPathClass.Free"/> for a
    /// file the read didn't ask about.
    /// </summary>
    public BayPathClass Class { get; init; }

    /// <summary>The guard's reason for <see cref="Class"/>, in plain English; empty for <see cref="BayPathClass.Free"/>.</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>The file as text, read as Latin-1 byte for byte; empty without <see cref="Content"/>.</summary>
    public string Text => Content is null ? string.Empty : Encoding.Latin1.GetString(Content);
}

/// <summary>
/// The PS2's setup as one read found it (<see cref="SetupReader.ReadAsync"/>), which every tab of PS2 Setup uses: the
/// address and Loadout Bay's version it was read through, CONSOLE_INFO, the apps in OPL's <c>APPS</c>, which memory cards
/// are in (and whether each has OPL's <c>OPL</c> folder), what CARD_INFO said of each slot, whether the USB stick is in,
/// and the settings files read, by path in any case.
/// </summary>
public sealed record SetupSnapshot(
    string Host,
    string BayVersion,
    BayConsoleInfo Info,
    IReadOnlyList<PsApp> Apps,
    bool Card1,
    bool Card2,
    bool Card1HasOplFolder,
    bool Card2HasOplFolder,
    bool Stick,
    IReadOnlyDictionary<string, SetupFile> Files)
{
    /// <summary>The files by path, in any case: a copy of what the snapshot was given.</summary>
    public IReadOnlyDictionary<string, SetupFile> Files { get; init; } = new Dictionary<string, SetupFile>(Files, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The folders the read listed, by path in the PATH commands' form and in any case (<c>mc0:/</c>, <c>mass0:/</c>,
    /// <c>mc0:/OPL</c>, <c>hdd0:__sysconf/FMCB</c>), each with what is in it, or null for a folder that isn't there; a
    /// folder Loadout Bay failed to list isn't among them. Only STARTS's " · missing" tells by them whether a file a
    /// launcher starts is there (<see cref="MenuTargets.ShownThere"/>); nothing that decides a save, a refusal or a restore
    /// takes them.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BayPathEntry>?> Listings { get; init; } =
        new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The memory card slot (0 or 1) this snapshot holds as erased (<see cref="BayWays.Erasing"/>): a file a launcher's path
    /// names on that card is missing (<see cref="MenuTargets.IsThere"/>). Null for a PS2 as read.
    /// </summary>
    internal int? ErasedCard { get; init; }

    /// <summary>
    /// What CARD_INFO said is in each memory card slot, memory card 1's then memory card 2's: a card's kind (which tells a
    /// card that isn't formatted from an empty slot, as a listing can't) and a formatted card's free KB. Null from a
    /// Loadout Bay without CARD_INFO, and when the call failed with a status (one slot's look failing fails both).
    /// <see cref="Card1"/> and <see cref="Card2"/>, from the slots' listings, still say whether a card can be used.
    /// </summary>
    public IReadOnlyList<BayCardSlot>? CardSlots { get; init; }

    /// <summary>
    /// Why memory card 1 or 2 (<paramref name="slot"/> 0 or 1) that the read couldn't use can't be, as a sentence about
    /// the card goes on after its subject: "isn't formatted" for a PS2 card CARD_INFO says isn't, "isn't a PS2 memory card"
    /// for a PlayStation card or another kind, else "isn't in the PS2" (an empty slot, or CARD_INFO not read).
    /// </summary>
    internal string CardOut(int slot) => CardSlots?.ElementAtOrDefault(slot)?.Kind switch
    {
        BayCardKind.Ps2Unformatted => "isn't formatted",
        BayCardKind.PlayStation or BayCardKind.Other => "isn't a PS2 memory card",
        _ => "isn't in the PS2",
    };

    /// <summary>True when the PS2's hard disk has OPL's partition.</summary>
    public bool HasOplPartition => Info.OplPartition.Length > 0;

    /// <summary>
    /// Where OPL keeps its settings on the hard disk: the root of its partition when the name starts with <c>+</c>
    /// (<c>hdd0:+OPL</c>), else its <c>OPL</c> folder (<c>hdd0:__common/OPL</c>); null without the partition.
    /// </summary>
    public string? HardDiskOplFolder => SetupReader.HardDiskOplFolder(Info);

    /// <summary>The file at <paramref name="path"/>, in any case; for a path the read didn't look at, a file that isn't there.</summary>
    public SetupFile File(string path) =>
        Files.TryGetValue(path, out var file) ? file : new SetupFile(path, null, HasBak: false, HasPart: false, Error: null);

    /// <summary>
    /// The PS2 as it would be with these files' contents (null for a file gone), for the rules that judge a change before it
    /// is made. What else the read found of a file (its backup, its <c>.part</c>, the guard's class) stays; a file with
    /// content on a card or the stick puts that device in, and in a card's <c>OPL</c> folder, the folder too. This snapshot
    /// doesn't change.
    /// </summary>
    public SetupSnapshot With(IReadOnlyDictionary<string, byte[]?> replaced)
    {
        ArgumentNullException.ThrowIfNull(replaced);
        var files = new Dictionary<string, SetupFile>(Files, StringComparer.OrdinalIgnoreCase);
        var after = this;
        foreach (var (path, content) in replaced)
        {
            files[path] = File(path) with { Content = content, Error = null };
            if (content is not null)
            {
                after = after with
                {
                    Card1 = after.Card1 || IsIn(path, "mc0:/"),
                    Card2 = after.Card2 || IsIn(path, "mc1:/"),
                    Card1HasOplFolder = after.Card1HasOplFolder || IsIn(path, "mc0:/OPL/"),
                    Card2HasOplFolder = after.Card2HasOplFolder || IsIn(path, "mc1:/OPL/"),
                    Stick = after.Stick || IsIn(path, "mass0:/"),
                };
            }
        }

        return after with { Files = files };
    }

    private static bool IsIn(string path, string folder) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
}
