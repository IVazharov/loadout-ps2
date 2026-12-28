using System.Globalization;
using Loadout.Persistence;

namespace Loadout.Discs;

/// <summary>What is on this PC of a disc whose install failed.</summary>
public enum CopyOnPc
{
    Whole,

    /// <summary>All of it, but it doesn't match Redump, or isn't checked yet.</summary>
    Doubtful,

    /// <summary>It is copied still, and the install followed it.</summary>
    BeingMade,
}

/// <summary>Back up discs' one line over its status: how new copies are kept, and what an install from the page adds; each is changed in its menu.</summary>
public static class BackupTexts
{
    /// <summary>What the line's text and its Change say of how the copies are kept.</summary>
    public const string KeptTip = "How Loadout keeps what it copies from now on, the copy under way too. Every copy is checked against Redump first. A CHD is smaller and installs just like an ISO.";

    /// <summary>The tick's tooltip: for whom it is, and what happens.</summary>
    public const string KeepGoingTip = "For a collection: the finished disc comes out, and the next PS2 disc you put in is backed up by itself.";

    /// <summary>The tooltip of a memory card larger than Sony's.</summary>
    public const string LargeCardTip = "Some games take only 8 MB.";

    /// <summary>How new copies are kept: "DVDs as CHD, CDs as bin/cue".</summary>
    public static string Kept(bool dvdAsChd, bool cdAsChd) => "DVDs as " + (dvdAsChd ? "CHD" : "ISO") + ", CDs as " + (cdAsChd ? "CHD" : "BIN/CUE");

    /// <summary>What a screen reader calls their Change, so that the choice is heard again when its menu closes.</summary>
    public static string ChangeKept(bool dvdAsChd, bool cdAsChd) => "Change how new copies are kept: " + Kept(dvdAsChd, cdAsChd);

    /// <summary>
    /// What an install from the page adds to the game: "Artwork, 8 MB memory card, check", or that it adds nothing. With <paramref name="narrow"/>,
    /// for the smallest window, "Artwork, 8 MB card, check".
    /// </summary>
    public static string Adds(InstallOptions options, bool narrow = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        var adds = Parts(options, narrow ? " MB card" : " MB memory card");
        return adds.Length == 0 ? "The game alone" : char.ToUpperInvariant(adds[0]) + adds[1..];
    }

    /// <summary>What a screen reader calls its Change.</summary>
    public static string ChangeAdds(InstallOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return "Change what installs from this page add: " + (Parts(options, " MB memory card") is { Length: > 0 } adds ? adds : "the game alone");
    }

    /// <summary>What the line's text and its Change say of what installs add; <paramref name="install"/> is the page's button: "Install on PS2", "Install to X:".</summary>
    public static string AddsTip(string install) => "What Also install and " + install + " on this page add to each game. The Install page has its own.";

    /// <summary>The menu's line for the card, with the size chosen: "_Memory card for each game: none".</summary>
    public static string CardsItem(InstallOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return "_Memory card for each game: " + (options.MemoryCards ? options.MemoryCardSize.ToString(CultureInfo.InvariantCulture) + " MB" : "none");
    }

    /// <summary>What came after a choice of how copies are kept, for those kept the other way: where to do it later.</summary>
    public static string ConvertLater(bool toChd, bool one) => "Later: select " + (one ? "it" : "them") + ", then More ▾, Convert to " + (toChd ? "CHD." : "ISO/BIN.");

    /// <summary>Why a game installed from the page wasn't, from its result's sentence for Logs, which begins with the game's name.</summary>
    public static string WhyNot(Bay.BayQueueResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var title = result.Item.DetectedTitle;
        if (title.Length == 0 || !result.Message.StartsWith(title + " ", StringComparison.Ordinal))
        {
            return result.Message;
        }

        var rest = result.Message[(title.Length + 1)..];
        foreach (var start in new[] { "failed: ", "was skipped: ", "was not installed: ", "failed the check: " })
        {
            if (rest.StartsWith(start, StringComparison.Ordinal))
            {
                return Capital(rest[start.Length..]);
            }
        }

        return "It " + rest;
    }

