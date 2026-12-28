using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>What happens to the files that are on the PS2 already (<see cref="CopyToPs2Plan.Answers"/>).</summary>
public enum OnPs2Already
{
    /// <summary>The PS2 keeps each old one as <c>.bak</c>, and this PC a copy, made before the first byte of the new one is sent; none of
    /// one too big for that (<see cref="Ps2Entry.OldTooBig"/>), which the question names.</summary>
    ReplaceWithCopy,

    /// <summary>The PS2 keeps each old one as <c>.bak</c>, and this PC nothing.</summary>
    ReplaceOnly,

    /// <summary>They aren't copied.</summary>
    Skip,
}

/// <summary>
/// A file or folder a copy to the PS2 makes: <paramref name="Source"/> is what it is on this PC, and <paramref name="Inner"/> its
/// path in the place, in the wire form (<see cref="Place.PathOf"/>), its last name one Loadout Bay makes.
/// </summary>
public sealed record Ps2Entry(PcItem Source, string Inner)
{
    /// <summary>The file it replaces, as its folder lists it; null for a new one.</summary>
    public BayBrowseEntry? Replaces { get; init; }

    /// <summary>The size of that file's older <c>.bak</c>, which goes with the replace; null for none.</summary>
    public long? OlderBak { get; init; }

    /// <summary>The size of an older <c>.part</c> beside it, whoever's, whose room the file takes; null for none.</summary>
    public long? OldPart { get; init; }

    /// <summary>
    /// That older <c>.bak</c>, as its folder lists it, where it may be a memory card's or a save's (<see cref="SavesRule.MayBeSaves"/>): this PC
    /// gets a copy of it first, whatever the answer. Null for any other.
    /// </summary>
    public BayBrowseEntry? OlderSave { get; init; }

    /// <summary>True when the file it replaces is listed as 4 GiB or more, which can't be read: this PC never gets a copy of that one.</summary>
    public bool OldTooBig => Replaces?.Size == uint.MaxValue;

    /// <summary>
    /// Another program's or a person's own <c>.part</c> beside it, as its folder lists it, which goes as the file is written: this PC
    /// gets a copy of it first, whatever the answer. Null for none, and for one Loadout left itself, by its open record.
    /// </summary>
    public BayBrowseEntry? AnothersPart { get; init; }

    /// <summary>True when a <c>.part</c> beside it is Loadout's own unfinished copy, by its open record: it goes without a copy, also one that comes later.</summary>
    public bool PartIsOurs { get; init; }

    /// <summary>True when the question's yes is for this one: it goes with the confirmed flag, and no other does.</summary>
    public bool Confirmed { get; init; }

    /// <summary>
    /// For a settings file the PS2's start-up is read from, the bytes it was judged with (<see cref="BayWays"/>):
    /// these are sent, not what the file holds by then. Null for any other file.
    /// </summary>
    public byte[]? Judged { get; init; }

    /// <summary>The bytes sent.</summary>
    public long Size => Judged?.Length ?? Source.Size;
}

/// <summary>
/// What a copy to the PS2 would send, or why it sends nothing (<see cref="Refusal"/>, the news as it stands). With a
/// <see cref="Question"/> it needs a yes first, and one without a Confirm button is a message: nothing can be copied. Without
/// either it starts at once. <see cref="Folders"/> are made first, in order, then <see cref="Files"/> are sent, in order.
/// </summary>
public sealed record CopyToPs2Plan(FolderRead Into, PcItems Items, IReadOnlyList<Ps2Entry> Folders, IReadOnlyList<Ps2Entry> Files)
{
    public FilesResult? Refusal { get; init; }

    public FileQuestion? Question { get; init; }

    /// <summary>What each option of the question's picker does, in its order (<see cref="FileAnswer.Option"/>).</summary>
    public IReadOnlyList<OnPs2Already> Answers { get; init; } = [OnPs2Already.ReplaceWithCopy];

    /// <summary>
    /// Every folder the copy writes into that is on the PS2 already, as the question was made by it, <see cref="Into"/> the
    /// first: a name there now that isn't in its listing here is one the question didn't know.
    /// </summary>
    public IReadOnlyList<FolderRead> Listed { get; init; } = [Into];

    /// <summary>
    /// The PS2's setup as the page read it, by which the settings files are judged once more as they are sent, and which PS2
    /// that was; null only for a plan that sends nothing.
    /// </summary>
    internal SetupSnapshot? Setup { get; init; }

    /// <summary>True for a Restore of what was deleted: its news say so.</summary>
    public bool Restores { get; init; }

    /// <summary>The deleted items a Restore puts back, whose deletes it answers once all of it arrived; null for any other.</summary>
    internal FilesRestore? PutsBack { get; init; }

    /// <summary>
    /// True for Put it back after a delete that was cut short: a file that is there with its copy's size is one the delete hadn't come to,
    /// and stays unless the question's answer replaces it. One of another size counts as missing: it is replaced, whatever the answer.
    /// </summary>
    internal bool AfterCut { get; init; }

    /// <summary>For a Restore of one file's previous version, which one it is, as a sentence; null for any other.</summary>
    internal string? Version { get; init; }

    /// <summary>For a previous version that is the PS2's <c>.bak</c>, this PC's copy of it, which the PS2 loses with the replace; null for none.</summary>
    internal PcCopyTarget? KeptFirst { get; init; }

    /// <summary>What isn't copied, by its path from what was added, with why.</summary>
    internal IReadOnlyList<(string Shown, string Reason)> LeftOut { get; init; } = [];

    /// <summary>The copies a Restore sends; null for one a person's own files are in.</summary>
    internal IReadOnlyList<FileCopy>? Restored => Items.Kept is not { } kept ? null
        : [.. kept.Where(copy => Files.Any(file => file.Source.Path.Equals(copy.File, StringComparison.Ordinal)))];

