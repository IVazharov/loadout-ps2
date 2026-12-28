using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Loadout.Bay;
using Microsoft.Data.Sqlite;
using InputKey = System.Windows.Input.Key;

namespace Loadout.App;

/// <summary>
/// The controls' part: the rows of Settings' list and of the rail's menu, with Rename… and Forget. There are none with one PS2.
/// </summary>
public sealed partial class Ps2sViewModel
{
    private Ps2Row? _selectedRow;

    /// <summary>The PS2s to choose from, in the order Loadout met them; none while there is one alone. Each stays the same object while it is listed.</summary>
    public ObservableCollection<Ps2Row> Rows { get; } = [];

    /// <summary>The row the keyboard is on in Settings' list, which picks nothing.</summary>
    public Ps2Row? SelectedRow
    {
        get => _selectedRow;
        set => SetField(ref _selectedRow, value);
    }

    /// <summary>Why no other PS2 can be picked now, as each one's row says; null when one can (<see cref="MainViewModel.WhyNoOtherPs2"/>).</summary>
    public string? Why { get; private set; }

    /// <summary>The foot of the rail: the name of the PS2 picked, or the address where none is, as one typed since.</summary>
    public string RailLabel => Name ?? _settings.Host;

    /// <summary>
    /// What a pick has to say beside the PS2 still picked: "Going to Bedroom…" once it waits longer than a moment, or that Loadout stayed, as something came
    /// first; null for nothing.
    /// </summary>
    public string? News { get; private set; }

    public string RailTip => Ps2Texts.RailTip(_settings.Host);

    public string RailName => Ps2Texts.RailName(RailLabel);

    // Loadout is on its way to another PS2, and that one's key, whose row says so too; null for one it is told by its address alone.
    private (bool IsOn, string? Key) _way;

    /// <summary>Whether <see cref="News"/> is that way, and not that Loadout stayed.</summary>
    internal bool IsGoing => _way.IsOn;

    /// <summary>"Going to Bedroom…", until <see cref="WayIsOver"/>.</summary>
    internal void SayGoing(string to, string? key) => Say(Ps2Texts.GoingTo(to), (true, key));

    /// <summary>That Loadout stayed with the PS2 picked, and why; until <see cref="StayedWasRead"/>.</summary>
    internal void SayStayed(string line) => Say(line, default);

    /// <summary>Loadout is there, or goes no further.</summary>
    internal void WayIsOver()
    {
        if (_way.IsOn)
        {
            Say(null, default);
        }
    }

    /// <summary>The line that Loadout stayed goes with the next pick or Connect, and as another page is opened.</summary>
    internal void StayedWasRead()
    {
        if (!_way.IsOn)
        {
            Say(null, default);
        }
    }

    private void Say(string? news, (bool IsOn, string? Key) way)
    {
        if ((News, _way) != (news, way))
        {
            (News, _way) = (news, way);
            Changed();
        }
    }

    /// <summary>Goes to the PS2 with this key (<see cref="MainViewModel.PickPs2Async"/>).</summary>
    internal Func<string, Task> PickOne { get; set; } = _ => Task.CompletedTask;

    /// <summary>The PS2 picked was forgotten: Loadout goes to the other one, and doesn't connect; false where it can't now.</summary>
    internal Func<KnownPs2, Task<bool>> LeaveForgotten { get; set; } = _ => Task.FromResult(true);

    /// <summary>Whether a change on this PS2 was cut short and waits for a Connect to it.</summary>
    internal Func<KnownPs2, bool> HasOpenChange { get; set; } = _ => false;

    /// <summary>Something that keeps another PS2 from being picked may have begun or ended.</summary>
    internal void WhyChanged()
    {
        if (!Several && Why is null)
        {
            return;
        }

        var why = Several ? WhyNot() : null;
        if (why != Why)
        {
            Why = why;
            OnPropertyChanged(nameof(Why));
            ShowRows();
        }
    }

