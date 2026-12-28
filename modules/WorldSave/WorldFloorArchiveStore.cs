using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Text;
using System.IO;
using System.Linq;

namespace QuickSave.WorldSave;

public enum WorldFloorArchiveSource
{
    None = 0,
    Active = 1,
    Previous = 2
}

public sealed class WorldFloorArchiveLoadResult
{
    public bool Success { get; init; }
    public WorldFloorArchiveDocument? Document { get; init; }
    public WorldFloorArchiveSource Source { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public static class WorldFloorArchiveStore
{
    private static readonly byte[] StorageMagic = Encoding.ASCII.GetBytes("WFA1");
    private const long MaximumStoredBytes = WorldFloorArchiveContract.MaximumArchiveBytes + 1_048_576L;
    public static string GetPreviousPath(string activePath) => activePath + ".previous";

    public static string GetSaveSidecarPath(string saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
            throw new ArgumentException("Save directory is required.", nameof(saveDirectory));
        return Path.Combine(Path.GetFullPath(saveDirectory), "WorldSaveEngine", "WorldFloorArchive.wfa");
    }

    /// <summary>
    /// Stores one independently versioned archive sidecar. The active file is replaced
    /// by same-directory rename only after staging and the previous generation are verified.
    /// This method does not choose a save path or hook into the game save lifecycle.
    /// </summary>
    public static void SaveAtomic(string activePath, WorldFloorArchiveDocument document)
    {
        if (string.IsNullOrWhiteSpace(activePath)) throw new ArgumentException("Archive path is required.", nameof(activePath));
        if (document == null) throw new ArgumentNullException(nameof(document));

        string fullPath = Path.GetFullPath(activePath);
        string directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidDataException("Archive path has no parent directory.");
        Directory.CreateDirectory(directory);

        string stagingPath = fullPath + ".staging";
        string previousPath = GetPreviousPath(fullPath);
        string previousStagingPath = previousPath + ".staging";
        string rollbackPath = fullPath + ".rollback";

        byte[] payload = WorldFloorArchiveCodec.Serialize(document);
        WorldFloorArchiveDocument verifiedInput = WorldFloorArchiveCodec.Deserialize(payload);
        EnsureSameSaveIdentity(document, verifiedInput);

        if (File.Exists(fullPath))
        {
            WorldFloorArchiveDocument current = ReadArchive(fullPath);
            EnsureSameSaveIdentity(document, current);
        }
        else if (File.Exists(previousPath))
        {
            WorldFloorArchiveDocument previous = ReadArchive(previousPath);
            EnsureSameSaveIdentity(document, previous);
        }

        WriteCompressedDurable(stagingPath, payload);
        EnsureSameSaveIdentity(document, ReadArchive(stagingPath));

        if (File.Exists(fullPath))
        {
            CopyDurable(fullPath, previousStagingPath);
            EnsureSameSaveIdentity(document, ReadArchive(previousStagingPath));
            File.Move(previousStagingPath, previousPath, overwrite: true);
            EnsureSameSaveIdentity(document, ReadArchive(previousPath));
        }

        // Staging and active are in the same directory, so the final rename is atomic
        // on supported local filesystems. The old active has already been verified in .previous.
        File.Move(stagingPath, fullPath, overwrite: true);
        try
        {
            EnsureSameSaveIdentity(document, ReadArchive(fullPath));
        }
        catch
        {
            if (File.Exists(previousPath))
            {
                CopyDurable(previousPath, rollbackPath);
                File.Move(rollbackPath, fullPath, overwrite: true);
                ReadArchive(fullPath).Validate();
            }
            throw;
        }
        finally
        {
            TryDelete(stagingPath);
            TryDelete(previousStagingPath);
            TryDelete(rollbackPath);
        }
    }

    public static WorldFloorArchiveLoadResult Load(string activePath, ulong expectedSaveUniqueId,
        string expectedSaveName, string? expectedGameVersion = null)
    {
        if (string.IsNullOrWhiteSpace(activePath))
            return new WorldFloorArchiveLoadResult { Warnings = new[] { "ARCHIVE_PATH_MISSING" } };

        string fullPath = Path.GetFullPath(activePath);
        string previousPath = GetPreviousPath(fullPath);
        var warnings = new List<string>();

        foreach ((string path, WorldFloorArchiveSource source) in new[]
        {
            (fullPath, WorldFloorArchiveSource.Active),
            (previousPath, WorldFloorArchiveSource.Previous)
        })
        {
            if (!File.Exists(path)) continue;
            try
            {
                WorldFloorArchiveDocument document = ReadArchive(path);
                if (document.SaveUniqueId != expectedSaveUniqueId
                    || !string.Equals(document.SaveName, expectedSaveName, StringComparison.Ordinal))
                {
                    warnings.Add(source + ":SAVE_IDENTITY_MISMATCH");
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(expectedGameVersion)
                    && !string.Equals(document.GameVersion, expectedGameVersion, StringComparison.Ordinal))
                {
                    warnings.Add(source + ":GAME_VERSION_MISMATCH");
                    continue;
                }
                return new WorldFloorArchiveLoadResult
                {
                    Success = true,
                    Document = document,
                    Source = source,
                    Warnings = warnings.ToArray()
                };
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                warnings.Add(source + ":REJECTED:" + ex.GetType().Name);
            }
        }

        return new WorldFloorArchiveLoadResult
        {
            Success = false,
            Source = WorldFloorArchiveSource.None,
            Warnings = warnings.ToArray()
        };
    }

    private static WorldFloorArchiveDocument ReadArchive(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("World Floor Archive file is missing.", path);
        if (info.Length <= 0 || info.Length > MaximumStoredBytes)
            throw new InvalidDataException("World Floor Archive file size is outside the accepted range.");

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] header = new byte[StorageMagic.Length];
        int headerBytes = stream.Read(header, 0, header.Length);
        if (headerBytes == StorageMagic.Length && header.SequenceEqual(StorageMagic))
        {
            using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var output = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > WorldFloorArchiveContract.MaximumArchiveBytes)
                    throw new InvalidDataException("Decompressed World Floor Archive exceeds the maximum size.");
                output.Write(buffer, 0, read);
            }
            return WorldFloorArchiveCodec.Deserialize(output.ToArray());
        }

        stream.Position = 0;
        using var legacy = new MemoryStream();
        stream.CopyTo(legacy);
        if (legacy.Length > WorldFloorArchiveContract.MaximumArchiveBytes)
            throw new InvalidDataException("Legacy World Floor Archive exceeds the maximum size.");
        return WorldFloorArchiveCodec.Deserialize(legacy.ToArray());
    }

    private static void WriteCompressedDurable(string path, byte[] json)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.WriteThrough);
        stream.Write(StorageMagic, 0, StorageMagic.Length);
        using (var gzip = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(json, 0, json.Length);
        stream.Flush(flushToDisk: true);
    }
    private static void EnsureSameSaveIdentity(WorldFloorArchiveDocument expected, WorldFloorArchiveDocument actual)
    {
        if (expected.SaveUniqueId != actual.SaveUniqueId
            || !string.Equals(expected.SaveName, actual.SaveName, StringComparison.Ordinal))
            throw new InvalidDataException("World Floor Archive path belongs to a different save identity.");
    }


    private static void CopyDurable(string sourcePath, string destinationPath)
    {
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.WriteThrough);
        source.CopyTo(destination);
        destination.Flush(flushToDisk: true);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* A stale staging file is harmless; the next save verifies before promotion. */ }
    }
}
