using System.Globalization;
using Loadout.Core;
using Loadout.Library;

namespace Loadout.Images;

public enum QueueItemStatus
{
    Ready,
    NeedsConversion,
    NeedsMetadataReview,
    Duplicate,
    Failed,
    Installed,
    Installing,
}

public enum InstallationState
{
    NotInstalled,
    Installed,

    /// <summary>Only an incomplete install of the disc is on the PS2, which installing it replaces.</summary>
    Incomplete,
}

public enum DuplicateMatch
{
    None,
    InLibrary,
    InQueue,
}

public enum MediaKind
{
    Unknown,
    Cd,
    CdMultiTrack,
    Dvd5,
    Dvd9,
}

public enum ScanDepth
{
    File,
    Directory,

    /// <summary>A folder with the folders in it.</summary>
    DirectoryRecursive,

    /// <summary>What a person dropped: a file, or a folder with the folders in it.</summary>
    Dropped,
}

/// <summary>
/// HDLoader disc-type byte stored in the game entry's <c>DiscType</c> field.
/// This is not the image's sector mode (2048-byte, MODE1, or MODE2).
/// DVD9 uses <see cref="Ps2Dvd"/> and keeps two layer sector counts.
/// </summary>
public static class HdlDiscTypes
{
    public const byte Ps2Cd = 0x12;

    public const byte Ps2CdDa = 0x13;

    public const byte Ps2Dvd = 0x14;
}

public sealed record ScanInput(string Path, ScanDepth Depth);

public sealed record ScanProgress(int Completed, int Total, string CurrentPath);

public sealed record DiscScanResult(
    IReadOnlyList<QueuePreviewItem> Items,
    bool Cancelled)
{
    /// <summary>Selected images left unread because <see cref="DiscScanOptions.Queued"/> names them.</summary>
    public IReadOnlyList<string> AlreadyQueued { get; init; } = [];

    /// <summary>The folders looked through that hold no file Loadout installs.</summary>
    public IReadOnlyList<string> EmptyFolders { get; init; } = [];
}

public sealed record QueuePreviewItem
{
    public required string SourceFile { get; init; }

    public string? DataFile { get; init; }

    public IReadOnlyList<string> RelatedFiles { get; init; } = Array.Empty<string>();

    public string? DiscId { get; init; }

    public string? Region { get; init; }

    public string DetectedTitle { get; init; } = string.Empty;

    /// <summary>The FILE column: the file's name, whose whole path is its tooltip.</summary>
    public string FileName => Path.GetFileName(SourceFile) is { Length: > 0 } name ? name : SourceFile;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => DetectedTitle + ", " + StatusLabel;

    public string StatusLabel => Status switch
    {
        QueueItemStatus.NeedsConversion => "Needs conversion",
        QueueItemStatus.NeedsMetadataReview or QueueItemStatus.Failed => "Can't install",
        _ => Status.ToString(),
    };

    public string InstallationLabel => InstallationStatus switch
    {
        InstallationState.Installed => "Installed",
        InstallationState.Incomplete => "Incomplete",
        _ => "Not installed",
    };

    /// <summary>The Detail of a disc with only an incomplete install on the PS2.</summary>
    public const string IncompleteDetail = "An incomplete install of it is on the PS2. Installing it replaces that copy.";

    public string DuplicateLabel => DuplicateStatus switch
    {
        DuplicateMatch.InLibrary => "In library",
        DuplicateMatch.InQueue => "In queue",
        _ => "None",
    };

    /// <summary>The table's Detail: why a file can't be installed in plain words (<see cref="Refusal"/>), <see cref="Detail"/> being the exact reason for the Logs page.</summary>
    public string FriendlyDetail => Already ?? (string.IsNullOrWhiteSpace(Detail) ? string.Empty : Refusal.Say(SourceFile, Detail));

    /// <summary>Of a duplicate, where the game is already: "Already on the PS2", "Already in the queue"; null for a row that is none.</summary>
    public string? Already { get; init; }

    public bool TitleIsFilenameFallback { get; init; }

    /// <summary>True when a person gave the title, asked for one or by Change title…: then it is also the name of the game's file on a drive for NHDDL alone, and not Redump's.</summary>
    public bool TitleIsGiven { get; init; }

    /// <summary>
    /// True when the title is only the disc ID: the title database doesn't know the disc, and neither its file's name
    /// nor its label is a name (King of Fighters XI's label is "1"). Loadout asks the user for one before installing it.
    /// </summary>
    public bool NeedsName { get; init; }

