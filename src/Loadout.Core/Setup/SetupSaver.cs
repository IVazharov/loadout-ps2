using System.Security.Cryptography;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Files;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Setup;

/// <summary>How a save or a restore of PS2 Setup ended (<see cref="SetupSaver.SaveAsync"/>).</summary>
public enum SaveOutcome
{
    /// <summary>Every file is written and read back as it was sent.</summary>
    Saved,

    /// <summary>A file isn't as the read found it (O14, L12): nothing was written, and <see cref="SaveResult.Reread"/> holds the files as they are now.</summary>
    ChangedOnPs2,

    /// <summary>The memory card or the USB stick a file is on isn't in the PS2 any more, or the hard disk can't be reached (O13): nothing was written to that file.</summary>
    PlaceGone,

    /// <summary>There isn't room for a file where it goes (O15); the file is as it was.</summary>
    NoRoom,

    /// <summary>
    /// Loadout Bay's guard refused a file (O16, <see cref="SaveResult.Detail"/> its reason), or the PS2 as it is now
    /// would be left with no way to start Loadout Bay (<see cref="SetupSaver.NoWayLeft"/>) or with more files than Loadout
    /// Bay's guard keeps track of (<see cref="SetupSaver.TooManyFiles"/>), then before anything is sent.
    /// </summary>
    Refused,

    /// <summary>The connection was lost after a change was sent (O17): the note of the write stays, so the next Connect checks the file.</summary>
    ConnectionLost,

    /// <summary>The copy on this PC of a file the save replaces couldn't be kept: nothing was sent to the PS2.</summary>
    CopyFailed,

    /// <summary>Any other failure, <see cref="SaveResult.Detail"/> its message.</summary>
    Failed,

    /// <summary>
    /// Another PS2 answers than the one the page read (<see cref="ListedPs2"/>), <see cref="SaveResult.Detail"/> saying so:
    /// nothing was sent to it, nor kept or noted on this PC.
    /// </summary>
    OtherPs2,

    /// <summary>
    /// Cancel stopped it while it waited for Loadout Bay's turn (<see cref="SetupSaver.SaveInTurnAsync"/>): nothing was
    /// sent to the PS2, nor kept or noted on this PC.
    /// </summary>
    Cancelled,
}

/// <summary>
/// How a save ended: its <see cref="Outcome"/>; <see cref="Detail"/>, the guard's reason or the failure's message (empty
/// for <see cref="SaveOutcome.Saved"/> and <see cref="SaveOutcome.ChangedOnPs2"/>), never a value of a file; and, for
/// <see cref="SaveOutcome.ChangedOnPs2"/>, <see cref="Reread"/>: the PS2 as it is now, its memory cards, USB stick and
/// every file the read looks at read again (<c>IPCONFIG.DAT</c> too), with CONSOLE_INFO and the apps as read (O14's new
/// read), else null.
/// </summary>
public sealed record SaveResult(SaveOutcome Outcome, string Detail, SetupSnapshot? Reread)
{
    /// <summary>
    /// The file the outcome is about: the one that changed on the PS2, whose memory card or USB stick is gone, that had no
    /// room, that the guard refused, whose copy failed, or where the save stopped; null for <see cref="SaveOutcome.Saved"/>.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// For <see cref="SaveOutcome.Failed"/>: nothing was written, as OPL uses another partition than the page read (<see cref="LoadoutBayClient.OplWas"/>). The
    /// changes are for a file of the one it left, so they stay on the page as they are until a person connects again.
    /// </summary>
    public bool OplElsewhere { get; init; }

    /// <summary>
    /// The files this save changed on the PS2 before it stopped, in the order they were written: each whose write Loadout
    /// Bay confirmed (read back or not, as sent or not), or that reads back as sent; all of them for
    /// <see cref="SaveOutcome.Saved"/>. A stop on a later file of a save of two (OPL's two files, a menu's "Save writes
    /// both") leaves the earlier one here, so the tabs say O13's, O15's and O16's "Nothing changed." only while this is
    /// empty.
    /// </summary>
    public IReadOnlyList<string> Written { get; init; } = [];

    /// <summary>
    /// The files of <see cref="Written"/> that were there when the save wrote them, so it replaced them: each is kept as
    /// Loadout Bay's backup and as a copy on this PC. A file the save made where there was none isn't one.
    /// </summary>
    public IReadOnlyList<string> Replaced { get; init; } = [];

    /// <summary>
    /// The files whose change went out and that read back neither as sent nor as they were, or couldn't be read again: what they hold isn't
    /// known, and their notes stay for the next Connect. A lost connection leaves its file here too, once its change went out.
    /// </summary>
    public IReadOnlyList<string> InDoubt { get; init; } = [];

    /// <summary>
    /// For <see cref="SaveOutcome.ConnectionLost"/>, whether Loadout Bay still answered, but the memory card or USB stick of
    /// <see cref="Path"/> didn't any more, as its file was put in place there: it was taken out, and that file may be cut short.
    /// </summary>
    public bool TakenOut { get; init; }

    /// <summary>
    /// What the save made or wrote before its files, in order: each folder it made (<c>mc0:/OPL</c>) and each of OPL's
    /// icon files it wrote (<c>mc0:/OPL/icon.sys</c>), so that a stop before a file is written still says what changed.
    /// </summary>
    public IReadOnlyList<string> Prepared { get; init; } = [];

    /// <summary>
    /// For <see cref="SaveOutcome.NoRoom"/> before anything was written, the bytes the save needs free on the memory card of
    /// <see cref="Path"/>, as the check before it counted them (<see cref="SetupSaver.CardNeedKb"/>), which O15 says; null
    /// otherwise.
    /// </summary>
    public long? RoomNeeded { get; init; }
}

/// <summary>
/// What a save writes: <see cref="Files"/>, each file's whole new bytes by its path in the PATH commands' form, written in
/// the dictionary's insertion order (a value is never null: a save never deletes); <see cref="NewCardFolder"/> true when
/// the first file goes into an <c>OPL</c> folder Loadout makes on a memory card, with OPL's icon
/// (<see cref="OplChoice.NewFolder"/>); any save or restore that writes into a memory card's <c>OPL</c> folder puts the
/// icon files it lacks into it first, whatever this says, and never writes over one there; <see cref="Restore"/> true for
/// a version brought back by Restore, which the log words so.
/// </summary>
public sealed record SaveRequest(IReadOnlyDictionary<string, byte[]?> Files, bool NewCardFolder, bool Restore)
{
    /// <summary>
    /// True for the restore that brings the PS2 back as it was before a save cut short (P12, <see cref="CutShortFind"/>),
    /// which the refuse rule never blocks.
    /// </summary>
    public bool AfterCutShort { get; init; }
}

