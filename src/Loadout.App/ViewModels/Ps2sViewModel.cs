using System.IO;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.App;

/// <summary>
/// The PS2s Loadout has connected to, and which of them is picked: the rule of several PS2s (<see cref="Ps2Rule"/>) over what is stored, and its
/// questions. With one PS2 no name shows anywhere, and nothing is asked. Used on the window's thread.
/// </summary>
public sealed partial class Ps2sViewModel : ObservableObject
{
    private readonly SaveBackupStore _store;
    private readonly SettingsViewModel _settings;
    private readonly OperationLog _log;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, int?> _choose;
    private readonly Func<Question, string?> _askText;
    private readonly TimeProvider _clock;

    // The PS2 Loadout went to last, by a pick or a Connect, and where: what comes back when the one at an address typed since isn't wanted.
    private (string Host, string Key)? _before;

    public Ps2sViewModel(
        SaveBackupStore store,
        SettingsViewModel settings,
        OperationLog log,
        Func<Question, bool> confirm,
        Func<Question, int?> choose,
        Func<Question, string?> askText,
        TimeProvider clock)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _choose = choose ?? throw new ArgumentNullException(nameof(choose));
        _askText = askText ?? throw new ArgumentNullException(nameof(askText));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Read();

        // An address kept without its PS2, as by a Loadout from before: the PS2 that was there last.
        if (_settings.Ps2Key is null && _settings.Host.Length > 0
            && Listed.Where(ps2 => ps2.Host == _settings.Host).MaxBy(ps2 => ps2.LastConnected) is { } there)
        {
            _settings.SetPs2(_settings.Host, there.Key);
        }

