using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// What only the page knows of why a change of OPL's partition has to wait: a game installs, PS2 Setup has unsaved changes, and
/// <paramref name="Waits"/>, a message about OPL's partition stands at the Files tab's top. <paramref name="Finishes"/> where that message has the
/// button Finish itself. <paramref name="Finds"/>, that a change to a file in OPL's partition was cut short and waits there for its answer
/// (<see cref="FilesBrowser.FindsInOpl"/>). <paramref name="BringsBay"/>, that this Loadout has its own Loadout Bay with it, which it can start on a PS2 whose own is too old
/// to change OPL's partition.
/// </summary>
public readonly record struct OplHeld(bool Installs, bool Unsaved, bool Waits, bool Finishes = false, bool Finds = false, bool BringsBay = false);

/// <summary>What a partition that isn't OPL's is to it, for its row and its note.</summary>
internal enum OplLeftAs
{
    None,

    /// <summary>The one it left last, by a change: its backup, without the saves made since.</summary>
    Backup,

    /// <summary>One it left before that.</summary>
    Older,

    /// <summary>
    /// The one it used last, where it went back to an older one: with what was made there since, so no backup. By Loadout's switch, or by something else.
    /// </summary>
    Before,

    /// <summary>
    /// The whole copy of a move that was cut at its last step. Loadout Bay counts it among those OPL left, as OPL may have used it, but it isn't OPL's
    /// old one.
    /// </summary>
    Copy,
}

/// <summary>
/// What the Files tab offers of the partition OPL uses and of those it left, in the header of an open one, its note, its row's menu and the menu
/// beside HARD DISK: another size, the switch to another one, and what a change left to do. All of it by the page's read; each job looks at the PS2 itself.
/// </summary>
internal static class OplPane
{
    /// <summary>
    /// The partition OPL left last, of those on the disk: the one it can be switched back to. Null for none, and while which one OPL uses isn't
    /// known, as OPL's own may then be among them.
    /// </summary>
    public static OplLeft? Newest(PlacesRead? places, FilesContext context) => Lefts(places, context).FirstOrDefault();

    /// <summary>Whether a partition is one that OPL left, by what Loadout Bay tells; <see cref="Newest"/> the last of them.</summary>
    public static OplLeft? Left(Place place, PlacesRead? places, FilesContext context) =>
        place.Kind == PlaceKind.Partition ? Lefts(places, context).FirstOrDefault(left => left.Name == place.Name) : null;

    // Of a name twice in the record the newest counts.
    private static IEnumerable<OplLeft> Lefts(PlacesRead? places, FilesContext context)
    {
        var info = context.Setup.Info;
        return info.OplSetting != OplSetting.Named || places?.Disk is not { } disk ? []
            : info.OplLeft.Where(left => left.Name != info.OplPartition && disk.Partitions.Any(partition => partition.Name == left.Name)).DistinctBy(left => left.Name);
    }

    /// <summary>What a partition is to OPL, which uses another one; <see cref="OplLeftAs.None"/> also while it isn't known which one that is.</summary>
    public static OplLeftAs AsWhat(Place place, PlacesRead? places, FilesContext context)
    {
        var info = context.Setup.Info;
        return place.Kind != PlaceKind.Partition || info.OplSetting != OplSetting.Named || place.Name == info.OplPartition
                || places?.Disk?.Partitions.Any(partition => partition.Name == place.Name) != true ? OplLeftAs.None
            : info.OplMove is { } record && record.To == place.Name && record.NewNow(info.DiskChangeHeld, places.Disk) == OplNewNow.Kept ? OplLeftAs.Copy
            : info.OplWhole == place.Name ? OplLeftAs.Before
            : Left(place, places, context) is null ? OplLeftAs.None
            : Newest(places, context)?.Name != place.Name ? OplLeftAs.Older
            : FilesTexts.IsBack(place.Name, info.OplPartition) ? OplLeftAs.Backup
            : OplLeftAs.Before;
    }

    /// <summary>
    /// The partition a row's or a header's switch goes to: the one OPL used last, or the whole copy of a change that ended without OPL in it. Null for
    /// any other place, an older one too.
    /// </summary>
    public static string? SwitchTo(Place? place, PlacesRead? places, FilesContext context) =>
        place is not null && AsWhat(place, places, context) is OplLeftAs.Backup or OplLeftAs.Before or OplLeftAs.Copy ? place.Name : null;

    /// <summary>
    /// Another size for OPL's partition, on or with the line why it is off (<see cref="OplMovePlans.Off"/>). It is no reason against it that the PS2's Loadout
    /// Bay is too old, where this Loadout can start its own (<see cref="StartsBay"/>): an update of the old one has no room in a full partition.
    /// </summary>
    public static FileCommandState ChangeSize(string label, PlacesRead? places, FilesContext context, OplHeld held, bool busy)
    {
        var starts = StartsBay(context, held);
        return State(
            FileCommand.ChangeOplSize, label, starts ? FilesTexts.ChangeOplSizeStartsBayTip : FilesTexts.ChangeOplSizeTip,
            places is null && !busy ? CardTexts.WaitForPage : Off(places, context, held, busy, aside: false, starts));
    }

