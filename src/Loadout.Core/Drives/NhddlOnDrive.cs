using System.Security.Cryptography;
using System.Text;
using Loadout.Persistence;

namespace Loadout.Drives;

/// <summary>
/// What of NHDDL and Neutrino a drive holds: NHDDL's ELF at the root (<c>nhddl.elf</c>, or <c>nhddl-&lt;mode&gt;.elf</c>)
/// or in <c>APPS\NHDDL</c>, and Neutrino in <c>neutrino\</c>, where NHDDL looks for it on a USB, MX4SIO or exFAT
/// drive. NHDDL's ELF names no version, so it is known by its SHA-256 when Loadout put it there; Neutrino's
/// <c>version.txt</c> names its own.
/// </summary>
public sealed record NhddlOnDrive(string? NhddlElf, string? NhddlSha256, bool HasNeutrino, LoaderVersion? Neutrino, string? NeutrinoSha256)
{
    public const string NeutrinoFolder = "neutrino";

    /// <summary>NHDDL's file name for the device: MX4SIO has to be named in it, as NHDDL leaves MX4SIO off otherwise.</summary>
    public static string ElfName(DriveDevice device) => device == DriveDevice.Mx4sio ? "nhddl-m4s.elf" : "nhddl.elf";

    public static NhddlOnDrive Read(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var elf = FindElf(root) ?? FindElf(Path.Combine(root, "APPS", "NHDDL"));
        var neutrino = Path.Combine(root, NeutrinoFolder, "neutrino.elf");
        var hasNeutrino = File.Exists(neutrino);
        LoaderVersion? version = null;
        var versionFile = Path.Combine(root, NeutrinoFolder, "version.txt");
        if (hasNeutrino && File.Exists(versionFile))
        {
            try
            {
                version = LoaderVersion.Parse(File.ReadLines(versionFile).FirstOrDefault());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return new NhddlOnDrive(
            elf is null ? null : Path.GetRelativePath(root, elf),
            elf is null ? null : Sha256(elf),
            hasNeutrino,
            version,
            hasNeutrino ? Sha256(neutrino) : null);
    }

    private static string? FindElf(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "nhddl*.elf").OrderBy(path => path.Length).ThenBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Sha256(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>What Loadout offers a drive set up for NHDDL: nothing, NHDDL and Neutrino as they are missing, or newer ones.</summary>
public enum NhddlOfferKind
{
    None,
    Missing,
    Update,
}

/// <summary>
/// The line Loadout shows for a drive set up for NHDDL (alone or with OPL), and whether acting on it replaces files
/// Loadout didn't put there (which it does only after asking).
/// </summary>
public sealed record NhddlOffer(NhddlOfferKind Kind, string Text, bool ReplacesOthers)
{
    public static readonly NhddlOffer None = new(NhddlOfferKind.None, string.Empty, false);

    /// <summary>Whether a drive set up for NHDDL (alone or with OPL) has none that could start a game, as it is now; false too where it can't be read.</summary>
    public static bool IsMissingOn(string root, DriveSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        try
        {
            return setup.Loader != DriveLoader.Opl && !NhddlOnDrive.Read(root).HasNeutrino;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <param name="putByLoadout">The version of a file Loadout put on a drive, by its SHA-256; null for any other file.</param>
    public static NhddlOffer For(DriveSetup setup, NhddlOnDrive onDrive, NhddlRelease? latest, Func<string, LoaderVersion?> putByLoadout)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(onDrive);
        ArgumentNullException.ThrowIfNull(putByLoadout);
        if (setup.Loader == DriveLoader.Opl)
        {
            return None;
        }

        var others = (onDrive.NhddlSha256 is { } elf && putByLoadout(elf) is null) || (onDrive.NeutrinoSha256 is { } neutrino && putByLoadout(neutrino) is null);
        if (!onDrive.HasNeutrino)
        {
            return new NhddlOffer(
                NhddlOfferKind.Missing,
                onDrive.NhddlElf is null
                    ? "NHDDL and Neutrino aren't on this drive. NHDDL lists its games and starts them with Neutrino."
                    : "NHDDL starts games with Neutrino, which isn't on this drive.",
                others);
        }

        if (latest is null)
        {
            return None;
        }

        var nhddl = onDrive.NhddlSha256 is { } hash ? putByLoadout(hash) : null;
        var neutrinoVersion = onDrive.Neutrino ?? (onDrive.NeutrinoSha256 is { } neutrinoHash ? putByLoadout(neutrinoHash) : null);
        if (!(nhddl is not null && nhddl < latest.Nhddl) && !(neutrinoVersion is not null && neutrinoVersion < latest.Neutrino))
        {
            return None;
        }

        var has = new List<string>();
        if (nhddl is not null)
        {
            has.Add("NHDDL " + nhddl);
        }

        if (neutrinoVersion is not null)
        {
            has.Add("Neutrino " + neutrinoVersion);
        }

        return new NhddlOffer(NhddlOfferKind.Update, latest.Describe() + " are out (this drive has " + string.Join(" and ", has) + ").", others);
    }
}

/// <summary>
/// Copies NHDDL and Neutrino onto a drive: NHDDL's ELF at the root, named for the device (<see
/// cref="NhddlOnDrive.ElfName"/>), and with OPL and NHDDL together also in <c>APPS\NHDDL</c> with a <c>title.cfg</c>,
/// so OPL's Apps tab starts it; Neutrino's files in <c>neutrino\</c>. Each file is written past Windows' cache under a
/// <c>.part</c> name and then given its own, so a drive pulled out early keeps whole files.
/// </summary>
public static class NhddlDriveInstaller
{
    public const string AppFolder = "NHDDL";

    /// <returns>The paths written, relative to the drive's root.</returns>
    public static IReadOnlyList<string> Install(string root, DriveSetup setup, NhddlPackage package)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(package);
        var written = new List<string>();
        var elfName = NhddlOnDrive.ElfName(setup.Device);
        foreach (var entry in package.Neutrino)
        {
            var path = Path.Combine(root, NhddlOnDrive.NeutrinoFolder, entry.Name.Replace('/', Path.DirectorySeparatorChar));
            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                Write(root, path, entry.Data, written);
            }
        }

        // NHDDL last: a drive with NHDDL on it has its Neutrino too.
        Write(root, Path.Combine(root, elfName), package.NhddlElf, written);
        if (setup.Loader == DriveLoader.Both)
        {
            var app = Path.Combine(root, "APPS", AppFolder);
            Write(root, Path.Combine(app, elfName), package.NhddlElf, written);
            Write(root, Path.Combine(app, "title.cfg"), Encoding.ASCII.GetBytes("title=NHDDL\nboot=" + elfName + "\n"), written);
        }

        DriveFileWriter.Flush(root);
        return written;
    }

    private static void Write(string root, string path, byte[] content, List<string> written)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        if (content.Length == 0)
        {
            File.WriteAllBytes(part, content);
        }
        else
        {
            DriveFileWriter.WriteAll(part, content);
        }

        PutInPlace.Move(part, path);
        written.Add(Path.GetRelativePath(root, path));
    }
}