    /// <summary>The disc's volume label as the image gives it, or null.</summary>
    public string? VolumeLabel { get; init; }

    public MediaKind Media { get; init; }

    public string MediaLabel { get; init; } = "Unknown";

    public uint Layer0Sectors { get; init; }

    public uint Layer1Sectors { get; init; }

    /// <summary>The bytes the game takes on the PS2, which the install sends: its sectors, 2048 bytes each. Zero while unknown.</summary>
    public long InstallBytes => ((long)Layer0Sectors + Layer1Sectors) * 2048;

    /// <summary>The Size column, as Installed Games shows it: "1.40 GB", or a dash while the size is unknown.</summary>
    public string SizeLabel => InstalledGameRow.Size(checked(Layer0Sectors + Layer1Sectors));

    public byte HdlDiscType { get; init; }

    public int VolumeSetSize { get; init; }

    public int VolumeSequence { get; init; }

    public long? ConvertedSize { get; init; }

    public QueueItemStatus Preliminary { get; init; }

    public QueueItemStatus Status { get; init; }

    public InstallationState InstallationStatus { get; init; }

    public DuplicateMatch DuplicateStatus { get; init; }

    /// <summary>True once this queue's own install put the disc on the PS2, which makes it the copy there rather than a duplicate of it.</summary>
    public bool InstalledFromQueue { get; init; }

    /// <summary>
    /// Why this queue's install left the game without a new memory card, its Detail while it is there; null when it
    /// didn't. Gone with the game: a row that is ready again says nothing of it.
    /// </summary>
    public string? CardLeftOut { get; init; }

    /// <summary>The same of its artwork: that none was found, or why none could be had or sent; null for a game that has some, or was to have none.</summary>
    public string? ArtworkLeftOut { get; init; }

    /// <summary>True while this queue's install is sending the disc to the PS2.</summary>
    public bool Installing { get; init; }

    public string? Detail { get; init; }

    public int TrackCount { get; init; }

    /// <param name="incompleteOnPs2">True when an incomplete install of the disc is on the PS2. The row stays ready,
    /// as installing replaces that copy, and says so.</param>
    /// <param name="target">Where the games go, which a game already there says: "on the PS2", "on E:".</param>
    public QueuePreviewItem Resolve(bool inLibrary, bool inQueue, bool incompleteOnPs2 = false, string target = InstallTexts.OnThePs2)
    {
        var status = Preliminary;
        var installation = inLibrary ? InstallationState.Installed : InstallationState.NotInstalled;
        var duplicate = DuplicateMatch.None;
        var detail = Detail;
        string? already = null;
        if (Preliminary == QueueItemStatus.Ready && Installing)
        {
            status = QueueItemStatus.Installing;
        }
        else if (Preliminary == QueueItemStatus.Ready && inLibrary && InstalledFromQueue)
        {
            status = QueueItemStatus.Installed;
            detail = CardLeftOut is null ? ArtworkLeftOut ?? Detail : ArtworkLeftOut is null ? CardLeftOut : CardLeftOut + " " + Artwork.ArtworkTexts.AfterCard(CardLeftOut, ArtworkLeftOut);
        }
        else if (Preliminary == QueueItemStatus.Ready && (inLibrary || inQueue))
        {
            status = QueueItemStatus.Duplicate;
            duplicate = inLibrary ? DuplicateMatch.InLibrary : DuplicateMatch.InQueue;
            already = InstallTexts.Already(inLibrary ? target : null);
        }
        else if (Preliminary == QueueItemStatus.Ready && incompleteOnPs2)
        {
            installation = InstallationState.Incomplete;
            detail = IncompleteDetail;
        }

        return this with
        {
            Status = status,
            InstallationStatus = installation,
            DuplicateStatus = duplicate,
            Detail = detail,
            Already = already,
        };
    }

    public static string DescribeMedia(MediaKind kind, int volumeSetSize, int volumeSequence)
    {
        var name = kind switch
        {
            MediaKind.Cd => "CD",
            MediaKind.CdMultiTrack => "CD (multi-track)",
            MediaKind.Dvd5 => "DVD5",
            MediaKind.Dvd9 => "DVD9",
            _ => "Unknown",
        };

        if (volumeSetSize > 1)
        {
            return name
                + " (disc "
                + volumeSequence.ToString(CultureInfo.InvariantCulture)
                + " of "
                + volumeSetSize.ToString(CultureInfo.InvariantCulture)
                + ")";
        }

        return name;
    }
}
