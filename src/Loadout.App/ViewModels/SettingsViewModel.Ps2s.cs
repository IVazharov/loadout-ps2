using System.Globalization;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>Settings' part of several PS2s: which PS2 the address is of.</summary>
public sealed partial class SettingsViewModel
{
    private string? _ps2Key;

    /// <summary>
    /// The console key of the PS2 picked, which <see cref="Host"/> is the last address of; null once an address was typed or found, until the next
    /// Connect says which PS2 is there.
    /// </summary>
    public string? Ps2Key => _ps2Key;

    /// <summary>The name of the PS2 picked; null for one PS2 alone.</summary>
    internal Func<string?> Ps2Name { get; set; } = () => null;

    internal Func<bool> SeveralPs2s { get; set; } = () => false;

    /// <summary>What each PS2 that Find the PS2 found is called, from two PS2s on; null for one that isn't named.</summary>
    internal Func<IReadOnlyList<FoundBay>, CancellationToken, Task<IReadOnlyList<string?>>> NamesOf { get; set; } = (_, _) => Task.FromResult<IReadOnlyList<string?>>([]);

    /// <summary>The PS2s, or a name of one, changed: the lines that say which of them something is for follow.</summary>
    internal void Ps2sChanged()
    {
        OnPropertyChanged(nameof(ConnectAtStartNote));
        OnPropertyChanged(nameof(AutoBackupNote));
    }

    /// <summary>
    /// Why the address stays as it is, "Once the install on Living room is done": a job works on the PS2 there, or waits for it. Null when it can be changed.
    /// Every page names that PS2 by the address, and another one would stand in its place while the job goes on.
    /// </summary>
    internal Func<string?> WhyAddressStays { get; set; } = () => null;

    /// <summary>The same as the page shows it.</summary>
    internal string? AddressStays => _addressStays;

    private string? _addressStays;

    /// <summary>False while a job works on the PS2 at the address: neither the box nor <see cref="CanFind"/> changes it then.</summary>
    public bool CanEditAddress => _addressStays is null;

    public string FindTip => _addressStays ?? "Looks on your network for the PS2 running Loadout Bay and fills in its address.";

    /// <summary>A job on the PS2 may have begun or ended. One that begins stops a search and closes what it found.</summary>
    internal void AddressMayStay()
    {
        if (WhyAddressStays() is var stays && stays == _addressStays)
        {
            return;
        }

        if (stays is not null)
        {
            CancelFind();
            IsChoosing = false;
        }

        _addressStays = stays;
        foreach (var name in new[]
        {
            nameof(CanEditAddress), nameof(CanFind), nameof(FindTip), nameof(AddressNote), nameof(NoteIsPlain), nameof(NoteIsFound), nameof(NoteIsNoneFound), nameof(NoteOffersSearch),
        })
        {
            OnPropertyChanged(name);
        }
    }

    // Whether what was typed or found comes too late, as a job has begun: the box shows the one that stays.
    private bool ComesTooLate()
    {
        if (WhyAddressStays() is not { } why)
        {
            return false;
        }

        _log.Add("The PS2's address stays " + _host + ". " + why + ", it can be changed.");
        return true;
    }

    /// <summary>
    /// The PS2 Loadout goes to from now on, and where it was last: one picked, or the one that answered a Connect. Without a key, whichever is at
    /// that address. The section only says that it was saved where the address on it is another one.
    /// </summary>
    internal void SetPs2(string host, string? key)
    {
        ArgumentNullException.ThrowIfNull(host);
        var moved = SetField(ref _host, host.Trim(), nameof(Host));
        if (!SetPs2Key(key) && !moved)
        {
            return;
        }

        if (!moved)
        {
            SaveInstallOptions(settings => settings with { Ps2Host = _host, Ps2Key = _ps2Key });
        }
        else
        {
            SetNote(AddressNoteKind.Plain, HelpNote);
            OnPropertyChanged(nameof(CanConnectAtStart));
            OnPropertyChanged(nameof(ConnectAtStart));
            OnPropertyChanged(nameof(ConnectAtStartNote));
            if (Save(Ps2, settings => settings with { Ps2Host = _host, Ps2Key = _ps2Key }))
            {
                _log.Add(string.Create(CultureInfo.InvariantCulture, $"PS2 address set to {_host}."));
            }
        }

        ReadAutoBackup();
    }

    private bool SetPs2Key(string? key) => SetField(ref _ps2Key, string.IsNullOrEmpty(key) ? null : key, nameof(Ps2Key));

    // "Automatic backups" is about the PS2 picked, which may not be the one connected to last.
    private ConsoleAnswer? PickedAnswer() => _ps2Key is { } key ? _saveStore.Answer(key) : null;
}
