using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>What Loadout Bay's guard_from_launcher answers for a value of a launcher's settings.</summary>
public enum GuardReading
{
    /// <summary>A file it keeps track of (0).</summary>
    File,

    /// <summary>A file with a '?' a launcher fills in, such as FreeMcBoot's <c>B?DATA-SYSTEM</c> (0, with *wild set).</summary>
    Wild,

    /// <summary>A command a launcher runs, no file (-ENOENT).</summary>
    Command,

    /// <summary>Not read (-EINVAL): a launcher's file that names it leaves the PS2's whole start-up unread to the guard.</summary>
    NotRead,
}

/// <summary>The places Add item…'s "Another program on the PS2…" offers for a path, in a launcher's own form.</summary>
public enum PathDevice
{
    /// <summary>No path in this row.</summary>
    None,

    /// <summary><c>mc0:/</c>.</summary>
    MemoryCard1,

    /// <summary><c>mc1:/</c>.</summary>
    MemoryCard2,

    /// <summary><c>mc?:/</c>, which the launchers look for on memory card 1, then on memory card 2.</summary>
    EitherCard,

    /// <summary><c>mass:/</c>.</summary>
    UsbStick,

    /// <summary><c>hdd0:&lt;partition&gt;:pfs:/</c>.</summary>
    HardDisk,
}

/// <summary>
/// A value of a launcher's settings as Loadout Bay reads it, and the values Add item…'s "Another program on the PS2…"
/// writes. <see cref="Reads"/> is the C# twin of the Bay's guard_from_launcher (ps2/src/guard.c) and <see cref="NeverPlace"/>
/// of its guard_never_place, kept in step with them by one table of values with the guard's answer,
/// <c>ps2/tests/fixtures/GUARD-VALUES.txt</c>, that both test suites read:
/// a value the guard doesn't read in a launcher's file leaves the PS2's whole start-up unread to it at the next connection
/// (every menu then left as it is, every ELF a question), so Loadout never writes one (<see cref="Unparses"/>).
/// </summary>
public static class LauncherValue
{
    /// <summary>The longest value the guard reads (guard.h's GUARD_PATH_MAX).</summary>
    public const int MaxLength = 255;

    /// <summary>The longest name between two '/' (guard.c's SEGMENT_MAX).</summary>
    public const int NameMax = 64;

    /// <summary>The longest partition name (guard.c's PARTITION_MAX).</summary>
    public const int PartitionMax = 32;

    private const string RunKelf = "$RUNKELF:";

    private const string Pfs = ":pfs:";

    // launchers.c's LINE_MAX_BYTES: a trimmed value of this many characters or more doesn't fit its buffer.
    private const int LineMax = 512;

    // card_fixed_never's first folders: the PS2's and the icon exploits' start-up folders, '?' any one character.
    private static readonly string[] CardBootFolders = ["B?EXEC-SYSTEM", "B?EXEC-DVDPLAYER", "B?DATA-SYSTEM", "OPENTUNA", "FORTUNA", "BXEXEC-OPENTUNA", "BXEXEC-FUNTUNA"];

    // card_fixed_never's FreeMcBoot files in SYS-CONF, by their extension.
    private static readonly string[] SysConfFiles = [".IRX", ".dat", ".ELF"];

    // mass_never's files.
    private static readonly string[] StickStartFiles = ["RESCUE.ELF", "PS2BBL/CONFIG.INI", "FREEMCB.CNF", "FREEHDB.CNF", "FUNTUNA.CNF"];

    // guard_from_launcher's commands, whole (strcasecmp) and by their start (strncasecmp).
    private static readonly string[] Specials =
        ["$CDVD", "$CDVD_NO_PS2LOGO", "$CREDITS", "$OSDSYS", "$HDDCHECKER", "$HOSDSYS", "$PSBBN", "$XOSD", "$OSDMENU", "dvd", "FASTBOOT", "OSDMENU"];

    private static readonly string[] NotFiles = ["rom0:", "cdrom", "OSDSYS", "POWEROFF", "$!"];

