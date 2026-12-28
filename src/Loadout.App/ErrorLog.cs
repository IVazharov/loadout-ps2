using System.Globalization;
using System.IO;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// Full exceptions, with stack traces, for failures nothing else handled.
/// The file sits in the portable data folder next to the executable.
/// Above 1 MiB the file is renamed to <c>errors.old.log</c> and a new one starts.
/// </summary>
public static class ErrorLog
{
    public const string FileName = "data/errors.log";

    private const long MaxBytes = 1024 * 1024;

    // The newest ones kept for the Logs page's file; an error that comes back again and again writes thousands.
    private const int Kept = 20;

    private static readonly object Lock = new();

    private static readonly Queue<string> Newest = [];

    private static int _count;

    public static string PathOnDisk { get; internal set; } =
        Path.Combine(AppContext.BaseDirectory, PortableData.DataFolderName, "errors.log");

    /// <summary>What was written since Loadout started: how many, and the newest <see cref="Kept"/>, oldest first.</summary>
    public static (int Count, IReadOnlyList<string> Newest) SinceStart
    {
        get
        {
            lock (Lock)
            {
                return (_count, [.. Newest]);
            }
        }
    }

    public static void Write(string source, Exception exception)
    {
        var entry = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {source}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        try
        {
            lock (Lock)
            {
                _count++;
                Newest.Enqueue(entry);
                if (Newest.Count > Kept)
                {
                    Newest.Dequeue();
                }

                Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
                var file = new FileInfo(PathOnDisk);
                if (file.Exists && file.Length > MaxBytes)
                {
                    File.Move(PathOnDisk, Path.ChangeExtension(PathOnDisk, ".old.log"), overwrite: true);
                }

                File.AppendAllText(PathOnDisk, entry);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The error file is a convenience. Failing to write it must not add a second failure.
        }
    }
}
