using System.Globalization;
using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Setup;

/// <summary>
/// One row of PS2 Setup's OPL tab as the tab shows it: whether it shows, whether it can be changed, whether its value
/// differs from the file's (the amber bar), the line under it (in AppWarn when <see cref="NoteIsWarning"/>, else muted;
/// empty for none) and its control's tooltip (empty for none). A row that hides may still have a note, which the tab
/// shows in its place: <see cref="OplForm.Network"/>'s while ETH Start Mode is Off, <see cref="OplForm.BdmHdd"/>'s at
/// the end of GAMES AND APPS while an OPL on the PS2 doesn't have the setting.
/// </summary>
public sealed record OplRow(bool Visible, bool Enabled, bool Changed, string Note, bool NoteIsWarning, string ToolTip);

/// <summary>A field of NETWORK SETTINGS, for its changed mark (<see cref="OplForm.NetChanged"/>).</summary>
public enum OplNetField
{
    /// <summary>IP Address Type: Static or DHCP.</summary>
    Dhcp,

    Ip,

    Mask,

    Gateway,

    /// <summary>DNS Server.</summary>
    Dns,

    /// <summary>The SMB server's Address Type: IP or NetBIOS.</summary>
    NetBios,

    /// <summary>The SMB server's Address: its IP or its NetBIOS name, by its address type.</summary>
    SmbAddress,

    Port,

    Share,

    User,

    Password,
}

/// <summary>
/// PS2 Setup's OPL tab as the user edits it: the settings file OPL reads (<see cref="Choice"/>), the OPLs on the PS2
/// (<see cref="Builds"/>), the values as read (<see cref="Read"/>, <see cref="ReadNet"/>) and as edited
/// (<see cref="Now"/>, <see cref="NowNet"/>), each row's state and words, and the files a save writes
/// (<see cref="Files"/>). It is immutable: each <c>With…</c> gives a new one. It judges only the PS2 it was read from,
/// so the Start-up menu tab's unsaved edits never count; a read after a save gives it a new one (<see cref="Rebase"/>).
/// </summary>
/// <remarks>
/// The rules are the design's ("The controls", "Rules that keep every value valid", "Settings an OPL on the PS2 doesn't
/// know", "Network and SMB", "Loadout Bay stays reachable"), each as OPL itself does it. The file's place locks a start
/// mode on Auto, also for the file a save will make, and a locked value is never written; a setting an OPL on the PS2
/// doesn't have (HDD (GPT/MBR)) keeps its value as read and is never written either. While ETH Start Mode is Off the
/// network settings stay as they are. Off for Applications or HDD (APA) Start Mode is refused when the save it makes
/// would leave no way to start Loadout Bay (<see cref="BayWays.Refuses"/>), judged once per form.
/// </remarks>
public sealed class OplForm
{
    private const string HddLocked = "Stays on Auto: OPL reads this settings file from the hard disk, so it must look there as soon as it starts.";

    private const string BdmLocked = "Stays on Auto: OPL reads this settings file from the USB stick, so it must look there as soon as it starts.";

    private const string HddOff = "OPL won't list the games and apps on the hard disk";

    private const string AppsOff = "OPL won't show its Apps tab.";

    private const string AppsTab = "OPL's Apps tab";

    private const string EthOff = "OPL uses its network settings only for ETH Games, so they stay as they are.";

    private const string ILinkTip = "iLink: a drive on the i.LINK port of early PS2s.";

    private const string Mx4sioTip = "MX4SIO: an SD card adapter in memory card slot 2.";

    private const string BdmHddTip = "HDD (GPT/MBR): a hard disk inside the PS2 that a PC formatted.";

    private const string OneMode = ": OPL uses one hard disk mode at a time.";

    private const string Refusal = "Off would leave no way to start Loadout Bay";

    private const string BarDefault = "OPL uses these the next time it starts.";

    private const string NoPlace = "Put a memory card in slot 1 and Connect again: OPL's settings go there.";

    private const string Incomplete = "Type four numbers, such as 192.168.0.10.";

    private const string BdmHddName = "HDD (GPT/MBR)";

    // Why HDD (GPT/MBR) is greyed when Loadout can't tell which OPLs have it: one it doesn't know, or none it sees.
    private const string CantTellBdmHdd = "Loadout can't tell whether every OPL on the PS2 has " + BdmHddName + ", so it leaves it as it is.";

    private const string Differently = " number ETH Games and HDD Games differently, so only these two can be chosen";

    private readonly Context _context;

    private readonly bool _netIncomplete;

    // The menu whose start mode went Off while it was Default Menu, which moved Default Menu on; null for none.
    private readonly OplMenu? _movedFrom;

    private readonly bool _appsOffRefused;

    private readonly bool _hddOffRefused;

    // The latest read, when it found the memory card or the USB stick of the form's settings file out of the PS2 (or the
    // hard disk out of reach) and the form kept its changes for that file (Rebase); null otherwise.
    private readonly SetupSnapshot? _later;

    private OplForm(Context context, OplValues now, OplNetValues nowNet, bool netIncomplete, OplMenu? movedFrom, (bool Apps, bool Hdd)? refused, SetupSnapshot? later = null)
    {
        _context = context;
        Now = now;
        NowNet = nowNet;
        _netIncomplete = netIncomplete;
        _movedFrom = movedFrom;
        (_appsOffRefused, _hddOffRefused) = refused
            ?? (OffRefused(now with { Apps = OplStartMode.Off }), context.Choice.Lock != OplLock.HddAuto && OffRefused(now with { Hdd = OplStartMode.Off }));
        _later = later;
    }

    /// <summary>The settings file the tab shows and changes, and the network file (<see cref="OplFiles.Choose"/>).</summary>
    public OplChoice Choice => _context.Choice;

    /// <summary>The OPLs on the PS2, which decide what can be chosen and the labels.</summary>
    public OplBuilds Builds => _context.Builds;

    /// <summary>
    /// The place chosen for a new settings file in "Where should OPL's settings go?" (<see cref="WithNewPlace"/>), which
    /// counts as one change; null for Loadout's own place, and once OPL reads a file or the place is no longer offered.
    /// </summary>
    public OplPlace? NewPlace => Choice.Chosen ? Choice.Place : null;

    /// <summary>The places for a new settings file, as the read found the PS2 (<see cref="OplFiles.Places"/>); none while OPL reads a file.</summary>
    public OplPlaces Places => _context.Places;

