using System.Globalization;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>A choice of Default Menu as its segment shows it: whether it is offered, whether it can be chosen, and why not (null for no tooltip).</summary>
public sealed record OplMenuOption(bool Offered, bool Enabled, string? ToolTip);

/// <summary>
/// PS2 Setup's tab "OPL's settings": the form as the user edits it
/// (<see cref="Form"/>, an <see cref="OplForm"/> replaced on every edit, which holds every rule), its Save, Undo changes,
/// Restore previous settings… and O5's Go to Apps. It only holds the edits and calls Core: OplForm for the rows, their
/// changed marks and notes; <see cref="OplTexts"/> for the questions and statuses; <see cref="SetupRestore"/> for the
/// versions; the frame (<see cref="SetupViewModel"/>) for the read, the save and the status. A new read of the page
/// (Connect again, the other tab's save) keeps the edits over it (<see cref="OplForm.Rebase"/>). The SMB password is
/// only ever held in the form: the questions say "Password: changed", and no status or tooltip shows it.
/// </summary>
public sealed class OplTabViewModel : ObservableObject, ISetupTab, IDisposable
{
    private const string RestoreWords = "Restore previous settings…";

    // OPL's own dialog takes a port from 1 to 65353.
    private const int MaxPort = 65353;

    private readonly SetupViewModel _setup;
    private OplForm? _form;

    // True while this tab's save or restore runs, or Restore reads the versions: the read a save ends with is taken by
    // the save itself, and one that came otherwise meanwhile when it ends (CatchUp).
    private bool _busy;

    // The page's read the form follows: the last one the tab took.
    private SetupSnapshot? _read;
    private bool _offersRestore;

    // The port as typed while it isn't a port yet (empty, 0) or not as the form holds it; null shows the form's.
    private string? _portText;

    // Each address box left half empty (AddressEditor.IsIncomplete), which keeps Save off while it shows.
    private bool _ipIncomplete;
    private bool _maskIncomplete;
    private bool _gatewayIncomplete;
    private bool _dnsIncomplete;
    private bool _smbIpIncomplete;

