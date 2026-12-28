using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>"Copy PS2 path": where a file or folder on the PS2 is, as launchers' settings and wLaunchELF write it.</summary>
public static class Ps2PathText
{
    /// <summary>
    /// The path of what is at <paramref name="wirePath"/>, a path Loadout Bay takes: <c>hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF</c>,
    /// <c>mc0:/BOOT/BOOT.ELF</c>, <c>mass:/APPS/x.elf</c>. Null where it has a name no launcher's settings can hold, by the rule for the
    /// values Loadout writes there (<see cref="LauncherValue.Make"/>), is longer than those, or is a place's top folder.
    /// </summary>
    public static string? Of(string wirePath)
    {
        ArgumentNullException.ThrowIfNull(wirePath);
        if (Place.Of(wirePath) is not { Inner.Length: > 0 } at)
        {
            return null;
        }

        try
        {
            return LauncherValue.Make(null, DeviceOf(at.Place), at.Place.Name, at.Inner);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The device a launcher's path names a place by.</summary>
    internal static PathDevice DeviceOf(Place place) => place.Kind switch
    {
        PlaceKind.Card1 => PathDevice.MemoryCard1,
        PlaceKind.Card2 => PathDevice.MemoryCard2,
        PlaceKind.Stick => PathDevice.UsbStick,
        _ => PathDevice.HardDisk,
    };
}
