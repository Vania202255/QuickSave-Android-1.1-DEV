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
        string probeRoot = Path.Combine(directory, ".quicksave-storage-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(probeRoot);
        try
        {
            // Exercise the exact durable overwrite path used by generation commits.
            // Both files are owned by this probe and remain inside the selected root.
            string durableFile = Path.Combine(probeRoot, "durable.bin");
            byte[] first = { 1, 3, 5, 7 };
            byte[] replacement = { 2, 4, 6, 8, 10 };
            FileOps.WriteAllBytesDurable(durableFile, first);
            FileOps.WriteAllBytesDurable(durableFile, replacement);
            if (!File.ReadAllBytes(durableFile).AsSpan().SequenceEqual(replacement))
                throw new IOException("durable file overwrite did not preserve the replacement bytes");

            // Generation rotation relies on same-volume directory moves. Probe that
            // operation under the candidate root before selecting it for real saves.
            string moveSource = Path.Combine(probeRoot, "move-source");
            string moveTarget = Path.Combine(probeRoot, "move-target");
            Directory.CreateDirectory(moveSource);
            File.WriteAllBytes(Path.Combine(moveSource, "marker.bin"), replacement);
            FileOps.MoveDirectory(moveSource, moveTarget);
            if (Directory.Exists(moveSource)
                || !File.ReadAllBytes(Path.Combine(moveTarget, "marker.bin")).AsSpan().SequenceEqual(replacement))
                throw new IOException("same-volume directory move did not preserve its contents");
        }
        finally
        {
            try
            {
                if (Directory.Exists(probeRoot))
                    Directory.Delete(probeRoot, recursive: true);
            }
            catch (Exception ex)
            {
                throw new IOException("Could not remove the QuickSave-owned storage probe directory.", ex);
            }
        }
    }}
