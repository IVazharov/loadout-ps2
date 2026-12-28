using System.Runtime.InteropServices;
using System.Windows;
using Loadout.Files;

namespace Loadout.App.Controls;

/// <summary>What another program drags over Loadout, by what Windows tells of it.</summary>
internal static class DraggedFiles
{
    /// <summary>The kind of what is dragged. A program that lets its files only be moved or linked gives none to copy.</summary>
    public static PcDrag KindOf(DragEventArgs e)
    {
        try
        {
            return !e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? PcDrag.Other
                : PcDrop.Of(PathsOf(e), e.Data.GetDataPresent("FileGroupDescriptorW") || e.Data.GetDataPresent("FileGroupDescriptor"));
        }
        catch (COMException)
        {
            return PcDrag.Other;
        }
    }

    /// <summary>The files and folders on this PC, or null for none.</summary>
    public static string[]? PathsOf(DragEventArgs e)
    {
        try
        {
            return e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
        }
        catch (COMException)
        {
            // The other program doesn't answer.
            return null;
        }
    }

    /// <summary>Whether a button of the mouse is down, which WPF tells nothing of as a drag leaves.</summary>
    public static bool ButtonIsDown() => GetAsyncKeyState(0x01) < 0 || GetAsyncKeyState(0x02) < 0;

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern short GetAsyncKeyState(int key);
}
