using System.Diagnostics;

namespace Loadout.Persistence;

/// <summary>
/// Puts a file just written in its place, that of the one it stands for: a disc backup's map, its hashes, a copy converted, Redump's list, and a game,
/// its settings or its artwork on a drive.
/// </summary>
internal static class PutInPlace
{
    private const int SharingViolation = unchecked((int)0x80070020);

    private const int LockViolation = unchecked((int)0x80070021);

    private static readonly TimeSpan Waits = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Moves <paramref name="made"/> to <paramref name="path"/>, over what is there unless <paramref name="replace"/> is false. While something has
    /// either open, such as the page's own list, a virus scanner looking at a file just written or the index of Windows' search, Windows refuses that:
    /// it lasts a moment, so it is tried again for 2 seconds, and the work of hours isn't lost to it. A refusal that stays is thrown as Windows
    /// gave it, both files left as they are, but that "access denied" for a file another program has open is thrown as the sharing violation it is;
    /// one that no wait mends (no such file or folder, a name that is taken) is thrown at once.
    /// </summary>
    public static void Move(string made, string path, bool replace = true)
    {
        var begun = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                File.Move(made, path, replace);
                return;
            }
            catch (Exception ex) when (IsHeld(ex) && Stopwatch.GetElapsedTime(begun) < Waits)
            {
                Thread.Sleep(20);
            }
            catch (UnauthorizedAccessException ex) when (IsOpen(path) || IsOpen(made))
            {
                throw new IOException("Another program has " + Path.GetFileName(path) + " open.", ex) { HResult = SharingViolation };
            }
        }
    }

    /// <summary>
    /// Whether this may be a refusal of a moment: Windows refuses to replace a file that is open with "access denied", as one it may not write, and to
    /// move one that is with a sharing or lock violation.
    /// </summary>
    internal static bool IsHeld(Exception ex) => ex is UnauthorizedAccessException or IOException { HResult: SharingViolation or LockViolation };

    private static bool IsOpen(string path)
    {
        try
        {
            using var alone = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex is IOException { HResult: SharingViolation or LockViolation };
        }
    }
}