    /// <summary>
    /// True when O2's note ends with "Choose another place…": OPL has no settings file anywhere it looks, two places or
    /// more are offered, and the form isn't kept for a device that is out (<see cref="Away"/>).
    /// </summary>
    public bool OffersPlaces => Choice.Path is null && Away is null && Places.Any;

    /// <summary>
    /// The form with Save's new settings file in <paramref name="place"/>, one of <see cref="Places"/>: Loadout's own place
    /// puts it back, another counts as one change (<see cref="NewPlace"/>), and the lock, O2's note and the network file
    /// follow it. Every value the page showed stays, also one the old place's lock held on Auto, which is then unlocked and
    /// a change from OPL's default there that Save names; so a place never quietly turns Hard disk games back to OPL's Off,
    /// which would hide the hard disk's games and Loadout Bay. The new place's lock holds its own value on Auto, and the
    /// result is judged as any edit's (<see cref="BayWays.Refuses"/>). A place not offered gives this form.
    /// </summary>
    public OplForm WithNewPlace(OplPlace place)
    {
        if (!OffersPlaces || Places.Offered.FirstOrDefault(offer => offer.Place == place) is not { } offer)
        {
            return this;
        }

        var context = new Context(_context.Snapshot, offer.Recommended ? null : place);
        if (string.Equals(context.Choice.NewPath, Choice.NewPath, StringComparison.OrdinalIgnoreCase))
        {
            return this;
        }

        return new OplForm(context, Fixed(context, Now), NowNet, _netIncomplete, _movedFrom, null);
    }

    /// <summary>The values as read, as OPL reads them, with the file's lock applied (HDD (APA) or BDM Start Mode on Auto).</summary>
    public OplValues Read => _context.Read;

    /// <summary>The network values as read: those OPL uses now (<see cref="OplChoice.NetworkValues"/>).</summary>
    public OplNetValues ReadNet => _context.ReadNet;

    /// <summary>The values as edited.</summary>
    public OplValues Now { get; }

    /// <summary>The network values as edited.</summary>
    public OplNetValues NowNet { get; }

    /// <summary>True while an address box is left half empty (<see cref="WithNetIncomplete"/>).</summary>
    public bool NetIncomplete => _netIncomplete;

    /// <summary>The design's O5: no OPL on the PS2 and no settings file, so the tab shows its card instead.</summary>
    public bool NoOpl => !Builds.Any && Choice.Path is null;

    /// <summary>
    /// The place of the settings file the changes were made for while the latest read found its memory card or USB stick
    /// out of the PS2 (or the hard disk out of reach): the form keeps that file and the changes (<see cref="Rebase"/>), so
    /// Save can only write that file, and its read first says O13 until the device is back; null otherwise, and once no
    /// change is left to keep (the form then is the latest read's, as <see cref="With"/> and <see cref="Undo"/> give it).
    /// </summary>
    public OplPlace? Away => _later is not null && CanUndo && SettingsPath is { } path ? OplFiles.PlaceOf(path) : null;

    /// <summary>BDM Start Mode: on Auto and disabled for a file on the USB stick, its note also its segments' tooltip.</summary>
    public OplRow Bdm => new(
        true,
        Editable && Choice.Lock != OplLock.BdmAuto,
        Now.Bdm != Read.Bdm,
        Choice.Lock == OplLock.BdmAuto ? BdmLocked : string.Empty,
        false,
        Choice.Lock == OplLock.BdmAuto ? BdmLocked : string.Empty);

    /// <summary>BDM Devices, the row of iLink, MX4SIO and HDD (GPT/MBR): shown only while BDM Start Mode isn't Off.</summary>
    public OplRow BdmDevices => new(
        Now.Bdm != OplStartMode.Off,
        Editable,
        Now.ILink != Read.ILink || Now.Mx4sio != Read.Mx4sio || Now.BdmHdd != Read.BdmHdd,
        string.Empty,
        false,
        string.Empty);

    /// <summary>The iLink box, with its tooltip.</summary>
    public OplRow ILink => new(Now.Bdm != OplStartMode.Off, Editable, Now.ILink != Read.ILink, string.Empty, false, ILinkTip);

    /// <summary>The MX4SIO box, with its tooltip.</summary>
    public OplRow Mx4sio => new(Now.Bdm != OplStartMode.Off, Editable, Now.Mx4sio != Read.Mx4sio, string.Empty, false, Mx4sioTip);

    /// <summary>
    /// The HDD (GPT/MBR) box: while an OPL on the PS2 doesn't have it, shown read-only with its value as read, its tooltip
    /// why ("OPL 1.1 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is."), and for an OPL Loadout knows lacks it
    /// that note at the end of GAMES AND APPS too, also beside an OPL it doesn't know; only when no OPL Loadout knows lacks
    /// it, with one it doesn't know (also in <see cref="UnknownTip"/>) or none it sees, the note is "Loadout can't tell
    /// whether every OPL on the PS2 has HDD (GPT/MBR), so it leaves it as it is.";
    /// it can't be ticked while HDD (APA) Start Mode isn't Off, as OPL uses one hard disk mode at a time, which its note
    /// then says too, and while it is ticked it can always be unticked, also when a file has both modes on.
    /// </summary>
    public OplRow BdmHdd
    {
        get
        {
            var canTick = Now.Hdd == OplStartMode.Off;
            var enabled = Editable && Builds.KnowsBdmHdd && (canTick || Now.BdmHdd);
            var hidden = HiddenBdmHdd();
            var toolTip = !Builds.KnowsBdmHdd ? (hidden.Length > 0 ? hidden : CantTellBdmHdd)
                : canTick || Now.BdmHdd ? BdmHddTip
                : Choice.Lock == OplLock.HddAuto ? PlainLabel(nameof(Hdd)) + " stays on Auto, as OPL reads its settings file from the hard disk" + OneMode
                : "Turn " + PlainLabel(nameof(Hdd)) + " off first" + OneMode;

            // No setting is greyed without a line saying why (U6): an OPL Loadout knows lacks it, also beside one it doesn't
            // know, else that Loadout can't tell, else the other hard disk mode, while the box shows.
            var note = !Builds.KnowsBdmHdd ? KnownLackingBdmHdd() ?? CantTellBdmHdd
                : enabled || !Editable || Now.Bdm == OplStartMode.Off ? string.Empty
                : Choice.Lock == OplLock.HddAuto ? BdmHddName + " stays off while " + PlainLabel(nameof(Hdd)) + " stays on Auto" + OneMode
                : "To turn " + BdmHddName + " on, turn " + PlainLabel(nameof(Hdd)) + " off first" + OneMode;
            return new OplRow(
                Now.Bdm != OplStartMode.Off,
                enabled,
                Now.BdmHdd != Read.BdmHdd,
                note,
                false,
                toolTip);
        }
    }