/// <summary>
/// Saves PS2 Setup's files to the PS2, and restores older versions the same way (the design's "Edits stay on the PC until
/// Save", "Copies on this PC, and Restore" and "A save cut short"): reads each file again first and writes nothing over
/// what it didn't read, keeps a copy of each file it replaces on this PC before anything goes to the PS2, notes each
/// write so that a save cut short is found at the next Connect, writes with a yes from the user (Loadout Bay keeps the old file
/// as its backup), and reads each file back.
/// </summary>
public static class SetupSaver
{
    /// <summary>
    /// <see cref="SaveResult.Detail"/> for a save the refuse rule stops on the PS2 as it is now, which the tabs' own
    /// controls judged on the PS2 as read.
    /// </summary>
    public const string NoWayLeft = "Loadout Bay could no longer be started after this.";

    /// <summary>
    /// <see cref="SaveResult.Detail"/> for a save or a restore of a start-up menu's file that would pass the files Loadout
    /// Bay's guard keeps track of on the PS2 as it is now (<see cref="MenuTargets.GuardOver"/>), PA7's first sentence; the
    /// tabs add what to do (<see cref="MenuTexts.GuardFullAtSave"/>).
    /// </summary>
    public const string TooManyFiles = "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it.";

    /// <summary>
    /// The longest file of a start-up menu that Loadout Bay reads (setup.h's <c>SETUP_CONFIG_MAX_BYTES</c>). One longer would leave
    /// the PS2's whole start-up unread to it: every menu read only, and no partition to remove.
    /// </summary>
    public const int MaxMenuBytes = 32 * 1024;

    /// <summary>
    /// <see cref="SaveResult.Detail"/> for a save or a restore of a start-up menu's file longer than <see cref="MaxMenuBytes"/>;
    /// the tabs add what to do (<see cref="MenuTexts.TooLongAtSave"/>).
    /// </summary>
    public const string TooLong = "Loadout Bay reads a start-up menu of up to 32 KB, and this one would be longer.";

    /// <summary>
    /// <see cref="SaveResult.Detail"/> for a save or a restore of a start-up menu's file while Loadout Bay, asked again,
    /// says it couldn't read the launchers' settings (<see cref="BayConsoleInfo.ConfigUnparsed"/>, which it also says when
    /// the files its guard keeps don't fit its answer), so what the file would add can't be counted: the words the page
    /// then shows for every menu (<see cref="LauncherConfigs.CouldntReadSettings"/>), said of all the settings, and now.
    /// </summary>
    public const string CantCount = "Loadout couldn't read the settings your PS2 starts with now, so it leaves them as they are.";

    private const string IconSysName = "icon.sys";

    /// <summary>The result of a save or a restore that Cancel stopped while it waited for Loadout Bay's turn.</summary>
    public static SaveResult WaitStopped { get; } = new(SaveOutcome.Cancelled, string.Empty, null);

    /// <summary>
    /// <see cref="SaveAsync"/> in PS2 Setup's turn of Loadout Bay (<see cref="BayTurn"/>, <see cref="BayUse.Setup"/>),
    /// given back as soon as the save ends: <paramref name="waiting"/> hears the wait as
    /// <see cref="BayTurn.TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/> says, and <paramref name="stopWaiting"/>
    /// (the page's Cancel) stops only the wait, giving <see cref="WaitStopped"/>: nothing sent to the PS2, nothing kept or
    /// noted on this PC, nothing logged. Once the turn comes, <paramref name="taken"/> hears it, on the caller's context,
    /// and the save runs as <see cref="SaveAsync"/> does, with no Cancel: a save isn't stopped halfway.
    /// </summary>
    /// <exception cref="ArgumentException">As <see cref="SaveAsync"/>.</exception>
    public static async Task<SaveResult> SaveInTurnAsync(
        BayTurn turn,
        IProgress<BayUse?>? waiting,
        Action? taken,
        string host,
        SetupSnapshot read,
        SaveRequest request,
        SetupCopyStore store,
        string copiesRoot,
        Func<DateTimeOffset> now,
        OperationLog log,
        CancellationToken stopWaiting,
        int port = BayWire.Port,
        PcCopies? pcCopies = null)
    {
        ArgumentNullException.ThrowIfNull(turn);

        // The caller's context is kept: taken and the release run there, as the page's own code would.
        using var held = await turn.TakeOrNullAsync(BayUse.Setup, waiting, stopWaiting).ConfigureAwait(true);
        if (held is null)
        {
            return WaitStopped;
        }

        taken?.Invoke();
        return await SaveAsync(host, read, request, store, copiesRoot, now, log, CancellationToken.None, port, pcCopies).ConfigureAwait(true);
    }

    private const string OplIcnName = "opl.icn";

