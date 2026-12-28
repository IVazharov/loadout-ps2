using System.Runtime.InteropServices;

namespace Loadout.App;

/// <summary>
/// Asks Windows not to go to sleep by itself while a job of the Files tab runs, as a copy to the USB stick in the PS2 may take an
/// hour; the screen may still turn off. Windows keeps the wish for the thread that made it: use it on the window's.
/// </summary>
internal static class PcAwake
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;

    /// <summary>From here on Windows stays awake.</summary>
    public static void Keep() => _ = SetThreadExecutionState(Continuous | SystemRequired);

    /// <summary>Windows may go to sleep again.</summary>
    public static void LetGo() => _ = SetThreadExecutionState(Continuous);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SetThreadExecutionState(uint flags);
}