    /// <summary>
    /// The one line under the Settings file row while an OPL Loadout doesn't know is on the PS2: "An OPL that Loadout
    /// doesn't know is on the PS2, so only the settings every OPL has are shown."; empty otherwise. Where the only such OPL is the copy in
    /// the partition OPL left, which a menu starts until Finish, it says that (<see cref="FilesTexts.OplStartsFromOld"/>).
    /// </summary>
    public string UnknownNote => !Builds.AnyUnknown ? string.Empty
        : Builds.All.All(build => build.Known || build.Old is not null) && Builds.All.First(build => !build.Known).Old is { } old
            ? FilesTexts.OplStartsFromOld(old.Menu.Title, old.Menu.IsButtons, BayWire.NameText(old.Partition))
            : "An OPL that Loadout doesn't know is on the PS2, so only the settings every OPL has are shown.";

    /// <summary>
    /// The (i) beside <see cref="UnknownNote"/>: what that means here, each part only where it applies: "It may number
    /// ETH Games and HDD Games differently, so Default Menu offers only BDM Games and Apps." and "It may not have HDD
    /// (GPT/MBR), so Loadout leaves that setting as it is."; empty without such an OPL.
    /// </summary>
    public string UnknownTip
    {
        get
        {
            if (!Builds.AnyUnknown)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            if (Builds.Numbering == OplNumbering.Mixed)
            {
                parts.Add("It may number ETH Games and HDD Games differently, so Default Menu offers only BDM Games and Apps.");
            }

            if (!Builds.KnowsBdmHdd)
            {
                parts.Add("It may not have " + BdmHddName + ", so Loadout leaves that setting as it is.");
            }

            return string.Join(" ", parts);
        }
    }

    /// <summary>
    /// The muted line under Applications Start Mode: "OPL's Apps tab, where Loadout Bay is." while Loadout Bay is in OPL's
    /// Apps on the hard disk (<see cref="BayWays.BayIsInOplsApps"/>), else "OPL's Apps tab.".
    /// </summary>
    public string AppsLine => _context.BayInApps ? AppsTab + ", where Loadout Bay is." : AppsTab + ".";

    /// <summary>
    /// HDD (APA) Start Mode: on Auto and disabled for a file on the hard disk, its note also its segments' tooltip;
    /// disabled while HDD (GPT/MBR) is on, as OPL's own menu has it whatever BDM Start Mode is (gui.c), with the way to
    /// that box in its note while BDM Start Mode is Off and the box hidden; else its note the refusal while Off is refused
    /// (<see cref="HddRefusal"/>), or what Off does while it is chosen.
    /// </summary>
    public OplRow Hdd
    {
        get
        {
            var locked = Choice.Lock == OplLock.HddAuto;
            var other = !locked && Builds.KnowsBdmHdd && Now.BdmHdd;
            var hidden = other && Now.Bdm == OplStartMode.Off;
            var note = locked ? HddLocked
                : hidden ? BdmHddName + " is on: to change this, turn " + PlainLabel(nameof(Bdm)) + " on, then turn off " + BdmHddName + " under " + Label(nameof(BdmDevices)) + "."
                : _hddOffRefused ? HddRefusal
                : Now.Hdd == OplStartMode.Off ? HddOff + (_context.BayInApps ? ", Loadout Bay's among them." : ".")
                : other && Editable ? "Turn off " + BdmHddName + " first" + OneMode
                : string.Empty;
            return new OplRow(
                true,
                Editable && !locked && !other,
                Now.Hdd != Read.Hdd,
                note,
                _hddOffRefused && Now.Hdd == OplStartMode.Off && note == HddRefusal,
                locked ? HddLocked : other ? "Turn off " + BdmHddName + " first" + OneMode : string.Empty);
        }
    }

    /// <summary>ETH Start Mode; while it is Off, <see cref="Network"/> hides with its own note.</summary>
    public OplRow Eth => new(true, Editable, Now.Eth != Read.Eth, string.Empty, false, string.Empty);

    /// <summary>
    /// Applications Start Mode: its note the refusal while Off is refused (<see cref="AppsRefusal"/>), else, while Off is
    /// chosen, what Off does, and with no way yet to start Loadout Bay while it is in OPL's Apps, what On would do.
    /// </summary>
    public OplRow Apps
    {
        get
        {
            var note = _appsOffRefused ? AppsRefusal
                : Now.Apps == OplStartMode.Off ? AppsOff + NoWayYet()
                : string.Empty;
            return new OplRow(true, Editable, Now.Apps != Read.Apps, note, _appsOffRefused && Now.Apps == OplStartMode.Off, string.Empty);
        }
    }

    /// <summary>
    /// Default Menu: its note says where it moved when its menu's start mode went Off; in AppWarn, that the menu chosen
    /// has its start mode Off, so OPL can't open on it ("Default Menu is Apps, but Apps is off, so OPL can't open on it.
    /// Turn it on, or choose another page."); else, in one line, why each other menu offered is greyed out ("BDM Games
    /// needs USB games on; HDD Games needs Hard disk games on."); and why only two menus can be chosen when the OPLs on
    /// the PS2 that Loadout knows number them differently.
    /// </summary>
    public OplRow DefaultMenu
    {
        get
        {
            var chosenOff = !IsOn(Now, Now.DefaultMenu) && MenuChoices.Contains(Now.DefaultMenu);
            var greyed = MenuChoices.Where(menu => menu != Now.DefaultMenu && menu != _movedFrom && !IsOn(Now, menu))
                .Select((menu, at) => (at == 0 ? "OPL's " : "its ") + MenuName(menu) + " page needs " + PlainLabel(RowOf(menu)) + " on")
                .ToList();
            var why = chosenOff
                ? "Default Menu is " + MenuName(Now.DefaultMenu) + ", but " + PlainLabel(RowOf(Now.DefaultMenu)) + " is off, so OPL can't open on it. Turn it on, or choose another page."
                : greyed.Count > 0 ? string.Join("; ", greyed) + "."
                : string.Empty;
            return new OplRow(
                true,
                Editable,
                Now.DefaultMenu != Read.DefaultMenu,
                string.Join(" ", new[] { MovedNote(), why, NumberingNote() }.Where(note => note.Length > 0)),
                chosenOff,
                string.Empty);
        }
    }