    /// <summary>The tab of <paramref name="setup"/>'s page, which it reads, saves and shows its news through.</summary>
    public OplTabViewModel(SetupViewModel setup)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        SaveCommand = new AsyncRelayCommand(SaveAsync, ex => Failed("OPL's settings weren't saved", ex));
        UndoCommand = new RelayCommand(Undo);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync, ex => Failed("OPL's settings weren't restored", ex));
        GoToAppsCommand = new RelayCommand(() => _setup.ShowApps());
        ChoosePlaceCommand = new RelayCommand(ChoosePlace);
        ShowInFilesCommand = new RelayCommand(() =>
        {
            if (Form?.Choice.Path is { } file && _setup.Snapshot is { } shown)
            {
                _setup.ShowInFiles(file, Loadout.Bay.ListedPs2.Of(shown.Host, shown.Info));
            }
        });
        _setup.SnapshotChanged += OnSnapshotChanged;
        _setup.PropertyChanged += OnSetupChanged;
        CatchUp();
    }

    /// <summary>The start modes' Off segment's tooltip.</summary>
    public static string OffTip => "OPL hides this menu.";

    /// <summary>The start modes' Manual segment's tooltip.</summary>
    public static string ManualTip => "OPL shows it; choose Start Device to start the device.";

    /// <summary>The start modes' Auto segment's tooltip.</summary>
    public static string AutoTip => "OPL starts the device when it starts.";

    /// <summary>Save…: asks first, then writes the files OPL reads. Ctrl+S too.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Undo changes: every value as read.</summary>
    public ICommand UndoCommand { get; }

    /// <summary>Restore previous settings…: the version picker, then the version chosen written back.</summary>
    public ICommand RestoreCommand { get; }

    /// <summary>O5's Go to Apps.</summary>
    public ICommand GoToAppsCommand { get; }

    /// <summary>"Choose another place…" at the end of O2's note: "Where should OPL's settings go?", then the place chosen (P5).</summary>
    public ICommand ChoosePlaceCommand { get; }

    /// <summary>The form as edited; null before the page's first read. Every row, note and changed mark comes from it.</summary>
    public OplForm? Form
    {
        get => _form;
        private set
        {
            if (ReferenceEquals(_form, value))
            {
                return;
            }

            var was = _form;
            _form = value;

            // A form kept for a file whose card was out that follows the latest read again (no change left, Undo, the
            // card back) shows another file, whose versions Restore looks at; so does another place for a new file.
            if ((was?.Away is not null && value?.Away is null) || (was is not null && value is not null && was.NewPlace != value.NewPlace))
            {
                RefreshRestore();
            }

            // Every value, row and mark follows the form, and the frame counts the changes again.
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>The settings a save changes; 0 for none. The frame's dot and its questions take it.</summary>
    public int Changes => Form?.Changes ?? 0;

    public bool HasChanges => Changes > 0;

    /// <summary>True while nothing runs on the page: the form and its save bar can be used.</summary>
    public bool IsIdle => _setup.IsIdle && !_busy;

    /// <summary>O5: no OPL on the PS2 and no settings file; the tab's card shows instead of the form.</summary>
    public bool NoOpl => Form?.NoOpl ?? false;

    public bool ShowsForm => Form is not null && !Form.NoOpl;

    /// <summary>O5's card: its headline, its detail, and Go to Apps only where Loadout can install OPL (OPL's partition).</summary>
    public string NoOplHeadline => NoOplCard.Headline;

    public string NoOplDetail => NoOplCard.Detail;

    public bool ShowsGoToApps => NoOplCard.Button is not null;

    // --- The Settings file row ---

    /// <summary>The (i) beside the Settings file row: the file's exact path, why OPL reads it, and another OPL's file; null for none.</summary>
    public string? SettingsTip => Tip(Form?.Choice.Tip);

    public bool HasSettingsTip => SettingsTip is not null;

    /// <summary>The row's right-click: the file OPL reads on the Files tab.</summary>
    public System.Windows.Input.ICommand ShowInFilesCommand { get; }

    /// <summary>False while OPL has no settings file yet.</summary>
    public bool CanShowInFiles => Form?.Choice.Path is not null;

    /// <summary>The row's tooltip, which says that it has a menu; null while its item is off.</summary>
    public string? ShowInFilesHint => CanShowInFiles ? Loadout.Cards.CardTexts.ShowInFilesHint : null;

    /// <summary>The file's row for a screen reader, with that line.</summary>
    public string SettingsFileName => Form is not { } form ? string.Empty : ShowInFilesHint is { } hint ? form.Choice.Row + ". " + hint : form.Choice.Row;

    /// <summary>What it does, or why it is off.</summary>
    public string ShowInFilesTip => CanShowInFiles ? Loadout.Cards.CardTexts.ShowInFilesTip : "OPL has no settings file yet. The first Save makes it.";

    /// <summary>
    /// Why nothing in the file can be changed (O9, O10), in AppWarn under the row; empty for none. A memory card taken out
    /// while changes are kept for its file is said by O13 and the save bar, not here.
    /// </summary>
    public string Blocked => Form?.Choice.Blocked ?? string.Empty;

    /// <summary>
    /// True while O2's note ends with "Choose another place…" (<see cref="OplForm.OffersPlaces"/>): OPL has no settings
    /// file anywhere it looks, and two places or more are offered.
    /// </summary>
    public bool OffersPlaces => Form?.OffersPlaces ?? false;

    /// <summary>O2's note, which the link ends, while <see cref="OffersPlaces"/>; empty otherwise.</summary>
    public string PlaceNote => OffersPlaces && Form!.Choice.Notes.Count > 0 ? Form.Choice.Notes[0] : string.Empty;

    /// <summary>The lines under the Settings file row but <see cref="PlaceNote"/>, which shows with its link.</summary>
    public IReadOnlyList<string> OtherNotes => Form?.Choice.Notes is { } notes ? (PlaceNote.Length > 0 ? [.. notes.Skip(1)] : notes) : [];

    /// <summary>The link's words.</summary>
    public static string PlaceLink => OplTexts.PlaceLink;

    /// <summary>The one line under the row while an OPL Loadout doesn't know is on the PS2; empty for none.</summary>
    public string UnknownNote => Form?.UnknownNote ?? string.Empty;

    /// <summary>The (i) beside <see cref="UnknownNote"/>: what that OPL changes here; null for none.</summary>
    public string? UnknownTip => Tip(Form?.UnknownTip);

    public bool HasUnknownTip => UnknownTip is not null;

    public bool HasUnknownNote => UnknownNote.Length > 0;

    // --- GAMES AND APPS ---

    /// <summary>The one line under GAMES AND APPS that says what the start modes' values do.</summary>
    public static string ModesLine => "Off: OPL doesn't look there. Manual: OPL looks when you open that page. Auto: OPL looks as soon as it starts.";

    /// <summary>A start mode's label in plain words ("USB games"), with OPL's own name beside it (<see cref="BdmTvLabel"/>).</summary>
    public string BdmLabel => Plain(nameof(OplForm.Bdm));

    /// <summary>OPL's own name for the row, as the TV shows it, muted beside the plain label: "BDM Start Mode".</summary>
    public string BdmTvLabel => Label(nameof(OplForm.Bdm));

    /// <summary>The row's name for screen readers: "USB games (BDM Start Mode)".</summary>
    public string BdmName => Named(nameof(OplForm.Bdm));

    public string BdmDevicesLabel => Label(nameof(OplForm.BdmDevices));

    public string ILinkLabel => Label(nameof(OplForm.ILink));

    public string Mx4sioLabel => Label(nameof(OplForm.Mx4sio));

    public string BdmHddLabel => Label(nameof(OplForm.BdmHdd));

    public string HddLabel => Plain(nameof(OplForm.Hdd));

    public string HddTvLabel => Label(nameof(OplForm.Hdd));

    public string HddName => Named(nameof(OplForm.Hdd));

    /// <summary>OPL 1.1's label where it differs ("OPL 1.1 calls it HDD Device Start Mode."); null for none.</summary>
    public string? HddLabelTip => Tip(Form?.LabelToolTip(nameof(OplForm.Hdd)));

    public string EthLabel => Plain(nameof(OplForm.Eth));

    public string EthTvLabel => Label(nameof(OplForm.Eth));

    public string EthName => Named(nameof(OplForm.Eth));

    public string? EthLabelTip => Tip(Form?.LabelToolTip(nameof(OplForm.Eth)));

    public string AppsLabel => Plain(nameof(OplForm.Apps));

    public string AppsTvLabel => Label(nameof(OplForm.Apps));

    public string AppsName => Named(nameof(OplForm.Apps));

    /// <summary>The muted line under Apps: "OPL's Apps tab, where Loadout Bay is." only while it is there.</summary>
    public string AppsLine => Form?.AppsLine ?? string.Empty;

    public string DefaultMenuLabel => Label(nameof(OplForm.DefaultMenu));

    public string RememberLastLabel => Label(nameof(OplForm.RememberLast));

    public OplStartMode BdmMode
    {
        get => Form?.Now.Bdm ?? OplStartMode.Off;
        set => Change(now => now with { Bdm = value });
    }

    /// <summary>BDM Start Mode's segments' tooltips: why the group is locked, else what each does.</summary>
    public string BdmOffTip => Tip(Form?.Bdm.ToolTip) ?? OffTip;

    public string BdmManualTip => Tip(Form?.Bdm.ToolTip) ?? ManualTip;

    public string BdmAutoTip => Tip(Form?.Bdm.ToolTip) ?? AutoTip;

    public bool ILink
    {
        get => Form?.Now.ILink ?? false;
        set => Change(now => now with { ILink = value });
    }

    public string? ILinkTip => Tip(Form?.ILink.ToolTip);

    public bool Mx4sio
    {
        get => Form?.Now.Mx4sio ?? false;
        set => Change(now => now with { Mx4sio = value });
    }

    public string? Mx4sioTip => Tip(Form?.Mx4sio.ToolTip);

    public bool BdmHdd
    {
        get => Form?.Now.BdmHdd ?? false;
        set => Change(now => now with { BdmHdd = value });
    }

    public string? BdmHddTip => Tip(Form?.BdmHdd.ToolTip);

    /// <summary>The line at the end of GAMES AND APPS while an OPL on the PS2 doesn't have HDD (GPT/MBR); empty for none.</summary>
    public string BdmHddNote => Form?.BdmHdd.Note ?? string.Empty;

    public OplStartMode HddMode
    {
        get => Form?.Now.Hdd ?? OplStartMode.Off;
        set => Change(now => now with { Hdd = value });
    }

    /// <summary>False while Off for HDD (APA) Start Mode would leave no way to start Loadout Bay.</summary>
    public bool HddOffEnabled => Form?.HddOffEnabled ?? true;

    /// <summary>HDD (APA)'s Off: why the group can't be changed, else the refusal while Off is refused, else what Off does.</summary>
    public string HddOffTip => Tip(Form?.Hdd.ToolTip) ?? (HddOffEnabled ? OffTip : Form!.HddRefusal);

    public string HddManualTip => Tip(Form?.Hdd.ToolTip) ?? ManualTip;

    public string HddAutoTip => Tip(Form?.Hdd.ToolTip) ?? AutoTip;

    public OplStartMode EthMode
    {
        get => Form?.Now.Eth ?? OplStartMode.Off;
        set => Change(now => now with { Eth = value });
    }

    public OplStartMode AppsMode
    {
        get => Form?.Now.Apps ?? OplStartMode.Off;
        set => Change(now => now with { Apps = value });
    }

    /// <summary>False while Off for Applications Start Mode would leave no way to start Loadout Bay.</summary>
    public bool AppsOffEnabled => Form?.AppsOffEnabled ?? true;

    public string AppsOffTip => AppsOffEnabled ? OffTip : Form!.AppsRefusal;

    public OplMenu DefaultMenu
    {
        get => Form?.Now.DefaultMenu ?? OplMenu.BdmGames;
        set => Change(now => now with { DefaultMenu = value });
    }

    public OplMenuOption BdmGamesMenu => Menu(OplMenu.BdmGames);

    public OplMenuOption EthGamesMenu => Menu(OplMenu.EthGames);

    public OplMenuOption HddGamesMenu => Menu(OplMenu.HddGames);

    public OplMenuOption AppsMenu => Menu(OplMenu.Apps);

    public bool RememberLast
    {
        get => Form?.Now.RememberLast ?? false;
        set => Change(now => now with { RememberLast = value });
    }

    // --- NETWORK SETTINGS and SMB SERVER ---

    /// <summary>IP Address Type's Static segment.</summary>
    public bool IpStatic
    {
        get => !(Form?.NowNet.Dhcp ?? true);
        set
        {
            if (value)
            {
                ChangeNet(net => net with { Dhcp = false });
            }
        }
    }

    /// <summary>IP Address Type's DHCP segment.</summary>
    public bool IpDhcp
    {
        get => Form?.NowNet.Dhcp ?? false;
        set
        {
            if (value)
            {
                ChangeNet(net => net with { Dhcp = true });
            }
        }
    }

    public bool DhcpChanged => NetChanged(OplNetField.Dhcp);

    public string Ip
    {
        get => Form?.NowNet.Ip ?? string.Empty;
        set => ChangeNet(net => net with { Ip = value ?? string.Empty });
    }

    public bool IpChanged => NetChanged(OplNetField.Ip);

    public bool IpIncomplete
    {
        get => _ipIncomplete;
        set => SetIncomplete(ref _ipIncomplete, value);
    }

    public string Mask
    {
        get => Form?.NowNet.Mask ?? string.Empty;
        set => ChangeNet(net => net with { Mask = value ?? string.Empty });
    }

    public bool MaskChanged => NetChanged(OplNetField.Mask);

    public bool MaskIncomplete
    {
        get => _maskIncomplete;
        set => SetIncomplete(ref _maskIncomplete, value);
    }

    public string Gateway
    {
        get => Form?.NowNet.Gateway ?? string.Empty;
        set => ChangeNet(net => net with { Gateway = value ?? string.Empty });
    }

    public bool GatewayChanged => NetChanged(OplNetField.Gateway);

    public bool GatewayIncomplete
    {
        get => _gatewayIncomplete;
        set => SetIncomplete(ref _gatewayIncomplete, value);
    }

    public string Dns
    {
        get => Form?.NowNet.Dns ?? string.Empty;
        set => ChangeNet(net => net with { Dns = value ?? string.Empty });
    }

    public bool DnsChanged => NetChanged(OplNetField.Dns);

    public bool DnsIncomplete
    {
        get => _dnsIncomplete;
        set => SetIncomplete(ref _dnsIncomplete, value);
    }

    /// <summary>The SMB server's Address Type: IP.</summary>
    public bool SmbByIp
    {
        get => !(Form?.NowNet.NetBios ?? true);
        set
        {
            if (value)
            {
                ChangeNet(net => net with { NetBios = false });
            }
        }
    }

    /// <summary>The SMB server's Address Type: NetBIOS.</summary>
    public bool SmbByName
    {
        get => Form?.NowNet.NetBios ?? false;
        set
        {
            if (value)
            {
                ChangeNet(net => net with { NetBios = true });
            }
        }
    }

    public bool NetBiosChanged => NetChanged(OplNetField.NetBios);

    public string SmbIp
    {
        get => Form?.NowNet.SmbIp ?? string.Empty;
        set => ChangeNet(net => net with { SmbIp = value ?? string.Empty });
    }

    public bool SmbIpIncomplete
    {
        get => _smbIpIncomplete;
        set => SetIncomplete(ref _smbIpIncomplete, value);
    }

    public string SmbName
    {
        get => Form?.NowNet.SmbName ?? string.Empty;
        set => ChangeNet(net => net with { SmbName = value ?? string.Empty });
    }

    /// <summary>
    /// The port box: digits only, 1 to 65353. A larger number is taken as 65353; while it is empty or 0 the form keeps
    /// the last port typed, which the box shows again once it is left (<see cref="EndPortEdit"/>).
    /// </summary>
    public string PortText
    {
        get => _portText ?? Form?.NowNet.Port.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            var digits = new string((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
            var port = digits.Length == 0 ? 0 : digits.Length > 5 ? MaxPort + 1 : int.Parse(digits, CultureInfo.InvariantCulture);
            _portText = port > MaxPort ? MaxPort.ToString(CultureInfo.InvariantCulture) : digits;
            if (port >= 1)
            {
                ChangeNet(net => net with { Port = Math.Min(port, MaxPort) });
            }

            OnPropertyChanged();
        }
    }

    public bool PortChanged => NetChanged(OplNetField.Port);

    public string Share
    {
        get => Form?.NowNet.Share ?? string.Empty;
        set => ChangeNet(net => net with { Share = value ?? string.Empty });
    }

    public bool ShareChanged => NetChanged(OplNetField.Share);

    public string User
    {
        get => Form?.NowNet.User ?? string.Empty;
        set => ChangeNet(net => net with { User = value ?? string.Empty });
    }

    public bool UserChanged => NetChanged(OplNetField.User);

    /// <summary>
    /// Raised when the panel's shown password goes back to hidden (P30's eye): Undo changes, a read that replaces the
    /// form, and Save…; the panel hides it too as it is left, never as Loadout's window loses the focus.
    /// </summary>
    public event EventHandler? PasswordHides;

    /// <summary>The SMB password, for the PasswordBox alone (and the box its eye shows): never in a question, a status, a log line or a tooltip.</summary>
    public string Password
    {
        get => Form?.NowNet.Password ?? string.Empty;
        set => ChangeNet(net => net with { Password = value ?? string.Empty });
    }

    public bool PasswordChanged => NetChanged(OplNetField.Password);

    // --- The save bar ---

    /// <summary>Restore previous settings… shows while the files OPL reads have a version to go back to, on the PS2 or on this PC.</summary>
    public bool ShowsRestore => _offersRestore;

    /// <summary>
    /// "Restore previous settings…", naming its file's place ("Restore previous settings (hard disk)…") while the page
    /// shows P12's Restore of OPL's settings in another place, so two restores of different files never read alike.
    /// </summary>
    public string RestoreLabel => _setup.CutShort is { } find && Form is { } form && (form.Choice.Path ?? form.Choice.NewPath) is { } path
        && IsOplSettings(find.Ps2Path) && !string.Equals(Loadout.Apps.LauncherConfigs.Place(find.Ps2Path), Loadout.Apps.LauncherConfigs.Place(path), StringComparison.Ordinal)
            ? SetupTexts.RestoreNamed(RestoreWords, path)
            : RestoreWords;

    /// <summary>
    /// Restore previous settings… is off only while something runs: with unsaved changes too (U4), as the dialog then says
    /// they are dropped too, and a restore drops them.
    /// </summary>
    public bool CanRestore => _offersRestore && IsIdle;

    /// <summary>Save… is amber, and on, while there are changes it may save.</summary>
    public bool CanSave => Form?.CanSave ?? false;

    public bool CannotSave => !CanSave;

    public bool CanUndo => Form?.CanUndo ?? false;

    /// <summary>"OPL uses these the next time it starts.", or why Save stays off where no single control can say it, in AppWarn.</summary>
    public string BarLine => Form?.BarLine ?? string.Empty;

    public bool BarLineIsWarning => Form?.BarLineIsWarning ?? false;

    /// <summary>Drops the changes: the frame's Read again (P11) came with a new read.</summary>
    public void DropChanges() => Undo();

    /// <summary>
    /// The tab's panel was made again (the tab or the page shown again): its boxes show the form's values, so none is left
    /// half empty any more and the port box shows the form's port. Without this, a flag of a box left half empty before
    /// would keep Save off under four full boxes.
    /// </summary>
    public void PanelShown() => EndTyping();

    /// <summary>
    /// The panel goes, as another tab or page is shown. What was typed halfway goes with its boxes, so it holds up nothing there: no change of OPL's
    /// partition waits for a box nobody sees.
    /// </summary>
    public void PanelGone() => EndTyping();

    private void EndTyping()
    {
        if (!_ipIncomplete && !_maskIncomplete && !_gatewayIncomplete && !_dnsIncomplete && !_smbIpIncomplete && _portText is null)
        {
            return;
        }

        ClearTyping();
        if (Form is { NetIncomplete: true } form)
        {
            Form = form.WithNetIncomplete(false);
        }
        else
        {
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>The port box was left: it shows the port the form holds.</summary>
    public void EndPortEdit()
    {
        if (_portText is not null)
        {
            _portText = null;
            OnPropertyChanged(nameof(PortText));
        }
    }

    public void Dispose()
    {
        _setup.SnapshotChanged -= OnSnapshotChanged;
        _setup.PropertyChanged -= OnSetupChanged;
        (SaveCommand as IDisposable)?.Dispose();
        (RestoreCommand as IDisposable)?.Dispose();
    }

    // An empty tooltip shows as an empty box: none instead.
    private static string? Tip(string? text) => string.IsNullOrEmpty(text) ? null : text;

    // The files Restore looks at: the settings file OPL reads (or the one Save makes) and its network file.
    private static List<string> RestorePaths(OplForm form) =>
        [.. new[] { form.Choice.Path ?? form.Choice.NewPath, form.Choice.NetworkPath }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    // The picker's view of a version: the body names the files it puts back, and those of them there now that are kept;
    // Save's risk line shows only for a version that turns a start mode Off, with a warning note for each that does
    // (offNote), their lines kept empty for the others (QuestionPicker.RiskLine, KeepsNoteLine), so the buttons stay put;
    // and a version that can't be restored keeps Restore off, with why under the picker.
    // The list says what it changes (P8a), from the file now, never the password's value; the link shows its copy.
    private QuestionView VersionView(RestoreVersion version, SetupSnapshot read, OplForm form, string offNote, bool turnsOff, int leftOut)
    {
        var lines = RestorePreview.Of(version, read, form);
        return new QuestionView([.. lines.Select(line => line.Text)], offNote, offNote.Length > 0, version.Enabled)
        {
            Body = SetupRestore.Question([.. version.Files.Keys], read, menu: false, turnsOff, leftOut, unsaved: form.CanUndo, riskApart: true).Body,
            ItemTips = [.. lines.Select(line => line.Tip)],
            ItemHeadings = SetupViewModel.Headings(lines),
            ItemDetails = [.. lines.Select(line => line.Details)],
            ShowsRiskLine = offNote.Length > 0,
            Link = _setup.CopyLink(version),
            ChoiceNote = version.Why,
        };
    }

    private string Label(string row) => Form?.Label(row) ?? string.Empty;

    private string Plain(string row) => Form?.PlainLabel(row) ?? string.Empty;

    private string Named(string row) => Form?.Named(row) ?? string.Empty;

    // O5's words for the PS2 the page read: Go to Apps only where Loadout can install OPL.
    private (string Headline, string Detail, string? Button) NoOplCard =>
        _setup.Snapshot is { } read ? OplTexts.NoOpl(read) : (string.Empty, string.Empty, null);

    private bool NetChanged(OplNetField field) => Form?.NetChanged(field) ?? false;

    private OplMenuOption Menu(OplMenu menu) =>
        Form is { } form ? new OplMenuOption(form.MenuChoices.Contains(menu), form.MenuEnabled(menu), Tip(form.MenuToolTip(menu))) : new OplMenuOption(false, false, null);

    private void Change(Func<OplValues, OplValues> change)
    {
        if (Form is { } form && !_busy)
        {
            Form = form.With(change(form.Now));
        }
    }

    private void ChangeNet(Func<OplNetValues, OplNetValues> change)
    {
        if (Form is { } form && !_busy)
        {
            Form = form.WithNet(change(form.NowNet));
            SyncIncomplete();
        }
    }

    private void SetIncomplete(ref bool field, bool value)
    {
        if (SetField(ref field, value))
        {
            SyncIncomplete();
        }
    }

    // An address box left half empty keeps Save off while it shows: the static ones with Static, the SMB server's with IP.
    private void SyncIncomplete()
    {
        if (Form is not { } form)
        {
            return;
        }

        var incomplete = (!form.NowNet.Dhcp && (_ipIncomplete || _maskIncomplete || _gatewayIncomplete || _dnsIncomplete))
            || (!form.NowNet.NetBios && _smbIpIncomplete);
        if (incomplete != form.NetIncomplete)
        {
            Form = form.WithNetIncomplete(incomplete);
        }
    }

    // The boxes show the form's values again: none left half empty, the port as the form holds it.
    private void ClearTyping()
    {
        _portText = null;
        _ipIncomplete = _maskIncomplete = _gatewayIncomplete = _dnsIncomplete = _smbIpIncomplete = false;
    }

    // "Where should OPL's settings go?": the places offered, Loadout's own first and the one the form has selected, each
    // with its line; those not offered in the muted note under it. The place chosen is one change (Undo puts Loadout's
    // back); a read that came while the question was open is taken as any, and the place goes over the form it gave
    // while still offered there.
    private void ChoosePlace()
    {
        if (_busy || !IsIdle || Form is not { OffersPlaces: true } form)
        {
            return;
        }

        var offered = form.Places.Offered;
        var selected = Math.Max(0, offered.ToList().FindIndex(offer => offer.Place == form.Choice.Place));
        var notOffered = string.Join(" ", form.Places.NotOffered);
        var question = new Question(
            OplTexts.PlaceTitle,
            OplTexts.PlaceBody,
            OplTexts.PlaceConfirm,
            "Cancel",
            Picker: new QuestionPicker(OplTexts.PlacePicker, [.. offered.Select(offer => offer.Label)], selected, index => new QuestionView([offered[index].Line], notOffered, false, true))
            {
                ItemLines = 2,
                PlainItems = true,
            });
        if (_setup.Answer(question) is not { } answer || answer.Option < 0 || answer.Option >= offered.Count || Form is not { } now)
        {
            return;
        }

        Form = now.WithNewPlace(offered[answer.Option].Place);
    }

    private void Undo()
    {
        if (Form is { } form && !_busy)
        {
            ClearTyping();
            HidePassword();
            Form = form.Undo();
        }
    }

    // A form for a new read that keeps no edits: after a save or a restore.
    private void Fresh(SetupSnapshot read)
    {
        ClearTyping();
        HidePassword();
        Form = OplForm.From(read);
    }

    // The panel's password goes back to hidden (P30): Undo changes, a new read, Save….
    private void HidePassword() => PasswordHides?.Invoke(this, EventArgs.Empty);

    // The page read the PS2 again (Connect again, the other tab's save, Put Loadout Bay on the hard disk…): the edits stay
    // over the new read. During this tab's own save, the save's end decides.
    private void OnSnapshotChanged(object? sender, EventArgs e)
    {
        if (_busy)
        {
            return;
        }

        CatchUp();
        RefreshRestore();
    }

    private void OnSetupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SetupViewModel.IsIdle))
        {
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(CanRestore));
        }

        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SetupViewModel.CutShort))
        {
            OnPropertyChanged(nameof(RestoreLabel));
        }
    }

    // OPL's own settings files, whose P12 Restore sits beside this tab's.
    private static bool IsOplSettings(string path) =>
        Loadout.Apps.LauncherConfigs.FileName(path) is var name
        && (string.Equals(name, OplFiles.SettingsName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, OplFiles.NetworkName, StringComparison.OrdinalIgnoreCase));

    private void SetBusy(bool busy)
    {
        _busy = busy;
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanRestore));
    }

    // Whether the files OPL reads have a version to go back to; a store that can't be read offers none.
    private void RefreshRestore()
    {
        var offers = false;
        if (_setup.Snapshot is { } read && Form is { } form && RestorePaths(form) is { Count: > 0 } paths)
        {
            try
            {
                offers = SetupRestore.Offered(read, paths, _setup.Copies);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                offers = false;
            }
        }

        _offersRestore = offers;
        OnPropertyChanged(nameof(ShowsRestore));
        OnPropertyChanged(nameof(CanRestore));
    }

    // The read the save ended with, when the page read the PS2 again after it; null when that read failed.
    private SetupSnapshot? ReadAfter(SetupSnapshot before) => _setup.Snapshot is { } now && !ReferenceEquals(now, before) ? now : null;

    private void Failed(string headline, Exception ex) => _setup.Show(this, PageStatus.Error(headline, ex.Message));

    // Save…: the question, then the files OPL reads written, then the form from the read after it, and the outcome.
    internal async Task SaveAsync()
    {
        HidePassword();
        if (_busy || Form is not { CanSave: true } form || _setup.Snapshot is not { } read || !_setup.HasRead || !_setup.IsIdle || _setup.BayIsBusy())
        {
            return;
        }

        var files = form.Files();
        if (files.Count == 0 || !_setup.Confirm(SetupViewModel.AsQuestion(OplTexts.Save(form, read, _setup.GamesOnHardDisk()))))
        {
            return;
        }

        // While the question was open, the page may have read again (the form then follows that read) or another page
        // started using Loadout Bay (BayIsBusy says so): nothing is written, and the status says why.
        if (ReadMeanwhile(form, read))
        {
            _setup.Show(this, PageStatus.Warn(OplTexts.NotSavedMeanwhile.Headline, OplTexts.NotSavedMeanwhile.Detail));
            return;
        }

        if (_setup.BayIsBusy())
        {
            return;
        }

        // The icons go with conf_opl.cfg into a folder Loadout makes, which the save writes first.
        var newFolder = form.Choice.NewFolder && form.Choice.NewPath is { } made && files.ContainsKey(made);
        SetBusy(true);
        try
        {
            var result = await _setup.SaveAsync(new SaveRequest(files, newFolder, Restore: false), OplTexts.Saving(form));
            var after = ReadAfter(read);
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    // When the read after it failed, the form shows the PS2 as saved. O12 names the old files the save kept,
                    // as it found them when it wrote, and the OPL folder or OPL's icon it made.
                    Fresh(after ?? read.With(files));
                    var (saved, then) = OplTexts.Saved(result);
                    _setup.Show(this, PageStatus.Ok(saved, then));
                    break;
                case SaveOutcome.ChangedOnPs2:
                    // O14: the changes kept over the file as it is now, what changed there named; dropped, as it says,
                    // when OPL now reads another.
                    var changed = OplTexts.NotSaved(result, form, Follow(form, after ?? result.Reread ?? read));
                    _setup.Show(this, PageStatus.Warn(changed.Headline, changed.Detail), log: false);
                    break;
                case SaveOutcome.Cancelled:
                    // Cancel while it waited for Loadout Bay: nothing was sent, nor read again, and the form keeps its
                    // changes as they are.
                    var (cancelled, kept) = OplTexts.NotSaved(result, form);
                    _setup.Show(this, PageStatus.Warn(cancelled, kept));
                    break;
                default:
                    // The read after it may find OPL reading another file, as when the one saved to is gone: the changes
                    // are dropped then. With its card or stick out they stay for it (OplForm.Away), as O13 says, a Warn:
                    // nothing went wrong but the card.
                    var next = after is not null ? Follow(form, after) : null;
                    var (headline, detail) = OplTexts.NotSaved(result, form, next);
                    _setup.Show(this, result.Outcome is SaveOutcome.PlaceGone or SaveOutcome.OtherPs2 ? PageStatus.Warn(headline, detail) : PageStatus.Error(headline, detail), log: false);
                    break;
            }

            _read = _setup.Snapshot;
        }
        finally
        {
            Ended();
        }
    }

    // Restore previous settings…: the versions, the picker, then the version chosen written back as a save is (O18).
    private async Task RestoreAsync()
    {
        if (_busy || !CanRestore || Form is not { } form || _setup.Snapshot is not { } read || !_setup.HasRead || _setup.BayIsBusy())
        {
            return;
        }

        RestoreList? list;
        SetBusy(true);
        try
        {
            list = await _setup.VersionsAsync(RestorePaths(form), SetupRestore.OplReadable);
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Nothing was tried yet: the versions, on the PS2 or in the copies' records on this PC, couldn't be read.
            var (failed, why) = ex is LoadoutBayException { Unreachable: true } ? SetupTexts.CantReach(read.Host) : OplTexts.VersionsFailed(ex.Message);
            _setup.Show(this, PageStatus.Error(failed, why) with { LogPath = (ex as LoadoutBayException)?.LogNote });
            return;
        }
        finally
        {
            Ended();
        }

        if (list is null)
        {
            // Cancel while the read waited for Loadout Bay: nothing was read, and nothing changed.
            // Nothing chosen yet, so nothing was restored.
            _setup.Show(this, PageStatus.Warn(SetupTexts.NothingRestored.Headline, SetupTexts.NothingRestored.Detail));
            return;
        }

        var (versions, leftOut) = list;
        if (versions.Count == 0)
        {
            _setup.Show(this, PageStatus.Idle(OplTexts.NoVersions.Headline, OplTexts.NoVersions.Detail));
            return;
        }

        // While the picker is open the tab isn't busy, so a read of the page that comes meanwhile is taken as any other.
        // A version that turns USB games, Hard disk games or Apps Off asks in Save's warning style, and its entry says which.
        // Where only copies that may be another PS2's can go back, nothing is chosen, and Restore is off until something is.
        var first = SetupRestore.DefaultChoice(versions);
        var offNotes = versions.Select(version => OplTexts.RestoreOff(form, version)).ToList();
        var turnsOff = offNotes.Where((note, at) => versions[at].Enabled).Any(note => note.Length > 0);
        var question = SetupViewModel.AsQuestion(SetupRestore.Question([.. versions[Math.Max(0, first)].Files.Keys], read, menu: false, turnsOff, leftOut, unsaved: form.CanUndo, riskApart: true)) with
        {
            Picker = new QuestionPicker(SetupRestore.PickerLabel, [.. versions.Select(version => version.Label)], first, index => VersionView(versions[index], read, form, offNotes[index], turnsOff, leftOut))
            {
                Enabled = [.. versions.Select(version => version.Enabled)],
                Placeholder = first < 0 ? SetupRestore.ChooseOne : null,
                ItemsHeading = RestorePreview.Heading,
                ItemLines = RestorePreview.ShownLines,
                KeepsNoteLine = offNotes.Any(note => note.Length > 0),
                RiskLine = offNotes.Any(note => note.Length > 0) ? OplTexts.OffRisk : null,
            },
        };
        if (_setup.Answer(question) is not { } answer || answer.Option < 0 || answer.Option >= versions.Count || !versions[answer.Option].Enabled)
        {
            return;
        }

        // The versions were judged on the read before the picker: one that came meanwhile stops it, as does another page
        // using Loadout Bay (BayIsBusy says so).
        if (ReadMeanwhile(form, read))
        {
            _setup.Show(this, PageStatus.Warn(OplTexts.NotRestoredMeanwhile.Headline, OplTexts.NotRestoredMeanwhile.Detail));
            return;
        }

        if (_setup.BayIsBusy())
        {
            return;
        }

        var chosen = versions[answer.Option];
        SetBusy(true);
        try
        {
            // Onto a card without its OPL folder, SetupSaver makes it with OPL's icon first, as it does for every such folder.
            var result = await _setup.SaveAsync(new SaveRequest(chosen.Files, NewCardFolder: false, Restore: true), OplTexts.Restoring([.. chosen.Files.Keys]));
            var after = ReadAfter(read);
            if (result.Outcome == SaveOutcome.Saved)
            {
                // O18 names the version that came back, and says the files it replaced are kept only when it replaced one.
                Fresh(after ?? read.With(chosen.Files));
                var (restored, then) = OplTexts.Restored(result, chosen);
                _setup.Show(this, PageStatus.Ok(restored, then));
            }
            else
            {
                // As the other paths: changes left (a half-filled address box) are dropped with their words when OPL reads
                // another file now. O15 counts OPL's icon and its folder as the read restored over has them.
                var dropped = (after ?? result.Reread) is { } now ? OplTexts.Dropped(form, Follow(form, now)) : null;
                // A Cancel while it waited for Loadout Bay sent nothing; SetupSaver logged no line for it, so this one is.
                var (headline, detail) = OplTexts.NotRestored(result, chosen.Files, read, dropped);
                var cancelled = result.Outcome == SaveOutcome.Cancelled;
                _setup.Show(this, result.Outcome is SaveOutcome.ChangedOnPs2 or SaveOutcome.PlaceGone or SaveOutcome.OtherPs2 || cancelled ? PageStatus.Warn(headline, detail) : PageStatus.Error(headline, detail), log: cancelled);
            }

            _read = _setup.Snapshot;
        }
        finally
        {
            Ended();
        }
    }

    // True when the page read the PS2 again since the form was built on read, or is reading it: the form follows the new
    // read (CatchUp), so what was asked about is no longer what would be written.
    private bool ReadMeanwhile(OplForm form, SetupSnapshot read)
    {
        CatchUp();
        return !ReferenceEquals(Form, form) || !ReferenceEquals(_setup.Snapshot, read) || !_setup.IsIdle;
    }

    // A save, a restore or the versions' read is over: the tab is free again, takes a read that came while it was busy,
    // and looks again for versions to restore.
    private void Ended()
    {
        SetBusy(false);
        CatchUp();
        RefreshRestore();
    }

    // A read of the page the tab hasn't taken (one that came while it was busy): the edits go over it, as for any new read,
    // unless it chose another settings file than the one they were made for: then they are dropped, and the page's status
    // after the read says so once (SetupViewModel.NoteDropped).
    private void CatchUp()
    {
        if (_setup.Snapshot is { } now && !ReferenceEquals(now, _read))
        {
            _read = now;
            HidePassword();
            if (Form is not { } form)
            {
                Form = OplForm.From(now);
                return;
            }

            var next = form.Rebase(now);
            if (OplTexts.Dropped(form, next) is { } dropped)
            {
                ClearTyping();
                _setup.NoteDropped(dropped);
            }

            Form = next;
        }
    }

    // The form for the read after this tab's own save that stopped: the edits over it, or dropped when it chose another
    // settings file (OplTexts.Dropped says so), which the save's status then says; that form is given back.
    private OplForm Follow(OplForm form, SetupSnapshot read)
    {
        var next = form.Rebase(read);
        if (OplTexts.Dropped(form, next) is not null)
        {
            ClearTyping();
        }

        Form = next;
        return next;
    }
}