    /// <summary>
    /// What stands under "TEST wasn't installed": why, that the copy on this PC is there all the same, and what to do: nobody should copy a disc
    /// again, or think it broken, as the PS2 was off.
    /// </summary>
    public static string NotInstalled(string why, Bay.BayInstallOutcome? outcome, Drives.InstallTarget target, CopyOnPc copy)
    {
        ArgumentNullException.ThrowIfNull(why);
        ArgumentNullException.ThrowIfNull(target);
        var there = copy switch
        {
            CopyOnPc.Whole => "The copy on this PC is whole",
            CopyOnPc.Doubtful => "The copy stays on this PC",
            _ => "Its copy goes on. Once done",
        };
        var next = outcome switch
        {
            // Nothing to press again helps there; the reason says what the game is.
            Bay.BayInstallOutcome.TooLargeForFileSystem or Bay.BayInstallOutcome.NotReady => copy == CopyOnPc.BeingMade ? null : ".",
            Bay.BayInstallOutcome.DoesNotFit when target.Drive is null => ": make room there, then Install on PS2.",
            _ when target.Drive is { } drive => ": Install to " + drive.Letter + " tries again.",
            _ => ": Connect, then Install on PS2.",
        };

        // "Connect" is the step here already, and said twice it would push that out of the panel's two lines.
        var reason = Capital(why.Trim());

        // It answers, so to connect again is no help: it is done with that by itself.
        if (reason.StartsWith(Bay.LoadoutBayClient.ChangesOpl, StringComparison.Ordinal))
        {
            return Bay.LoadoutBayClient.ChangesOpl + (copy == CopyOnPc.BeingMade ? " Its copy goes on. Once both are done" : " " + there + ": once that's done") + ", press Install on PS2.";
        }

        var looks = Bay.BaySearch.LooksForIt.TrimEnd('.');
        if (reason.TrimEnd('.').EndsWith(looks, StringComparison.Ordinal))
        {
            reason = reason.TrimEnd('.')[..^looks.Length].TrimEnd();
        }

        return reason + (reason.EndsWith('.') || reason.EndsWith('?') || reason.EndsWith('!') ? string.Empty : ".") + (next is null ? string.Empty : " " + there + next);
    }

    /// <summary>Why a disc isn't copied into a folder on a FAT32 drive: no room there helps, only another drive.</summary>
    public static string TooLargeForFat32(string title, string size, string folder) =>
        $"The copy of {title} is one file of {size}, and the backup folder, {folder}, is on a FAT32 drive, which holds no file of 4 GB or more. Choose a folder on another drive in Settings: Change… beside Disc copies.";

    /// <summary>
    /// What a conversion back to an ISO that its drive took no more of says: that it is full, or that a file over 4 GB doesn't go on a FAT32 one, or
    /// both where nobody knows how that drive is formatted (<paramref name="fileSystem"/> null).
    /// </summary>
    /// <param name="size"><paramref name="bytes"/> as the page says it.</param>
    public static string NotConverted(long bytes, string size, string? fileSystem) =>
        bytes <= uint.MaxValue || (fileSystem is not null && !Drives.DriveGameNames.TooLargeFor(fileSystem, bytes))
            ? "There was not enough room on its drive to convert it, so it is kept as a CHD. Convert to ISO/BIN, under More ▾, converts it once there is room."
        : fileSystem is null
            ? "There was not enough room on its drive to convert it, or that drive is FAT32, which holds no file of 4 GB or more, so it is kept as a CHD."
        : $"Its ISO would be one file of {size}, and its drive is FAT32, which holds no file of 4 GB or more, so it is kept as a CHD.";

    /// <summary>Why a copy kept as a CHD, <paramref name="name"/>, can't be an ISO again in a folder on a FAT32 drive; one of several there, null.</summary>
    public static string IsoTooLargeForFat32(string? name, string size, string folder) =>
        (name is null ? "Each of these ISOs would be one file of 4 GB or more" : $"The ISO of {name} would be one file of {size}")
        + $", and the backup folder, {folder}, is on a FAT32 drive, which holds no file of 4 GB or more. To convert {(name is null ? "them, move their" : "it, move its")}"
        + " files to a folder on another drive, then choose that folder in Settings: Change… beside Disc copies.";