    /// <summary>Remember Last Played Game.</summary>
    public OplRow RememberLast => new(true, Editable, Now.RememberLast != Read.RememberLast, string.Empty, false, string.Empty);

    /// <summary>
    /// NETWORK SETTINGS as a whole: shown only while ETH Start Mode isn't Off, with OPL's line in its place while it is;
    /// disabled, with its line in AppWarn, when the network file can't be changed (<see cref="OplChoice.NetworkBlocked"/>);
    /// else its note the line under the heading (<see cref="OplChoice.NetworkNote"/>).
    /// </summary>
    public OplRow Network => new(
        Now.Eth != OplStartMode.Off,
        NetEditable,
        NetworkChanges.Count > 0,
        Now.Eth == OplStartMode.Off ? EthOff : Choice.NetworkBlocked ?? Choice.NetworkNote,
        Now.Eth != OplStartMode.Off && Choice.NetworkBlocked is not null,
        string.Empty);

    /// <summary>IP Address, Mask, Gateway and DNS Server: shown only with Static.</summary>
    public OplRow StaticRows => new(
        Now.Eth != OplStartMode.Off && !NowNet.Dhcp,
        NetEditable,
        NetChanged(OplNetField.Ip) || NetChanged(OplNetField.Mask) || NetChanged(OplNetField.Gateway) || NetChanged(OplNetField.Dns),
        string.Empty,
        false,
        string.Empty);

    /// <summary>The SMB server's address: its IP or its NetBIOS name, by the address type.</summary>
    public OplRow SmbAddress => new(Now.Eth != OplStartMode.Off, NetEditable, NetChanged(OplNetField.SmbAddress), string.Empty, false, string.Empty);

    /// <summary>False while Off for Applications Start Mode is refused, as the save would leave no way to start Loadout Bay.</summary>
    public bool AppsOffEnabled => !_appsOffRefused;

    /// <summary>False while Off for HDD (APA) Start Mode is refused, as the save would leave no way to start Loadout Bay.</summary>
    public bool HddOffEnabled => !_hddOffRefused;

    /// <summary>
    /// Why Off for Applications Start Mode is refused, for its tooltip and the row's note, which stands muted while another mode is chosen, as nothing is
    /// wrong then, and amber where Off is, as after a save on the Start-up menu tab: "Off would leave no way to start Loadout Bay: first add it to Free HDBoot's menu on the Start-up menu tab."; empty while it isn't.
    /// </summary>
    public string AppsRefusal => _appsOffRefused ? Refusal + (_context.FinishFirst is null ? _context.AddFirst : ": press Finish on the Files tab first") + "." : string.Empty;

    /// <summary>Why Off for HDD (APA) Start Mode is refused, as <see cref="AppsRefusal"/>; empty while it isn't.</summary>
    public string HddRefusal => _hddOffRefused ? Refusal + (_context.FinishFirst is null ? _context.AddFirst : ": press Finish on the Files tab first") + "." : string.Empty;

    /// <summary>
    /// The menus Default Menu offers, in OPL's order: all four, or only BDM Games and Apps when the OPLs on the PS2 number
    /// the others differently (<see cref="OplNumbering.Mixed"/>), with the value read too when it is one of those.
    /// </summary>
    public IReadOnlyList<OplMenu> MenuChoices => _context.MenuChoices;

    /// <summary>
    /// The settings a save changes, counting each network setting, and a place chosen for a new file as one; the tab's
    /// dot and questions take it.
    /// </summary>
    public int Changes => SettingsChanges.Count + NetworkChanges.Count + (NewPlace is null ? 0 : 1);

    /// <summary>
    /// True when Save may save: some change, a place for the file (not O3), no address box left half empty, and no Off
    /// that would leave no way to start Loadout Bay.
    /// </summary>
    public bool CanSave => Changes > 0 && SettingsPath is not null && !NetWaits && !RefusedNow;

    /// <summary>
    /// True when Undo changes has something to put back: a change a save would make (<see cref="Changes"/>), or an address
    /// box left half empty while it shows. Values kept but hidden (network settings while ETH Start Mode is Off, a static
    /// address with DHCP, the SMB address of the type not chosen) count for nothing.
    /// </summary>
    public bool CanUndo => Changes > 0 || NetWaits;

    /// <summary>
    /// The save bar's line: "OPL uses these the next time it starts.", or why Save stays off where no single control can
    /// show it: O3's line with no place for a new file, or "Type four numbers, such as 192.168.0.10." for an address box
    /// left half empty; while <see cref="Away"/>, O13's words, "Memory card 1 isn't in the PS2. Put it back and choose Save
    /// again.", with Save on.
    /// </summary>
    public string BarLine => SettingsPath is null && Choice.Blocked is null ? NoPlace : NetWaits ? Incomplete : Away is { } away ? AwayLine(away) : BarDefault;

    /// <summary>True when <see cref="BarLine"/> is a reason Save stays off, or O13's while <see cref="Away"/>, shown in AppWarn.</summary>
    public bool BarLineIsWarning => !string.Equals(BarLine, BarDefault, StringComparison.Ordinal);

    /// <summary>The <c>key=value</c> changes a save makes in <c>conf_opl.cfg</c>, without locked or hidden values.</summary>
    internal IReadOnlyList<KeyValuePair<string, string>> SettingsChanges => SettingsChangesOf(Now);

    /// <summary>
    /// The <c>key=value</c> changes a save makes in <c>conf_network.cfg</c>: of the values shown (<see cref="ShownNet"/>),
    /// none while ETH Start Mode is Off; they hold the SMB password: never show them.
    /// </summary>
    internal IReadOnlyList<KeyValuePair<string, string>> NetworkChanges =>
        Editable && Choice.NetworkBlocked is null && Now.Eth != OplStartMode.Off ? OplSettings.NetChanges(ReadNet, ShownNet) : [];

    /// <summary>
    /// The network values as edited, with the fields the tab hides as read: the static address while IP Address Type is
    /// DHCP, and of the SMB server's IP and NetBIOS name the one its address type doesn't use. What was typed there stays
    /// in <see cref="NowNet"/>, so it shows again when the field does, but it is neither counted nor written.
    /// </summary>
    internal OplNetValues ShownNet => NowNet with
    {
        Ip = NowNet.Dhcp ? ReadNet.Ip : NowNet.Ip,
        Mask = NowNet.Dhcp ? ReadNet.Mask : NowNet.Mask,
        Gateway = NowNet.Dhcp ? ReadNet.Gateway : NowNet.Gateway,
        Dns = NowNet.Dhcp ? ReadNet.Dns : NowNet.Dns,
        SmbIp = NowNet.NetBios ? ReadNet.SmbIp : NowNet.SmbIp,
        SmbName = NowNet.NetBios ? NowNet.SmbName : ReadNet.SmbName,
    };

