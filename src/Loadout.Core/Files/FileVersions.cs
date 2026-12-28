using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>An older version of a file: this PC's <paramref name="Copy"/>, or with null the PS2's <c>.bak</c>.</summary>
internal sealed record FileVersion(FileCopy? Copy, long Size, DateTime? Modified)
{
    /// <summary>True for a copy that is also the PS2's <c>.bak</c>, by its size and its date there: one version, listed once.</summary>
    public bool IsBak { get; init; }

    /// <summary>True for a <c>.bak</c> this PC has no record of: whole, but nothing tells what it is.</summary>
    public bool Unknown { get; init; }
}

/// <summary>
/// The older versions of <paramref name="Item"/> in the folder <paramref name="In"/>. It is <see cref="Off"/>, with the line
/// that says why, or has a <see cref="Question"/> whose picker chooses one (<see cref="FileAnswer.Option"/>).
/// </summary>
public sealed record VersionsPlan(FolderRead In, BayBrowseEntry Item)
{
    public string? Off { get; init; }

    public FileQuestion? Question { get; init; }

    internal IReadOnlyList<FileVersion> Versions { get; init; } = [];

    /// <summary>The PS2's <c>.bak</c> as the folder lists it, offered or not; null for none.</summary>
    internal BayBrowseEntry? Bak { get; init; }

    /// <summary>The SHA-256 of each content this PC's records know as a whole version of the file.</summary>
    internal IReadOnlySet<string> Known { get; init; } = new HashSet<string>();

    internal FilesContext? Context { get; init; }

    /// <summary>The unfinished copies of Loadout's there (<see cref="PcCopies.Unfinished"/>).</summary>
    internal UnfinishedParts Unfinished { get; init; } = UnfinishedParts.None;

    /// <summary>The version the question starts with.</summary>
    internal int Picked { get; init; }

    /// <summary>Why the file asks first, as the question says; null where it doesn't.</summary>
    internal string? Asks => RenameFiles.AsksBy(In.Place, Item.Verdict);

    /// <summary>True when this PC can't keep a copy of the file as it is now.</summary>
    internal bool TooBig => Item.Size == uint.MaxValue;
}