    // launchers.c's launch_like_n: the values it asks the guard about; any other is a plain setting or a word.
    private static readonly string[] LaunchPrefixes = ["hdd0:", "mc?:", "mc0:", "mc1:", "pfs0:", "$"];

    /// <summary>
    /// What guard_from_launcher answers for <paramref name="value"/> as it stands (no trimming): a file on the hard disk
    /// (<c>hdd0:&lt;partition&gt;:pfs:/x</c>, OSDMenu's <c>hdd0:&lt;partition&gt;/x</c>), a memory card (<c>mc0:</c>,
    /// <c>mc1:</c>, <c>mc?:</c>) or the USB stick (<c>mass</c> or <c>usb</c>, one character or none but 1 to 9), also behind
    /// one <c>$RUNKELF:</c>, each name of a FAT long name's characters but <c>\ / : * ? " &lt; &gt; |</c> and <c>~</c>, 64 at
    /// most, not ending in '.' or a space but on a memory card, whose driver keeps them (never a name of nothing but those
    /// there), the whole 255 characters at most; <see cref="GuardReading.Wild"/> for such a file
    /// with a '?' in a name or the partition; <see cref="GuardReading.Command"/> for the launchers' commands and
    /// <c>hdd0:&lt;partition&gt;:PATINFO</c>; else <see cref="GuardReading.NotRead"/>, a word too (which
    /// <see cref="Unparses"/> knows the launchers never ask about).
    /// </summary>
    public static GuardReading Reads(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Read(value, out _);
    }

    /// <summary>
    /// True when <paramref name="value"/> is a file guard_from_launcher reads (<see cref="GuardReading.File"/> or
    /// <see cref="GuardReading.Wild"/>) in a place the guard never lets change, on each card it names (<c>mc?:</c> both):
    /// the C# twin of guard.c's guard_never_place. On a memory card, a first folder the PS2 or an exploit starts from
    /// (<c>B?EXEC-SYSTEM</c>, <c>B?DATA-SYSTEM</c>, <c>B?EXEC-DVDPLAYER</c>, <c>OPENTUNA</c>, <c>FORTUNA</c>,
    /// <c>BXEXEC-OPENTUNA</c>, <c>BXEXEC-FUNTUNA</c>, where '?' matches any one character), FreeMcBoot's <c>.IRX</c>,
    /// <c>.dat</c> and <c>.ELF</c> files in <c>SYS-CONF</c>, OSDMenu's <c>SYS-CONF/osdsys.bin</c> and PS2BBL's drivers; on the
    /// hard disk, every partition whose name starts with <c>__</c> but <c>__common</c> (a '?' there may make it
    /// <c>__common</c>, so <c>__comm?n</c> isn't one) and those starting <c>PP.</c>; on the USB stick, the files that would
    /// start the PS2 from it.
    /// launchers.c's add_value leaves such a file out of the guard's list, and there a '?' a launcher fills in stands for
    /// any file, so it is read.
    /// </summary>
    public static bool NeverPlace(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Read(value, out var place) is GuardReading.File or GuardReading.Wild && place is { } found && Never(found);
    }

    /// <summary>
    /// True when <paramref name="value"/>, in a launcher's file, would leave the PS2's whole start-up unread to Loadout
    /// Bay's guard (launchers.c's parse_lines, handle_pair and add_value): trimmed as its lines are, a value it asks the
    /// guard about (a device a launcher starts from, <c>pfs0:</c>, or one starting with <c>$</c>) that is 512 characters or
    /// more (its line's buffer), that the guard doesn't read, or that it reads with a '?' a launcher fills in outside a
    /// place it never changes (<see cref="NeverPlace"/>). A word, a number or another setting is never asked about.
    /// </summary>
    public static bool Unparses(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim(' ', '\t', '\r');
        if (trimmed.Length == 0 || !LaunchLike(trimmed))
        {
            return false;
        }

        if (trimmed.Length >= LineMax)
        {
            return true;
        }

        return Read(trimmed, out var place) switch
        {
            GuardReading.NotRead => true,
            GuardReading.Wild => place is not { } found || !Never(found),
            _ => false,
        };
    }