    /// <summary>Whether another size begins with this Loadout's own Loadout Bay, started from memory: the PS2's is too old for it.</summary>
    public static bool StartsBay(FilesContext context, OplHeld held) => held.BringsBay && OplMovePlans.NeedsNewerBay(context.Setup);

    /// <summary>The switch to <paramref name="to"/>, which goes also where OPL's own partition is gone or doesn't open: that is a way out of it.</summary>
    public static FileCommandState Switch(string label, string to, PlacesRead? places, FilesContext context, OplHeld held, bool busy) =>
        State(FileCommand.SwitchOpl, label, FilesTexts.SwitchOplTip(BayWire.NameText(to)), Off(places, context, held, busy, aside: true));

    /// <summary>
    /// What a change of OPL's partition left to do, as far as the page's read tells it: null for nothing. It stays to be done here after the message
    /// about it got its "Leave it". <paramref name="from"/> asks for what starts from that partition alone.
    /// </summary>
    public static FileCommandState? Finish(string label, PlacesRead? places, FilesContext context, OplHeld held, bool busy, string? from = null)
    {
        if (LeftToDo(places, context, from) is not { } menus)
        {
            return null;
        }

        var to = context.Setup.Info.OplPartition;
        return State(FileCommand.FinishOpl, label, FilesTexts.OplFinishTip(BayWire.NameText(to), menus), FinishOff(busy, held.Installs, held.Unsaved, held.Finds));
    }

    /// <summary>Why it waits, by its page: something runs there, a start-up menu's save among it, a game installs, PS2 Setup has unsaved changes, or a file in OPL's partition waits for its answer; null for nothing.</summary>
    public static string? FinishOff(bool busy, bool installs, bool unsaved, bool finds) =>
        busy ? FilesTexts.OplWaitForJob : installs ? FilesTexts.OplWaitForInstall : unsaved ? FilesTexts.OplSaveSetupFirst : finds ? FilesTexts.OplAnswerFirst : null;

    /// <summary>Whether what is left to do is only Loadout Bay's restart from the partition OPL uses, and no menu.</summary>
    public static bool OnlyRestarts(PlacesRead places, FilesContext context, string? from) => LeftToDo(places, context, from) is { Count: 0 };

    // The menus Finish changes, none for a restart of Loadout Bay alone; null for nothing to do.
    private static IReadOnlyList<OplMenuChange>? LeftToDo(PlacesRead? places, FilesContext context, string? from)
    {
        var (setup, info) = (context.Setup, context.Setup.Info);
        if (info is not { OplSetting: OplSetting.Named, OplMove.Now: OplMoveNow.Ended, OplLeft.Count: > 0, OplPartition.Length: > 0 } || places?.Disk?.ApaJail != false)
        {
            return null;
        }

        List<string> left = [.. info.OplLeft.Select(each => each.Name).Where(name => from is null || name == from)];
        var menus = OplMenus.PlanAsRead(setup, left, info.OplPartition, drops: false).Changes;
        return menus.Count > 0 ? menus
            // Where the menu passes the new partition by, it starts the old one's again each time: a restart alone would never end.
            : context.Start?.Verdict != OplStart.NotWorking && Place.Of(info.BayPath ?? string.Empty) is { Place.Kind: PlaceKind.Partition, Inner.Length: > 0 } bay && left.Contains(bay.Place.Name)
                && setup.Apps.SelectMany(app => app.Files).Any(file => file.Path == "hdd0:" + info.OplPartition + "/" + bay.Inner) ? []
            : null;
    }

    private static string? Off(PlacesRead? places, FilesContext context, OplHeld held, bool busy, bool aside, bool startsBay = false)
    {
        var place = new Place(PlaceKind.Partition, context.Setup.Info.OplPartition).Root;
        return OplMovePlans.Off(
            places?.Disk, context.Setup, held.Installs, busy, held.Unsaved, places is { Disk: null, BrokenList: { } broken } && FilesTexts.IsRepairable(broken),
            places?.SpacesUnread.Contains(place) == true || places?.Spaces.GetValueOrDefault(place) is { Opens: false }, held.Waits, places?.DiskError, aside, startsBay);
    }

    private static FileCommandState State(FileCommand command, string label, string tip, string? off) => new(command, label, off is null ? tip : null, off is null, off);

    /// <summary>
    /// Why nothing is written into a folder: it isn't known which partition OPL uses, and what is in the one Loadout Bay goes by may be OPL's old one
    /// (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/> refuses the same). Null where something may be.
    /// </summary>
    public static string? NoWrites(Place place, PlacesRead places, FilesContext context) =>
        PlacesPane.IsOpl(place, context) && OplHold.Unknown(context.Setup.Info, tellsOfSetting: true) is { } why && OplHold.NamesAnother(context.Setup.Info, places.Disk) ? why : null;
}