    /// <summary>
    /// Saves <paramref name="request"/>'s files through Loadout Bay at <paramref name="host"/>, in this order, on a
    /// connection of its own: asks which PS2 it is, and stops with <see cref="SaveOutcome.OtherPs2"/> on another than
    /// <paramref name="read"/>'s (<see cref="ListedPs2.CheckAsync"/>); reads each file again and compares it with <paramref name="read"/> (a file there now and
    /// not then, gone now and there then, or with other bytes gives <see cref="SaveOutcome.ChangedOnPs2"/>; a memory card
    /// or USB stick no longer in, <see cref="SaveOutcome.PlaceGone"/>); lists the memory cards' and the USB stick's roots
    /// and reads again, too, every other file the read looks at (OPL's settings files and <c>IPCONFIG.DAT</c> wherever OPL
    /// may read them, and the launchers' files CONSOLE_INFO names) on each device that is in now, one put in since the
    /// read too, so that a change made since counts without stopping the save; and judges the change by the refuse rule
    /// (<see cref="BayWays.Refuses"/>) on the PS2 as it is now, after a file on the USB stick that a rename of the Files tab cut
    /// short holds failed it (<paramref name="pcCopies"/>, <see cref="PcCopies.WhyHeldAsync"/>): those files, with CONSOLE_INFO and the apps in OPL's
    /// <c>APPS</c> as <paramref name="read"/> has them, unless it is <see cref="SaveRequest.AfterCutShort"/>; for a
    /// start-up menu's file (any file but OPL's settings, by its name, whether <paramref name="read"/> names it or not, so
    /// a file a save cut short left missing too), a save and a restore alike, asks Loadout Bay for CONSOLE_INFO again and
    /// refuses (<see cref="TooManyFiles"/>) when the values the request's files add would pass the files its guard keeps
    /// track of now (<see cref="MenuTargets.GuardOver"/>, the count of Add item…), refuses (<see cref="CantCount"/>) when
    /// it says it couldn't read the launchers' settings, so that can't be counted, or fails when it doesn't answer,
    /// nothing written in any case; for a save that puts OPL's icon on a memory card, asks CARD_INFO and stops with
    /// <see cref="SaveOutcome.NoRoom"/> (<see cref="SaveResult.RoomNeeded"/>) when the card has less room free than all the
    /// save writes there takes as Loadout Bay writes it (<see cref="CardNeedKb"/>), nothing written; keeps
    /// a copy on this PC of every file it replaces, all in one folder under <paramref name="copiesRoot"/>
    /// (<see cref="SetupCopies.SaveFolder"/>), a root that isn't a full path failing as a copy that can't be written;
    /// notes each write in <paramref name="store"/> with the size and SHA-256 about to be written (the copies and the notes
    /// with <paramref name="read"/>'s console key, <see cref="BayConsoleInfo.ConsoleKey"/>); makes each file's folder
    /// that isn't there, then writes OPL's <c>icon.sys</c> and <c>opl.icn</c> into each memory card's <c>OPL</c> folder it
    /// writes into where its listing lacks them (one it made, one another tool made, one cut short between its PATH_MKDIR
    /// and the icon; a save, a restore, the restore after a save cut short alike, as OPL does when it makes the folder),
    /// never over one there; writes each file with a yes from the user; then reads each back and clears its note. The notes are
    /// kept before the folder and the icons, so a save cut short between them is found at the next Connect as any other.
    /// The result names the files it replaced (<see cref="SaveResult.Replaced"/>) and the folders and icon files it made
    /// before them (<see cref="SaveResult.Prepared"/>). After a failure Loadout Bay answered, each
    /// note is cleared whose file reads back as it was or as sent; a lost connection keeps them.
    /// <paramref name="cancellationToken"/> stops it, with an <see cref="OperationCanceledException"/>, only until the
    /// copies are kept, while nothing has changed: a save isn't stopped halfway. One log line per file ("Saved
    /// conf_opl.cfg on memory card 1."), never a value.
    /// </summary>
    /// <exception cref="ArgumentException">The request has no file, a file with no bytes or null for one (a save never deletes), or a path Loadout Bay doesn't take; or a new card folder for a file that isn't on a memory card.</exception>
    public static async Task<SaveResult> SaveAsync(
        string host,
        SetupSnapshot read,
        SaveRequest request,
        SetupCopyStore store,
        string copiesRoot,
        Func<DateTimeOffset> now,
        OperationLog log,
        CancellationToken cancellationToken,
        int port = BayWire.Port,
        PcCopies? pcCopies = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(copiesRoot);
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(log);
        var save = new Save(host, read, request, Files(request), store, copiesRoot, now, log, pcCopies);
        LoadoutBayClient bay;
        try
        {
            bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            return save.End(SaveOutcome.Failed, ex.Message, save.First);
        }

        using (bay)
        {
            return await save.RunAsync(bay, cancellationToken).ConfigureAwait(false);
        }
    }

    // The request's files in their order, each checked.
    private static List<(string Path, byte[] Content)> Files(SaveRequest request)
    {
        if (request.Files.Count == 0)
        {
            throw new ArgumentException("A save writes at least one file.", nameof(request));
        }

        var files = new List<(string Path, byte[] Content)>();
        foreach (var (path, content) in request.Files)
        {
            if (!BayWire.IsPath(path))
            {
                throw new ArgumentException("\"" + path + "\" is no path Loadout Bay takes.", nameof(request));
            }

            if (content is null)
            {
                throw new ArgumentException("A save never deletes a file, and " + path + " has no content.", nameof(request));
            }

            if (content.Length == 0)
            {
                throw new ArgumentException("Loadout Bay does not write empty files, and " + path + " has no bytes.", nameof(request));
            }

            files.Add((path, content));
        }

        if (request.NewCardFolder && OplFiles.PlaceOf(files[0].Path) is not (OplPlace.Card1 or OplPlace.Card2))
        {
            throw new ArgumentException("A new OPL folder with OPL's icon goes only on a memory card.", nameof(request));
        }

        return files;
    }

    internal static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // A file by its name and its place, for the log: "conf_opl.cfg on memory card 1".
    internal static string Named(string path) => LauncherConfigs.FileName(path) + " " + LauncherConfigs.Place(path);