    /// <summary>
    /// The value a launcher's line holds for the file at <paramref name="inner"/> (its folders and name, without the first
    /// '/': <c>APPS/MYAPP.ELF</c>) on <paramref name="device"/>: <c>mc0:/APPS/MYAPP.ELF</c>, <c>mc1:/…</c>, <c>mc?:/…</c>,
    /// <c>mass:/…</c>, or <c>hdd0:+OPL:pfs:/…</c> in <paramref name="partition"/>, the forms FreeMcBoot, Free HDBoot, FunTuna,
    /// OSDMenu and PS2BBL (<paramref name="family"/> null) all read and Loadout Bay's guard reads as a file; never the hard
    /// disk for FunTuna, which has no hard disk support.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// No device, the hard disk for FunTuna, a partition or a name Loadout Bay's folder lists can't carry
    /// (<see cref="BayWire.IsPathName"/>: letters, digits, space and <c>_ . - + ( )</c>, 64 at most, not ending in '.' or a
    /// space), a partition starting with a space (the hard disk's driver skips it), an empty name, or a value over
    /// <see cref="MaxLength"/>.
    /// </exception>
    public static string Make(MenuFamily? family, PathDevice device, string? partition, string inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        if (inner.Length == 0 || !inner.Split('/').All(BayWire.IsPathName))
        {
            throw new ArgumentException("A path is names Loadout Bay's folder lists carry, between '/'.", nameof(inner));
        }

        string prefix;
        if (device == PathDevice.HardDisk)
        {
            if (family == MenuFamily.FunTuna)
            {
                throw new ArgumentException("FunTuna has no hard disk support.", nameof(device));
            }

            // A space first is one the hard disk's driver skips: the guard reads another partition there.
            if (partition is null || partition.Length > PartitionMax || !BayWire.IsPathName(partition) || partition.StartsWith(' '))
            {
                throw new ArgumentException("A partition's name is one Loadout Bay's folder lists carry, 32 characters at most.", nameof(partition));
            }

            prefix = "hdd0:" + partition + Pfs;
        }
        else
        {
            prefix = Prefix(device) ?? throw new ArgumentException("A path needs a device.", nameof(device));
        }

        var value = prefix + "/" + inner;
        return value.Length <= MaxLength && Reads(value) == GuardReading.File
            ? value
            : throw new ArgumentException("A launcher's value is " + MaxLength + " characters at most.", nameof(inner));
    }

