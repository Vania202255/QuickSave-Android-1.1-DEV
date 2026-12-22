using System;
using System.IO;
using System.Text;

namespace QuickSave.Core;

/// <summary>
/// Resolves a private QuickSave data directory without touching vanilla saves or other mods.
/// Primary: the QuickSave mod directory. Fallback: a dedicated child of the game's saves root.
/// A write probe is created and removed only inside the candidate directory.
/// </summary>
internal sealed class StorageResolution
{
    public string Root { get; set; } = string.Empty;
    public bool IsFallback { get; set; }
    public string PrimaryError { get; set; } = string.Empty;
}

internal static class StorageResolver
{
    public const string DataFolderName = "QuickSaveData";
    public const string FallbackFolderName = "QuickSaveAndroidData";

    public static StorageResolution Resolve(string modDirectory, string savesRoot)
    {
        if (string.IsNullOrWhiteSpace(modDirectory))
            throw new ArgumentException("QuickSave mod directory is unavailable.", nameof(modDirectory));
        if (string.IsNullOrWhiteSpace(savesRoot))
            throw new ArgumentException("Game saves root is unavailable.", nameof(savesRoot));

        string primary = Path.GetFullPath(Path.Combine(modDirectory, DataFolderName));
        string fallback = Path.GetFullPath(Path.Combine(savesRoot, FallbackFolderName));

        try
        {
            ProbeWritableDirectory(primary);
            return new StorageResolution { Root = primary, IsFallback = false };
        }
        catch (Exception primaryError)
        {
            try
            {
                ProbeWritableDirectory(fallback);
                return new StorageResolution
                {
                    Root = fallback,
                    IsFallback = true,
                    PrimaryError = primaryError.GetType().Name + ": " + primaryError.Message
                };
            }
            catch (Exception fallbackError)
            {
                throw new IOException(
                    "Neither QuickSave storage location is writable. Primary='" + primary +
                    "' (" + primaryError.Message + "); fallback='" + fallback +
                    "' (" + fallbackError.Message + "). No save operation was started.",
                    fallbackError);
            }
        }
    }

    private static void ProbeWritableDirectory(string directory)
    {
        Directory.CreateDirectory(directory);
        string probe = Path.Combine(directory, ".quicksave-write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes("QuickSave storage probe");
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
        }
        finally
        {
            try { if (File.Exists(probe)) File.Delete(probe); }
            catch (Exception ex) { throw new IOException("Could not remove the QuickSave-owned storage probe.", ex); }
        }
    }
}
