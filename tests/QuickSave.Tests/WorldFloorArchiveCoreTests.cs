using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using QuickSave.WorldSave;

namespace QuickSave.Tests;

internal static class WorldFloorArchiveCoreTests
{
    public static void Register(Action<string, Action> run)
    {
        run("World Floor Archive codec round-trips a complete floor", CodecRoundTrip);
        run("World Floor Archive rejects duplicate JSON properties", DuplicateJsonProperty);
        run("World Floor Archive rejects unknown JSON properties", UnknownJsonProperty);
        run("World Floor Archive rejects duplicate logical floor keys", DuplicateFloorKeys);
        run("World Floor Archive detects payload tampering with SHA-256", IntegrityRejectsTampering);
        run("World Floor Archive binds save identity and revision into archive integrity", ArchiveIntegrityRejectsMetadataTampering);
        run("World Floor Archive merge preserves previously archived unloaded floors", MergePreservesOldFloor);
        run("World Floor Archive recipe cannot overwrite a captured floor", RecipeCannotOverwrite);
        run("World Floor Archive partial capture cannot overwrite a captured floor", PartialCannotOverwrite);
        run("World Floor Archive merge rejects a different save identity", WrongSaveIdentity);
        run("World Floor Archive merge rejects stale revisions", StaleRevision);
        run("World Floor Archive restore preflight rejects recipe-only floors", PreflightRejectsRecipe);
        run("World Floor Archive restore preflight rejects partial floors", PreflightRejectsPartial);
        run("World Floor Archive restore preflight accepts complete floors with an apply adapter", PreflightAcceptsComplete);
        run("World Floor Archive restore preflight rejects missing apply adapter", PreflightRejectsUnsupportedAdapter);
        run("World Floor Archive accepts complete capture with restore blockers", FullCaptureCanCarryRestoreWarnings);
        run("World Floor Archive store writes and loads active generation", StoreWritesAndLoadsActive);
        run("World Floor Archive store rotates verified previous generation", StoreRotatesPrevious);
        run("World Floor Archive store falls back to previous after active corruption", StoreFallsBackToPrevious);
        run("World Floor Archive store refuses overwrite when active is corrupt", StoreRefusesCorruptActiveOverwrite);
        run("World Floor Archive store rejects cross-save overwrite", StoreRejectsWrongSaveIdentity);
        run("World Floor Archive store checks game version and can fall back", StoreFallsBackOnGameVersionMismatch);
        run("World Floor Archive store reads legacy uncompressed JSON", StoreReadsLegacyJson);
        run("World Floor Archive sidecar path is scoped inside the save folder", StoreSidecarPathIsSaveScoped);
        run("World Floor Archive restore preflight rejects a different game version", PreflightRejectsGameVersionMismatch);
        run("World Floor Archive restore preflight rejects a different mod manifest", PreflightRejectsRuntimeManifestMismatch);
        run("World Floor Archive semantic verification detects map changes", SemanticDetectsMapChange);
        run("World Floor Archive semantic verification detects entity changes", SemanticDetectsEntityChange);
        run("World Floor Archive semantic verification detects missing floors", SemanticDetectsMissingFloor);
        run("World Floor Archive semantic verification includes xTile animation clock", SemanticDetectsMapClockChange);
        run("World Floor Archive restore plan owns defensive payload copies", PlanDefensiveCopies);
    }

