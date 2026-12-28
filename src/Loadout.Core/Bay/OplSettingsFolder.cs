using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Bay;

/// <summary>
/// OPL's <c>CFG</c> folder on the PS2's hard disk over one connection, each settings file by the name OPL opens it by. Most are
/// listed, read, written and deleted by their names (FILE_LIST and its kin); one whose name those leave out, such as
/// <c>SLUS_210.05;.cfg</c> of a game whose header keeps its startup file's <c>;1</c>, is listed, read and deleted by its path
/// (PATH_LIST with all names, its name escaped), and never written, as Loadout Bay makes no file of such a name
/// (<see cref="CanWrite"/>).
/// </summary>
internal sealed class OplSettingsFolder
{
    private const string Extension = ".cfg";

    private readonly LoadoutBayClient _bay;

    private readonly Dictionary<string, BayFile> _byName;

    private readonly Dictionary<string, (string? Path, long Size)> _byPath = new(StringComparer.Ordinal);

    // Why the folder couldn't be listed by its path, so nothing is known of a file only that names.
    private LoadoutBayException? _unlisted;

    private OplSettingsFolder(LoadoutBayClient bay, IReadOnlyList<BayFile> files)
    {
        _bay = bay;
        _byName = files.ToDictionary(file => file.Name, StringComparer.Ordinal);
    }

    /// <summary>The names of the settings files there.</summary>
    public IReadOnlyList<string> Files =>
        [.. _byName.Keys.Concat(_byPath.Keys).Where(name => name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))];

    /// <summary>True for a settings file Loadout Bay writes; one of any other name it only reads and deletes.</summary>
    public static bool CanWrite(string file) => BayWire.IsFileName(file);

    /// <summary>Every file of the folder beside OPL's <paramref name="vmcFolder"/> (<see cref="Ps2CardReader.VmcFolderOf"/>). Throws Loadout Bay's failure.</summary>
    public static async Task<OplSettingsFolder> ListAsync(LoadoutBayClient bay, string vmcFolder, CancellationToken ct)
    {
        var folder = new OplSettingsFolder(bay, await bay.ListFilesAsync(BayFolder.Cfg, ct).ConfigureAwait(false));
        await folder.ListByPathAsync(vmcFolder[..vmcFolder.LastIndexOf('/')], ct).ConfigureAwait(false);
        return folder;
    }

    /// <summary>
    /// The folder for these settings files (<see cref="OplGameSettings.FileOf"/>): listed by its path, found by CONSOLE_INFO, only
    /// when one of them needs it, as few do. When that fails with a status, as on a Loadout Bay older than 0.12.0, such a file
    /// can't be read (<see cref="ReadAsync"/>), and the others can.
    /// </summary>
    public static async Task<OplSettingsFolder> ListForAsync(LoadoutBayClient bay, IEnumerable<string?> needed, CancellationToken ct)
    {
        var folder = new OplSettingsFolder(bay, await bay.ListFilesAsync(BayFolder.Cfg, ct).ConfigureAwait(false));
        if (needed.Any(file => file is not null && !CanWrite(file)))
        {
            try
            {
                var opl = SetupReader.HardDiskOplFolder(await bay.GetConsoleInfoAsync(ct).ConfigureAwait(false));
                await folder.ListByPathAsync(opl ?? throw new LoadoutBayException("OPL has no partition on the PS2's hard disk.", BayWire.StatusNotFound), ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                folder._unlisted = ex;
            }
        }

        return folder;
    }

    /// <summary>
    /// A settings file whole; null for one that isn't there, which OPL takes as one without a line. One the PS2 can't read to its
    /// end throws <see cref="BayWire.StatusIo"/>, as does any failure of one only a path names.
    /// </summary>
    public async Task<byte[]?> ReadAsync(string file, CancellationToken ct)
    {
        if (CanWrite(file))
        {
            return _byName.TryGetValue(file, out var listed) ? await WholeFile.ReadAsync(_bay, BayFolder.Cfg, listed, ct).ConfigureAwait(false) : null;
        }

        try
        {
            return _unlisted is { } why ? throw why
                : !_byPath.TryGetValue(file, out var there) ? null
                : there.Path is null ? throw new LoadoutBayException(CardTexts.NameUnread, BayWire.StatusInvalid)
                : await WholeFile.ReadAsync(_bay, there.Path, there.Size, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status is not (0 or BayWire.StatusIo))
        {
            throw new LoadoutBayException(ex.Message, BayWire.StatusIo, ex);
        }
    }

    /// <summary>Writes a settings file, over the one there. Throws Loadout Bay's failure, and one with a status for a file it never writes (<see cref="CanWrite"/>).</summary>
    public Task WriteAsync(string file, byte[] content, CancellationToken ct) =>
        CanWrite(file)
            ? _bay.WriteFileAsync(BayFolder.Cfg, file, content, cancellationToken: ct)
            : throw new LoadoutBayException("Loadout Bay can't write a file named " + BayWire.NameText(file), BayWire.StatusInvalid);

    /// <summary>Deletes a settings file the folder lists. Throws Loadout Bay's failure.</summary>
    public Task DeleteAsync(string file, CancellationToken ct) =>
        CanWrite(file) ? BayLeftovers.DeleteSettingsAsync(_bay, file, _byName.Keys, ct) : _bay.DeletePathAsync(_byPath[file].Path!, confirmed: true, ct);

    // The files only a path names; none where there is no such folder yet.
    private async Task ListByPathAsync(string oplFolder, CancellationToken ct)
    {
        var cfg = oplFolder + "/CFG";
        IReadOnlyList<BayPathEntry> entries;
        try
        {
            entries = await _bay.ListPathAsync(cfg, allNames: true, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return;
        }

        foreach (var entry in entries.Where(entry => !entry.IsFolder && !CanWrite(entry.Name)))
        {
            _byPath[entry.Name] = (Ps2CardReader.PathOf(cfg + "/", entry.Name), entry.Size);
        }
    }
}
