using System;
using System.IO;

namespace QuickSave.Core;

/// <summary>File-system primitives shared by the save store and the sidecar manager.</summary>
internal static class FileOps
{
    /// <summary>
    /// Writes <paramref name="bytes"/> to a temp file next to <paramref name="path"/>,
    /// flushes it to the storage device (fsync via <see cref="FileStream.Flush(bool)"/>)
    /// and atomically replaces the destination. On failure the temp file is removed and
    /// the destination is left untouched.
    /// </summary>
    public static void WriteAllBytesDurable(string path, byte[] bytes)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDeleteFile(temp);
            throw;
        }
    }

    /// <summary>Moves a directory to a new path; the destination must not exist.</summary>
    public static void MoveDirectory(string source, string destination)
    {
        string? parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        Directory.Move(source, destination);
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort cleanup only
        }
    }

    /// <summary>Deletes a directory tree; returns false instead of throwing.</summary>
    public static bool TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when <paramref name="candidate"/> equals or is inside <paramref name="root"/>.</summary>
    public static bool IsWithin(string root, string candidate)
    {
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullCandidate = Path.GetFullPath(candidate);
        if (string.Equals(fullRoot, fullCandidate, StringComparison.Ordinal))
        {
            return true;
        }

        return fullCandidate.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Rejects rooted paths, empty names and any parent-directory traversal.</summary>
    public static bool IsSafeRelativePath(string relative, bool allowSeparators)
    {
        if (string.IsNullOrWhiteSpace(relative))
        {
            return false;
        }

        if (Path.IsPathRooted(relative) || relative.StartsWith("/", StringComparison.Ordinal) || relative.StartsWith("\\", StringComparison.Ordinal))
        {
            return false;
        }

        if (!allowSeparators && (relative.IndexOf('/') >= 0 || relative.IndexOf('\\') >= 0))
        {
            return false;
        }

        string normalized = relative.Replace('\\', '/');
        foreach (string part in normalized.Split('/'))
        {
            if (part.Length == 0 || part == "." || part == ".." || part.IndexOf(':') >= 0 || part.IndexOf('\0') >= 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Converts a relative path to the forward-slash form used inside manifests.</summary>
    public static string ToManifestPath(string relative)
    {
        return relative.Replace('\\', '/');
    }

    /// <summary>Converts a manifest path (forward slashes) to a platform path under a root.</summary>
    public static string ResolveUnder(string root, string manifestRelative)
    {
        if (!IsSafeRelativePath(manifestRelative, allowSeparators: true))
        {
            throw new InvalidOperationException("unsafe relative path in manifest");
        }

        string[] parts = manifestRelative.Replace('\\', '/').Split('/');
        string current = root;
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
        }

        string full = Path.GetFullPath(current);
        if (!IsWithin(root, full))
        {
            throw new InvalidOperationException("path escapes its root");
        }

        return full;
    }
}