    /// <summary>Another name for a PS2, by its row's Rename… or F2.</summary>
    internal void Rename(string key)
    {
        if (Of(key) is not { } ps2 || _askText(new Question(
            Ps2Texts.RenameTitle(ps2.Called),
            Ps2Texts.RenameTip,
            "_Rename",
            "_Cancel",
            Text: Naming(ps2.Name ?? string.Empty, key, null, string.Empty))) is not { } name || Ps2Names.Clean(name) == ps2.Name)
        {
            return;
        }

        try
        {
            if (_store.RenamePs2(key, name))
            {
                _log.Add((ps2.Name ?? "The PS2 at " + ps2.Host) + " is called " + Ps2Names.Clean(name) + " now.");
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            _settings.Ps2.ShowError();
            _log.Add(ps2.Called + " could not be renamed: " + ex.Message);
        }

        Read();
    }

    /// <summary>No longer lists a PS2, once asked: only a mark, which a Connect to it takes away. The one picked is left for the other first.</summary>
    internal async Task ForgetAsync(string key)
    {
        if (Of(key) is not { Forgotten: false } ps2 || (key == PickedKey && WhyNot() is not null)
            || !_confirm(new Question(Ps2Texts.ForgetTitle(ps2.Called), Ps2Texts.ForgetBody(HasOpenChange(ps2)), "_Forget", "_Cancel", QuestionKind.Warn, CancelIsDefault: true))
            || (key == PickedKey && Listed.FirstOrDefault(each => each.Key != key) is { } other && !await LeaveForgotten(other)))
        {
            return;
        }

        try
        {
            _store.ForgetPs2(key);
            _log.Add("Loadout no longer lists " + ps2.Called + ". Nothing on it changed, and its backups stay on this PC.");
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            _settings.Ps2.ShowError();
            _log.Add(ps2.Called + " could not be forgotten: " + ex.Message);
        }

        Read();
    }

    /// <summary>A click, Space or Enter on a row. Its mark shows the PS2 picked again where nothing came of it.</summary>
    internal async Task PickAsync(string key)
    {
        await PickOne(key);
        ShowRows();
    }

    // The rows as they are now, each kept by its key, so the keyboard stays where it is.
    private void ShowRows()
    {
        var listed = Several ? Listed : [];
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (listed.All(ps2 => ps2.Key != Rows[i].Key))
            {
                Rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < listed.Count; i++)
        {
            if (Rows.FirstOrDefault(row => row.Key == listed[i].Key) is not { } row)
            {
                row = new Ps2Row(this, listed[i].Key);
                Rows.Insert(Math.Min(i, Rows.Count), row);
            }

            row.Show(listed[i], _settings.Host, listed[i].Key == PickedKey, Why, _way.IsOn && listed[i].Key == _way.Key ? News : null, _clock.GetUtcNow());
        }

        SelectedRow = SelectedRow is { } on && Rows.Contains(on) ? on : Rows.FirstOrDefault(row => row.IsPicked) ?? Rows.FirstOrDefault();
    }
}

/// <summary>One PS2 of several: a row of Settings' list, and an item of the rail's menu.</summary>
public sealed class Ps2Row : ObservableObject
{
    internal Ps2Row(Ps2sViewModel ps2s, string key)
    {
        Key = key;

        // Pressed with the mouse too, the keyboard's row is this one.
        PickCommand = new AsyncRelayCommand(() =>
        {
            ps2s.SelectedRow = this;
            return ps2s.PickAsync(key);
        });
        RenameCommand = new RelayCommand(() =>
        {
            ps2s.SelectedRow = this;
            ps2s.Rename(key);
        });
        ForgetCommand = new AsyncRelayCommand(() =>
        {
            ps2s.SelectedRow = this;
            return ps2s.ForgetAsync(key);
        });
    }

    public string Key { get; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Its address and when Loadout connected to it last, why it can't be picked now, or that Loadout is on its way to it; that it stayed stands at the foot of the rail.</summary>
    public string Detail { get; private set; } = string.Empty;

    public bool IsPicked { get; private set; }

    /// <summary>Why it can't be picked now, "Once the install on Living room is done"; null when it can, and for the one picked.</summary>
    public string? Why { get; private set; }

    /// <summary>False while something runs on the PS2 picked, for each of the others.</summary>
    public bool CanPick => Why is null;

    /// <summary>The one picked isn't forgotten while something runs on it.</summary>
    public bool CanForget { get; private set; } = true;

    public ICommand PickCommand { get; }

    public ICommand RenameCommand { get; }

    public ICommand ForgetCommand { get; }

    /// <summary>What a screen reader says of the row.</summary>
    public string Spoken => IsPicked ? Ps2Texts.Chosen(Name, Host) : Name + ", " + Detail;

    public string ForgetTip => CanForget ? Ps2Texts.ForgetTip : Blocked ?? Ps2Texts.ForgetTip;

    public override string ToString() => Spoken;

    /// <summary>A key on the row in Settings' list; false for one that means nothing there.</summary>
    internal bool Press(InputKey key)
    {
        var command = key switch
        {
            InputKey.Space or InputKey.Enter => PickCommand,
            InputKey.F2 => RenameCommand,
            InputKey.Delete => ForgetCommand,
            _ => null,
        };

        // While something runs on the PS2 picked, none is picked or forgotten: both look themselves.
        command?.Execute(null);
        return command is not null;
    }

    private string Host { get; set; } = string.Empty;

    private string? Blocked { get; set; }

    internal void Show(KnownPs2 ps2, string host, bool picked, string? why, string? news, DateTimeOffset now)
    {
        (Name, IsPicked, Host) = (ps2.Called, picked, picked ? host : ps2.Host);
        (Why, CanForget, Blocked) = (picked ? null : why, !picked || why is null, why);
        Detail = news ?? Why ?? Ps2Texts.SettingsRow(Host, ps2.LastConnected, now);
        OnPropertyChanged(string.Empty);
    }
}
