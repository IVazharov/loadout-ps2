using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>What the Files tab's panes are drawn from: a PS2 with a stick, two cards and a hard disk, as the reads give it.</summary>
internal static class PanesScene
{
    public const long Mb = 1L << 20;
    public const long Gb = 1L << 30;
    public const string Asks = "The PS2's start-up menu starts this file.";
    public const string Never = "The PS2 can start from this file.";

    public static readonly Place Opl = new(PlaceKind.Partition, "+OPL");
    public static readonly Place Common = new(PlaceKind.Partition, "__common");
    public static readonly Place Media = new(PlaceKind.Partition, "+MEDIA");
    public static readonly PlaceMark Mark = PlaceMark.Of(CopyRig.Stick);
    public static readonly BayVerdict Free = new(BayPathClass.Free, string.Empty);

    public static readonly DateTime Day = new DateTime(2026, 11, 26, 9, 15, 0, DateTimeKind.Local).ToUniversalTime();

    public static FilesContext Context(SetupSnapshot? setup = null, CardFacts? card1 = null, CardFacts? card2 = null) => new(setup ?? Snapshot(), card1, card2);

    public static BayPartition Part(string name, bool changes = true, bool removes = true, bool files = true, int megabytes = 128, string reason = "") =>
        new(name, files, megabytes, 1, changes, removes, reason);

    public static BayPartitions Disk(params BayPartition[] partitions) => new(500 * Gb, 400 * Gb, 0, false, 32768, [128, 1024], 57, partitions);

    /// <summary>The disk of the sketch.</summary>
    public static BayPartitions Usual => Disk(
        Part("__mbr", false, false, files: false), Part("__net", false, false), Part("__system", false, false), Part("PP.FHDB.APPS", false, false),
        Part("+MEDIA", megabytes: 16384), Part("__common", removes: false, reason: "OPL and other programs keep settings in __common, so Loadout keeps it."),
        Part("+OPL", removes: false, reason: "OPL keeps its apps here."), Part("+DATA"));

    public static BayPlaceSpace Room(long free, long total, bool opens = true) => new(total, free, opens ? 8192 : 0, opens, 0);

    public static PlacesRead Places(BayPartitions? disk = null, bool noDisk = false) => new(
        "ps2", "key", noDisk ? null : disk ?? Usual, noDisk ? null : 412 * Gb, Slots(BayCardKind.Ps2, BayCardKind.None), true,
        new Dictionary<string, BayPlaceSpace>
        {
            ["mass0:/"] = Room(7_945_689_498, 8_053_063_680),
            ["mc0:/"] = Room(2_202_010, 0),
            ["hdd0:+OPL"] = Room(3_984_589, 128 * Mb),
            ["hdd0:__common"] = Room(120 * Mb, 128 * Mb),
            ["hdd0:+MEDIA"] = Room(12 * Gb, 16 * Gb),
            ["hdd0:+DATA"] = Room(0, 128 * Mb, opens: false),
        },
        DateTimeOffset.UnixEpoch);

    public static BayBrowseEntry File(string name, uint size = 40, BayVerdict? verdict = null, DateTime? modified = null) =>
        new(name, false, size, modified) { Wire = BayWire.EscapeName(name), Verdict = verdict ?? Free };

    public static BayBrowseEntry Dir(string name, BayVerdict? verdict = null, DateTime? modified = null) =>
        new(name, true, 0, modified) { Wire = BayWire.EscapeName(name), Verdict = verdict ?? Free };

    public static FolderRead Folder(Place place, string inner, params BayBrowseEntry[] entries) =>
        new(place, inner, new BayBrowse(entries, 0, Free, Free), place == Place.Stick ? Mark : PlaceMark.None);

    /// <summary>The same, where Loadout Bay never makes a file or a folder.</summary>
    public static FolderRead ReadOnly(this FolderRead folder, string reason, bool files = true, bool folders = true) => folder with
    {
        Browse = folder.Browse with
        {
            NewFile = files ? new(BayPathClass.Never, reason) : Free,
            NewFolder = folders ? new(BayPathClass.Never, reason) : Free,
        },
    };

    public static FolderRead LeavesOut(this FolderRead folder, int names) => folder with { Browse = folder.Browse with { LeftOut = names } };

    /// <summary>What Loadout knows of memory card 1: its top folders with their files' names.</summary>
    public static CardFacts Card1(SetupSnapshot? setup, params (string Folder, string[] Files)[] folders) => CardFacts.OfPs2Slot(
        0, setup ?? Snapshot(), folders.ToDictionary(each => each.Folder, each => (IReadOnlyList<string>)each.Files), []);

    public static FilesRecord Record(string path, string? newPath = null, FilesChange change = FilesChange.Replace, int id = 1) => new(
        id, "key", change, path, newPath, 10, null, 20, null, null, null, DateTimeOffset.UnixEpoch, path.StartsWith("mass0:", StringComparison.Ordinal) ? Mark : PlaceMark.None);

    public static FilesFind Find(string path, CardNewsKind kind = CardNewsKind.Warn, string headline = "Copying it didn't finish", string? link = null) =>
        new(Record(path), new CardNews(kind, headline, "Detail.") { Link = link is null ? null : FilesTexts.FindLink(link) }, null);
}