    private bool Editable => Choice.Blocked is null;

    private bool NetEditable => Editable && Choice.NetworkBlocked is null;

    // The settings file a save writes: the one OPL reads, or the one Save makes; null for none (O3).
    private string? SettingsPath => Choice.Path ?? Choice.NewPath;

    // O13's words for the bar while the file's device is out: its headline, then its advice ("Put it back and choose Save
    // again."), as nothing was tried.
    private static string AwayLine(OplPlace place)
    {
        var (headline, detail) = OplTexts.CardOut(place);
        const string Nothing = "Nothing changed. ";
        return headline + ". " + (detail.StartsWith(Nothing, StringComparison.Ordinal) ? detail[Nothing.Length..] : detail);
    }

    // True when the device of a file at path is in the PS2 as the read found it: its memory card or the USB stick, or for
    // the hard disk, OPL's partition seen.
    private static bool DeviceIn(SetupSnapshot snapshot, string path) => OplFiles.PlaceOf(path) switch
    {
        OplPlace.Card1 => snapshot.Card1,
        OplPlace.Card2 => snapshot.Card2,
        OplPlace.Stick => snapshot.Stick,
        _ => snapshot.HasOplPartition,
    };

    // An address box left half empty keeps Save off while the network settings show and can be changed.
    private bool NetWaits => _netIncomplete && Now.Eth != OplStartMode.Off && NetEditable;

    // The values as edited would leave no way to start Loadout Bay: an Off that is refused, chosen anyway (as after a
    // read that took away the way the form leaned on).
    private bool RefusedNow => (Now.Apps == OplStartMode.Off && _appsOffRefused) || (Now.Hdd == OplStartMode.Off && _hddOffRefused);

    /// <summary>The form for the PS2 <paramref name="snapshot"/> holds, with every value as read.</summary>
    public static OplForm From(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var context = new Context(snapshot);
        return new OplForm(context, context.Read, context.ReadNet, false, null, null);
    }

    /// <summary>
    /// The form with these values: a locked value stays on Auto, a hidden one as read; turning off the start mode of the
    /// menu that is Default Menu moves Default Menu to the first menu offered that is still on, in OPL's order (with every
    /// mode Off it stays).
    /// </summary>
    public OplForm With(OplValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var next = Fixed(_context, values);
        var moved = _movedFrom;
        if (next.DefaultMenu != Now.DefaultMenu)
        {
            moved = null;
        }
        else if (IsOn(Now, Now.DefaultMenu) && !IsOn(next, next.DefaultMenu)
            && _context.Offered.Where(menu => IsOn(next, menu)).Select(menu => (OplMenu?)menu).FirstOrDefault() is { } first)
        {
            moved = next.DefaultMenu;
            next = next with { DefaultMenu = first };
        }

        // Only Applications and HDD (APA) Start Mode decide a way to start Loadout Bay.
        (bool, bool)? refused = next.Apps == Now.Apps && next.Hdd == Now.Hdd ? (_appsOffRefused, _hddOffRefused) : null;
        return Settled(new OplForm(_context, next, NowNet, _netIncomplete, moved, refused, _later));
    }

    /// <summary>The form with these network values.</summary>
    public OplForm WithNet(OplNetValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Settled(new OplForm(_context, Now, values, _netIncomplete, _movedFrom, (_appsOffRefused, _hddOffRefused), _later));
    }

    /// <summary>The form with an address box left half empty (true), which keeps Save off with its line, or not.</summary>
    public OplForm WithNetIncomplete(bool incomplete) =>
        Settled(new OplForm(_context, Now, NowNet, incomplete, _movedFrom, (_appsOffRefused, _hddOffRefused), _later));

    /// <summary>
    /// The form with every value as read: Undo changes. While <see cref="Away"/>, with no change left to keep for that
    /// file, it is the latest read's form, of the file OPL reads now.
    /// </summary>
    public OplForm Undo() => _later is { } later ? From(later) : Choice.Wanted is not null ? From(_context.Snapshot) : new(_context, Read, ReadNet, false, null, null);

    /// <summary>
    /// The form for a new read of the PS2 (after the file changed on the PS2, O14, and after the other tab's save), with
    /// this form's changed values applied over it: a value the user didn't change takes the new read's. When the new read
    /// chooses another settings file than the one the changes were made for (<see cref="SameFile"/>: another device or
    /// path, as the card's file gone after a save cut short leaves the hard disk's), they are dropped, not applied, and
    /// the form is the new read's as read (<see cref="OplTexts.Dropped"/> says so). But while the new read finds the
    /// memory card or the USB stick of that file out of the PS2 (or the hard disk out of reach), the changes are kept on
    /// this form, for that file (<see cref="Away"/>): a save can only write that file, its read first says O13 while the
    /// device is out, and once a read finds it back the changes go over the file, or are dropped when OPL reads another.
    /// </summary>
    public OplForm Rebase(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (CanUndo && SettingsPath is { } path && !DeviceIn(snapshot, path))
        {
            return new OplForm(_context, Now, NowNet, _netIncomplete, _movedFrom, (_appsOffRefused, _hddOffRefused), snapshot);
        }

        // A place chosen for a new file stays while it is still offered, also through a read for which it was Loadout's own
        // (memory card 2 while memory card 1 was out); else the read's own choice decides.
        var context = new Context(snapshot, Choice.Wanted);
        if (!SameFile(context.Choice))
        {
            return new OplForm(context, context.Read, context.ReadNet, false, null, null);
        }

        var (values, net) = Over(context);
        return new OplForm(context, values, net, _netIncomplete, _movedFrom, null);
    }