    /// <summary>
    /// The device, partition (empty off the hard disk) and path (without its first '/') of a value in one of the forms
    /// <see cref="Make"/> writes, the device's letters in any case: <c>mc0:/</c>, <c>mc1:/</c>, <c>mc?:/</c>, <c>mass:/</c>,
    /// <c>hdd0:&lt;partition&gt;:pfs:/</c>, with names <see cref="Make"/> takes; null for any other value.
    /// </summary>
    public static (PathDevice Device, string Partition, string Inner)? Split(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        PathDevice device;
        var partition = string.Empty;
        string rest;
        if (StartsAscii(value, "hdd0:"))
        {
            var pfs = value.IndexOf(Pfs, 5, StringComparison.OrdinalIgnoreCase);
            if (pfs < 0)
            {
                return null;
            }

            device = PathDevice.HardDisk;
            partition = value[5..pfs];
            rest = value[(pfs + Pfs.Length)..];
        }
        else
        {
            device = Array.Find([PathDevice.MemoryCard1, PathDevice.MemoryCard2, PathDevice.EitherCard, PathDevice.UsbStick], each => StartsAscii(value, Prefix(each)! + "/"));
            if (device == PathDevice.None)
            {
                return null;
            }

            rest = value[Prefix(device)!.Length..];
        }

        if (!rest.StartsWith('/'))
        {
            return null;
        }

        var inner = rest[1..];
        try
        {
            // Make takes only what it writes back the same, its device's letters aside.
            _ = Make(null, device, device == PathDevice.HardDisk ? partition : null, inner);
            return (device, partition, inner);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // guard_from_launcher, with the place it fills in (out): the device, the hard disk's partition (without the spaces
    // before it, which the disk's driver skips when the launcher mounts it), and the file's folders and name joined by one
    // '/', empty segments skipped (parse_inner); null for a value that names no file.
    private static GuardReading Read(string value, out Place? place)
    {
        place = null;
        if (StartsAscii(value, RunKelf))
        {
            var after = value[RunKelf.Length..];
            return StartsAscii(after, RunKelf) ? GuardReading.NotRead : Read(after, out place);
        }

        if (Specials.Any(special => EqualsAscii(value, special)) || NotFiles.Any(prefix => StartsAscii(value, prefix)))
        {
            return GuardReading.Command;
        }

        if (value.Length > MaxLength)
        {
            return GuardReading.NotRead;
        }

        var wild = false;
        string rest;
        var device = PlaceDevice.Card;
        var partition = string.Empty;
        if (StartsAscii(value, "hdd0:"))
        {
            var name = value[5..].TrimStart(' ');
            var length = name.IndexOfAny([':', '/']);
            length = length < 0 ? name.Length : length;
            if (!Segment(name[..length], ref wild, fat: false) || length > PartitionMax)
            {
                return GuardReading.NotRead;
            }

            var after = name[length..];
            if (EqualsAscii(after, ":PATINFO"))
            {
                return GuardReading.Command;
            }

            if (StartsAscii(after, Pfs))
            {
                rest = after[Pfs.Length..];
            }
            else if (after.StartsWith('/'))
            {
                rest = after;
            }
            else
            {
                return GuardReading.NotRead;
            }

            device = PlaceDevice.HardDisk;
            partition = name[..length];
        }
        else if (StartsAscii(value, "mc?:") || StartsAscii(value, "mc0:") || StartsAscii(value, "mc1:"))
        {
            rest = value[4..];
        }
        else if (UsbRest(value) is { } usb)
        {
            rest = usb;
            device = PlaceDevice.Stick;
        }
        else
        {
            return GuardReading.NotRead;
        }

        if (device != PlaceDevice.HardDisk && !rest.StartsWith('/'))
        {
            return GuardReading.NotRead;
        }

        var segments = rest.Split('/').Where(segment => segment.Length > 0).ToList();
        foreach (var segment in segments)
        {
            if (!Segment(segment, ref wild, fat: true, card: device == PlaceDevice.Card))
            {
                return GuardReading.NotRead;
            }
        }

        place = new Place(device, partition, string.Join('/', segments));
        return wild ? GuardReading.Wild : GuardReading.File;
    }

    // guard.c's guard_never_place: hdd_never, card_fixed_never (which holds for both cards alike, so for mc?: on each card
    // it names) and mass_never.
    private static bool Never(Place place) => place.Device switch
    {
        PlaceDevice.HardDisk => HardDiskNever(place.Partition),
        PlaceDevice.Card => CardNever(place.Inner),
        _ => StickStartFiles.Any(file => EqualsAscii(place.Inner, file)),
    };

    // hdd_never: every partition whose name starts with __ (the system's own and other systems') but __common in that very
    // case, and games' (PP.). A '?' a launcher fills in matches any one character only where a rule takes one: __comm?n may
    // be __common.
    private static bool HardDiskNever(string partition) =>
        StartsAscii(partition, "PP.") || (StartsAscii(partition, "__") && !CouldBe(partition, "__common"));

    // guard.c's partition_could_be: the same length, each character the name's own, as the disk's driver compares names
    // byte for byte (so __COMMON is another partition than __common), or a '?'.
    private static bool CouldBe(string partition, string name) =>
        partition.Length == name.Length && partition.Zip(name).All(pair => pair.First == '?' || pair.First == pair.Second);

    // card_fixed_never.
    private static bool CardNever(string inner) =>
        CardBootFolders.Any(folder => FirstFolderIs(inner, folder))
        || (FirstFolderIs(inner, "SYS-CONF") && SysConfFiles.Any(extension => EndsAscii(inner, extension)))
        || EqualsAscii(inner, "SYS-CONF/osdsys.bin")
        || (FirstFolderIs(inner, "PS2BBL") && EndsAscii(inner, ".IRX"));

    // guard.c's first_segment_is: the first segment of inner is pattern, where '?' matches any one character, and the
    // others compare with 0x20 set, as the C does.
    private static bool FirstFolderIs(string inner, string pattern)
    {
        var at = 0;
        for (; at < pattern.Length; at++)
        {
            if (at >= inner.Length || inner[at] == '/' || (pattern[at] != '?' && (inner[at] | 0x20) != (pattern[at] | 0x20)))
            {
                return false;
            }
        }

        return at == inner.Length || inner[at] == '/';
    }

    // A device's form in a launcher's line, without its '/'.
    private static string? Prefix(PathDevice device) => device switch
    {
        PathDevice.MemoryCard1 => "mc0:",
        PathDevice.MemoryCard2 => "mc1:",
        PathDevice.EitherCard => "mc?:",
        PathDevice.UsbStick => "mass:",
        _ => null,
    };

    // launchers.c's launch_like_n.
    private static bool LaunchLike(string value)
    {
        var usb = StartsAscii(value, "mass") ? 4 : StartsAscii(value, "usb") ? 3 : 0;
        if (usb > 0 && ((value.Length > usb && value[usb] == ':') || (value.Length > usb + 1 && value[usb + 1] == ':')))
        {
            return true;
        }

        return LaunchPrefixes.Any(prefix => StartsAscii(value, prefix));
    }

    // guard.c's usb_rest: what follows mass: or usb:, or their one character but 1 to 9 and ':'; null for anything else.
    private static string? UsbRest(string value)
    {
        var n = StartsAscii(value, "mass") ? 4 : StartsAscii(value, "usb") ? 3 : 0;
        if (n == 0 || value.Length <= n)
        {
            return null;
        }

        if (value[n] == ':')
        {
            return value[(n + 1)..];
        }

        return value.Length <= n + 1 || value[n + 1] != ':' || value[n] is >= '1' and <= '9' ? null : value[(n + 2)..];
    }

    // guard.c's segment_wild_ok: 1 to 64 characters, not ending in '.' or a space (on a memory card, whose driver keeps
    // them, not of nothing but those), each one guard_char_ok takes (or a FAT long name's with fat), or a '?', which sets
    // wild.
    private static bool Segment(string segment, ref bool wild, bool fat, bool card = false)
    {
        if (segment.Length == 0 || segment.Length > NameMax
            || (card ? segment.All(c => c is '.' or ' ') : segment[^1] is '.' or ' '))
        {
            return false;
        }

        foreach (var c in segment)
        {
            if (c == '?')
            {
                wild = true;
            }
            else if (!(fat ? FatChar(c) : GuardChar(c)))
            {
                return false;
            }
        }

        return true;
    }

    // guard.c's guard_char_ok.
    private static bool GuardChar(char c) => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '.' or '-' or '+' or '(' or ')';

    // guard.c's fat_char_ok.
    private static bool FatChar(char c) => GuardChar(c) || (c > ' ' && c < '\u007F' && !"\\/:*?\"<>|~".Contains(c, StringComparison.Ordinal));

    // strncasecmp and strcasecmp: ASCII letters alike in either case, every other character only itself.
    private static bool StartsAscii(string value, string prefix) => value.Length >= prefix.Length && EqualsAscii(value[..prefix.Length], prefix);

    // guard.c's has_extension.
    private static bool EndsAscii(string value, string suffix) => value.Length >= suffix.Length && EqualsAscii(value[^suffix.Length..], suffix);

    private static bool EqualsAscii(string one, string other)
    {
        if (one.Length != other.Length)
        {
            return false;
        }

        for (var at = 0; at < one.Length; at++)
        {
            if (Lower(one[at]) != Lower(other[at]))
            {
                return false;
            }
        }

        return true;

        static char Lower(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
    }

    // The place guard_from_launcher fills in for a file: its device (either card for mc?:), partition and folders and name.
    private sealed record Place(PlaceDevice Device, string Partition, string Inner);

    private enum PlaceDevice
    {
        Card,
        HardDisk,
        Stick,
    }
}