    private static WorldFloorSnapshot Full(string key="mine|UndergroundMine5|5",long revision=1)
    {
        bool volcano = key.StartsWith("volcano|", StringComparison.Ordinal);
        string kind = volcano ? "volcano" : "mine";
        string locationName = volcano ? "VolcanoDungeon2" : "UndergroundMine5";
        string runtimeType = volcano ? "StardewValley.Locations.VolcanoDungeon" : "StardewValley.Locations.MineShaft";
        int level = volcano ? 2 : 5;
        string variant = volcano ? string.Empty : "map=3;forceLayout=none";
        string mapPath = volcano ? "Maps\\Mines\\Volcano" : "Maps\\Mines\\3";
        var floor = new WorldFloorSnapshot
        {
            FloorKey=key, Kind=kind, LocationName=locationName,
            RuntimeType=runtimeType, Level=level, Variant=variant,
            MapPath=mapPath, GenerationFingerprint="gen-abc", RuntimeManifestFingerprint="mods-abc",
            MapFingerprint="map-sha256", TextureManifestFingerprint="texture-sha256",
            CapturedAtUtcTicks=638000000000000000L+revision, Revision=revision,
            CaptureStatus=WorldFloorCaptureStatus.WorldCaptured, RestoreSupported=true,
            MapPayload=Bytes("map"), EntityPayload=Bytes("entities"), NetFieldsPayload=Bytes("netfields"),
            ClrStatePayload=Bytes("clr"), RandomStatePayload=Bytes("rng"), AssetManifestPayload=Bytes("assets")
        };
        floor.SealIntegrity();
        return floor;
    }

    private static WorldFloorSnapshot Recipe(string key="volcano|VolcanoDungeon2|2") => new WorldFloorSnapshot
    {
        FloorKey=key, Kind="volcano", LocationName="VolcanoDungeon2",
        RuntimeType="StardewValley.Locations.VolcanoDungeon", Level=2,
        MapPath="Maps\\Mines\\VolcanoTemplate", GenerationFingerprint="seed-12-layout-7", RuntimeManifestFingerprint="mods-abc",
        CapturedAtUtcTicks=638000000000000010L, Revision=1,
        CaptureStatus=WorldFloorCaptureStatus.RecipeOnly
    };

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private static WorldFloorArchiveDocument Doc(params WorldFloorSnapshot[] floors)
    {
        var doc=new WorldFloorArchiveDocument
        {
            SaveUniqueId=123456789, SaveName="TestFarm_123456789", GameVersion="1.6.15.3",
            ArchiveRevision=1, UpdatedAtUtcTicks=638000000000000000L,
            Floors=new List<WorldFloorSnapshot>(floors)
        };
        doc.SealIntegrity(); doc.Validate(); return doc;
    }

    private static void CodecRoundTrip()
    {
        WorldFloorArchiveDocument source=Doc(Full());
        WorldFloorArchiveDocument copy=WorldFloorArchiveCodec.Deserialize(WorldFloorArchiveCodec.Serialize(source));
        Assert(copy.Floors.Count==1 && copy.Floors[0].SemanticSha256==source.Floors[0].SemanticSha256,"floor payload changed");
    }

    private static void DuplicateJsonProperty()
    {
        Expect<InvalidDataException>(()=>WorldFloorArchiveCodec.Deserialize(Bytes("{\"SchemaVersion\":1,\"SchemaVersion\":1}")));
    }

    private static void UnknownJsonProperty()
    {
        string json=Encoding.UTF8.GetString(WorldFloorArchiveCodec.Serialize(Doc(Full())));
        json=json.Replace("\"SchemaVersion\":1","\"SchemaVersion\":1,\"Unexpected\":true");
        Expect<InvalidDataException>(()=>WorldFloorArchiveCodec.Deserialize(Bytes(json)));
    }

    private static void DuplicateFloorKeys()
    {
        var doc=new WorldFloorArchiveDocument
        {
            SaveUniqueId=123456789, SaveName="TestFarm_123456789", GameVersion="1.6.15.3",
            ArchiveRevision=1, UpdatedAtUtcTicks=638000000000000000L,
            Floors=new List<WorldFloorSnapshot>{Full(),Full()}
        };
        Expect<InvalidDataException>(()=>doc.Validate());
    }