    // This form's changed values over another context's read: a value the user didn't change takes that read's, and a
    // value its place locks stays on Auto.
    private (OplValues Values, OplNetValues Net) Over(Context context)
    {
        OplValues was = Read, now = Now, fresh = context.Read;
        var values = Fixed(context, new OplValues(
            Keep(was.Bdm, now.Bdm, fresh.Bdm),
            Keep(was.ILink, now.ILink, fresh.ILink),
            Keep(was.Mx4sio, now.Mx4sio, fresh.Mx4sio),
            Keep(was.BdmHdd, now.BdmHdd, fresh.BdmHdd),
            Keep(was.Hdd, now.Hdd, fresh.Hdd),
            Keep(was.Eth, now.Eth, fresh.Eth),
            Keep(was.Apps, now.Apps, fresh.Apps),
            Keep(was.DefaultMenu, now.DefaultMenu, fresh.DefaultMenu),
            Keep(was.RememberLast, now.RememberLast, fresh.RememberLast)));
        OplNetValues wasNet = ReadNet, nowNet = NowNet, freshNet = context.ReadNet;
        var net = new OplNetValues(
            Keep(wasNet.Dhcp, nowNet.Dhcp, freshNet.Dhcp),
            Keep(wasNet.Ip, nowNet.Ip, freshNet.Ip),
            Keep(wasNet.Mask, nowNet.Mask, freshNet.Mask),
            Keep(wasNet.Gateway, nowNet.Gateway, freshNet.Gateway),
            Keep(wasNet.Dns, nowNet.Dns, freshNet.Dns),
            Keep(wasNet.NetBios, nowNet.NetBios, freshNet.NetBios),
            Keep(wasNet.SmbIp, nowNet.SmbIp, freshNet.SmbIp),
            Keep(wasNet.SmbName, nowNet.SmbName, freshNet.SmbName),
            Keep(wasNet.Port, nowNet.Port, freshNet.Port),
            Keep(wasNet.Share, nowNet.Share, freshNet.Share),
            Keep(wasNet.User, nowNet.User, freshNet.User),
            Keep(wasNet.Password, nowNet.Password, freshNet.Password));
        return (values, net);
    }

    /// <summary>
    /// True when <paramref name="choice"/>, a new read's, is for the same settings file as this form, the one OPL reads or
    /// the one Save makes, in any case; or when this form has none (O3), as changes made with no place for a file are made
    /// for no file. A form with a file and a read with none (O3) are for different files.
    /// </summary>
    public bool SameFile(OplChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return SettingsPath is not { } was || ((choice.Path ?? choice.NewPath) is { } now && string.Equals(was, now, StringComparison.OrdinalIgnoreCase));
    }

    // A form kept for a file whose device is out (Rebase) that has no change left to keep follows the latest read.
    private static OplForm Settled(OplForm form) => form._later is { } later && !form.CanUndo ? From(later) : form;

    /// <summary>
    /// The bytes of each file a save writes, by path, in the order they are written (the dictionary's insertion order):
    /// <c>conf_opl.cfg</c> when one of its values changed, <c>conf_network.cfg</c> when one of its values changed. An
    /// existing file changes only the lines of the values changed (<see cref="OplConfigText.With"/>); a new
    /// <c>conf_opl.cfg</c> holds every value shown (<see cref="OplSettings.All"/>), and comes with every network change, as
    /// those show only once ETH Start Mode, Off by OPL's defaults, is on (OPL reads <c>conf_network.cfg</c> only beside
    /// the <c>conf_opl.cfg</c> it finds); a new <c>conf_network.cfg</c> holds every network value
    /// (<see cref="OplSettings.AllNet"/>), so the <c>IPCONFIG.DAT</c> values OPL used carry over. A locked or hidden value
    /// is never changed in them: no network value while ETH Start Mode is Off, no static address with DHCP, and only the
    /// SMB address of the type chosen (<see cref="ShownNet"/>). No value is ever null, as a save never deletes. Empty with
    /// no change, no place for the file (O3), or a tab that is blocked.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]?> Files()
    {
        var files = new Dictionary<string, byte[]?>();
        if (!Editable || SettingsPath is not { } path)
        {
            return files;
        }

        var network = NetworkChanges;
        if (SettingsBytes(Now) is { } settings)
        {
            files[path] = settings;
        }

        if (network.Count > 0 && Choice.NetworkPath is { } networkPath
            && (Choice.NetworkIsNew ? OplConfigText.New(OplSettings.AllNet(ShownNet)) : _context.NetworkText?.With(network)) is { } bytes)
        {
            files[networkPath] = bytes;
        }

        return files;
    }

    /// <summary>The read this form shows (the latest one only through <see cref="Rebase"/>), for the room a stop still needs.</summary>
    internal SetupSnapshot Snapshot => _context.Snapshot;

    /// <summary>True when Loadout Bay is in OPL's Apps on the hard disk (<see cref="BayWays.BayIsInOplsApps"/>), as this form's read found it.</summary>
    internal bool BayInApps => _context.BayInApps;

    /// <summary>
    /// True when a save changes <paramref name="field"/>, for its row's amber bar: never for a field that is hidden (every
    /// one while ETH Start Mode is Off, the static address with DHCP, the SMB address of the type not chosen) nor while the
    /// network settings can't be changed.
    /// </summary>
    public bool NetChanged(OplNetField field) => NetworkChanges.Any(change => IsKeyOf(field, change.Key));

    /// <summary>True when Default Menu can be set to <paramref name="menu"/>: it is offered and its start mode isn't Off.</summary>
    public bool MenuEnabled(OplMenu menu) => Editable && MenuChoices.Contains(menu) && IsOn(Now, menu);

    /// <summary>
    /// Why <paramref name="menu"/> is greyed out, by the start mode it needs, in its plain words and OPL's ("HDD Games
    /// needs Hard disk games (HDD (APA) Start Mode) on."); empty while it isn't.
    /// </summary>
    public string MenuToolTip(OplMenu menu) => IsOn(Now, menu) ? string.Empty : "OPL's " + MenuName(menu) + " page needs " + Named(RowOf(menu)) + " on.";

    /// <summary>
    /// A row's plain name, which leads its label: "USB games", "Hard disk games",
    /// "Network games", "Apps" for the start modes, with OPL's own name (<see cref="Label"/>) beside it; the other rows'
    /// own names.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A name that isn't one of the settings' rows.</exception>
    public string PlainLabel(string row) => row switch
    {
        nameof(Bdm) => "USB games",
        nameof(Hdd) => "Hard disk games",
        nameof(Eth) => "Network games",
        nameof(Apps) => "Apps",
        _ => Label(row),
    };

    /// <summary>
    /// A row as the save question's change lines and the notes that point at it name it: a start mode's plain name with
    /// OPL's in brackets, "USB games (BDM Start Mode)"; another row's own name.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A name that isn't one of the settings' rows.</exception>
    public string Named(string row) => PlainLabel(row) is var plain && plain != Label(row) ? plain + " (" + Label(row) + ")" : plain;