    /// <summary>
    /// Why a copy over 4 GB stopped as its drive took no more of it, where nobody knows how that is formatted: a server says NTFS of a FAT32 stick too.
    /// </summary>
    public static string FullOrFat32(string folder) =>
        $"The drive of the backup folder, {folder}, is full, or it is FAT32, which holds no file of 4 GB or more. If it has room, choose a folder on another drive in Settings:"
        + " Change… beside Disc copies. If not, make room: Resume this disc goes on from there.";

    /// <summary>
    /// Why Back up again's Replace kept the earlier copy, <paramref name="name"/>, that is being compressed or converted, or that is done and
    /// <paramref name="waits"/> for an install to end, as its row in the list says.
    /// </summary>
    public static string KeptBoth(string name, bool toChd, bool waits) =>
        $"{name} is {Still(toChd, waits)}, so it was not replaced and both are kept. Delete it once that is done.";

    /// <summary>What the earlier copy still does then, after "is".</summary>
    public static string Still(bool toChd, bool waits) =>
        (waits, toChd) switch
        {
            (true, true) => "compressed and waits for an install to end",
            (true, false) => "converted and waits for an install to end",
            (false, true) => "still being compressed",
            _ => "still being converted",
        };

    /// <summary>What closing Loadout says of a copy that is compressed or converted already, while an install still reads what it was made from.</summary>
    /// <param name="old">What that is: "ISO", "BIN and CUE", "CHD".</param>
    /// <param name="goesOn">Whether Loadout goes on with it by itself when it next starts.</param>
    public static string ClosingKeeps(string old, bool goesOn) => $"Closing keeps its {old} too until {(goesOn ? "next time" : "you convert it again")}.";

    /// <summary>What a copy that doesn't match may be, and how to find out.</summary>
    public const string NoMatch = "Another printing of the game, or a read error the drive didn't notice. Back up again: two equal copies mean another printing.";

    /// <summary>
    /// The news of copies that waited for Redump's list and don't match it: "Shrek 2 [SLUS-20745] doesn't match Redump", "3 copies don't match Redump".
    /// </summary>
    public static string DontMatch(IReadOnlyList<string> copies)
    {
        ArgumentNullException.ThrowIfNull(copies);
        return copies.Count == 1 ? copies[0] + " doesn't match Redump" : string.Create(CultureInfo.InvariantCulture, $"{copies.Count} copies don't match Redump");
    }

    /// <summary>What stands under it: that this is known only now, which copies they are, and <see cref="NoMatch"/>, with their discs in no drive yet.</summary>
    public static string FoundLater(int copies) => "Checked now that Loadout has the list"
        + (copies == 1 ? ". Another printing of the game, or a read error the drive didn't notice: put the disc in, then Back up again."
            : "; Result says which. Other printings, or read errors the drive didn't notice: put each disc in, then Back up again.")
        + " Two equal copies mean another printing.";

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];

    /// <summary>What the compressing after a backup adds to that backup's news: "Kept as a CHD, 40% smaller."</summary>
    /// <param name="chd">The chd's bytes, and <paramref name="image"/> the image's; 0 for one made already.</param>
    /// <param name="removed">How what it was made from went, as the report has it: said only where that is still there.</param>
    public static string KeptAsChd(long chd, long image, string removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        var smaller = image <= 0 ? 0 : Math.Min(99, (int)Math.Round(100 - (100.0 * chd / image)));
        return "Kept as a CHD"
            + (smaller < 1 ? string.Empty : ", " + smaller.ToString(CultureInfo.InvariantCulture) + "% smaller")
            + (removed.StartsWith(", but ", StringComparison.Ordinal) ? removed : ".");
    }

    private static string Parts(InstallOptions options, string card) => string.Join(", ", new[]
    {
        options.SendArtwork ? "artwork" : "",
        options.MemoryCards ? options.MemoryCardSize.ToString(CultureInfo.InvariantCulture) + card : "",
        options.Check ? "check" : "",
    }.Where(part => part.Length > 0));
}