    private static void MergePreservesOldFloor()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveResult result=engine.Merge(Doc(Full()),123456789,"TestFarm_123456789","1.6.15.3",
            new[]{Full("volcano|VolcanoDungeon2|2",2)},638000000000000100L);
        Assert(result.Success && result.Document!=null && result.Document.Floors.Count==2,"old unloaded floor was dropped");
    }

    private static void RecipeCannotOverwrite()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorSnapshot old=Full("volcano|VolcanoDungeon2|2");
        WorldFloorArchiveResult result=engine.Merge(Doc(old),123456789,"TestFarm_123456789","1.6.15.3",
            new[]{Recipe("volcano|VolcanoDungeon2|2")},638000000000000100L);
        Assert(result.Success && result.Document!.Floors[0].CaptureStatus==WorldFloorCaptureStatus.WorldCaptured
            && result.Document.Floors[0].SemanticSha256==old.SemanticSha256,"recipe replaced captured snapshot");
    }

    private static void PartialCannotOverwrite()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorSnapshot old=Full();
        WorldFloorSnapshot partial=Full(revision:2); partial.CaptureStatus=WorldFloorCaptureStatus.Partial;
        partial.MapPayload=Array.Empty<byte>(); partial.SealIntegrity();
        WorldFloorArchiveResult result=engine.Merge(Doc(old),123456789,"TestFarm_123456789","1.6.15.3",
            new[]{partial},638000000000000100L);
        Assert(result.Success && result.Document!.Floors[0].SemanticSha256==old.SemanticSha256,"partial replaced captured snapshot");
    }

    private static void RepeatedPartialPreservesLastGood()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveDocument original=Doc(Full());
        WorldFloorSnapshot first=Full(revision:2); first.CaptureStatus=WorldFloorCaptureStatus.Partial;
        first.CaptureWarnings=new[]{"CLR_AUDIT_PENDING"}; first.SealIntegrity();
        WorldFloorArchiveResult firstMerge=engine.Merge(original,123456789,"TestFarm_123456789","1.6.15.3",new[]{first},638000000000000002L);
        Assert(firstMerge.Success,"first partial merge failed: "+firstMerge.Message);
        WorldFloorSnapshot second=Full(revision:3); second.CaptureStatus=WorldFloorCaptureStatus.Partial;
        second.EntityPayload=Array.Empty<byte>(); second.NetFieldsPayload=Array.Empty<byte>();
        second.ClrStatePayload=Array.Empty<byte>(); second.RandomStatePayload=Array.Empty<byte>();
        second.AssetManifestPayload=Array.Empty<byte>(); second.CaptureWarnings=new[]{"TEXTURE_ASSET_UNAVAILABLE"};
        second.SealIntegrity();
        WorldFloorArchiveResult secondMerge=engine.Merge(firstMerge.Document,123456789,"TestFarm_123456789","1.6.15.3",new[]{second},638000000000000003L);
        Assert(secondMerge.Success,"second partial merge failed: "+secondMerge.Message);
        WorldFloorSnapshot retained=secondMerge.Document!.Floors[0];
        Assert(retained.SemanticSha256==original.Floors[0].SemanticSha256,"repeated partial capture erased last-good payload");
        Assert(retained.CaptureWarnings.Contains("TEXTURE_ASSET_UNAVAILABLE"),"latest partial diagnostic was not updated");
    }

    private static void MergeStoresNewPartialFloor()
    {
        WorldFloorSnapshot partial=Full(); partial.CaptureStatus=WorldFloorCaptureStatus.Partial;
        partial.RestoreSupported=false; partial.CaptureWarnings=new[]{"MISSING_CLR_AUDIT"}; partial.SealIntegrity();
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().Merge(null,123456789,"TestFarm_123456789","1.6.15.3",new[]{partial},638000000000000003L);
        Assert(result.Success && result.Document!.Floors.Count==1,"new partial floor observation was dropped");
        Assert(result.Document!.Floors[0].CaptureStatus==WorldFloorCaptureStatus.Partial,"new floor observation was incorrectly promoted to complete");
    }

    private static void WrongSaveIdentity()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveResult result=engine.Merge(Doc(Full()),999,"OtherSave","1.6.15.3",Array.Empty<WorldFloorSnapshot>(),638000000000000100L);
        Assert(!result.Success,"different save identity accepted");
    }

    private static void StaleRevision()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveResult result=engine.Merge(Doc(Full(revision:4)),123456789,"TestFarm_123456789","1.6.15.3",
            new[]{Full(revision:3)},638000000000000100L);
        Assert(!result.Success,"stale floor revision accepted");
    }

    private static void PreflightRejectsRecipe()
    {
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().PrepareRestore(Doc(Recipe()),123456789,"TestFarm_123456789");
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"recipe-only floor marked restorable");
    }

    private static void PreflightRejectsPartial()
    {
        WorldFloorSnapshot floor=Full(); floor.CaptureStatus=WorldFloorCaptureStatus.Partial; floor.SealIntegrity();
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().PrepareRestore(Doc(floor),123456789,"TestFarm_123456789");
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"partial floor marked restorable");
    }

    private static void PreflightAcceptsComplete()
    {
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().PrepareRestore(Doc(Full()),123456789,"TestFarm_123456789");
        Assert(result.Success && result.Plan!=null,"complete floor with apply adapter rejected: "+result.Message);
    }

    private static void PreflightRejectsUnsupportedAdapter()
    {
        WorldFloorSnapshot floor=Full(); floor.RestoreSupported=false; floor.SealIntegrity();
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().PrepareRestore(Doc(floor),123456789,"TestFarm_123456789");
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"floor without an apply adapter was marked restorable");
    }

    private static void PreflightRejectsRuntimeManifestMismatch()
    {
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().PrepareRestore(
            Doc(Full()),123456789,"TestFarm_123456789","1.6.15.3","mods-def");
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial
            && result.Message.Contains("manifest",StringComparison.Ordinal),
            "different loaded mod/content manifest was accepted");
    }

    private static void FullCaptureCanCarryRestoreWarnings()
    {
        WorldFloorSnapshot floor=Full();
        floor.RestoreWarnings=new[]{"ENTITY_RESTORE_NOT_IMPLEMENTED"};
        floor.RestoreSupported=false;
        floor.SealIntegrity();
        floor.Validate();
        Assert(floor.CaptureStatus==WorldFloorCaptureStatus.WorldCaptured && !floor.RestoreSupported,
            "complete capture was conflated with restore readiness");
    }

    private static void PreflightRejectsGameVersionMismatch()
    {
        WorldFloorArchiveResult result=new WorldFloorArchiveEngine().PrepareRestore(
            Doc(Full()),123456789,"TestFarm_123456789","1.6.15.4");
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Failed,"different game version was accepted");
    }

    private static void IntegrityRejectsTampering()
    {
        WorldFloorSnapshot floor=Full();
        floor.MapPayload[0]^=0x01;
        Expect<InvalidDataException>(()=>floor.Validate());
    }

    private static void StoreWritesAndLoadsActive()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.json");
            WorldFloorArchiveDocument document=Doc(Full());
            WorldFloorArchiveStore.SaveAtomic(path,document);
            WorldFloorArchiveLoadResult loaded=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(loaded.Success && loaded.Source==WorldFloorArchiveSource.Active,"active archive was not loaded");
            Assert(loaded.Document!.ArchiveIntegritySha256==document.ArchiveIntegritySha256,"archive integrity changed on disk");
            Assert(File.ReadAllBytes(path).Take(4).SequenceEqual(Encoding.ASCII.GetBytes("WFA1")),"sidecar storage compression header is missing");
            Assert(!File.Exists(path+".staging") && !File.Exists(path+".previous.staging"),"staging files remained after commit");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static void StoreRotatesPrevious()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.json");
            WorldFloorArchiveDocument first=Doc(Full());
            WorldFloorArchiveDocument second=Doc(Full(revision:2));
            second.ArchiveRevision=2; second.UpdatedAtUtcTicks++; second.SealIntegrity();
            WorldFloorArchiveStore.SaveAtomic(path,first);
            WorldFloorArchiveStore.SaveAtomic(path,second);
            WorldFloorArchiveLoadResult previous=WorldFloorArchiveStore.Load(WorldFloorArchiveStore.GetPreviousPath(path),123456789,"TestFarm_123456789","1.6.15.3");
            WorldFloorArchiveLoadResult active=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(previous.Success && previous.Document!.Floors[0].Revision==1,"previous generation was not preserved");
            Assert(active.Success && active.Source==WorldFloorArchiveSource.Active && active.Document!.Floors[0].Revision==2,
                "new active generation was not committed");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static void StoreFallsBackToPrevious()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.json");
            WorldFloorArchiveStore.SaveAtomic(path,Doc(Full()));
            WorldFloorArchiveDocument second=Doc(Full(revision:2));
            second.ArchiveRevision=2; second.UpdatedAtUtcTicks++; second.SealIntegrity();
            WorldFloorArchiveStore.SaveAtomic(path,second);
            File.WriteAllText(path,"{corrupt");
            WorldFloorArchiveLoadResult loaded=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(loaded.Success && loaded.Source==WorldFloorArchiveSource.Previous,"corrupt active did not fall back to previous");
            Assert(loaded.Document!.Floors[0].Revision==1 && loaded.Warnings.Count>0,"fallback result lost previous generation or warning");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static void StoreRefusesCorruptActiveOverwrite()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.wfa");
            WorldFloorArchiveStore.SaveAtomic(path,Doc(Full()));
            WorldFloorArchiveDocument second=Doc(Full(revision:2));
            second.ArchiveRevision=2; second.UpdatedAtUtcTicks++; second.SealIntegrity();
            WorldFloorArchiveStore.SaveAtomic(path,second);
            File.WriteAllText(path,"broken-active");
            WorldFloorArchiveDocument third=Doc(Full(revision:3));
            third.ArchiveRevision=3; third.UpdatedAtUtcTicks++; third.SealIntegrity();
            Expect<InvalidDataException>(()=>WorldFloorArchiveStore.SaveAtomic(path,third));
            WorldFloorArchiveLoadResult fallback=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(fallback.Success && fallback.Source==WorldFloorArchiveSource.Previous
                && fallback.Document!.Floors[0].Revision==1,"corrupt active overwrite attempt damaged previous generation");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static void StoreRejectsWrongSaveIdentity()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.json");
            WorldFloorArchiveStore.SaveAtomic(path,Doc(Full()));
            WorldFloorArchiveDocument wrong=Doc(Full());
            wrong.SaveUniqueId=999; wrong.SaveName="OtherFarm_999"; wrong.SealIntegrity();
            Expect<InvalidDataException>(()=>WorldFloorArchiveStore.SaveAtomic(path,wrong));
            WorldFloorArchiveLoadResult loaded=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(loaded.Success && loaded.Source==WorldFloorArchiveSource.Active,"wrong identity attempt damaged existing archive");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static void StoreFallsBackOnGameVersionMismatch()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.json");
            WorldFloorArchiveStore.SaveAtomic(path,Doc(Full()));
            WorldFloorArchiveDocument newer=Doc(Full(revision:2));
            newer.GameVersion="1.6.15.4"; newer.ArchiveRevision=2; newer.UpdatedAtUtcTicks++; newer.SealIntegrity();
            WorldFloorArchiveStore.SaveAtomic(path,newer);
            WorldFloorArchiveLoadResult loaded=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(loaded.Success && loaded.Source==WorldFloorArchiveSource.Previous,"game-version mismatch did not select compatible previous archive");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static void StoreSidecarPathIsSaveScoped()
    {
        string saveDirectory=Path.Combine(Path.GetTempPath(),"Saves","Farm_123456789");
        string path=WorldFloorArchiveStore.GetSaveSidecarPath(saveDirectory);
        Assert(path==Path.Combine(Path.GetFullPath(saveDirectory),"WorldSaveEngine","WorldFloorArchive.wfa"),
            "sidecar path is not inside the save's dedicated WorldSaveEngine folder");
    }

    private static void StoreReadsLegacyJson()
    {
        string directory=CreateTempDirectory();
        try
        {
            string path=Path.Combine(directory,"WorldFloorArchive.json");
            File.WriteAllBytes(path,WorldFloorArchiveCodec.Serialize(Doc(Full())));
            WorldFloorArchiveLoadResult loaded=WorldFloorArchiveStore.Load(path,123456789,"TestFarm_123456789","1.6.15.3");
            Assert(loaded.Success && loaded.Source==WorldFloorArchiveSource.Active,"legacy JSON sidecar was not loaded");
        }
        finally { Directory.Delete(directory,true); }
    }

    private static string CreateTempDirectory()
    {
        string directory=Path.Combine(Path.GetTempPath(),"world-floor-archive-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void ArchiveIntegrityRejectsMetadataTampering()
    {
        WorldFloorArchiveDocument doc=Doc(Full());
        doc.GameVersion="1.6.15.4";
        Expect<InvalidDataException>(()=>doc.Validate());
    }

    private static void SemanticDetectsMapChange()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveRestorePlan plan=engine.PrepareRestore(Doc(Full()),123456789,"TestFarm_123456789").Plan!;
        WorldFloorSnapshot changed=Full(); changed.MapPayload=Bytes("changed-map"); changed.SealIntegrity();
        WorldFloorArchiveResult result=engine.CompleteRestore(plan,new[]{changed});
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"map change passed semantic check");
    }

    private static void SemanticDetectsRuntimeManifestChange()
    {
        WorldFloorSnapshot floor=Full();
        string before=floor.SemanticSha256;
        floor.RuntimeManifestFingerprint="mods-new";
        floor.SealIntegrity();
        Assert(before!=floor.SemanticSha256,"semantic identity ignored the loaded mod/content manifest");
    }

    private static void SemanticDetectsEntityChange()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveRestorePlan plan=engine.PrepareRestore(Doc(Full()),123456789,"TestFarm_123456789").Plan!;
        WorldFloorSnapshot changed=Full(); changed.EntityPayload=Bytes("changed-entities"); changed.SealIntegrity();
        WorldFloorArchiveResult result=engine.CompleteRestore(plan,new[]{changed});
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"entity change passed semantic check");
    }

    private static void SemanticDetectsMissingFloor()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveRestorePlan plan=engine.PrepareRestore(Doc(Full()),123456789,"TestFarm_123456789").Plan!;
        WorldFloorArchiveResult result=engine.CompleteRestore(plan,Array.Empty<WorldFloorSnapshot>());
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"missing floor passed semantic check");
    }

    private static void SemanticDetectsMapClockChange()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveRestorePlan plan=engine.PrepareRestore(Doc(Full()),123456789,"TestFarm_123456789").Plan!;
        WorldFloorSnapshot changed=Full(); changed.MapElapsedTime++; changed.SealIntegrity();
        WorldFloorArchiveResult result=engine.CompleteRestore(plan,new[]{changed});
        Assert(!result.Success && result.Status==WorldFloorRestoreStatus.Partial,"changed map animation clock passed semantic check");
    }

    private static void PlanDefensiveCopies()
    {
        var engine=new WorldFloorArchiveEngine();
        WorldFloorArchiveRestorePlan plan=engine.PrepareRestore(Doc(Full()),123456789,"TestFarm_123456789").Plan!;
        WorldFloorSnapshot exposed=plan.Floors[0]; exposed.MapPayload[0]=0;
        Assert(engine.CompleteRestore(plan,new[]{Full()}).Success,"mutating exposed plan payload changed internal plan");
    }

    private static void Assert(bool condition,string message)
    {
        if(!condition) throw new InvalidOperationException(message);
    }

    private static void Expect<T>(Action action) where T:Exception
    {
        try { action(); } catch(T) { return; }
        throw new InvalidOperationException("Expected exception was not thrown: "+typeof(T).Name);
    }
}