    // The folder a file is in, as Loadout Bay lists it: the stick's root (mass0:/) and a card's keep their slash.
    internal static string FolderOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return path[..slash].EndsWith(':') ? path[..(slash + 1)] : path[..slash];
    }

    internal static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    // The root of the memory card or the USB stick a file is on, which must be in the PS2; null on the hard disk.
    internal static string? DeviceRoot(string path) =>
        path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) ? "mc0:/"
        : path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) ? "mc1:/"
        : path.StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? path[..(path.IndexOf(':', StringComparison.Ordinal) + 1)] + "/"
        : null;

    internal static bool SameBytes(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

    // A file's bytes, read through Loadout Bay, once more when they end before the size it should have (listed, or sent); null
    // when it isn't there. Whole: one short again is the PS2's read error (WholeFile); else it is given as it reads, for a
    // caller that compares it with what it should be.
    internal static async Task<byte[]?> ReadOrNullAsync(LoadoutBayClient bay, string path, long size, bool whole, CancellationToken cancellationToken)
    {
        try
        {
            return await (whole ? WholeFile.ReadAsync(bay, path, size, cancellationToken) : Ps2CardReader.ReadFileAsync(bay, path, size, cancellationToken)).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return null;
        }
    }

    // A folder's listing: a folder that isn't there lists nothing (Missing); a memory card or USB stick that isn't in
    // the PS2, or a hard disk Loadout Bay can't reach, is Gone. Any other failure of Loadout Bay's throws.
    internal static async Task<Listing> ListAsync(LoadoutBayClient bay, string folder, bool deviceRoot, CancellationToken cancellationToken)
    {
        try
        {
            return new Listing(folder, await bay.ListPathAsync(folder, cancellationToken).ConfigureAwait(false), Missing: false, Gone: false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoDevice || (deviceRoot && ex.Status is BayWire.StatusNotFound or BayWire.StatusIo))
        {
            return new Listing(folder, [], Missing: true, Gone: true);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return new Listing(folder, [], Missing: true, Gone: false);
        }
    }

    /// <summary>What a folder's listing found; names match as the device matches them (the stick's in any case).</summary>
    internal sealed record Listing(string Folder, IReadOnlyList<BayPathEntry> Entries, bool Missing, bool Gone)
    {
        public bool Has(string name) => File(name) is not null;

        /// <summary>The file of that name as listed, or null for none.</summary>
        public BayPathEntry? File(string name)
        {
            var comparison = Folder.StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return Entries.FirstOrDefault(entry => !entry.IsFolder && string.Equals(entry.Name, name, comparison));
        }
    }

    /// <summary>
    /// A file a save writes on a memory card, in its folder: its new size, the size of the file it replaces (null for a new
    /// one), of that file's older <c>.bak</c>, which the commit deletes first (null for none), and of an older <c>.part</c>
    /// beside it, whose room is given back as the new one is begun (null for none).
    /// </summary>
    internal sealed record CardWrite(string Folder, long Bytes, long? OldBytes, long? OlderBakBytes, long? OldPartBytes = null);

    /// <summary>
    /// The KB a memory card must have free for <paramref name="writes"/>, in the order they are made, as Loadout Bay writes
    /// them (bay-protocol.md, "Memory cards have no rename"): the most that any moment of them takes. Each of
    /// <paramref name="foldersMade"/> takes its entry in its parent (a cluster, as <see cref="OplFiles.NewFolderBytes"/>
    /// counts it) and its first cluster, which "." and ".." take. Each file goes to its <c>.part</c> first (its clusters,
    /// and an entry in its folder, which each later <c>.part</c> there takes again, as the commit before it deleted its own);
    /// its commit then asks room for a copy of the larger of the old file and the new one and a cluster for its entry, an
    /// older <c>.bak</c>'s room given back, so a file needs about twice its room while it is committed. Replacing a file
    /// that has no <c>.bak</c> yet, the old file's copy to its <c>.bak</c> takes a new entry before Loadout Bay asks room
    /// again for the <c>.part</c>'s copy to the name (a copy of the new file and a cluster), so the commit also needs what
    /// that entry grows the folder by, unless the old file deleted gives it back. After it the file stays, the old one as
    /// its <c>.bak</c>, with a new entry for the file's name or, replacing one without a <c>.bak</c>, for the
    /// <c>.bak</c>. A folder's entries grow by <see cref="CardRoom.RootKb"/>'s rule from <paramref name="entries"/>, those
    /// its listing named (none for a folder made), whose comparer says when two folders are one: a card holds <c>A</c> and
    /// <c>a</c> apart. A cluster is 1 KB.
    /// </summary>
    internal static int CardNeedKb(int foldersMade, IReadOnlyDictionary<string, int> entries, IEnumerable<CardWrite> writes)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(writes);
        static long Kb(long bytes) => (bytes + 1023) / 1024;
        var folders = (entries as Dictionary<string, int>)?.Comparer ?? StringComparer.Ordinal;
        var count = new Dictionary<string, int>(entries, folders);
        var parts = new HashSet<string>(folders);
        long used = 2L * foldersMade;
        var need = used;
        foreach (var write in writes)
        {
            var listed = count.GetValueOrDefault(write.Folder);
            long Grow(int added)
            {
                var grown = CardRoom.RootKb(listed, added);
                listed += added;
                return grown;
            }

            used += Kb(write.Bytes) - Kb(write.OldPartBytes ?? 0) + (parts.Add(write.Folder) ? Grow(1) : 0);
            var givenBack = write.OldBytes is null ? 0 : Kb(write.OlderBakBytes ?? 0);
            var bakEntry = write.OldBytes is not null && write.OlderBakBytes is null ? CardRoom.RootKb(listed, 1) : 0;
            var copy = Math.Max(Kb(Math.Max(write.Bytes, write.OldBytes ?? 0)) + 1, Kb(write.Bytes) + 1 + bakEntry);
            need = Math.Max(need, used + copy - givenBack);
            used += Grow(write.OldBytes is null || write.OlderBakBytes is null ? 1 : 0) - givenBack;
            count[write.Folder] = listed;
        }

        return checked((int)need);
    }

    // One save as it runs.
    private sealed class Save(
        string host,
        SetupSnapshot read,
        SaveRequest request,
        List<(string Path, byte[] Content)> files,
        SetupCopyStore store,
        string copiesRoot,
        Func<DateTimeOffset> now,
        OperationLog log, PcCopies? pcCopies)
    {
        // The roots of the memory cards and the USB stick, listed as SetupReader lists them.
        private static readonly string[] DeviceRoots = ["mc0:/", "mc1:/", "mass0:/"];

        // Each file as it is now, by path, once read again.
        private readonly Dictionary<string, SetupFile> _now = new(StringComparer.OrdinalIgnoreCase);

        // The other files whose memory card or USB stick isn't in now.
        private readonly HashSet<string> _absent = new(StringComparer.OrdinalIgnoreCase);

        // The folders made and OPL's icon files written before the files, in order.
        private readonly List<string> _prepared = [];

        // The folders listed, by folder.
        private readonly Dictionary<string, Listing> _listings = new(StringComparer.OrdinalIgnoreCase);

        // The files read back as sent, each logged once; and those whose write Loadout Bay confirmed.
        private readonly HashSet<string> _written = new(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _confirmed = new(StringComparer.OrdinalIgnoreCase);

        // The files whose commit went out, until they read back as sent or as they were.
        private readonly HashSet<string> _inDoubt = new(StringComparer.OrdinalIgnoreCase);

        // The note of an older save cut short that each file's own took the place of: back once this save changed nothing of it.
        private readonly Dictionary<string, PendingWrite> _older = new(StringComparer.OrdinalIgnoreCase);

        public string First => files[0].Path;

        public async Task<SaveResult> RunAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
        {
            // 0. The PS2 the page read, and no other that has its address now.
            try
            {
                await ListedPs2.Of(read.Host, read.Info).CheckAsync(bay, host, cancellationToken).ConfigureAwait(false);
            }
            catch (OtherPs2Exception ex)
            {
                return End(SaveOutcome.OtherPs2, ex.Headline, First);
            }
            catch (LoadoutBayException ex)
            {
                return End(SaveOutcome.Failed, ex.Message, First);
            }

            // 1. The PS2 as it is now: the memory cards' and the USB stick's roots, then each file saved, never written
            // over unless it is as read.
            var at = First;
            try
            {
                foreach (var root in DeviceRoots)
                {
                    await ListingAsync(bay, root, deviceRoot: true, cancellationToken).ConfigureAwait(false);
                }

                foreach (var (path, _) in files)
                {
                    at = path;
                    if (await FileNowAsync(bay, path, cancellationToken).ConfigureAwait(false) is not { } file)
                    {
                        return End(SaveOutcome.PlaceGone, string.Empty, path);
                    }

                    _now[path] = file;
                }
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoDevice)
            {
                return End(SaveOutcome.PlaceGone, ex.Message, at);
            }
            catch (LoadoutBayException ex)
            {
                return End(SaveOutcome.Failed, ex.Message, at);
            }

            // Every other file the read looks at (SetupReader.SettingsPaths), on every device that is in now, one put in
            // since too: one changed on the TV since doesn't stop the save, it is judged as it is now. One on a card or the
            // stick that is out is as the read leaves such a file: not there. A file the read didn't have is judged by the
            // guard as the read judges it (not IPCONFIG.DAT, which Loadout only reads).
            var ipConfig = SetupReader.IpConfigFiles(read.Info).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var others = SetupReader.SettingsPaths(read.Info).Concat(read.Files.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(path => !_now.ContainsKey(path) && BayWire.IsPath(path))
                .ToList();
            try
            {
                foreach (var path in others)
                {
                    try
                    {
                        if (await FileNowAsync(bay, path, cancellationToken).ConfigureAwait(false) is not { } file)
                        {
                            _absent.Add(path);
                        }
                        else if (read.Files.ContainsKey(path) || ipConfig.Contains(path))
                        {
                            _now[path] = file;
                        }
                        else
                        {
                            var (pathClass, reason) = await bay.ClassifyPathAsync(path, cancellationToken).ConfigureAwait(false);
                            _now[path] = file with { Class = pathClass, Reason = reason };
                        }
                    }
                    catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoDevice)
                    {
                        _absent.Add(path);
                    }
                    catch (LoadoutBayException ex) when (ex.Status != 0)
                    {
                        _now[path] = read.File(path) with { Content = null, Error = ex.Message };
                    }
                }
            }
            catch (LoadoutBayException ex)
            {
                // The connection went while another file was read: the save is named, never a file it doesn't write.
                return End(SaveOutcome.Failed, ex.Message, First);
            }

            var reread = Reread();
            foreach (var (path, _) in files)
            {
                if (!SameBytes(read.File(path).Content, _now[path].Content))
                {
                    return End(SaveOutcome.ChangedOnPs2, string.Empty, path) with { Reread = reread };
                }
            }

            // 1a. OPL's partition, while it isn't known which one that is, or where OPL uses another than the page read: what is written there may be
            // where OPL no longer looks.
            foreach (var (path, _) in files)
            {
                try
                {
                    if (await bay.WhyOplWaitsAsync(path, cancellationToken).ConfigureAwait(false) is { } waits)
                    {
                        return End(SaveOutcome.Failed, waits, path) with { OplElsewhere = waits == Loadout.Files.FilesTexts.OplElsewhere };
                    }
                }
                catch (LoadoutBayException ex)
                {
                    return End(SaveOutcome.Failed, ex.Message, path);
                }
            }

            // 1b. A name on the USB stick that a rename cut short may share its clusters with: writing it would free them.
            if (pcCopies is not null)
            {
                foreach (var (path, _) in files)
                {
                    try
                    {
                        if (await pcCopies.WhyHeldAsync(bay, read.Info.ConsoleKey, path, cancellationToken).ConfigureAwait(false) is { } held)
                        {
                            return End(SaveOutcome.Failed, held, path);
                        }
                    }
                    catch (LoadoutBayException ex)
                    {
                        return End(SaveOutcome.Failed, ex.Message, path);
                    }
                }
            }

            // 2. The refuse rule, on the PS2 as it is now; a restore after a save cut short brings it back as it was.
            // The read's own word of Loadout Bay's file, its app and the OPLs may be old, as after a delete on the Files tab: they are asked for.
            if (!request.AfterCutShort)
            {
                SetupSnapshot judged;
                try
                {
                    judged = await BayFilesNow.AskAsync(bay, reread with { Listings = read.Listings }, [.. request.Files.Keys], cancellationToken).ConfigureAwait(false);
                    judged = request.Restore ? await SetupRestore.LookedAtAsync(bay, judged, request.Files.Values, cancellationToken).ConfigureAwait(false) : judged;
                }
                catch (LoadoutBayException ex)
                {
                    return End(SaveOutcome.Failed, ex.Message, First);
                }

                if (BayWays.Refuses(judged, request.Files))
                {
                    return End(SaveOutcome.Refused, NoWayLeft, First);
                }
            }

            // 3. The files Loadout Bay's guard keeps track of, on the PS2 as it is now: one more than it can keep leaves the
            // PS2's whole start-up unread to it, so a start-up menu's file is never written past them, whatever the page
            // last read (a read that failed after another menu's save, the Apps page's item in another file).
            if (await GuardOverAsync(bay, cancellationToken).ConfigureAwait(false) is { } over)
            {
                return over;
            }

            // 3b. Room on a memory card that gets OPL's icon, so a card too full for the whole save gets nothing, never
            // opl.icn without the icon.sys that names it.
            if (await RoomAsync(bay, cancellationToken).ConfigureAwait(false) is { } full)
            {
                return full;
            }

            // 4. A copy on this PC of every file replaced, all in one folder, before anything goes to the PS2. A cancel
            // counts until here, where nothing has been changed yet.
            cancellationToken.ThrowIfCancellationRequested();
            var when = now();
            var copies = new SaveCopies(store, copiesRoot, when, read.Info.ConsoleKey);
            foreach (var (path, _) in files)
            {
                if (_now[path].Content is { } old && copies.Keep(path, old) is { } failure)
                {
                    return End(SaveOutcome.CopyFailed, failure, path);
                }
            }

            // 5. The notes, so a save cut short is found at the next Connect through this address.
            at = First;
            try
            {
                foreach (var (path, content) in files)
                {
                    at = path;
                    if (store.NoteOf(host, path, read.Info.ConsoleKey) is { } older)
                    {
                        _older[path] = older;
                    }

                    store.Note(new PendingWrite(host, path, content.LongLength, Sha256(content), when) { ConsoleKey = read.Info.ConsoleKey });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ClearNotes();
                return End(SaveOutcome.CopyFailed, ex.Message, at);
            }

            // 6. The folders, OPL's icons, then the files, with a yes from the user; nothing stops them halfway.
            at = First;
            var committing = false;
            (SaveOutcome Outcome, string Detail)? stopped = null;
            try
            {
                var folders = files.Select(file => FolderOf(file.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var folder in folders.Where(folder => _listings[folder].Missing))
                {
                    await bay.MakeFolderAsync(folder, confirmed: true, CancellationToken.None).ConfigureAwait(false);
                    _prepared.Add(folder);
                }

                // A memory card's OPL folder written into gets the icon files it lacks first, as OPL gives the one it
                // makes, so the PS2's browser shows it properly: one made here, one another tool made, one cut short
                // between its PATH_MKDIR and the icon. One there is never written over. The icon goes before icon.sys,
                // which names it, so a card that fills up between them never holds an icon.sys without its icon.
                foreach (var folder in folders.Where(IsCardOplFolder))
                {
                    foreach (var (name, icon) in new[] { (OplIcnName, OplFiles.OplIcn), (IconSysName, OplFiles.IconSys) })
                    {
                        if (!_listings[folder].Has(name))
                        {
                            await bay.WritePathAsync(folder + "/" + name, icon, confirmed: true, null, null, CancellationToken.None).ConfigureAwait(false);
                            _prepared.Add(folder + "/" + name);
                        }
                    }
                }

                foreach (var (path, content) in files)
                {
                    at = path;
                    committing = false;
                    void Commits()
                    {
                        committing = true;
                        _inDoubt.Add(path);
                    }

                    await bay.WritePathAsync(path, content, confirmed: true, null, Commits, CancellationToken.None).ConfigureAwait(false);
                    _confirmed.Add(path);
                }
            }
            catch (BayGuardException ex)
            {
                stopped = (SaveOutcome.Refused, ex.Reason.Length > 0 ? ex.Reason : ex.Message);
            }
            catch (LoadoutBayException ex) when (ex.Status == 0 || (ex.Status == BayWire.StatusNoDevice && committing))
            {
                // The file may be cut short: its note stays for the next Connect.
                return End(SaveOutcome.ConnectionLost, ex.Message, at) with { TakenOut = ex.Status != 0 && DeviceRoot(at) is not null };
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoSpace)
            {
                stopped = (SaveOutcome.NoRoom, ex.Message);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoDevice)
            {
                stopped = (SaveOutcome.PlaceGone, ex.Message);
            }
            catch (LoadoutBayException ex)
            {
                stopped = (SaveOutcome.Failed, ex.Message);
            }

            if (stopped is { } failed)
            {
                // A card pulled as it was written may be another card in the slot by now: nothing is taken away there.
                if (failed.Outcome != SaveOutcome.PlaceGone)
                {
                    await UndoNewFoldersAsync(bay).ConfigureAwait(false);
                }

                await SettleAsync(bay).ConfigureAwait(false);
                return End(failed.Outcome, failed.Detail, at);
            }

            // 7. Each file read back as written.
            try
            {
                foreach (var (path, content) in files)
                {
                    at = path;
                    if (!SameBytes(await ReadOrNullAsync(bay, path, content.LongLength, whole: false, CancellationToken.None).ConfigureAwait(false), content))
                    {
                        return End(SaveOutcome.Failed, Named(path) + " doesn't read back as Loadout Bay wrote it.", path);
                    }

                    ReadBackAsSent(path);
                }
            }
            catch (LoadoutBayException ex) when (ex.Status == 0)
            {
                return End(SaveOutcome.ConnectionLost, ex.Message, at);
            }
            catch (LoadoutBayException ex)
            {
                return End(SaveOutcome.Failed, ex.Message, at);
            }

            return new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = Written(), Replaced = Replaced(), Prepared = [.. _prepared] };
        }

        // A failed save's result, with one log line for the file it is about; never a value.
        public SaveResult End(SaveOutcome outcome, string detail, string path)
        {
            var why = outcome switch
            {
                SaveOutcome.ChangedOnPs2 => "it changed on the PS2 since Loadout read it.",
                SaveOutcome.PlaceGone => Gone(path),
                SaveOutcome.ConnectionLost => "the connection was lost while it was written; Connect again checks it.",
                SaveOutcome.CopyFailed => "Loadout couldn't keep a copy of it on this PC, so nothing was sent. " + detail,
                _ => detail,
            };
            why = why.Trim();
            log.Add("Couldn't " + (request.Restore ? "restore " : "save ") + Named(path) + ": " + (why.EndsWith('.') || why.EndsWith('?') ? why : why + "."));
            return new SaveResult(outcome, detail, null)
            {
                Path = path, Written = Written(), Replaced = Replaced(), InDoubt = [.. files.Select(file => file.Path).Where(_inDoubt.Contains)], Prepared = [.. _prepared],
            };
        }

        // A save that stopped before any of its files went into a memory card's OPL folder it made takes that folder away
        // again, so a card too full for the save ends as it was. It lists the folder first and takes away only what this
        // save wrote there, one file at a time: OPL's icon files it wrote, as it wrote them, and the .part of its own files;
        // then the folder, only once it lists empty. Anything else there (another card's OPL folder in the slot by now, a
        // file of the save's own name it never finished) leaves the folder and all in it as they are. Prepared names what
        // is still there, so the result says what the card holds.
        private async Task UndoNewFoldersAsync(LoadoutBayClient bay)
        {
            var written = Written();
            foreach (var folder in _prepared.Where(IsCardOplFolder).ToList())
            {
                if (written.Exists(path => string.Equals(FolderOf(path), folder, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                try
                {
                    var listing = await ListAsync(bay, folder, deviceRoot: false, CancellationToken.None).ConfigureAwait(false);
                    if (listing.Missing || listing.Entries.Any(entry => !Own(folder, entry)))
                    {
                        continue;
                    }

                    foreach (var entry in listing.Entries)
                    {
                        var path = folder + "/" + entry.Name;
                        await bay.DeletePathAsync(path, confirmed: true, CancellationToken.None).ConfigureAwait(false);
                        _prepared.RemoveAll(made => string.Equals(made, path, StringComparison.Ordinal));
                    }

                    if ((await ListAsync(bay, folder, deviceRoot: false, CancellationToken.None).ConfigureAwait(false)) is { Missing: false, Entries.Count: 0 })
                    {
                        await bay.DeletePathAsync(folder, confirmed: true, CancellationToken.None).ConfigureAwait(false);
                        _prepared.RemoveAll(made => string.Equals(made, folder, StringComparison.Ordinal));
                    }
                }
                catch (LoadoutBayException)
                {
                    // What Loadout Bay couldn't list or take away stays, and Prepared still names it.
                }
            }
        }

        // An entry of an OPL folder this save made that is this save's own: an icon file it wrote there, the size it wrote,
        // or the .part of one of its files.
        private bool Own(string folder, BayPathEntry entry)
        {
            if (entry.IsFolder)
            {
                return false;
            }

            var path = folder + "/" + entry.Name;
            if (_prepared.Contains(path, StringComparer.Ordinal))
            {
                return entry.Size == (entry.Name == OplIcnName ? OplFiles.OplIcn : OplFiles.IconSys).Length;
            }

            return files.Exists(file => string.Equals(file.Path + ".part", path, StringComparison.Ordinal));
        }

        // The files written, in their order: each whose write Loadout Bay confirmed, or that reads back as sent.
        private List<string> Written() => [.. files.Select(file => file.Path).Where(path => _written.Contains(path) || _confirmed.Contains(path))];

        // The files written that were there when they were written, each kept as Loadout Bay's backup and a copy on this PC.
        private List<string> Replaced() => [.. Written().Where(path => _now.TryGetValue(path, out var file) && file.Content is not null)];

        // A memory card's OPL folder, where OPL keeps its settings and its icon.
        private static bool IsCardOplFolder(string folder) => folder is "mc0:/OPL" or "mc1:/OPL";

        // A file as it is now: its folder's listing and its bytes; null when its memory card or USB stick isn't in, or
        // Loadout Bay can't reach the hard disk.
        private async Task<SetupFile?> FileNowAsync(LoadoutBayClient bay, string path, CancellationToken cancellationToken)
        {
            if (DeviceRoot(path) is { } root && (await ListingAsync(bay, root, deviceRoot: true, cancellationToken).ConfigureAwait(false)).Gone)
            {
                return null;
            }

            var listing = await ListingAsync(bay, FolderOf(path), deviceRoot: false, cancellationToken).ConfigureAwait(false);
            if (listing.Gone)
            {
                return null;
            }

            var name = NameOf(path);
            var content = listing.File(name) is { } there ? await ReadOrNullAsync(bay, path, there.Size, whole: true, cancellationToken).ConfigureAwait(false) : null;
            return read.File(path) with { Content = content, HasBak = listing.Has(name + ".bak"), HasPart = listing.Has(name + ".part"), Error = null };
        }

        // A folder's listing, once per save.
        private async Task<Listing> ListingAsync(LoadoutBayClient bay, string folder, bool deviceRoot, CancellationToken cancellationToken)
        {
            if (!_listings.TryGetValue(folder, out var listing))
            {
                listing = await ListAsync(bay, folder, deviceRoot, cancellationToken).ConfigureAwait(false);
                _listings[folder] = listing;
            }

            return listing;
        }

        // Step 3b: null when the save puts none of OPL's icon files on a memory card, or when the card has room for all the
        // save writes on it, as Loadout Bay will write it (CardNeedKb, over step 6's writes in their order: the folders it
        // makes, the icon files the folders' listings lack, then the files); else the save's end, NoRoom with what it needs,
        // with nothing written. The room is CARD_INFO's, asked on this connection, so a figure of now. A Loadout Bay without
        // CARD_INFO, one whose CARD_INFO fails with a status, and a slot that holds no formatted PS2 card leave it to the
        // writes, as before; a lost connection stops the save as at step 3.
        private async Task<SaveResult?> RoomAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
        {
            var folders = files.Select(file => FolderOf(file.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            IReadOnlyList<BayCardSlot>? slots = null;
            foreach (var (slot, root) in new[] { (0, "mc0:/"), (1, "mc1:/") })
            {
                bool OnCard(string path) => path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
                var writes = new List<CardWrite>();
                foreach (var folder in folders.Where(folder => IsCardOplFolder(folder) && OnCard(folder)))
                {
                    writes.AddRange(new[] { (Name: OplIcnName, Bytes: OplFiles.OplIcn.LongLength), (Name: IconSysName, Bytes: OplFiles.IconSys.LongLength) }
                        .Where(icon => !_listings[folder].Has(icon.Name))
                        .Select(icon => new CardWrite(folder, icon.Bytes, null, null)));
                }

                if (writes.Count == 0)
                {
                    continue;
                }

                foreach (var (path, content) in files.Where(file => OnCard(file.Path)))
                {
                    var listing = _listings[FolderOf(path)];
                    var old = _now[path].Content;
                    var olderBak = old is null ? null
                        : listing.Entries.FirstOrDefault(entry => !entry.IsFolder && string.Equals(entry.Name, NameOf(path) + ".bak", StringComparison.Ordinal))?.Size;
                    writes.Add(new CardWrite(FolderOf(path), content.LongLength, old?.LongLength, olderBak));
                }

                var first = files.First(file => OnCard(file.Path)).Path;
                try
                {
                    slots ??= await bay.GetCardInfoAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex) when (ex.Status != 0 || ex.InnerException is InvalidDataException)
                {
                    return null;
                }
                catch (LoadoutBayException ex)
                {
                    return End(SaveOutcome.Failed, ex.Message, first);
                }

                if (slots.ElementAtOrDefault(slot) is not { Kind: BayCardKind.Ps2 } card)
                {
                    continue;
                }

                var made = folders.Count(folder => OnCard(folder) && _listings[folder].Missing);
                var entries = folders.Where(OnCard).ToDictionary(folder => folder, folder => _listings[folder].Entries.Count, StringComparer.OrdinalIgnoreCase);
                var need = CardNeedKb(made, entries, writes);
                if (need > card.FreeKb)
                {
                    return End(SaveOutcome.NoRoom, "There isn't room for " + (Place.Named(first) ?? first) + " on the memory card.", first) with { RoomNeeded = need * 1024L };
                }
            }

            return null;
        }

        // Step 3: null when the save writes no start-up menu's file, or when what it writes fits the length Loadout Bay reads
        // and the files its guard keeps track of; else the save's end, with nothing written. A start-up menu's file is any
        // file but OPL's settings, by its name: not only one the read names, as Loadout Bay names only the launchers' files it finds, and
        // the restore after a save cut short between its two renames writes one that isn't there. CONSOLE_INFO is asked
        // again on this connection, whose first PATH command had Loadout Bay find it afresh, and the values each such file
        // holds that it doesn't hold on the PS2 now are counted over that list as Add item… counts (MenuTargets.GuardOver):
        // the file's other values are in the list already, and a file not there adds all of its own. A Loadout Bay that
        // says it couldn't read the launchers' settings, which it also says when the files its guard keeps don't fit its
        // answer, names none of them, so nothing can be counted and the file isn't written; one that doesn't answer stops
        // the save as one that can't be reached does.
        private async Task<SaveResult?> GuardOverAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
        {
            var menus = files.Where(file => !OplFiles.IsOplsFile(file.Path)).ToList();
            if (menus.Count == 0)
            {
                return null;
            }

            if (menus.Where(file => file.Content.Length > MaxMenuBytes).Select(file => file.Path).FirstOrDefault() is { } tooLong)
            {
                return End(SaveOutcome.Refused, TooLong, tooLong);
            }

            BayConsoleInfo info;
            try
            {
                info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex)
            {
                return End(SaveOutcome.Failed, ex.Message, menus[0].Path);
            }

            if (info.ConfigUnparsed)
            {
                return End(SaveOutcome.Refused, CantCount, menus[0].Path);
            }

            var added = menus.SelectMany(file => MenuTargets.GuardValues(file.Content)
                .Except(_now[file.Path].Content is { } now ? MenuTargets.GuardValues(now) : [], StringComparer.OrdinalIgnoreCase));
            return MenuTargets.GuardOver(info, added) ? End(SaveOutcome.Refused, TooManyFiles, menus[0].Path) : null;
        }

        // The PS2 as it is now: the read's CONSOLE_INFO and apps, with the memory cards, the USB stick and every file read
        // again as they are now; a file on a card or the stick that is out isn't there, as the read leaves it. Only the
        // files' folders were listed again, so it holds no listings (SetupSnapshot.Listings). It keeps the read's CARD_INFO
        // too, so a slot still out still says why (a card that isn't formatted); one that is in now is in by its listing. And
        // what the PS2's launchers were seen to start, or a change the page allows would be refused.
        private SetupSnapshot Reread()
        {
            var all = new Dictionary<string, SetupFile>(read.Files, StringComparer.OrdinalIgnoreCase);
            foreach (var (path, file) in _now)
            {
                all[path] = file;
            }

            foreach (var path in _absent)
            {
                all.Remove(path);
            }

            bool In(string root) => !_listings[root].Gone;
            bool HasOplFolder(string root) =>
                In(root) && _listings[root].Entries.Any(entry => entry.IsFolder && string.Equals(entry.Name, "OPL", StringComparison.Ordinal));
            return new SetupSnapshot(
                read.Host, read.BayVersion, read.Info, read.Apps, In("mc0:/"), In("mc1:/"), HasOplFolder("mc0:/"), HasOplFolder("mc1:/"), In("mass0:/"), all)
            {
                CardSlots = read.CardSlots,
                ProvenLaunchers = read.ProvenLaunchers,
            };
        }

        // After a failure Loadout Bay answered: each note whose file reads back as sent (logged as written) or as it was
        // is cleared; one that can't be read stays for the next Connect.
        private async Task SettleAsync(LoadoutBayClient bay)
        {
            foreach (var (path, content) in files)
            {
                try
                {
                    var back = await ReadOrNullAsync(bay, path, content.LongLength, whole: false, CancellationToken.None).ConfigureAwait(false);
                    if (SameBytes(back, content))
                    {
                        ReadBackAsSent(path);
                    }
                    else if (SameBytes(back, _now[path].Content))
                    {
                        ClearNote(path);
                    }
                }
                catch (LoadoutBayException)
                {
                    // Left for the next Connect, which reads it again.
                }
            }
        }

        // A file read back as sent: written, its note cleared and its line logged.
        private void ReadBackAsSent(string path)
        {
            ClearNote(path, written: true);
            if (_written.Add(path))
            {
                log.Add((request.Restore ? "Restored " : "Saved ") + Named(path) + ".");
            }
        }

        private void ClearNotes()
        {
            foreach (var (path, _) in files)
            {
                ClearNote(path);
            }
        }

        // Written: every note of this PS2's file goes. Not changed: its own goes, and the one before is back.
        private void ClearNote(string path, bool written = false)
        {
            _inDoubt.Remove(path);
            try
            {
                store.Clear(host, path, written ? read.Info.ConsoleKey : null);
                if (!written && _older.TryGetValue(path, out var older))
                {
                    store.Note(older);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A note that stays is checked at the next Connect, which clears it for a file as written.
            }
        }

        // Why a file's place is gone, for the log.
        private static string Gone(string path) => OplFiles.PlaceOf(path) switch
        {
            OplPlace.Card1 => "memory card 1 isn't in the PS2.",
            OplPlace.Card2 => "memory card 2 isn't in the PS2.",
            OplPlace.Stick => "the USB stick isn't in the PS2.",
            _ => "Loadout Bay can't reach the PS2's hard disk.",
        };
    }
}

/// <summary>
/// One save's copies on this PC of the files it replaces (<see cref="SetupCopies"/>), all in one folder under its root,
/// made at the first copy: PS2 Setup's saves and restores, and the Apps page's writes of a launcher's settings
/// (settled open item 2). Each record keeps the PS2's console key (none from a Loadout Bay that gives none). A root that
/// isn't a full path, as when Windows can't name the Documents folder, fails like a copy that can't be written, so nothing
/// goes under the current folder.
/// </summary>
internal sealed class SaveCopies(SetupCopyStore store, string root, DateTimeOffset when, string? consoleKey)
{
    private string? _folder;

    /// <summary>Keeps a copy of <paramref name="content"/>, the file at <paramref name="ps2Path"/>: null when it is kept, else why not.</summary>
    public string? Keep(string ps2Path, byte[] content)
    {
        if (!Path.IsPathFullyQualified(root))
        {
            return "Windows didn't name a Documents folder for the copies.";
        }

        if (store.FolderHeld?.Invoke(root) is { } held)
        {
            return "The drive of those copies is busy: " + held + ".";
        }

        try
        {
            _folder ??= SetupCopies.SaveFolder(root, when);
            SetupCopies.Keep(store, _folder, ps2Path, content, when, consoleKey);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The disk refused or is full, a file is in the way, or the record couldn't be written: no copy, no save.
            return Why(ex, root);
        }
    }

    /// <summary>Why no copy could be kept under <paramref name="root"/>, which is in the Files backups folder, with the way out of a full drive.</summary>
    internal static string Why(Exception failure, string root)
    {
        var told = Files.PcCopyException.Of(failure, root);
        return told.DiskFull ? told.Message + " " + Files.FilesTexts.MakeRoomForCopies : told.Message;
    }
}
