using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickSave.WorldSave;

/// <summary>Pure policy layer; no Stardew, SMAPI, DungeonEngine, QuickSaveCore, filesystem or lifecycle dependency.</summary>
public sealed class WorldFloorArchiveEngine
{
    public WorldFloorArchiveResult Merge(WorldFloorArchiveDocument? previous,ulong saveUniqueId,string saveName,
        string gameVersion,IEnumerable<WorldFloorSnapshot> capturedFloors,long nowUtcTicks)
    {
        if(capturedFloors==null) return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"captured floor list is null");
        if(saveUniqueId==0 || string.IsNullOrWhiteSpace(saveName) || string.IsNullOrWhiteSpace(gameVersion) || nowUtcTicks<0)
            return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"save identity, game version, or timestamp is invalid");
        try
        {
            previous?.Validate();
            if(previous!=null && (previous.SaveUniqueId!=saveUniqueId || !string.Equals(previous.SaveName,saveName,StringComparison.Ordinal)))
                return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"previous archive belongs to a different save identity");
            var merged=previous==null
                ? new Dictionary<string,WorldFloorSnapshot>(StringComparer.Ordinal)
                : previous.Floors.ToDictionary(f=>f.FloorKey,WorldFloorArchiveRestorePlan.Clone,StringComparer.Ordinal);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(WorldFloorSnapshot incoming in capturedFloors)
            {
                if(incoming==null) throw new InvalidDataException("capture contains a null floor record");
                if (string.IsNullOrWhiteSpace(incoming.IntegritySha256)) incoming.SealIntegrity();
                incoming.Validate();
                if(!seen.Add(incoming.FloorKey)) throw new InvalidDataException("capture contains duplicate floor key: "+incoming.FloorKey);
                if(merged.TryGetValue(incoming.FloorKey,out WorldFloorSnapshot? existing))
                {
                    if(incoming.CaptureStatus==WorldFloorCaptureStatus.RecipeOnly
                        && existing.CaptureStatus!=WorldFloorCaptureStatus.RecipeOnly)
                        continue;
                    if(incoming.Revision<=existing.Revision)
                        throw new InvalidDataException("incoming floor revision is not newer: "+incoming.FloorKey);

                    if(incoming.CaptureStatus==WorldFloorCaptureStatus.Partial
                        && (existing.CaptureStatus==WorldFloorCaptureStatus.WorldCaptured
                            || (existing.CaptureStatus==WorldFloorCaptureStatus.Partial
                                && PayloadCoverageScore(existing)>PayloadCoverageScore(incoming))))
                    {
                        WorldFloorSnapshot stale=WorldFloorArchiveRestorePlan.Clone(existing);
                        stale.CaptureStatus=WorldFloorCaptureStatus.Partial;
                        stale.RestoreSupported=false;
                        stale.CapturedAtUtcTicks=incoming.CapturedAtUtcTicks;
                        stale.Revision=incoming.Revision;
                        stale.CaptureWarnings=(string[])incoming.CaptureWarnings.Clone();
                        stale.RestoreWarnings=(string[])incoming.RestoreWarnings.Clone();
                        stale.IntegritySha256=string.Empty;
                        stale.SealIntegrity();
                        merged[incoming.FloorKey]=stale;
                        continue;
                    }
                }
                merged[incoming.FloorKey]=WorldFloorArchiveRestorePlan.Clone(incoming);
            }
            var document=new WorldFloorArchiveDocument
            {
                SaveUniqueId=saveUniqueId, SaveName=saveName, GameVersion=gameVersion,
                ArchiveRevision=(previous?.ArchiveRevision??0)+1, UpdatedAtUtcTicks=nowUtcTicks,
                Floors=merged.Values.OrderBy(f=>f.FloorKey,StringComparer.Ordinal).ToList()
            };
            document.SealIntegrity(); document.Validate(); return WorldFloorArchiveResult.Ok(document);
        }
        catch(Exception ex) when(ex is InvalidDataException || ex is NotSupportedException || ex is ArgumentException)
        { return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,ex.Message); }
    }

    private static int PayloadCoverageScore(WorldFloorSnapshot floor)
    {
        int score = 0;
        if (floor.MapPayload.Length > 0) score++;
        if (floor.EntityPayload.Length > 0) score++;
        if (floor.NetFieldsPayload.Length > 0) score++;
        if (floor.ClrStatePayload.Length > 0) score++;
        if (floor.RandomStatePayload.Length > 0) score++;
        if (floor.AssetManifestPayload.Length > 0) score++;
        return score;
    }

    public WorldFloorArchiveResult PrepareRestore(WorldFloorArchiveDocument? document,ulong expectedSaveUniqueId,string expectedSaveName,string? expectedGameVersion = null,string? expectedRuntimeManifestFingerprint = null)
    {
        if(document==null) return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"archive document is missing");
        try
        {
            document.Validate();
            if(document.SaveUniqueId!=expectedSaveUniqueId || !string.Equals(document.SaveName,expectedSaveName,StringComparison.Ordinal))
                return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"archive belongs to a different save identity");
            if(!string.IsNullOrWhiteSpace(expectedGameVersion)
                && !string.Equals(document.GameVersion,expectedGameVersion,StringComparison.Ordinal))
                return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"archive game version does not match the active runtime");
            if(!string.IsNullOrWhiteSpace(expectedRuntimeManifestFingerprint))
            {
                string[] incompatible=document.Floors
                    .Where(f=>!string.Equals(f.RuntimeManifestFingerprint,expectedRuntimeManifestFingerprint,StringComparison.Ordinal))
                    .Select(f=>f.FloorKey).ToArray();
                if(incompatible.Length>0)
                    return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,
                        "loaded mod/content manifest differs for floor(s): "+string.Join(", ",incompatible));
            }
            WorldFloorSnapshot[] restorable=document.Floors.Where(f=>f.CaptureStatus==WorldFloorCaptureStatus.WorldCaptured).ToArray();
            if(restorable.Length!=document.Floors.Count)
            {
                string[] warnings=document.Floors.Where(f=>f.CaptureStatus!=WorldFloorCaptureStatus.WorldCaptured)
                    .SelectMany(f=>f.CaptureWarnings).Distinct(StringComparer.Ordinal).ToArray();
                return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,
                    "archive contains recipe-only or partial floors; exact restore is incomplete"
                    + (warnings.Length==0 ? string.Empty : ": "+string.Join(", ",warnings)));
            }
            if(restorable.Length==0) return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,"archive has no captured floors");
            if(restorable.Any(f=>!f.RestoreSupported))
            {
                string[] warnings=restorable.Where(f=>!f.RestoreSupported)
                    .SelectMany(f=>f.RestoreWarnings).Distinct(StringComparer.Ordinal).ToArray();
                return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,
                    "one or more floors have no verified restore adapter"
                    + (warnings.Length==0 ? string.Empty : ": "+string.Join(", ",warnings)));
            }
            return WorldFloorArchiveResult.PlanReady(new WorldFloorArchiveRestorePlan(document.SaveUniqueId,document.SaveName,document.GameVersion,restorable));
        }
        catch(Exception ex) when(ex is InvalidDataException || ex is NotSupportedException || ex is ArgumentException)
        { return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,ex.Message); }
    }

    public WorldFloorArchiveResult CompleteRestore(WorldFloorArchiveRestorePlan? plan,IEnumerable<WorldFloorSnapshot>? actualFloors)
    {
        if(plan==null || actualFloors==null) return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,"restore plan or actual floor state is missing");
        try
        {
            var actual=new Dictionary<string,WorldFloorSnapshot>(StringComparer.Ordinal);
            foreach(WorldFloorSnapshot floor in actualFloors)
            {
                if(floor==null) throw new InvalidDataException("post-restore capture contains a null floor");
                floor.Validate();
                if(!actual.TryAdd(floor.FloorKey,floor)) throw new InvalidDataException("post-restore capture contains duplicate floor key: "+floor.FloorKey);
            }
            if(actual.Count!=plan.FloorsUnsafe.Count)
                return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,"restored floor count mismatch: expected="+plan.FloorsUnsafe.Count+", actual="+actual.Count);
            foreach(WorldFloorSnapshot expected in plan.FloorsUnsafe)
            {
                if(!actual.TryGetValue(expected.FloorKey,out WorldFloorSnapshot? restored))
                    return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,"restored floor is missing: "+expected.FloorKey);
                if(restored.CaptureStatus!=WorldFloorCaptureStatus.WorldCaptured || !restored.RestoreSupported)
                    return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,"restored floor capture or restore coverage is incomplete: "+expected.FloorKey);
                if(!string.Equals(expected.SemanticSha256,restored.SemanticSha256,StringComparison.Ordinal))
                    return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Partial,"restored floor semantic payload mismatch: "+expected.FloorKey);
            }
            var verifiedDocument = new WorldFloorArchiveDocument
            {
                SaveUniqueId=plan.SaveUniqueId, SaveName=plan.SaveName, GameVersion=plan.GameVersion,
                ArchiveRevision=1, UpdatedAtUtcTicks=DateTime.UtcNow.Ticks,
                Floors=actual.Values.Select(WorldFloorArchiveRestorePlan.Clone).OrderBy(f=>f.FloorKey,StringComparer.Ordinal).ToList()
            };
            verifiedDocument.SealIntegrity();
            verifiedDocument.Validate();
            return WorldFloorArchiveResult.Ok(verifiedDocument);
        }
        catch(Exception ex) when(ex is InvalidDataException || ex is NotSupportedException || ex is ArgumentException)
        { return WorldFloorArchiveResult.Fail(WorldFloorRestoreStatus.Failed,ex.Message); }
    }
}