    internal TransferWay Way => Into.Place.Kind switch
    {
        PlaceKind.Stick => TransferWay.ToStick,
        PlaceKind.Partition => TransferWay.ToHardDisk,
        _ => TransferWay.ToCard,
    };

    /// <summary>What an answer does with the files that are there already; null is for a plan without a question.</summary>
    public OnPs2Already Choice(FileAnswer? answer) => Answers[answer?.Option ?? 0];

    /// <summary>The files that are there already, of which a choice says what happens to them.</summary>
    internal IEnumerable<Ps2Entry> There => Files.Where(IsThere);

    /// <summary>The files a choice sends, in order.</summary>
    public IEnumerable<Ps2Entry> Sent(OnPs2Already choice) => Files.Where(file => choice != OnPs2Already.Skip || !IsThere(file));

    /// <summary>The files whose old ones a choice copies to this PC first.</summary>
    public IEnumerable<Ps2Entry> OldFirst(OnPs2Already choice) =>
        Sent(choice).Where(file => file.Replaces is not null && !file.OldTooBig && (choice != OnPs2Already.ReplaceOnly || !IsThere(file)));

    private bool IsThere(Ps2Entry file) => file.Replaces is { } old && !(AfterCut && old.Size != file.Source.Size);
}

/// <summary>Add from this PC: files and folders of this PC, into a folder on the PS2.</summary>
public static class CopyToPs2
{
    /// <summary>
    /// The most a launcher's or OPL's settings file may hold, which are a few KB: Loadout Bay reads no more of a launcher's (<c>SETUP_CONFIG_MAX_BYTES</c>),
    /// and with a bigger one there, every start-up menu can only be read.
    /// </summary>
    internal const int SettingsMax = 32 * 1024;

    // One that Put it back or Restore… brings back was on the PS2 before, where its launcher reads it though Loadout Bay doesn't.
    private const int SettingsBackMax = 1 << 20;

    /// <summary>
    /// Looks at what a copy of <paramref name="items"/> into <paramref name="into"/> would do, changing nothing on this PC or the
    /// PS2: each gets the name it has there, every folder that is there already is listed, Loadout Bay judges every file and new
    /// folder, and the room is looked at. A folder that is there takes what is in the one copied; a file that is there is
    /// replaced once asked; a file never goes in place of a folder, or the other way round. What can't be copied is left out by
    /// name, with its reason. It asks once, whatever the mix: when files are there already, a <c>.part</c> there goes for one
    /// that is sent and isn't in <paramref name="unfinished"/>, a name changes, something is left out or asks first, the place is a
    /// memory card, or a copy to the USB stick takes <see cref="FilesLimits.AskFrom"/> or longer. A cancel, a failed read and too little room are refusals. The connection isn't needed after it.
    /// <paramref name="freeBytes"/> gives a folder's free room on this PC, null where that isn't known; without it, Windows does.
    /// With <paramref name="afterCut"/> it puts back what a delete cut short took (<see cref="CopyToPs2Plan.AfterCut"/>).
    /// <paramref name="unfinished"/> are the unfinished copies of Loadout's own there (<see cref="PcCopies.Unfinished"/>). Any other
    /// <c>.part</c> is copied to this PC before it goes (<see cref="Ps2Entry.AnothersPart"/>), and so is the older <c>.bak</c> of what may be a
    /// memory card or a save (<see cref="Ps2Entry.OlderSave"/>), which is never replaced without a copy itself either.
    /// </summary>
    public static async Task<CopyToPs2Plan> PlanAsync(
        LoadoutBayClient bay, FolderRead into, PcItems items, FilesContext context, PcCopies copies, TransferTime time, FilesLimits limits,
        IProgress<CardNews>? progress, CancellationToken cancellationToken, Func<string, long?>? freeBytes = null,
        UnfinishedParts? unfinished = null, bool afterCut = false)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(limits);
        var look = new Look(bay, into, items, context, unfinished ?? UnfinishedParts.None, progress, cancellationToken);
        CopyToPs2Plan Refused(CardNews news, bool readAgain) =>
            new(into, items, [], []) { Refusal = new FilesResult(news) { ReadAgain = readAgain } };

