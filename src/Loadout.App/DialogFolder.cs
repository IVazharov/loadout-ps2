using System.IO;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// The folder one of Windows' file and folder dialogs starts in: only one that is there, as WPF's dialogs don't open at all on a server's
/// folder that can't be reached. One on a server isn't even asked for, which would hold the window while the server is off: Windows then
/// starts where Loadout's last dialog was.
/// </summary>
internal static class DialogFolder
{
    /// <summary>The first of these a dialog may start in; empty for none of them, which leaves it to Windows.</summary>
    public static string Of(params ReadOnlySpan<string> folders)
    {
        foreach (var folder in folders)
        {
            if (Volumes.OnAServer(folder))
            {
                return string.Empty;
            }

            if (Directory.Exists(folder))
            {
                return folder;
            }
        }

        return string.Empty;
    }
}
