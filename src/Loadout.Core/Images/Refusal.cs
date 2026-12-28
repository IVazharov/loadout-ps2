using Loadout.Core;

namespace Loadout.Images;

/// <summary>
/// Why a file can't be installed: the exact reasons, as the Logs page keeps them (<see cref="QueuePreviewItem.Detail"/>), and what the queue's
/// table says instead, for somebody who doesn't know what is in a disc image.
/// </summary>
internal static class Refusal
{
    public const string FileType = "Unsupported file type.";
    public const string Gone = "Path was not found.";
    public const string ImageGone = "Image file was not found.";
    public const string NoDiscId = "Unidentified: SYSTEM.CNF did not contain a disc ID.";
    public const string SeveralDiscIds = "Ambiguous disc ID in SYSTEM.CNF.";
    public const string CueNamesNone = "CUE sheet has no FILE entry.";
    public const string CueNamesMissing = "CUE references a missing image.";
    public const string CueFileLine = "CUE FILE line could not be parsed: ";
    public const string CueTrackLine = "CUE TRACK line could not be parsed: ";
    public const string CueMode = "CUE mode does not match the image bytes.";
    public const string ChdUnknown = "The CHD's metadata does not say it is a CD or a DVD. The file name was not used.";
    public const string ChdOther = "The CHD's metadata says it is not a PS2 CD or DVD. The file name was not used.";
    public const string Layout = "Unsupported image layout.";
    public const string Truncated = "Image is truncated or not an integral number of sectors.";
    public const string Header = "Image header could not be read.";
    public const string SyncWithoutMode = "CD sync is present but the mode byte is not MODE1 or MODE2.";
    public const string Descriptor = "ISO9660 primary volume descriptor was not found.";
    public const string BlockSize = "ISO9660 logical block size is not 2048.";
    public const string VolumeSize = "ISO9660 volume size does not fit the image.";
    public const string RootFolder = "ISO9660 root directory could not be read.";
    public const string Layer1 = "DVD9 layer 1 descriptor does not fit the image.";

    // What a person unpacks before Loadout can read what is in it.
    private static readonly string[] Archives = [".zip", ".7z", ".rar"];

    /// <summary>The table's words for <paramref name="detail"/>; what isn't one of Loadout's own reasons, as Windows' words, stays as it is.</summary>
    public static string Say(string sourceFile, string detail) => detail switch
    {
        FileType => Archives.Contains(Path.GetExtension(sourceFile), StringComparer.OrdinalIgnoreCase)
            ? "Unpack it first, then add the ISO, BIN and CUE, or CHD in it."
            : "Loadout installs ISO, BIN with CUE, and CHD files.",
        Gone or ImageGone => "This file isn't there any more.",
        NoDiscId => "This doesn't look like a PS2 game: it has no PS2 disc ID.",
        SeveralDiscIds => "Loadout can't tell which game this is.",
        CueNamesNone => "This cue file names no bin file.",
        CueNamesMissing => "The bin file this cue file names isn't there.",
        CueMode => "This cue file doesn't match its bin file.",
        ChdUnknown => "This CHD doesn't say whether it holds a CD or a DVD, so Loadout can't install it.",
        ChdOther => "This CHD holds no CD or DVD.",
        Layout or Truncated or Header or SyncWithoutMode or Descriptor or BlockSize or RootFolder =>
            "Loadout found no PS2 game in this file. It may be incomplete.",
        VolumeSize or Layer1 => "This file looks incomplete: it ends before the disc does.",
        ImageLimits.MultiTrack => "This game's disc has audio tracks, and Loadout can't install those yet.",
        ImageLimits.MultipleFiles => "This cue file names several bin files, and Loadout installs games of one.",
        ImageLimits.NotBinary => "This cue file names a file that isn't a bin file.",
        ImageLimits.BadMode => "Loadout can't read this kind of disc copy. Copy the disc again, as an ISO, or a BIN and CUE.",
        ImageLimits.DataNotAtStart => "The game doesn't begin at the start of its bin file, so Loadout can't install it.",
        _ when detail.StartsWith(CueFileLine, StringComparison.Ordinal) || detail.StartsWith(CueTrackLine, StringComparison.Ordinal) =>
            "Loadout can't read this cue file.",
        _ => UserFacingText.Describe(detail),
    };
}