        try
        {
            await look.RunAsync().ConfigureAwait(false);
            var plan = new CopyToPs2Plan(into, items, look.Folders(), look.Files()) { Listed = look.Listed, Setup = look.Setup, LeftOut = look.LeftOut, AfterCut = afterCut };
            if (plan.Folders.Count == 0 && plan.Files.Count == 0)
            {
                return look.LeftOut.Count == 0 ? plan : plan with { Question = FilesTexts.NothingToCopy(look.LeftOut) };
            }

            var space = await bay.GetPlaceSpaceAsync(into.Place.Root, cancellationToken).ConfigureAwait(false);
            return into.Place.Kind == PlaceKind.Stick && new PlaceMark(space.Serial, space.Total) != into.Mark
                ? throw PlaceWatch.AnotherStick()
                : new Asking(plan, look, space, context, copies, time, limits, freeBytes ?? CopyToPc.FreeBytes).Asked();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(FilesTexts.StoppedBefore, readAgain: false);
        }
        catch (WayNotSeenException ex)
        {
            return Refused(FilesTexts.NotConnected(ex.Message), readAgain: false);
        }
        catch (LoadoutBayException ex)
        {
            return Refused(FilesTexts.NotPlanned(into.Place, CopyToPcEnd.StopOf(ex), look.At, ex.Message), readAgain: true);
        }
    }

    // A file or folder added, and what became of it.
    private sealed class Node(PcItem source, Node? above)
    {
        public PcItem Source { get; } = source;

        /// <summary>The folder it goes in, null for one added itself.</summary>
        public Node? Above { get; } = above;

        public List<Node> Inside { get; } = [];

        /// <summary>Its name on the PS2, and its path in the place, in the wire form.</summary>
        public string Name { get; set; } = string.Empty;

        public string Inner { get; set; } = string.Empty;

        /// <summary>What the PS2 has under that name; null for nothing.</summary>
        public BayBrowseEntry? There { get; set; }

        /// <summary>What the folder holds on the PS2, by name; none for a file or a new folder.</summary>
        public Dictionary<string, BayBrowseEntry> Holds { get; set; } = [];

        /// <summary>How many more it holds there whose names a listing leaves out.</summary>
        public int HoldsLeftOut { get; set; }

        public BayVerdict Verdict { get; set; }

        public long? OlderBak { get; set; }

        public long? OldPart { get; set; }

        public BayBrowseEntry? AnothersPart { get; set; }

        public BayBrowseEntry? OlderSave { get; set; }

        /// <summary>Whether a <c>.part</c> beside it is what a cut copy of Loadout's left.</summary>
        public bool PartIsOurs { get; set; }

        public byte[]? Judged { get; set; }

        /// <summary>
        /// The PS2's files that go when it is sent, by name, each with why and whether this PC gets a copy first: an older
        /// <c>.part</c>, and the <c>.bak</c> of a replace.
        /// </summary>
        public List<(string Name, string Reason, bool Kept)> Deletes { get; } = [];

        /// <summary>Why it isn't copied; null for one that is, unless a folder above it isn't (<see cref="Goes"/>).</summary>
        public string? Reason { get; set; }

        public bool Goes { get; set; } = true;

        public bool IsNewFolder => Source.IsFolder && There is null;

        /// <summary>Its path from what was added, as this PC has it: <c>CFG\a.cfg</c>.</summary>
        public string Shown => Above is null ? Source.Name : Above.Shown + "\\" + Source.Name;

        /// <summary>What was added that it is, or is in, by its name on the PS2.</summary>
        public string Top => Above?.Top ?? BayWire.NameText(There?.Name ?? Name);

        public void LeaveOut(string reason)
        {
            Reason = reason;
            Goes = false;
        }
    }

    // Names every item, finds what is there, and settles what can't be copied.
    private sealed class Look
    {
        private readonly LoadoutBayClient _bay;
        private readonly FolderRead _into;
        private readonly PcItems _items;
        private readonly FilesContext _context;
        private readonly UnfinishedParts _unfinished;
        private readonly IProgress<CardNews>? _progress;
        private readonly CancellationToken _cancellationToken;
        private readonly IEqualityComparer<string> _same;

        // Each item, a folder always before what is in it.
        private readonly List<Node> _nodes = [];
        private readonly Dictionary<Ps2Entry, Node> _of = new(ReferenceEqualityComparer.Instance);

        // The settings files, in the order they were judged and are sent.
        private readonly List<Node> _settings = [];
        private int _files;

        // The folders there that have an icon.sys, once every folder that is written into is listed.
        private IReadOnlySet<string> _saveFolders = new HashSet<string>();

        public Look(
            LoadoutBayClient bay, FolderRead into, PcItems items, FilesContext context, UnfinishedParts unfinished, IProgress<CardNews>? progress,
            CancellationToken cancellationToken)
        {
            _unfinished = unfinished;
            (_bay, _into, _items, _context, _progress, _cancellationToken) = (bay, into, items, context, progress, cancellationToken);
            _same = FileNames.Same(into.Place);
            At = FilesTexts.FolderName(into.Place, into.Inner);
            Listed = [into];
            Setup = context.Setup;
            foreach (var item in items.Items)
            {
                var node = new Node(item, item.Parent < 0 ? null : _nodes[item.Parent]);
                node.Above?.Inside.Add(node);
                _nodes.Add(node);
            }
        }

        /// <summary>The folder it read last, as a person reads its name.</summary>
        public string At { get; private set; }

        public List<FolderRead> Listed { get; }

        /// <summary>The page's read of the setup, once a settings file is judged with Loadout Bay's own files as they are now.</summary>
        public SetupSnapshot Setup { get; private set; }

        /// <summary>What isn't copied, by its path from what was added, with why.</summary>
        public List<(string Shown, string Reason)> LeftOut { get; } = [];

        /// <summary>The names of what was added itself, as this PC has them.</summary>
        public IReadOnlyList<string> Added =>
            [.. _nodes.Where(node => node.Above is null).Select(node => node.Source.Name), .. _items.LeftOut.Where(item => item.Parent < 0).Select(item => item.Name)];

        private Place Place => _into.Place;

        public Node Of(Ps2Entry entry) => _of[entry];

        /// <summary>Whether what the PS2 has under a file's name is or may be a memory card or a save, which is always copied before it is replaced.</summary>
        public bool MayBeSaves(Node node) => SavesRule.MayBeSaves(Place, node.Inner, node.There!.Size, _saveFolders);

        public async Task RunAsync()
        {
            var top = _nodes.Where(node => node.Above is null).ToList();
            var holds = ByName(_into.Browse);
            Name(top, _into.Inner, holds);
            if (Place.Slot is not null && _into.Inner.Length > 0 && await NotAddedAsync(top).ConfigureAwait(false) is { } owned)
            {
                top.ForEach(node => node.LeaveOut(owned));
            }

            foreach (var node in _nodes)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                node.Goes &= node.Above?.Goes ?? true;
                if (node.Source.IsFolder && node.Goes)
                {
                    await EnterAsync(node).ConfigureAwait(false);
                }
            }

            await JudgeAsync().ConfigureAwait(false);
            _saveFolders = SavesRule.SaveFolders(Listed.SelectMany(folder => folder.Browse.Entries.Where(entry => !entry.IsFolder)
                .Select(entry => folder.Inner.Length == 0 ? entry.Wire : folder.Inner + "/" + entry.Wire)));
            OldTooBig();
            Beside(top, holds, _into.Browse.LeftOut);
            foreach (var folder in _nodes.Where(node => node.Source.IsFolder && node.Goes))
            {
                Beside(folder.Inside, folder.Holds, folder.HoldsLeftOut);
            }

            // By what still goes: a file that would keep a way to start Loadout Bay may have been left out until here.
            await SettingsAsync().ConfigureAwait(false);

            LeftOut.AddRange(_nodes.Where(node => node.Reason is not null).Select(node => (node.Shown, node.Reason!)));
            LeftOut.AddRange(_items.LeftOut.Where(item => item.Parent < 0 || _nodes[item.Parent].Goes)
                .Select(item => (item.Parent < 0 ? item.Name : _nodes[item.Parent].Shown + "\\" + item.Name, item.Reason)));
        }

        /// <summary>The new folders, each before what is in it; one left with nothing of what it held isn't made.</summary>
        public List<Ps2Entry> Folders()
        {
            var lost = _items.LeftOut.Where(item => item.Parent >= 0).Select(item => _nodes[item.Parent]).ToHashSet();
            var made = new HashSet<Node>();
            foreach (var node in Enumerable.Reverse(_nodes))
            {
                if (node.Goes && (!node.Source.IsFolder || !lost.Contains(node) || made.Contains(node)))
                {
                    made.Add(node);
                    if (node.Above is not null)
                    {
                        made.Add(node.Above);
                    }
                }
                else if (node.Above is not null)
                {
                    lost.Add(node.Above);
                }
            }

            return [.. _nodes.Where(node => node.IsNewFolder && node.Goes && made.Contains(node)).Select(Entry)];
        }

        /// <summary>
        /// The files; those that decide how the PS2 starts last, when what they name is there, but for a <c>.part</c> a Restore puts
        /// back: that one goes after the file beside it, whose first byte would take it.
        /// </summary>
        public List<Ps2Entry> Files() =>
        [
            .. _nodes.Where(node => !node.Source.IsFolder && node.Goes && node.Judged is null).Concat(_settings.Where(node => node.Goes))
                .OrderBy(node => _items.Kept is null ? 0 : Parts(node.Name)).Select(Entry),
        ];

        // How many .part a name ends with.
        private static int Parts(string name)
        {
            var count = 0;
            for (; name.EndsWith(".part", StringComparison.OrdinalIgnoreCase); name = name[..^5])
            {
                count++;
            }

            return count;
        }

        /// <summary>Why an item asks first, beyond the question every change of a memory card asks; null where it doesn't.</summary>
        public string? Asks(Ps2Entry entry) =>
            Of(entry).Verdict is { Class: BayPathClass.Confirm } verdict && !(Place.Slot is not null && verdict.Reason == FilesTexts.CardAsks)
                ? verdict.Reason
                : null;

        private Ps2Entry Entry(Node node)
        {
            var entry = new Ps2Entry(node.Source, node.Inner)
            {
                Replaces = node.There,
                OlderBak = node.OlderBak,
                OldPart = node.OldPart,
                AnothersPart = node.AnothersPart,
                OlderSave = node.OlderSave,
                PartIsOurs = node.PartIsOurs,
                Confirmed = Place.Slot is not null || node.Verdict.Class == BayPathClass.Confirm,
                Judged = node.Judged,
            };
            _of.Add(entry, node);
            return entry;
        }

        private Dictionary<string, BayBrowseEntry> ByName(BayBrowse browse)
        {
            var entries = new Dictionary<string, BayBrowseEntry>(_same);
            foreach (var entry in browse.Entries)
            {
                entries.TryAdd(entry.Name, entry);
            }

            return entries;
        }

        // Gives the items of one folder their names, and leaves out what can't have the one it gets.
        private void Name(List<Node> inside, string inner, Dictionary<string, BayBrowseEntry> holds)
        {
            var names = new CopyNames(Place, holds.Values.Select(entry => entry.Name));

            // Those that keep their name first, so that no changed one takes it.
            foreach (var node in inside.OrderBy(node => Keeps(node.Source) ? 0 : 1))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var item = node.Source;
                node.Name = names.For(item.Name, item.IsFolder);
                node.There = holds.GetValueOrDefault(node.Name);
                node.Inner = inner.Length == 0 ? node.Name : inner + "/" + node.Name;
                if ((node.There is { } there && there.IsFolder != item.IsFolder ? FilesTexts.NameIsThere(there.IsFolder)
                    : !item.IsFolder && item.Size >= uint.MaxValue ? FilesTexts.TooBigForPs2
                    : !BayWire.IsPath(Place.PathOf(node.Inner)) ? FilesTexts.PathTooLong
                    : null) is { } reason)
                {
                    node.LeaveOut(reason);
                }

                _files += item.IsFolder ? 0 : 1;
            }

            bool Keeps(PcItem item) =>
                FileNames.Shortened(FileNames.Plain(item.Name), string.Empty, FileNames.MaxLength(Place, item.IsFolder), item.IsFolder) == item.Name;
        }

        // Goes into a folder: lists it where it is there, looks whether a memory card lets anything be put in it, and names what goes in.
        private async Task EnterAsync(Node folder)
        {
            if (folder.There is not null)
            {
                At = BayWire.NameText(folder.There.Name);
                _progress?.Report(FilesTexts.Counting(At, _files));
                var browse = await _bay.BrowseAsync(Place.PathOf(folder.Inner), _cancellationToken).ConfigureAwait(false);
                if (PlaceMark.Of(browse.Stick) != _into.Mark)
                {
                    throw PlaceWatch.AnotherStick();
                }

                Listed.Add(new FolderRead(Place, folder.Inner, browse, _into.Mark));
                folder.Holds = ByName(browse);
                folder.HoldsLeftOut = browse.LeftOut;
            }

            // Judged as it would be once the copy is done: a folder that gets an icon.sys is a save too.
            if (Place.Slot is not null && _into.Inner.Length == 0 && folder.Above is null
                && NotAdded(folder.Name, [.. folder.Holds.Keys, .. folder.Inside.Select(node => node.Source.Name)]) is { } owned)
            {
                folder.LeaveOut(owned);
                return;
            }

            Name(folder.Inside, folder.Inner, folder.Holds);
        }

        // Why nothing is put in the folder the copy goes to, by the card's top folder that it is or is in, with what is added.
        private async Task<string?> NotAddedAsync(List<Node> added)
        {
            var top = _into.Inner.Split('/')[0];
            var name = BayWire.UnescapeName(top);
            if (top.Length == _into.Inner.Length)
            {
                return NotAdded(name, [.. _into.Browse.Entries.Select(entry => entry.Name), .. added.Select(node => node.Name)]);
            }

            if (Facts().TopFolders.ContainsKey(name))
            {
                return CardRules.NotAdded(Facts(), name);
            }

            // One the page's read doesn't know is listed before it is judged.
            var browse = await _bay.BrowseAsync(Place.PathOf(top), _cancellationToken).ConfigureAwait(false);
            return NotAdded(name, [.. browse.Entries.Select(entry => entry.Name)]);
        }

        private string? NotAdded(string topFolder, IReadOnlyList<string> files)
        {
            var facts = Facts();
            var folders = new Dictionary<string, IReadOnlyList<string>>(facts.TopFolders, StringComparer.Ordinal) { [topFolder] = files };
            return CardRules.NotAdded(facts with { TopFolders = folders }, topFolder);
        }

        // What the page's read knows of the card; the PS2's setup alone where it couldn't read it.
        private CardFacts Facts() =>
            _context.Card(Place) ?? CardFacts.OfPs2Slot(Place.Slot!.Value, _context.Setup, new Dictionary<string, IReadOnlyList<string>>(), []);

        // Loadout Bay's verdict of every file and new folder, in one go.
        private async Task JudgeAsync()
        {
            var judged = _nodes.Where(node => node.Goes && (!node.Source.IsFolder || node.IsNewFolder)).ToList();
            var from = _into.Inner.Length == 0 ? 0 : _into.Inner.Length + 1;
            var verdicts = await _bay.ClassifyPathsAsync(
                Place.PathOf(_into.Inner), [.. judged.Select(node => (node.Inner[from..], node.Source.IsFolder))], _cancellationToken).ConfigureAwait(false);
            foreach (var (node, verdict) in judged.Zip(verdicts))
            {
                node.Verdict = verdict;
                if (node.Above?.Goes == false)
                {
                    node.Goes = false;
                }
                else if (verdict.Class == BayPathClass.Never)
                {
                    node.LeaveOut(verdict.Reason);
                }
            }
        }

        // The settings files the PS2's start-up is read from, judged by the bytes they would get: none may take the last way to
        // start Loadout Bay. New ones first and by themselves, as those that replace one may be skipped; then each with those
        // before it, which is the order they are sent in, so that a copy that stops between two leaves a way too.
        private async Task SettingsAsync()
        {
            var after = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            var settings = _nodes
                .Where(node => node.Goes && !node.Source.IsFolder && _context.Setup.Files.ContainsKey(Place.PathOf(node.Inner)))
                .OrderBy(node => node.There is null ? 0 : 1).ToList();
            if (settings.Count > 0)
            {
                Setup = await BayFilesNow.AskAsync(
                    _bay, Setup, [.. settings.Select(node => Place.PathOf(node.Inner))], _cancellationToken).ConfigureAwait(false);
            }

            var most = _items.Kept is null ? SettingsMax : SettingsBackMax;
            foreach (var node in settings)
            {
                byte[] content;
                try
                {
                    content = await ReadAsync(node.Source.Path, most).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    node.LeaveOut(FilesTexts.NotRead(ex));
                    continue;
                }

                if (content.Length > most)
                {
                    node.LeaveOut(FilesTexts.TooBigForSettings);
                    continue;
                }

                var path = Place.PathOf(node.Inner);
                after[path] = content;
                if (BayWays.Refuses(Setup, after))
                {
                    after.Remove(path);
                    node.LeaveOut(DeleteFiles.LastWayOf(Setup));
                    continue;
                }

                node.Judged = content;
                _settings.Add(node);
            }
        }

        // The file's bytes; of one too big to judge, one more than the most.
        private async Task<byte[]> ReadAsync(string path, int most)
        {
            var file = new FileStream(PcFile.Extended(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, useAsync: true);
            await using (file.ConfigureAwait(false))
            {
                var bytes = new byte[most + 1];
                var read = await file.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, _cancellationToken).ConfigureAwait(false);
                return bytes[..read];
            }
        }

        // What may be a memory card or a save is never replaced without a copy here, so beside one, a file no copy can be made of stays.
        private void OldTooBig()
        {
            var replaced = _nodes.Where(node => node.Goes && node.There is { IsFolder: false }).ToList();
            if (replaced.Exists(MayBeSaves))
            {
                foreach (var node in replaced.Where(node => node.There!.Size == uint.MaxValue))
                {
                    node.LeaveOut(FilesTexts.OldTooBig);
                }
            }
        }

        // The names Loadout Bay writes a file under, among those of its folder: <name>.part while it is sent, and <name>.bak for the
        // old one it replaces. Another file of the copy with one of them isn't copied, but for a .part a Restore puts back, which can
        // go after it (Files); a folder with one stops the file itself. Such a name may be among those the folder's listing leaves
        // out, as its path is too long: a .bak and Loadout's own .part are told as ones that may go then, and any other .part, of
        // which no copy could be made, stops the file; so does the .bak of what may be a save.
        private void Beside(List<Node> inside, Dictionary<string, BayBrowseEntry> holds, int leftOut)
        {
            var sent = inside.Where(node => node.Goes).ToDictionary(node => node.Name, _same);

            // The shorter name first: one that isn't sent needs no names of its own.
            foreach (var node in sent.Values.Where(node => !node.Source.IsFolder).OrderBy(node => node.Name.Length))
            {
                if (!node.Goes)
                {
                    continue;
                }

                var (part, bak, replaces) = (node.Name + ".part", node.Name + ".bak", node.There is not null);
                if ((FolderAt(part) ? part : replaces && FolderAt(bak) ? bak : null) is { } taken)
                {
                    node.LeaveOut(FilesTexts.FolderHasName(taken));
                    continue;
                }

                var partThere = holds.GetValueOrDefault(part);
                node.OldPart = partThere?.Size;
                node.PartIsOurs = _unfinished.Has(node.Inner + ".part", partThere?.Size);
                node.AnothersPart = node.PartIsOurs ? null : partThere;
                if (node.AnothersPart is { Size: uint.MaxValue } big)
                {
                    node.LeaveOut(FilesTexts.PartTooBig(BayWire.NameText(big.Name)));
                    continue;
                }

                if (!node.PartIsOurs && MayHide(node, part))
                {
                    node.LeaveOut(FilesTexts.WouldDeleteUnseen(part));
                    continue;
                }

                // The older .bak of a save may be a save itself, and so may one by its own length: it goes with a copy, or stays with the file it is beside.
                var olderSave = replaces && (MayBeSaves(node)
                    || (holds.GetValueOrDefault(bak) is { } older && SavesRule.MayBeSaves(Place, node.Inner + ".bak", older.Size, _saveFolders)));
                if (olderSave && (MayHide(node, bak) || holds.GetValueOrDefault(bak) is { Size: uint.MaxValue }))
                {
                    node.LeaveOut(MayHide(node, bak) ? FilesTexts.WouldDeleteUnseen(bak) : FilesTexts.PartTooBig(BayWire.NameText(holds[bak].Name)));
                    continue;
                }

                if (_items.Kept is null || partThere is not null)
                {
                    sent.GetValueOrDefault(part)?.LeaveOut(FilesTexts.PartOf(node.Name));
                }

                Deletes(node, part, node.AnothersPart is null ? FilesTexts.PartOf(node.Name) : FilesTexts.KeptFirst(FilesTexts.PartOf(node.Name)), node.AnothersPart is not null);
                if (replaces)
                {
                    node.OlderBak = holds.GetValueOrDefault(bak)?.Size;
                    node.OlderSave = olderSave ? holds.GetValueOrDefault(bak) : null;
                    sent.GetValueOrDefault(bak)?.LeaveOut(FilesTexts.BakOf(node.Name));
                    Deletes(node, bak, olderSave ? FilesTexts.KeptFirst(FilesTexts.BakOf(node.Name)) : FilesTexts.BakOf(node.Name), olderSave);
                }
            }

            void Deletes(Node node, string name, string reason, bool kept)
            {
                if (holds.TryGetValue(name, out var there))
                {
                    node.Deletes.Add((there.Name, reason, kept));
                }
                else if (MayHide(node, name))
                {
                    node.Deletes.Add((name, FilesTexts.IfItIsThere(reason), kept));
                }
            }

            // Whether a name beside a file may be there without a line in the listing.
            bool MayHide(Node node, string name) =>
                leftOut > 0 && !holds.ContainsKey(name) && !BayWire.IsPath(Place.PathOf(node.Inner + name[node.Name.Length..]));

            bool FolderAt(string name) => holds.GetValueOrDefault(name)?.IsFolder == true || sent.GetValueOrDefault(name)?.Source.IsFolder == true;
        }
    }

    // The room, the time and the one question of what goes.
    private sealed class Asking(
        CopyToPs2Plan plan, Look look, BayPlaceSpace space, FilesContext context, PcCopies copies, TransferTime time, FilesLimits limits,
        Func<string, long?> freeBytes)
    {
        private readonly Place _place = plan.Into.Place;
        private readonly List<Ps2Entry> _replaced = [.. plan.Files.Where(file => file.Replaces is not null)];
        // Those the question's picker is about, and those of them whose old ones this PC can copy.
        private readonly List<Ps2Entry> _there = [.. plan.There];
        private readonly List<Ps2Entry> _copied = [.. plan.There.Where(file => !file.OldTooBig)];
        private readonly IReadOnlyList<string> _added = look.Added;
        private readonly long _free = PlaceRoom.Free(plan.Into.Place, space, context.Setup);

        // How many files and folders each folder written into holds, by its path.
        private readonly Dictionary<string, int> _entries = plan.Listed.ToDictionary(
            folder => folder.Place.PathOf(folder.Inner), folder => folder.Browse.Entries.Count + folder.Browse.LeftOut, StringComparer.Ordinal);

        private bool OnCard => _place.Slot is not null;

        private bool OnStick => _place.Kind == PlaceKind.Stick;

        // Whether another program's .part goes for the file, as far as Loadout knows; a .bak goes only for a replace, which asks.
        private bool DeletesAnothers(Ps2Entry file) => look.Of(file) is { Deletes.Count: > 0, PartIsOurs: false };

        public CopyToPs2Plan Asked()
        {
            var asked = plan with { Answers = Answers() };
            var pcFolder = !plan.OldFirst(OnPs2Already.ReplaceWithCopy).Any() && !plan.Files.Any(file => file.AnothersPart is not null || file.OlderSave is not null)
                ? null : CopiesFolder();
            var pcFree = pcFolder is null ? null : freeBytes(pcFolder);

            // What each answer needs on the PS2, and whether what it copies here fits.
            var rooms = asked.Answers.Select(answer => (
                Answer: answer,
                Sends: plan.Folders.Count > 0 || asked.Sent(answer).Any(),
                Need: Need(asked, answer),
                Here: KeptHere(asked, answer).Sum(CopyToPc.OnDrive))).ToList();
            bool FitsHere(long here) => here == 0 || pcFree is not { } left || here <= left;
            if (!rooms.Exists(room => room.Sends && room.Need <= _free && FitsHere(room.Here)))
            {
                var least = rooms.Where(room => room.Sends).MinBy(room => room.Need);
                return plan with
                {
                    Folders = [],
                    Files = [],
                    Refusal = least.Need > _free
                        ? new FilesResult(FilesTexts.NoRoomOnPs2(
                            _place, _added.Count == 1, least.Need, space.Free, space.Free - _free, asked.Sent(least.Answer).Any(file => file.Replaces is not null), PlacesPane.IsOpl(_place, context)))
                        {
                            Full = _place, Wanted = least.Need,
                        }
                        : new FilesResult(FilesTexts.NoRoomForCopies(pcFolder!, rooms.Where(room => room.Sends && room.Need <= _free).Min(room => room.Here), pcFree!.Value)),
                };
            }

            var asks = plan.Folders.Concat(plan.Files).Where(entry => look.Asks(entry) is not null).ToHashSet(ReferenceEqualityComparer.Instance);
            var renamed = plan.Folders.Concat(plan.Files).Where(entry => entry.Replaces is null && look.Of(entry) is var node && node.Name != node.Source.Name).ToList();
            if (_replaced.Count == 0 && renamed.Count == 0 && asks.Count == 0 && look.LeftOut.Count == 0 && !OnCard && !plan.Files.Any(DeletesAnothers)
                && !(OnStick && TimeOf(asked, asked.Answers[0]) >= limits.AskFrom))
            {
                return asked;
            }

            var views = rooms.Select(room => View(room.Answer, room.Need, room.Here)).ToList();
            return asked with
            {
                Question = new FileQuestion(
                    FilesTexts.AskCopyToPs2(_added, _place, plan.Into.Inner), views[0].Body!, views[0].Kind, views[0].CancelIsDefault, "_Copy", "Cancel")
                {
                    Items = views[0].Items,
                    Note = views[0].Note,
                    NoteWarns = views[0].NoteWarns,
                    Picker = _there.Count == 0 ? null : FilesTexts.AlreadyOnPs2(asked.Answers, _there.Count, _copied.Count, OldBytes(), OldTime()),
                    Show = answer => views[answer.Option],
                },
            };

            // What an answer does, how long that takes, and whether it fits.
            CardView View(OnPs2Already answer, long need, long here)
            {
                var (fitsHere, kept) = (FitsHere(here), KeptHere(asked, answer).Count());
                var asking = plan.Folders.Concat(asked.Sent(answer)).Where(asks.Contains).ToList();
                var noCopy = asked.Sent(answer).Where(file => file.OldTooBig).ToList();

                // Skip with nothing left to send writes nothing, on a memory card too: Enter presses it, and the news says why nothing was copied.
                var nothing = answer == OnPs2Already.Skip && plan.Folders.Count == 0 && !asked.Sent(answer).Any();
                var cancels = asking.Count > 0 || noCopy.Count > 0 || (OnCard && !nothing);

                // The triangle only where something goes: a copy to a memory card that replaces nothing just asks.
                var deletes = Deletes([.. asked.Sent(answer).Select(look.Of)]);
                var warn = asking.Count > 0 || noCopy.Count > 0 || (OnCard && !nothing && (deletes.Count > 0 || asked.Sent(answer).Any(file => file.Replaces is not null)));
                var body = FilesTexts.Text(
                    _replaced.Count == 0 ? string.Empty
                        : plan.AfterCut && plan.Files.Count > 1 ? FilesTexts.CutLeft(plan.Files.Count - _there.Count, plan.Files.Count, _added.Count == 1, look.LeftOut.Count > 0)
                        : FilesTexts.AreOnPs2(_replaced.Count, Who(_replaced)),
                    noCopy.Count == 0 ? string.Empty : FilesTexts.NoCopyOf(noCopy.Count, look.Of(noCopy[0]).Shown),
                    renamed.Count == 0 ? string.Empty : FilesTexts.NamesChange(renamed.Count),
                    asking.Count == 0 ? string.Empty : FilesTexts.NeedYes(asking.Count, Who(asking)),
                    look.LeftOut.Count == 0 ? string.Empty : FilesTexts.CantBeCopied(look.LeftOut.Count),
                    LooksCorrupted(asked, answer) ? FilesTexts.LooksCorrupted : string.Empty,
                    nothing ? string.Empty : FilesTexts.WhileItWrites(_place),
                    asked.Sent(answer).Any() ? FilesTexts.PlanTakes(OnStick, TimeOf(asked, answer), limits.AskFrom) : string.Empty);
                var problem = need > _free ? FilesTexts.NoRoomOnPs2Note(_place, need, space.Free, space.Free - _free)
                    : !fitsHere ? FilesTexts.NoRoomForCopiesNote(pcFolder!, here, pcFree!.Value)
                    : null;
                return new CardView(
                    [
                        .. FilesTexts.Listed(Replaces(asked, answer)),
                        .. FilesTexts.Listed(noCopy.Count < 2 ? [] : [.. noCopy.Select(file => FilesTexts.WithoutCopy(look.Of(file).Shown))]),
                        .. FilesTexts.Listed(deletes),
                        .. FilesTexts.Listed([.. asking.Select(entry => FilesTexts.AsksFirst(look.Of(entry).Shown, look.Asks(entry)!))]),
                        .. FilesTexts.Listed([.. renamed.Select(entry => FilesTexts.IsRenamed(look.Of(entry).Shown, look.Of(entry).Name))]),
                        .. FilesTexts.NotCopiedItems(look.LeftOut),
                    ],
                    problem ?? (kept > 0 && pcFolder is not null ? FilesTexts.CopiesGoTo(pcFolder, kept) : string.Empty),
                    problem is not null, need <= _free && fitsHere, nothing ? "_Skip" : "_Copy", null, body, warn ? CardQuestionKind.Warn : CardQuestionKind.Question, cancels);
            }
        }

        // Whether the PS2's browser will show a folder this makes on a memory card as Corrupted Data: one in its top folder without an icon.sys.
        private bool LooksCorrupted(CopyToPs2Plan asked, OnPs2Already answer)
        {
            var sent = asked.Sent(answer).Select(file => file.Inner).ToHashSet(StringComparer.Ordinal);
            return OnCard && plan.Folders.Any(folder => !folder.Inner.Contains('/', StringComparison.Ordinal) && !sent.Contains(folder.Inner + "/icon.sys"));
        }

        // The answers to files that are there, the first one picked: after a delete that was cut short, that they stay.
        private OnPs2Already[] Answers() => plan.AfterCut && _there.Count > 0 ? [OnPs2Already.Skip, .. Ways().Where(way => way != OnPs2Already.Skip)] : Ways();

        // The ways to have files there replaced, and to skip them: all without a copy on this PC only where that is big or slow, never for what may be a memory
        // card or a save, and always where none can be copied.
        private OnPs2Already[] Ways() =>
            _there.Count == 0 ? [OnPs2Already.ReplaceWithCopy]
            : _copied.Count == 0 ? [OnPs2Already.ReplaceOnly, OnPs2Already.Skip]
            : !_replaced.Exists(file => look.MayBeSaves(look.Of(file)))
                && (OldBytes() >= limits.ChoiceFrom || (OnStick && OldTime() >= limits.StickChoiceFrom))
                ? [OnPs2Already.ReplaceWithCopy, OnPs2Already.ReplaceOnly, OnPs2Already.Skip]
            : [OnPs2Already.ReplaceWithCopy, OnPs2Already.Skip];

        // The sizes of what this PC copies before an answer sends: the old files, another program's .part beside any, and a save's older .bak.
        private static IEnumerable<long> KeptHere(CopyToPs2Plan asked, OnPs2Already answer) =>
            asked.OldFirst(answer).Select(file => (long)file.Replaces!.Size)
                .Concat(asked.Sent(answer).SelectMany(file => new[] { file.AnothersPart, file.OlderSave }).OfType<BayBrowseEntry>().Select(file => (long)file.Size));

        private long OldBytes() => _copied.Sum(file => (long)file.Replaces!.Size);

        private TimeSpan OldTime() => FromPs2(OldBytes(), _copied.Count);

        private TimeSpan FromPs2(long bytes, int files) => time.Of(
            _place.Kind switch
            {
                PlaceKind.Stick => TransferWay.FromStick,
                PlaceKind.Partition => TransferWay.FromHardDisk,
                _ => TransferWay.FromCard,
            },
            bytes,
            files);

        private TimeSpan TimeOf(CopyToPs2Plan asked, OnPs2Already answer) =>
            time.Of(plan.Way, asked.Sent(answer).Sum(file => file.Size), asked.Sent(answer).Count())
            + FromPs2(KeptHere(asked, answer).Sum(), KeptHere(asked, answer).Count());

        private long Need(CopyToPs2Plan asked, OnPs2Already answer) => PlaceRoom.Need(
            _place,
            space,
            [
                .. plan.Folders.Concat(asked.Sent(answer)).Select(entry => new RoomItem(
                    _place.PathOf(entry.Inner[..Math.Max(entry.Inner.LastIndexOf('/'), 0)]), entry.Source.IsFolder, entry.Size, entry.Replaces?.Size, entry.OlderBak,
                    entry.OldPart)),
            ],
            _entries);

        // Where the old files' copies would go; null where Loadout has no folder for them, which the copy then tells.
        private string? CopiesFolder()
        {
            try
            {
                return copies.FolderFor(PcCopyKind.Replaced, _place, (plan.Into.Inner.Length == 0 ? string.Empty : plan.Into.Inner + "/") + "file");
            }
            catch (PcCopyException)
            {
                return null;
            }
        }

        // Whom a sentence is about: the one item added, its files, or some of several.
        private Some Who(IReadOnlyList<Ps2Entry> entries)
        {
            var inside = entries.Any(entry => look.Of(entry).Above is not null);
            return _added.Count == 1 ? (inside ? Some.OfItsFiles : Some.It) : inside ? Some.OfTheFiles : Some.OfThem;
        }

        // The PS2's files that go for those sent, told as the files that are there are.
        private static List<string> Deletes(IReadOnlyList<Node> sent) =>
        [
            .. sent.Where(node => node.Above is null).SelectMany(node => node.Deletes).Select(file => FilesTexts.DeletesFile(file.Name, file.Reason)),
            .. sent.Where(node => node.Above is not null).GroupBy(node => node.Top, StringComparer.Ordinal).SelectMany(folder =>
                folder.SelectMany(node => node.Deletes).GroupBy(file => file.Kept).OrderBy(files => files.Key ? 0 : 1)
                    .Select(files => FilesTexts.DeletesIn([.. files.Select(file => file.Name)], folder.Key, files.Key))),
        ];

        // The files that are there, one by one, and those in a folder added by that folder alone; those that are replaced first.
        private List<string> Replaces(CopyToPs2Plan asked, OnPs2Already answer)
        {
            var sent = asked.Sent(answer).ToHashSet<object>(ReferenceEqualityComparer.Instance);
            var skipped = _replaced.Where(file => !sent.Contains(file)).ToList();

            // After a cut delete the text says how many are still there, and the picker that they are skipped: said once more only beside some that aren't.
            return [.. Lines(_replaced.Where(sent.Contains), false), .. asked.AfterCut && skipped.Count == _replaced.Count ? [] : Lines(skipped, true)];
        }

        private IEnumerable<string> Lines(IEnumerable<Ps2Entry> files, bool skips) =>
        [
            .. files.Where(file => look.Of(file).Above is null).Select(file => FilesTexts.ReplacesFile(file, skips, dates: !OnStick)),
            .. files.Where(file => look.Of(file).Above is not null).GroupBy(file => look.Of(file).Top, StringComparer.Ordinal)
                .Select(folder => FilesTexts.ReplacesIn(folder.Count(), folder.Key, skips)),
        ];
    }
}