/// <summary>Restore previous version…: the versions of a file there are, the PS2's <c>.bak</c> first, then this PC's copies, newest first.</summary>
public static class FileVersions
{
    /// <summary>
    /// The older versions of the file <paramref name="name"/> (as <see cref="BayBrowseEntry.Name"/> has it) in
    /// <paramref name="folder"/>, or null when there is none. On a memory card, where a file cut short can have any name, only a
    /// content this PC's records know as whole is one: a <c>.bak</c> as long as none of the file's isn't offered, and one that is
    /// offered is read to this PC and compared by its SHA-256 before anything is sent (<see cref="FilesRunner.RestoreVersionAsync"/>).
    /// Elsewhere Loadout Bay makes a <c>.bak</c> by renaming the file, so one is whole: without a record it is offered as one this
    /// PC knows nothing of, but not while a change still recorded gives it its name, nor of 4 GiB or more. It is off for a name Loadout Bay can't make, in a
    /// memory card's save or another tab's folder, where Loadout Bay never changes the file, for a name of a rename cut short on the stick, and where an older <c>.bak</c> or
    /// another program's <c>.part</c> may be there that would go without a copy, as its path is too long for a listing. Reads the records and looks at
    /// each copy: not for the window's thread. Throws <see cref="PcCopyException"/> when the records can't be read.
    /// </summary>
    public static VersionsPlan? Of(FolderRead folder, string name, FilesContext context, PcCopies copies, TransferTime time)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);
        ArgumentNullException.ThrowIfNull(time);
        var item = folder.Browse.Entries.FirstOrDefault(entry => entry.Name == name && !entry.IsFolder)
            ?? throw new ArgumentException("Only a file the folder lists has versions.", nameof(name));
        var (path, key) = (RenameFiles.PathOf(folder, item.Wire), context.Setup.Info.ConsoleKey);
        var bak = DeleteFiles.Bak(folder, item);
        var kept = copies.Versions(path, key, folder.Mark);
        if (bak is null && kept.Count == 0)
        {
            return null;
        }

        var plan = new VersionsPlan(folder, item) { Bak = bak, Context = context };
        if (FileNames.IsNew(BayWire.NameText(name), folder.Place, folder: false) is not null)
        {
            return plan with { Off = FilesTexts.CantMakeName };
        }

        // A copy of a card's .bak itself doesn't tell that it is whole.
        var card = folder.Place.Slot is not null;
        IReadOnlyList<FileCopy> known = bak is null ? []
            : [.. copies.Known(path, key, folder.Mark), .. card ? [] : copies.Known(RenameFiles.PathOf(folder, bak.Wire), key, folder.Mark)];
        List<FileVersion> versions = [.. kept.Select(copy => new FileVersion(copy, copy.Size, copy.Modified))];
        if (bak is not null)
        {
            var isKnown = known.Any(copy => copy.Size == bak.Size);
            if (!card && bak.Modified is not null && versions.Find(version => (version.Size, version.Modified) == (bak.Size, bak.Modified)) is { } same)
            {
                versions.RemoveAll(version => version.Copy!.Sha256 == same.Copy!.Sha256);
                versions.Insert(0, same with { IsBak = true });
            }
            else if (isKnown || (!card && bak.Size != uint.MaxValue && !copies.IsBeingMade(RenameFiles.PathOf(folder, bak.Wire), key, folder.Mark)))
            {
                versions.Insert(0, new FileVersion(null, bak.Size, bak.Modified) { Unknown = !isKnown });
            }
        }

        return versions.Count == 0 ? null
            : RenameFiles.Owned(folder, context) is { } owned ? plan with { Off = owned }
            : item.Verdict.Class == BayPathClass.Never ? plan with { Off = FilesTexts.NeverRestored(BayWire.NameText(name), item.Verdict.Reason) }
            : copies.HeldBy(key, folder.Mark, path, path + ".bak", path + ".part") is { } held ? plan with { Off = FilesTexts.HeldByRename(held) }
            : Hidden(folder, item, context, copies) is { } hidden ? plan with { Off = FilesTexts.WouldDeleteUnseen(hidden) }
            : Asked(plan with { Versions = versions, Unfinished = copies.Unfinished(folder.Place, key, folder.Mark), Known = known.Select(copy => copy.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase) }, time);
    }

    /// <summary>
    /// The name of a file a restore would delete that may be there though its folder's listing leaves it out: the older <c>.bak</c>,
    /// or a <c>.part</c> that isn't Loadout's own; null for none.
    /// </summary>
    internal static string? Hidden(FolderRead folder, BayBrowseEntry item, FilesContext context, PcCopies copies)
    {
        var inner = Inner(folder, item);
        var ending = DeleteFiles.HidesBak(folder, inner) ? ".bak"
            : DeleteFiles.Hides(folder, inner + ".part") && !copies.Unfinished(folder.Place, context.Setup.Info.ConsoleKey, folder.Mark).Has(inner + ".part", null) ? ".part"
            : null;
        return ending is null ? null : BayWire.NameText(item.Name) + ending;
    }

    private static string Inner(FolderRead folder, BayBrowseEntry item) => folder.Inner.Length == 0 ? item.Wire : folder.Inner + "/" + item.Wire;

    /// <summary>The question of <paramref name="plan"/>, by its item and its versions, <see cref="VersionsPlan.Picked"/> picked.</summary>
    internal static VersionsPlan Asked(VersionsPlan plan, TransferTime time)
    {
        var (place, item) = (plan.In.Place, plan.Item);
        var warn = plan.Asks is not null || plan.TooBig || place.Slot is not null;
        var kind = warn ? CardQuestionKind.Warn : CardQuestionKind.Question;
        var shown = BayWire.NameText(item.Name);
        var part = plan.In.Browse.Entries.FirstOrDefault(entry => !entry.IsFolder && FileNames.Same(place).Equals(entry.Name, item.Name + ".part"));
        var another = part is not null && !plan.Unfinished.Has(Inner(plan.In, item) + ".part", part.Size);
        string[] items = part is null ? [] : [FilesTexts.DeletesFile(part.Name, another ? FilesTexts.KeptFirst(FilesTexts.PartOf(shown)) : FilesTexts.PartOf(shown))];
        var (from, to) = place.Kind switch
        {
            PlaceKind.Stick => (TransferWay.FromStick, TransferWay.ToStick),
            PlaceKind.Partition => (TransferWay.FromHardDisk, TransferWay.ToHardDisk),
            _ => (TransferWay.FromCard, TransferWay.ToCard),
        };
        var views = plan.Versions
            .Select(version => new CardView(items, string.Empty, false, true, "_Restore", null, FilesTexts.VersionBody(plan, version, Takes(version)), kind, warn)).ToList();
        return plan with
        {
            Question = new FileQuestion(FilesTexts.AskVersion(shown), views[plan.Picked].Body!, kind, warn, "_Restore", "Cancel")
            {
                Items = items,
                Picker = new CardPicker("Version", [.. plan.Versions.Select(version => FilesTexts.VersionOption(version, place, shown))], [.. views.Select(_ => true)], plan.Picked),
                Show = answer => views[answer.Option],
            },
        };

        // The .bak comes to this PC first, then the file it takes the place of and another program's .part; then the version goes.
        TimeSpan Takes(FileVersion version) => (version.Copy is null ? time.Of(from, version.Size, 1) : TimeSpan.Zero)
            + (plan.TooBig ? TimeSpan.Zero : time.Of(from, item.Size, 1)) + (another ? time.Of(from, part!.Size, 1) : TimeSpan.Zero) + time.Of(to, version.Size, 1);
    }
}