    /// <summary>
    /// A row's label, the TV's: OPL 1.2's ("HDD (APA) Start Mode"), or OPL 1.1's ("HDD Device Start Mode") when the OPLs
    /// on the PS2 are only 1.1s. <paramref name="row"/> is the row's name, as <c>nameof(OplForm.Hdd)</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A name that isn't one of the settings' rows.</exception>
    public string Label(string row) => row switch
    {
        nameof(Bdm) => "BDM Start Mode",
        nameof(BdmDevices) => "BDM Devices",
        nameof(ILink) => "iLink",
        nameof(Mx4sio) => "MX4SIO",
        nameof(BdmHdd) => BdmHddName,
        nameof(Hdd) => Builds.Labels11 ? "HDD Device Start Mode" : "HDD (APA) Start Mode",
        nameof(Eth) => Builds.Labels11 ? "ETH Device Start Mode" : "ETH Start Mode",
        nameof(Apps) => "Applications Start Mode",
        nameof(DefaultMenu) => "Default Menu",
        nameof(RememberLast) => "Remember Last Played Game",
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Not a row of OPL's settings."),
    };

    /// <summary>The label's tooltip: OPL 1.1's label where it differs ("OPL 1.1 calls it HDD Device Start Mode."), shown with OPL 1.2's; else empty.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A name that isn't one of the settings' rows.</exception>
    public string LabelToolTip(string row)
    {
        _ = Label(row);
        return Builds.Labels11 ? string.Empty : row switch
        {
            nameof(Hdd) => "OPL 1.1 calls it HDD Device Start Mode.",
            nameof(Eth) => "OPL 1.1 calls it ETH Device Start Mode.",
            _ => string.Empty,
        };
    }

    /// <summary>A Default Menu choice as the tab and the question name it: "BDM Games", "ETH Games", "HDD Games", "Apps".</summary>
    internal static string MenuName(OplMenu menu) => menu switch
    {
        OplMenu.BdmGames => "BDM Games",
        OplMenu.EthGames => "ETH Games",
        OplMenu.HddGames => "HDD Games",
        _ => "Apps",
    };

    private static OplStartMode ModeOf(OplValues values, OplMenu menu) => menu switch
    {
        OplMenu.BdmGames => values.Bdm,
        OplMenu.EthGames => values.Eth,
        OplMenu.HddGames => values.Hdd,
        _ => values.Apps,
    };

    private static bool IsOn(OplValues values, OplMenu menu) => ModeOf(values, menu) != OplStartMode.Off;

    // A network field's key in conf_network.cfg: the SMB address is either of its two.
    private static bool IsKeyOf(OplNetField field, string key) => field switch
    {
        OplNetField.Dhcp => key == OplSettings.DhcpKey,
        OplNetField.Ip => key == OplSettings.IpKey,
        OplNetField.Mask => key == OplSettings.MaskKey,
        OplNetField.Gateway => key == OplSettings.GatewayKey,
        OplNetField.Dns => key == OplSettings.DnsKey,
        OplNetField.NetBios => key == OplSettings.NetBiosKey,
        OplNetField.SmbAddress => key is OplSettings.SmbIpKey or OplSettings.SmbNameKey,
        OplNetField.Port => key == OplSettings.PortKey,
        OplNetField.Share => key == OplSettings.ShareKey,
        OplNetField.User => key == OplSettings.UserKey,
        _ => key == OplSettings.PasswordKey,
    };

    private static string RowOf(OplMenu menu) => menu switch
    {
        OplMenu.BdmGames => nameof(Bdm),
        OplMenu.EthGames => nameof(Eth),
        OplMenu.HddGames => nameof(Hdd),
        _ => nameof(Apps),
    };

    // The values as the tab can hold them: a locked start mode on Auto, a setting an OPL on the PS2 doesn't have as read.
    private static OplValues Fixed(Context context, OplValues values)
    {
        var result = context.Choice.Lock switch
        {
            OplLock.HddAuto => values with { Hdd = OplStartMode.Auto },
            OplLock.BdmAuto => values with { Bdm = OplStartMode.Auto },
            _ => values,
        };
        return context.Builds.KnowsBdmHdd ? result : result with { BdmHdd = context.Read.BdmHdd };
    }

    // The value a rebased form holds: the user's where it differs from the old read, else the new read's.
    private static T Keep<T>(T was, T now, T fresh) => EqualityComparer<T>.Default.Equals(was, now) ? fresh : now;

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    // The changes of conf_opl.cfg's values that a save writes: none for a blocked tab, never a locked or hidden value.
    private List<KeyValuePair<string, string>> SettingsChangesOf(OplValues values) =>
        Editable ? [.. OplSettings.Changes(Read, values, Builds.Numbering).Where(pair => Writable(pair.Key))] : [];

    // A key a save may write: not the start mode the file's place locks, not HDD (GPT/MBR) while an OPL doesn't have it.
    private bool Writable(string key) =>
        !(key == OplSettings.HddKey && Choice.Lock == OplLock.HddAuto)
        && !(key == OplSettings.BdmKey && Choice.Lock == OplLock.BdmAuto)
        && !(key == OplSettings.BdmHddKey && !Builds.KnowsBdmHdd);

    // The bytes of conf_opl.cfg with these values, or null when a save wouldn't write it: no change, no place, or a tab
    // that is blocked.
    private byte[]? SettingsBytes(OplValues values)
    {
        if (!Editable || SettingsPath is null)
        {
            return null;
        }

        // A place chosen for a new file makes it with OPL's defaults, also with no setting changed.
        var changes = SettingsChangesOf(values);
        if (changes.Count == 0 && NewPlace is null)
        {
            return null;
        }

        return Choice.Path is null
            ? OplConfigText.New([.. OplSettings.All(values, Builds.Numbering).Where(pair => Writable(pair.Key))])
            : _context.Text?.With(changes);
    }

    // True when a save of conf_opl.cfg with these values would be refused, as it would leave no way to start Loadout Bay.
    private bool OffRefused(OplValues values) =>
        SettingsPath is { } path
        && SettingsBytes(values) is { } bytes
        && BayWays.Refuses(_context.Snapshot, new Dictionary<string, byte[]?> { [path] = bytes });

    // " OPL's Apps tab lists Loadout Bay once …", while the PS2 has no way yet to start Loadout Bay and it is in OPL's Apps.
    private string NoWayYet() =>
        !_context.BayInApps || !_context.NoWayYet ? string.Empty
        : " OPL's Apps tab lists Loadout Bay once " + PlainLabel(nameof(Apps))
            + (Now.Hdd == OplStartMode.Off ? " and " + PlainLabel(nameof(Hdd)) + " are on." : " is on.");