        _before = _settings.Ps2Key is { } key ? (_settings.Host, key) : Listed.MaxBy(ps2 => ps2.LastConnected) is { } last ? (last.Host, last.Key) : null;
        _settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SettingsViewModel.Ps2Key) or nameof(SettingsViewModel.Host))
            {
                Changed();
            }
        };

        // The rows were made before that PS2 was.
        Changed();
    }

    /// <summary>Why no other PS2 can be picked now (<see cref="MainViewModel.WhyNoOtherPs2"/>); null when one can.</summary>
    internal Func<string?> WhyNot { get; set; } = () => null;

    /// <summary>Every PS2 Loadout has met, those forgotten too, in the order it met them.</summary>
    public IReadOnlyList<KnownPs2> Met { get; private set; } = [];

    /// <summary>Those it lists.</summary>
    public IReadOnlyList<KnownPs2> Listed { get; private set; } = [];

    /// <summary>Whether there are two or more, from where on each has a name that shows.</summary>
    public bool Several => Listed.Count > 1;

    /// <summary>The key of the PS2 picked; null for whichever is at the address typed or found since.</summary>
    public string? PickedKey => _settings.Ps2Key;

    /// <summary>The PS2 picked, while there are several to pick from; null else, and for one that isn't listed any more.</summary>
    public KnownPs2? Picked => Several && Of(PickedKey) is { Forgotten: false } picked ? picked : null;

    /// <summary>Its name; null while there is one PS2 alone, or none is picked.</summary>
    public string? Name => Picked?.Name;

    /// <summary>The name of the PS2 with this key, while there are several; null for one without a name or a key.</summary>
    public string? NameOf(string? key) => Several ? Of(key)?.Name : null;

    /// <summary>
    /// For the lists of copies and backups on this PC, whose each is: null while Loadout has met one PS2 alone. One forgotten counts, as its backups stay, and is
    /// called what it was.
    /// </summary>
    internal SeveralPs2s? OnThisPc => Met.Count < 2 ? null
        : new SeveralPs2s(key => Of(key) is not { } ps2 ? Ps2Texts.Another : ps2.Name ?? "the PS2 at " + ps2.Host);

    /// <summary>A page's status with the name its PS2 has now, as Rename…, a second PS2 or Forget changed it; any other status stays.</summary>
    /// <param name="notConnected">What the page says where it isn't connected and shows nothing.</param>
    internal static PageStatus Named(PageStatus status, string? was, string? now, Func<PageStatus> notConnected)
    {
        ArgumentNullException.ThrowIfNull(status);
        var before = was is null ? Ps2Texts.NotConnected : Ps2Texts.IsntConnected(was);
        return status.Headline == Ps2Texts.Connected(was) ? status with { Headline = Ps2Texts.Connected(now) }
            : status.Headline == Ps2Texts.CantReach(was) ? status with { Headline = Ps2Texts.CantReach(now) }
            : status.Kind == StatusKind.Idle && status.Headline == before ? notConnected()
            : status;
    }

    /// <summary>Whether a status only says that the PS2 picked isn't connected, or that Loadout is on its way to it (<see cref="MainViewModel.Going"/>).</summary>
    internal static bool SaysNoneIsConnected(PageStatus status, string? name) =>
        status.Kind == StatusKind.Idle && (status.Detail == Ps2Texts.GoesToAnother.Detail || (name is not null && status.Headline == Ps2Texts.IsntConnected(name)));

    /// <summary>What a Connect does with the PS2 that answers it.</summary>
    internal Ps2Meeting Meets(string? key) => Ps2Rule.Meets(PickedKey, key, Met);

    /// <summary>Reads the PS2s again. What can't be read leaves those known.</summary>
    internal void Read()
    {
        try
        {
            Met = _store.Ps2s();
            Listed = [.. Met.Where(ps2 => !ps2.Forgotten)];
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            _log.Add("The PS2s Loadout has connected to could not be read: " + ex.Message);
        }

        Changed();
    }

    /// <summary>
    /// The PS2 at <paramref name="host"/> answered a Connect, and Loadout goes on with it: it is the one picked from now on. Without a key it
    /// can't be told again, so then only the address counts, as ever.
    /// </summary>
    internal void Arrived(string host, string? key)
    {
        StayedWasRead();
        if (!string.IsNullOrEmpty(key))
        {
            _before = (host.Trim(), key);
            try
            {
                _store.Seen(key, host.Trim(), _clock.GetUtcNow());
            }
            catch (Exception ex) when (ex is SqliteException or IOException)
            {
                _log.Add("The PS2 at " + host + " could not be kept for the next start: " + ex.Message);
            }
        }

        // An address typed while it was read is of another Connect.
        if (string.Equals(_settings.Host, host.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _settings.SetPs2(host, key);
        }

        Read();
    }

    /// <summary>Loadout goes to this PS2 next, connected or not.</summary>
    internal void GoTo(string host, string? key)
    {
        _before = string.IsNullOrEmpty(key) ? _before : (host.Trim(), key);
        _settings.SetPs2(host, key);
    }

    /// <summary>The PS2 and the address from before an address was typed or found are back; where that one was forgotten since, the address stays.</summary>
    internal void Back()
    {
        if (_before is { } before && Of(before.Key) is not { Forgotten: true })
        {
            _settings.SetPs2(before.Host, before.Key);
        }
    }

    /// <summary>
    /// "This is another PS2": asks what the PS2 at <paramref name="host"/> is called and lists it; false for Not now, which is the default where
    /// another PS2 was picked (<paramref name="picked"/>). Added twice it is one, as the key is the same.
    /// </summary>
    internal bool Add(string host, string key, bool picked)
    {
        var only = Listed is [{ } one] ? one.Name ?? Ps2Names.Next([]) : null;
        var question = new Question(
            Ps2Texts.AddTitle,
            Ps2Texts.AddBody(host),
            Ps2Texts.AddIt,
            Ps2Texts.NotNow,
            CancelIsDefault: picked,
            Text: Naming(Ps2Names.Next([.. Listed.Select(ps2 => ps2.Name), only]), key, only, Ps2Texts.AddNote(only)));
        if (_askText(question) is not { } name)
        {
            return false;
        }

        try
        {
            if (!_store.AddPs2(key, host, name, _clock.GetUtcNow()))
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            _log.Add("The PS2 at " + host + " could not be added: " + ex.Message);
            return false;
        }

        Read();
        _log.Add("Added the PS2 at " + host + " as " + (NameOf(key) ?? name) + ".");
        return true;
    }

    /// <summary>"Bedroom answers, not Living room": whether Loadout goes to that one, which only a yes does.</summary>
    internal bool UsesOther(AnsweringPs2 there)
    {
        var name = Of(there.Key)?.Called ?? there.Bay.Address.ToString();
        return _confirm(new Question(
            Ps2Texts.OtherTitle(name, Name), Ps2Texts.NotOnNetwork(Name), Ps2Texts.UseOther(name), "_Cancel", QuestionKind.Warn, CancelIsDefault: true));
    }

    /// <summary>Of several others the one Loadout goes to; null for none, the default.</summary>
    internal AnsweringPs2? OneOf(IReadOnlyList<AnsweringPs2> there) =>
        _choose(new Question(
            Ps2Texts.SeveralTitle(Name),
            Ps2Texts.NotOnNetwork(Name) + " Choose one to connect to:",
            "_Use this one",
            "_Cancel",
            QuestionKind.Warn,
            Items: [.. there.Select(Row)],
            ChooseItem: true,
            CancelIsDefault: true)) is { } index ? there[index] : null;

    /// <summary>What a found PS2 is called in a list whose lines have the address of their own; null where it didn't say which it is.</summary>
    internal string? NameOfFound(AnsweringPs2 there) => string.IsNullOrEmpty(there.Key) ? null : Of(there.Key)?.Called ?? Ps2Texts.NotMet;

    /// <summary>A found PS2 in a list: by its name, as one not met yet, or by its Loadout Bay where it didn't say which it is.</summary>
    internal string Row(AnsweringPs2 there) =>
        string.IsNullOrEmpty(there.Key) ? BaySearch.Line(there.Bay) : Ps2Texts.Row(Of(there.Key)?.Called, there.Bay.Address.ToString());

    internal KnownPs2? Of(string? key) => string.IsNullOrEmpty(key) ? null : Met.FirstOrDefault(ps2 => string.Equals(ps2.Key, key, StringComparison.OrdinalIgnoreCase));

    // The box for a name: Confirm is on for one no other PS2 listed has. The first one gets its own as the second is added, so that is taken too.
    private QuestionText Naming(string initial, string? key, string? only, string note) => new(Ps2Texts.NameLabel, initial, Ps2Names.Longest)
    {
        AsTyped = true,
        Check = typed => Ps2Names.Taken(typed, only is null ? Listed : [Listed[0] with { Name = only }], key) is { } taken
            ? new QuestionTextView(taken, NoteIsWarning: true, CanConfirm: false, null)
            : new QuestionTextView(note, NoteIsWarning: false, CanConfirm: Ps2Names.Clean(typed).Length > 0, null),
    };

    private void Changed()
    {
        Why = Several ? WhyNot() : null;
        ShowRows();
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>A page read a PS2 that it doesn't go on with (<see cref="InstalledGamesViewModel.GoesOn"/>): nothing of it is shown.</summary>
internal sealed class AnotherPs2Answered(ListedPs2 ps2, string version) : Exception(Ps2Texts.AnswersAt(ps2.Host, ps2.ConsoleKey) + ".")
{
    public ListedPs2 Ps2 { get; } = ps2;

    public string Version { get; } = version;
}
