using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Fail-closed ownership marker for temporary vanilla-load staging folders.
/// A folder is deletable only when it is a direct child of Saves, has a valid marker
/// created by this QuickSave build, contains only the three expected files, and has no
/// directory/file reparse points.
/// </summary>
internal static class LoadStagingOwnership
{
    public const string MarkerFileName = ".quicksave-owner";
    public const string Prefix = "QuickSaveAndroidLoadTemp";
    private const string LegacyName = "QuickSaveAndroidLoadTemp";
    private const string LegacyName2 = "__QuickSaveAndroid_LoadTemp__";
    private const string OwnerId = "DLX.QuickSave";

    public static string CreateName(ulong saveId)
    {
        if (saveId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(saveId), "a non-zero Stardew save ID is required");
        }

        // SMAPI resolves the active save folder as <raw save name>_<unique ID>.
        // Keep the generated GUID as the first name segment and preserve the active save ID.
        return Prefix + Guid.NewGuid().ToString("N") + "_" + saveId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static bool IsGeneratedName(string? name)
    {
        if (string.IsNullOrEmpty(name) || !name.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string suffix = name.Substring(Prefix.Length);
        // Keep accepting the previous GUID-only format so an owned 1.1 staging folder
        // left behind by an interrupted load can still be safely recognized for cleanup.
        if (suffix.Length == 32 && suffix.All(Uri.IsHexDigit))
        {
            return true;
        }

        // New format: 32 hexadecimal GUID characters, underscore, non-zero save ID.
        if (suffix.Length < 34 || suffix[32] != '_')
        {
            return false;
        }

        string guid = suffix.Substring(0, 32);
        if (!guid.All(Uri.IsHexDigit))
        {
            return false;
        }

        return ulong.TryParse(
            suffix.Substring(33),
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out ulong parsedSaveId) && parsedSaveId != 0;
    }

    public static bool IsKnownTempName(string? name)
    {
        return string.Equals(name, LegacyName, StringComparison.Ordinal)
            || string.Equals(name, LegacyName2, StringComparison.Ordinal)
            || IsGeneratedName(name);
    }

    public static void WriteMarker(string stagingDir, string tempLoadName, string attempt)
    {
        if (!IsGeneratedName(tempLoadName))
        {
            throw new ArgumentException("temporary load name is not a QuickSave-generated name", nameof(tempLoadName));
        }
        if (string.IsNullOrWhiteSpace(attempt))
        {
            throw new ArgumentException("attempt ID is required", nameof(attempt));
        }

        Directory.CreateDirectory(stagingDir);
        var marker = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["format"] = "1",
            ["owner"] = OwnerId,
            ["tempLoadName"] = tempLoadName,
            ["attempt"] = attempt,
            ["createdUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture),
        };
        KeyValueFile.WriteAtomic(Path.Combine(stagingDir, MarkerFileName), marker);
    }

    public static bool TryDelete(string stagingDir, string savesRoot, string? expectedAttempt, out string error)
    {
        error = string.Empty;
        string full = Path.GetFullPath(stagingDir);
        if (!Directory.Exists(full))
        {
            return true;
        }

        if (!IsOwned(full, savesRoot, expectedAttempt, out error))
        {
            return false;
        }

        try
        {
            string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            HashSet<string> allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                MarkerFileName,
                name,
                GenerationFiles.InfoFileName,
            };
            // Re-check immediately before deleting, then delete only the exact file list
            // which was validated. A racing new file/subfolder makes the final nonrecursive
            // Directory.Delete fail instead of being traversed or deleted.
            if (IsReparsePoint(full) || Directory.EnumerateDirectories(full).Any())
            {
                error = "staging folder changed during cleanup or gained a reparse/subdirectory";
                return false;
            }
            string[] files = Directory.EnumerateFiles(full).ToArray();
            foreach (string file in files)
            {
                string fileName = Path.GetFileName(file);
                if (!allowed.Contains(fileName) || IsReparsePoint(file))
                {
                    error = "staging folder changed during cleanup; unexpected or unsafe file: " + fileName;
                    return false;
                }
            }
            foreach (string file in files)
            {
                File.Delete(file);
            }
            Directory.Delete(full, recursive: false);
            return true;
        }
        catch (Exception ex)
        {
            error = "owned staging folder could not be safely deleted: " + ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    public static bool IsOwned(string stagingDir, string savesRoot, string? expectedAttempt, out string error)
    {
        error = string.Empty;
        string full = Path.GetFullPath(stagingDir);
        string root = Path.GetFullPath(savesRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string? parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (!IsGeneratedName(name) || !string.Equals(parent, root, StringComparison.Ordinal))
        {
            error = "staging path is not a generated direct child of Saves";
            return false;
        }

        if (HasReparsePointInPath(root) || HasReparsePointInPath(full))
        {
            error = "a path component from Saves root to staging folder is a reparse point or cannot be verified";
            return false;
        }

        string markerPath = Path.Combine(full, MarkerFileName);
        if (!File.Exists(markerPath) || IsReparsePoint(markerPath))
        {
            error = "QuickSave ownership marker is missing or unsafe";
            return false;
        }

        Dictionary<string, string> marker;
        try
        {
            marker = KeyValueFile.ReadFile(markerPath);
        }
        catch (Exception ex)
        {
            error = "QuickSave ownership marker is unreadable: " + ex.Message;
            return false;
        }

        if (KeyValueFile.Get(marker, "format") != "1"
            || KeyValueFile.Get(marker, "owner") != OwnerId
            || KeyValueFile.Get(marker, "tempLoadName") != name
            || string.IsNullOrWhiteSpace(KeyValueFile.Get(marker, "attempt")))
        {
            error = "QuickSave ownership marker does not match this folder";
            return false;
        }

        if (expectedAttempt != null && !string.Equals(KeyValueFile.Get(marker, "attempt"), expectedAttempt, StringComparison.Ordinal))
        {
            error = "QuickSave ownership marker belongs to another attempt";
            return false;
        }

        try
        {
            if (Directory.EnumerateDirectories(full).Any())
            {
                error = "staging folder contains unexpected subdirectories";
                return false;
            }

            HashSet<string> allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                MarkerFileName,
                name,
                GenerationFiles.InfoFileName,
            };
            foreach (string file in Directory.EnumerateFiles(full))
            {
                string fileName = Path.GetFileName(file);
                if (!allowed.Contains(fileName) || IsReparsePoint(file))
                {
                    error = "staging folder contains an unexpected or unsafe file: " + fileName;
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            error = "staging folder contents could not be verified: " + ex.Message;
            return false;
        }

        return true;
    }

    private static bool HasReparsePointInPath(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full) ?? string.Empty;
            string current = root;
            if (current.Length > 0 && IsReparsePoint(current))
            {
                return true;
            }

            string remainder = full.Substring(root.Length);
            string[] parts = remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                current = Path.Combine(current, part);
                if (IsReparsePoint(current))
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!string.IsNullOrEmpty(info.LinkTarget))
            {
                return true;
            }
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
    }
}