    private string MovedNote() =>
        _movedFrom is { } from && !IsOn(Now, from) && Now.DefaultMenu != from
            ? "Default Menu is now " + MenuName(Now.DefaultMenu) + ", as " + MenuName(from) + " is off."
            : string.Empty;

    // Why Default Menu offers only BDM Games and Apps, naming an OPL of each numbering ("OPL 1.1 and OPL 1.2 beta 2271",
    // or betas Loadout knows only by their downloads' days by the day the numbering changed); for an OPL Loadout doesn't
    // know, UnknownTip says it.
    private string NumberingNote()
    {
        if (Builds.Numbering != OplNumbering.Mixed || !Builds.Any || Builds.AnyUnknown)
        {
            return string.Empty;
        }

        var old = Builds.All.First(build => !build.NewNumbering);
        var numbersNew = Builds.All.First(build => build.NewNumbering);
        return old.Name != numbersNew.Name ? old.Name + " and " + numbersNew.Name + Differently + " for both."
            : "OPL 1.2 betas built before and after " + Day(OplBuilds.NewNumberingSince) + Differently + " for both.";
    }

    // Why HDD (GPT/MBR) hides: an OPL Loadout knows doesn't have it (KnownLackingBdmHdd), else that one it doesn't know
    // may not.
    private string HiddenBdmHdd() =>
        Builds.KnowsBdmHdd || !Builds.Any ? string.Empty
        : KnownLackingBdmHdd() ?? "An OPL that Loadout doesn't know may not have " + BdmHddName + ", so Loadout leaves it as it is.";

    // The OPL on the PS2 Loadout knows doesn't have HDD (GPT/MBR), by name: OPL 1.1 first, then one told by its version
    // ("OPL 1.2 beta 2169") or by its download's day ("OPL 1.2 beta built 26 Dec 2024"); null for none.
    private string? KnownLackingBdmHdd()
    {
        if (Builds.KnowsBdmHdd || !Builds.Any)
        {
            return null;
        }

        const string Rest = " doesn't have " + BdmHddName + ", so Loadout leaves it as it is.";
        if (Builds.All.Any(build => build.Known && build.Is11))
        {
            return "OPL 1.1" + Rest;
        }

        return Builds.All.FirstOrDefault(build => build.Known && !build.HasBdmHdd) is { } lacking
            ? (lacking.Built is { } built ? lacking.Name + " built " + Day(built) : lacking.Name) + Rest
            : null;
    }

    // What a form takes from one read of the PS2: the file, the OPLs, the values as read, and what the rules need.
    private sealed class Context
    {
        private readonly Lazy<string> _addFirst;

        private readonly Lazy<string?> _finishFirst;

        private readonly Lazy<bool> _noWayYet;

        private readonly Lazy<OplPlaces> _places;

        public Context(SetupSnapshot snapshot, OplPlace? newPlace = null)
        {
            Snapshot = snapshot;
            Builds = OplBuilds.Of(snapshot);
            Choice = OplFiles.Choose(snapshot, Builds, newPlace);
            _places = new Lazy<OplPlaces>(() => OplFiles.Places(snapshot, Builds));
            Text = Choice.Path is { } path && snapshot.File(path).Content is { } content ? OplConfigText.Parse(content) : null;
            NetworkText = !Choice.NetworkIsNew && Choice.NetworkPath is { } network && snapshot.File(network).Content is { } bytes
                ? OplConfigText.Parse(bytes)
                : null;
            var read = OplSettings.Read(Text, Builds.Numbering);
            Read = Choice.Lock switch
            {
                OplLock.HddAuto => read with { Hdd = OplStartMode.Auto },
                OplLock.BdmAuto => read with { Bdm = OplStartMode.Auto },
                _ => read,
            };
            ReadNet = Choice.NetworkValues;
            _noWayYet = new Lazy<bool>(() => !BayWays.Any(snapshot));
            BayInApps = BayWays.BayIsInOplsApps(snapshot);
            Offered = Builds.Numbering == OplNumbering.Mixed ? [OplMenu.BdmGames, OplMenu.Apps] : Enum.GetValues<OplMenu>();
            MenuChoices = [.. Enum.GetValues<OplMenu>().Where(menu => Offered.Contains(menu) || menu == Read.DefaultMenu)];
            _addFirst = new Lazy<string>(() => AddFirstOf(snapshot));
            _finishFirst = new Lazy<string?>(() => OldStarts.KeepsBay(snapshot));
        }

        public SetupSnapshot Snapshot { get; }

        public OplBuilds Builds { get; }

        public OplChoice Choice { get; }

        // The places for a new settings file (none while OPL reads a file).
        public OplPlaces Places => _places.Value;

        // conf_opl.cfg as read; null without one, or one Loadout can't read safely.
        public OplConfigText? Text { get; }

        // The conf_network.cfg OPL reads now; null when Save makes one, or Loadout can't read it.
        public OplConfigText? NetworkText { get; }

        public OplValues Read { get; }

        public OplNetValues ReadNet { get; }

        // No way yet to start Loadout Bay on the PS2, and whether it is in OPL's Apps.
        public bool NoWayYet => _noWayYet.Value;

        public bool BayInApps { get; }

        // The menus Default Menu may move to, and those it offers (with the value read).
        public IReadOnlyList<OplMenu> Offered { get; }

        public IReadOnlyList<OplMenu> MenuChoices { get; }

        // The end of the refusal line: ": first add it to Free HDBoot's menu on the Start-up menu tab", "… to a start-up menu …"
        // with several launchers that can take its item, nothing when none can.
        public string AddFirst => _addFirst.Value;

        // Set while a menu still starts the Loadout Bay in the partition OPL left: adding it to that menu wouldn't help.
        public string? FinishFirst => _finishFirst.Value;

        private static string AddFirstOf(SetupSnapshot snapshot)
        {
            var able = StartupMenus.Of(snapshot).Menus.Where(menu => StartupMenus.CanTakeBay(menu, snapshot)).ToList();
            var launchers = able.Select(menu => menu.Launcher).Distinct(StringComparer.Ordinal).Count();
            return launchers switch
            {
                0 => string.Empty,
                1 => ": first add it to " + able[0].Title + " on the Start-up menu tab",
                _ => ": first add it to a start-up menu on the Start-up menu tab",
            };
        }
    }
}
