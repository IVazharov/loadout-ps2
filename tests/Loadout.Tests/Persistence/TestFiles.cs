using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Persistence;

/// <summary>
/// The tests' files aren't flushed to the disk: a run makes thousands, databases and 8 MB memory cards, and flushing them was
/// nearly all that a run wrote. Loadout's own always are (<see cref="DiskFlush.OffForTests"/>). And they are in a folder Windows compresses:
/// what stays long enough to reach the disk is mostly memory cards, of 8 MB with a few KB in them.
/// </summary>
internal static class TestFiles
{
    [ModuleInitializer]
    internal static void Unflushed()
    {
        DiskFlush.OffForTests = true;
        var folder = Path.Combine(Path.GetTempPath(), "loadout-tests");
        Directory.CreateDirectory(folder);
        Compress(folder);

        // For Path.GetTempPath, in this process alone.
        Environment.SetEnvironmentVariable("TMP", folder);
        Environment.SetEnvironmentVariable("TEMP", folder);
    }

    // What is made in it from now on is compressed too. A drive that can't, as one formatted FAT32, leaves it as it is.
    private static void Compress(string folder)
    {
        const uint ReadAndWrite = 0xC0000000, ShareAll = 7, OpenExisting = 3, BackupSemantics = 0x02000000, SetCompression = 0x9C040;
        using var handle = CreateFile(folder, ReadAndWrite, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        ushort byDefault = 1;
        if (handle.IsInvalid || !DeviceIoControl(handle, SetCompression, ref byDefault, sizeof(ushort), IntPtr.Zero, 0, out _, IntPtr.Zero))
        {
            Console.WriteLine("The tests' files aren't compressed: " + new Win32Exception(Marshal.GetLastPInvokeError()).Message);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, ref ushort input, int inputBytes, IntPtr output, int outputBytes, out int returned, IntPtr overlapped);

    /// <summary>A card file's swap (<see cref="Cards.ImageFileCard.Swap"/>) that doesn't have Windows write it to the disk.</summary>
    public static void Swap(string file, string card, string old) => File.Move(file, card, overwrite: true);
}
