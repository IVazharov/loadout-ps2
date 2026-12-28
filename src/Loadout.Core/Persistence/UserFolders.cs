namespace Loadout.Persistence;

/// <summary>The user's own folders on this PC, asked for in this one place, so that the tests of the App never touch them.</summary>
public static class UserFolders
{
    /// <summary>The tests' own folder in place of the user's Documents; null in Loadout.</summary>
    internal static string? DocumentsForTests { get; set; }

    /// <summary>
    /// The user's Documents, wherever Windows keeps them (moved to another drive or a server), even while they can't be reached; empty where
    /// Windows names none.
    /// </summary>
    public static string Documents =>
        DocumentsForTests ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);

    /// <summary>The user's Pictures, as <see cref="Documents"/>: where the dialog for a game's own picture opens first. Nothing is written there.</summary>
    public static string Pictures =>
        DocumentsForTests ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify);

    /// <summary>The user's own folder, "C:\Users\name", which no text that leaves the PC may show (<see cref="Core.LogFile.Clean"/>); nothing is kept in it.</summary>
    public static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
}
