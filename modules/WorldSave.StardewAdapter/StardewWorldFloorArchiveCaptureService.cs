using System;
using System.Collections.Generic;
using QuickSave.WorldSave;

namespace QuickSave.WorldSave.StardewAdapter;

/// <summary>
/// Save-time capture orchestration for a future authorized lifecycle caller.
/// It remains a standalone API and does not subscribe to game save events.
/// </summary>
public static class StardewWorldFloorArchiveCaptureService
{
    public static WorldFloorArchiveResult MergeCapturedSnapshots(WorldFloorArchiveDocument? previousArchive,
        ulong saveUniqueId, string saveName, string gameVersion,
        IReadOnlyList<WorldFloorSnapshot> capturedSnapshots)
    {
        if (capturedSnapshots == null) throw new ArgumentNullException(nameof(capturedSnapshots));
        previousArchive?.Validate();
        return new WorldFloorArchiveEngine().Merge(previousArchive, saveUniqueId, saveName,
            gameVersion, capturedSnapshots, DateTime.UtcNow.Ticks);
    }

    public static WorldFloorArchiveResult CaptureAndStore(string archivePath,
        WorldFloorArchiveDocument? previousArchive, ulong saveUniqueId, string saveName, string gameVersion, string runtimeManifestFingerprint)
    {
        IReadOnlyList<WorldFloorSnapshot> snapshots =
            StardewWorldFloorCatalogReader.CaptureActiveSnapshots(runtimeManifestFingerprint, previousArchive);
        WorldFloorArchiveResult result = MergeCapturedSnapshots(previousArchive, saveUniqueId,
            saveName, gameVersion, snapshots);
        if (!result.Success || result.Document == null)
            throw new InvalidOperationException("World Floor Archive merge failed: " + result.Message);
        WorldFloorArchiveStore.SaveAtomic(archivePath, result.Document);
        return result;
    }
}
