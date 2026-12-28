using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuickSave.WorldSave;
using StardewValley;
using Microsoft.Xna.Framework.Graphics;
using StardewValley.Locations;

namespace QuickSave.WorldSave.StardewAdapter;

/// <summary>
/// Read-only observation of one currently cached generated floor. It is deliberately
/// not a restorable snapshot: the full tile-map payload/apply path is a separate stage.
/// </summary>
public sealed class WorldFloorRuntimeObservation
{
    public string FloorKey { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string LocationName { get; init; } = string.Empty;
    public string RuntimeType { get; init; } = string.Empty;
    public int Level { get; init; }
    public string Variant { get; init; } = string.Empty;
    public string MapPath { get; init; } = string.Empty;
    public string GenerationFingerprint { get; init; } = string.Empty;
    public string RuntimeManifestFingerprint { get; init; } = string.Empty;
    public string MapFingerprint { get; init; } = string.Empty;
    public bool MapLoaded { get; init; }
    public string CaptureStatus { get; init; } = "PARTIAL";
    public bool TextureMetadataComplete { get; init; }
    public int MapPayloadBytes { get; init; }
    public bool MapRoundTripVerified { get; init; }
    public bool TextureAssetsRoundTripVerified { get; init; }
    public bool StateXmlRoundTripVerified { get; init; }
    public bool NetFieldsRoundTripVerified { get; init; }
    public string MapPayloadSha256 { get; init; } = string.Empty;
    public long MapElapsedTime { get; init; }
    public int AssetManifestBytes { get; init; }
    public string AssetManifestSha256 { get; init; } = string.Empty;
    public string StateXmlRoundTripRuntimeType { get; init; } = string.Empty;
    public string StateXmlRoundTripSha256 { get; init; } = string.Empty;
    public string NetFieldsRoundTripSha256 { get; init; } = string.Empty;
    public int ClrPublicMemberCount { get; init; }
    public int ClrUnverifiedMemberCount { get; init; }
    public int ClrAuditBytes { get; init; }
    public string ClrAuditSha256 { get; init; } = string.Empty;
    public int NetFieldsPayloadBytes { get; init; }
    public string NetFieldsSha256 { get; init; } = string.Empty;
    public int SerializedStateBytes { get; init; }
    public string SerializedStateSha256 { get; init; } = string.Empty;
    public string RandomAlgorithm { get; init; } = string.Empty;
    public string RandomStateSha256 { get; init; } = string.Empty;
    public IReadOnlyList<string> MissingCoverage { get; init; } = Array.Empty<string>();
    public WorldFloorSnapshot Snapshot { get; init; } = new WorldFloorSnapshot();
}

/// <summary>
/// Enumerates existing MineShaft.activeMines and VolcanoDungeon.activeLevels without
/// calling GetMine/GetLevel, touching Game1.random, forcing map loads, or changing caches.
/// </summary>
public static class StardewWorldFloorCatalogReader
{
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static IReadOnlyList<WorldFloorSnapshot> CaptureActiveSnapshots(string runtimeManifestFingerprint, WorldFloorArchiveDocument? previousArchive = null)
    {
        previousArchive?.Validate();
        if (string.IsNullOrWhiteSpace(runtimeManifestFingerprint)) throw new ArgumentException("Runtime mod manifest fingerprint is required.", nameof(runtimeManifestFingerprint));
        Dictionary<string, long> previousRevisions = previousArchive?.Floors
            .ToDictionary(floor => floor.FloorKey, floor => floor.Revision, StringComparer.Ordinal)
            ?? new Dictionary<string, long>(StringComparer.Ordinal);
        IReadOnlyList<WorldFloorRuntimeObservation> observations = ReadActiveFloors(runtimeManifestFingerprint);
        long capturedAt = DateTime.UtcNow.Ticks;
        foreach (WorldFloorRuntimeObservation observation in observations)
        {
            observation.Snapshot.CapturedAtUtcTicks = capturedAt;
            observation.Snapshot.Revision = previousRevisions.TryGetValue(observation.FloorKey, out long revision) ? checked(revision + 1) : 1;
            observation.Snapshot.SealIntegrity();
        }
        return observations.Select(observation => observation.Snapshot).ToArray();
    }

    public static IReadOnlyList<WorldFloorRuntimeObservation> ReadActiveFloors(string runtimeManifestFingerprint)
    {
        if (string.IsNullOrWhiteSpace(runtimeManifestFingerprint)) throw new ArgumentException("Runtime mod manifest fingerprint is required.", nameof(runtimeManifestFingerprint));
        MineShaft[] minesBefore = MineShaft.activeMines.ToArray();
        VolcanoDungeon[] volcanoBefore = VolcanoDungeon.activeLevels.ToArray();
        GameLocation[] worldLocationsBefore = Game1.locations.ToArray();
        byte[] globalRandomBefore = Game1.random == null ? Array.Empty<byte>() : CaptureRandomState(Game1.random, out _);
        var locations = new List<GameLocation>();
        var seen = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (MineShaft mine in minesBefore)
            if (mine != null && seen.Add(mine)) locations.Add(mine);
        foreach (VolcanoDungeon floor in volcanoBefore)
            if (floor != null && seen.Add(floor)) locations.Add(floor);

        IReadOnlyList<WorldSaveLocationDescriptor> descriptors = StardewWorldSaveLocationManifest.Capture(locations);
        var descriptorByLocation = new Dictionary<string, WorldSaveLocationDescriptor>(StringComparer.Ordinal);
        foreach (WorldSaveLocationDescriptor descriptor in descriptors)
        {
            string key = descriptor.RuntimeType + "|" + descriptor.Name;
            if (!descriptorByLocation.TryAdd(key, descriptor))
                throw new InvalidOperationException("Generated floor location identity is ambiguous: " + key);
        }

        var mapReferencesBefore = new Dictionary<GameLocation, object?>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in locations)
            mapReferencesBefore[location] = location.map;

        var textureHashCache = new Dictionary<Texture2D, string>(ReferenceEqualityComparer.Instance);
        var result = new List<WorldFloorRuntimeObservation>(locations.Count);
        foreach (GameLocation location in locations)
        {
            string runtimeType = location.GetType().FullName ?? location.GetType().Name;
            string descriptorKey = runtimeType + "|" + location.NameOrUniqueName;
            if (!descriptorByLocation.TryGetValue(descriptorKey, out WorldSaveLocationDescriptor? descriptor))
                throw new InvalidOperationException("Generated floor map descriptor is missing: " + descriptorKey);

            if (location is MineShaft mine)
                result.Add(CaptureMine(mine, descriptor, runtimeManifestFingerprint, textureHashCache));
            else if (location is VolcanoDungeon volcano)
                result.Add(CaptureVolcano(volcano, descriptor, runtimeManifestFingerprint, textureHashCache));
            else
                throw new NotSupportedException("Unexpected generated floor runtime type: " + runtimeType);
        }

        if (!SameReferences(minesBefore, MineShaft.activeMines.ToArray())
            || !SameReferences(volcanoBefore, VolcanoDungeon.activeLevels.ToArray())
            || !SameReferences(worldLocationsBefore, Game1.locations.ToArray()))
            throw new InvalidOperationException("Generated floor cache membership changed during read-only catalog capture.");
        foreach (GameLocation location in locations)
            if (!ReferenceEquals(mapReferencesBefore[location], location.map))
                throw new InvalidOperationException("Map loaded-state changed during read-only floor catalog capture: " + location.NameOrUniqueName);
        byte[] globalRandomAfter = Game1.random == null ? Array.Empty<byte>() : CaptureRandomState(Game1.random, out _);
        if (!globalRandomBefore.SequenceEqual(globalRandomAfter))
            throw new InvalidOperationException("Game1.random changed during read-only floor catalog capture.");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (WorldFloorRuntimeObservation observation in result)
            if (!keys.Add(observation.FloorKey))
                throw new InvalidOperationException("Generated floor logical key is ambiguous: " + observation.FloorKey);

        return result.OrderBy(item => item.FloorKey, StringComparer.Ordinal).ToArray();
    }

    private static WorldFloorRuntimeObservation CaptureMine(MineShaft mine, WorldSaveLocationDescriptor descriptor, string runtimeManifestFingerprint, IDictionary<Texture2D, string> textureHashCache)
    {
        if (!MineShaft.IsGeneratedLevel(mine, out int level, out int? forceLayout))
            throw new InvalidOperationException("MineShaft cache contained a non-generated floor.");
        string variant = "map=" + mine.loadedMapNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ";forceLayout=" + (forceLayout?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none");
        string generation = "mine|" + mine.NameOrUniqueName + "|" + level.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "|" + variant + "|" + (mine.mapPath?.Value ?? string.Empty);
        return BuildObservation(mine, descriptor, "mine", level, variant, generation, runtimeManifestFingerprint, mine.mineRandom, textureHashCache);
    }

    private static WorldFloorRuntimeObservation CaptureVolcano(VolcanoDungeon floor, WorldSaveLocationDescriptor descriptor, string runtimeManifestFingerprint, IDictionary<Texture2D, string> textureHashCache)
    {
        int level = floor.level.Value;
        string variant = string.Empty;
        string generation = "volcano|" + floor.NameOrUniqueName + "|" + level.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "|seed=" + floor.generationSeed.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "|layout=" + floor.layoutIndex.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "|" + (floor.mapPath?.Value ?? string.Empty);
        return BuildObservation(floor, descriptor, "volcano", level, variant, generation, runtimeManifestFingerprint, floor.generationRandom, textureHashCache);
    }

    private static WorldFloorRuntimeObservation BuildObservation(GameLocation location, WorldSaveLocationDescriptor descriptor,
        string kind, int level, string variant, string generationContext, string runtimeManifestFingerprint, Random? random, IDictionary<Texture2D, string> textureHashCache)
    {
        var restoreWarnings = new List<string>
        {
            "ENTITY_IDENTITY_AND_COLLECTION_RESTORE_NOT_IMPLEMENTED",
            "NETFIELDS_CLR_AND_RNG_APPLY_NOT_IMPLEMENTED",
            "MAP_LAYOUT_REFRESH_NOT_COMPOSED_WITH_FULL_RESTORE",
            "FULL_FLOOR_RESTORE_TRANSACTION_NOT_IMPLEMENTED"
        };
        var captureWarnings = new List<string>();
        WorldFloorMapPayload? mapPayload = null;
        byte[] netFields = Array.Empty<byte>();
        byte[] serialized = Array.Empty<byte>();
        byte[] randomPayload = Array.Empty<byte>();
        string randomAlgorithm = "UNAVAILABLE";
        try
        {
            if (location.map == null) throw new InvalidOperationException("map is not loaded");
            mapPayload = StardewWorldFloorMapCodec.Capture(location, descriptor.MapFingerprint, textureHashCache);
        }
        catch (Exception ex) { captureWarnings.Add("XTILE_TBIN_CAPTURE:" + ex.GetType().Name); }
        bool mapRoundTripVerified = false;
        bool textureAssetsRoundTripVerified = false;
        if (mapPayload != null)
        {
            try
            {
                mapRoundTripVerified = StardewWorldFloorMapCodec.VerifyRoundTrip(mapPayload);
                if (!mapRoundTripVerified) captureWarnings.Add("XTILE_TBIN_ROUNDTRIP_MISMATCH");
            }
            catch (Exception ex) { captureWarnings.Add("XTILE_TBIN_ROUNDTRIP:" + ex.GetType().Name); }
            try
            {
                textureAssetsRoundTripVerified = StardewWorldFloorMapCodec.VerifyRoundTripAndAssets(mapPayload, textureHashCache);
                if (!textureAssetsRoundTripVerified) captureWarnings.Add("TEXTURE_ASSET_ROUNDTRIP_MISMATCH");
            }
            catch (Exception ex) { captureWarnings.Add("TEXTURE_ASSET_ROUNDTRIP:" + ex.GetType().Name); }
        }
        try { netFields = CaptureNetFields(location); }
        catch (Exception ex) { captureWarnings.Add("NETFIELDS_CAPTURE:" + ex.GetType().Name); }
        try { serialized = StardewWorldSaveSnapshotSource.Serialize(location); }
        catch (Exception ex) { captureWarnings.Add("SERIALIZED_STATE_CAPTURE:" + ex.GetType().Name); }
        WorldFloorStateXmlRoundTripResult? stateRoundTrip = null;
        if (serialized.Length > 0 && netFields.Length > 0)
        {
            try
            {
                stateRoundTrip = StardewWorldFloorStateXmlCodec.VerifyRoundTrip(location, serialized, netFields);
                if (!stateRoundTrip.XmlRoundTripVerified) captureWarnings.Add("FLOOR_XML_ROUNDTRIP_MISMATCH");
                if (!stateRoundTrip.NetFieldsRoundTripVerified) captureWarnings.Add("FLOOR_NETFIELDS_ROUNDTRIP_MISMATCH");
            }
            catch (Exception ex) { captureWarnings.Add("FLOOR_STATE_XML_ROUNDTRIP:" + ex.GetType().Name); }
        }
        else
        {
            captureWarnings.Add("FLOOR_STATE_XML_ROUNDTRIP_INPUT_MISSING");
        }
        if (random != null)
        {
            try { randomPayload = CaptureRandomState(random, out randomAlgorithm); }
            catch (Exception ex) { randomAlgorithm = "UNSUPPORTED"; captureWarnings.Add("LOCAL_RANDOM_STATE:" + ex.GetType().Name); }
        }
        else
        {
            captureWarnings.Add("LOCAL_RANDOM_STATE:UNAVAILABLE");
        }
        if (string.IsNullOrWhiteSpace(runtimeManifestFingerprint)) captureWarnings.Add("RUNTIME_MOD_MANIFEST_MISSING");
        string generationFingerprint = Sha256(Encoding.UTF8.GetBytes(generationContext + "|runtime=" + runtimeManifestFingerprint));
        string floorKey = WorldFloorSnapshot.CreateFloorKey(kind, location.NameOrUniqueName, level);
        string mapFingerprint = descriptor.MapLoaded ? descriptor.MapFingerprint : string.Empty;
        bool textureComplete = IsTextureMetadataComplete(mapFingerprint) && mapPayload != null && mapPayload.AssetManifestBytes.Length > 0 && textureAssetsRoundTripVerified;
        if (!textureComplete) captureWarnings.Add("TEXTURE_METADATA_OR_PIXEL_HASH_COVERAGE_INCOMPLETE");
        WorldFloorClrAuditResult? clrAudit = null;
        if (serialized.Length > 0 && netFields.Length > 0 && randomPayload.Length > 0)
        {
            try
            {
                clrAudit = StardewWorldFloorClrAudit.Capture(location, serialized, netFields, mapPayload, randomPayload);
                if (clrAudit.UnverifiedMemberCount > 0)
                    captureWarnings.Add("PUBLIC_CLR_MEMBERS_UNVERIFIED:" + clrAudit.UnverifiedMemberCount);
            }
            catch (Exception ex) { captureWarnings.Add("PUBLIC_CLR_AUDIT:" + ex.GetType().Name); }
        }
        else
        {
            captureWarnings.Add("PUBLIC_CLR_AUDIT_INPUT_MISSING");
        }
        bool captureComplete = mapPayload != null && mapRoundTripVerified && textureAssetsRoundTripVerified
            && netFields.Length > 0 && serialized.Length > 0 && randomPayload.Length > 0
            && stateRoundTrip != null && stateRoundTrip.XmlRoundTripVerified && stateRoundTrip.NetFieldsRoundTripVerified
            && textureComplete && clrAudit != null && clrAudit.UnverifiedMemberCount == 0 && captureWarnings.Count == 0;
        var missing = restoreWarnings.Concat(captureWarnings).Distinct(StringComparer.Ordinal).ToList();
        var snapshot = new WorldFloorSnapshot
        {
            FloorKey = floorKey,
            Kind = kind,
            LocationName = location.NameOrUniqueName,
            RuntimeType = location.GetType().FullName ?? location.GetType().Name,
            Level = level,
            Variant = variant,
            MapPath = location.mapPath?.Value ?? string.Empty,
            GenerationFingerprint = generationFingerprint,
            RuntimeManifestFingerprint = runtimeManifestFingerprint,
            MapFingerprint = mapFingerprint,
            TextureManifestFingerprint = mapPayload?.AssetManifestSha256 ?? string.Empty,
            CapturedAtUtcTicks = DateTime.UtcNow.Ticks,
            Revision = 1,
            MapElapsedTime = mapPayload?.ElapsedTime ?? 0,
            RestoreSupported = false,
            CaptureStatus = captureComplete ? WorldFloorCaptureStatus.WorldCaptured : WorldFloorCaptureStatus.Partial,
            MapPayload = mapPayload?.TbinBytes ?? Array.Empty<byte>(),
            EntityPayload = serialized,
            NetFieldsPayload = netFields,
            ClrStatePayload = clrAudit?.Payload ?? Array.Empty<byte>(),
            RandomStatePayload = randomPayload,
            AssetManifestPayload = mapPayload?.AssetManifestBytes ?? Array.Empty<byte>(),
            CaptureWarnings = captureWarnings.ToArray(),
            RestoreWarnings = restoreWarnings.ToArray()
        };
        snapshot.SealIntegrity();

        return new WorldFloorRuntimeObservation
        {
            FloorKey = floorKey,
            Kind = kind,
            LocationName = location.NameOrUniqueName,
            RuntimeType = location.GetType().FullName ?? location.GetType().Name,
            Level = level,
            Variant = variant,
            MapPath = location.mapPath?.Value ?? string.Empty,
            GenerationFingerprint = generationFingerprint,
            RuntimeManifestFingerprint = runtimeManifestFingerprint,
            MapFingerprint = mapFingerprint,
            MapLoaded = descriptor.MapLoaded,
            TextureMetadataComplete = textureComplete,
            CaptureStatus = snapshot.CaptureStatus.ToString().ToUpperInvariant(),
            MapPayloadBytes = mapPayload?.TbinBytes.Length ?? 0,
            MapRoundTripVerified = mapRoundTripVerified,
            TextureAssetsRoundTripVerified = textureAssetsRoundTripVerified,
            StateXmlRoundTripVerified = stateRoundTrip?.XmlRoundTripVerified ?? false,
            NetFieldsRoundTripVerified = stateRoundTrip?.NetFieldsRoundTripVerified ?? false,
            MapPayloadSha256 = mapPayload?.TbinSha256 ?? string.Empty,
            MapElapsedTime = mapPayload?.ElapsedTime ?? 0,
            AssetManifestBytes = mapPayload?.AssetManifestBytes.Length ?? 0,
            AssetManifestSha256 = mapPayload?.AssetManifestSha256 ?? string.Empty,
            StateXmlRoundTripRuntimeType = stateRoundTrip?.RestoredRuntimeType ?? string.Empty,
            StateXmlRoundTripSha256 = stateRoundTrip?.RestoredXmlSha256 ?? string.Empty,
            NetFieldsRoundTripSha256 = stateRoundTrip?.RestoredNetFieldsSha256 ?? string.Empty,
            ClrPublicMemberCount = clrAudit?.PublicMemberCount ?? 0,
            ClrUnverifiedMemberCount = clrAudit?.UnverifiedMemberCount ?? 0,
            ClrAuditBytes = clrAudit?.Payload.Length ?? 0,
            ClrAuditSha256 = clrAudit == null ? string.Empty : Sha256(clrAudit.Payload),
            NetFieldsPayloadBytes = netFields.Length,
            NetFieldsSha256 = Sha256(netFields),
            SerializedStateBytes = serialized.Length,
            SerializedStateSha256 = Sha256(serialized),
            RandomAlgorithm = randomAlgorithm,
            RandomStateSha256 = randomPayload.Length == 0 ? string.Empty : Sha256(randomPayload),
            MissingCoverage = Array.AsReadOnly(missing.ToArray()),
            Snapshot = snapshot
        };
    }

    private static byte[] CaptureNetFields(GameLocation location)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            location.NetFields.WriteFull(writer);
        return stream.ToArray();
    }

    private static byte[] CaptureRandomState(Random random, out string algorithm)
    {
        Type randomType = typeof(Random);
        FieldInfo implField = randomType.GetField("_impl", InstanceFlags)
            ?? throw new MissingFieldException(randomType.FullName, "_impl");
        object impl = implField.GetValue(random)
            ?? throw new NotSupportedException("System.Random has no initialized implementation state.");
        Type implType = impl.GetType();
        var values = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        if (implType.FullName == "System.Random+XoshiroImpl")
        {
            algorithm = "dotnet-xoshiro256**-v1";
            ulong[] state = new[] { "_s0", "_s1", "_s2", "_s3" }.Select(name =>
            {
                FieldInfo field = implType.GetField(name, InstanceFlags)
                    ?? throw new MissingFieldException(implType.FullName, name);
                if (field.FieldType != typeof(ulong))
                    throw new NotSupportedException("Unexpected Xoshiro state field type: " + name);
                return (ulong)(field.GetValue(impl) ?? 0UL);
            }).ToArray();
            if (state.All(value => value == 0))
                throw new NotSupportedException("Xoshiro state is all-zero and cannot be restored.");
            for (int i = 0; i < state.Length; i++) values["_s" + i] = state[i];
        }
        else if (implType.FullName == "System.Random+Net5CompatSeedImpl")
        {
            algorithm = "dotnet-net5-compat-subtractive-v1";
            FieldInfo prngField = implType.GetField("_prng", InstanceFlags)
                ?? throw new MissingFieldException(implType.FullName, "_prng");
            object prng = prngField.GetValue(impl)
                ?? throw new NotSupportedException("Net5CompatSeedImpl has no CompatPrng state.");
            Type prngType = prng.GetType();
            FieldInfo seedField = prngType.GetField("_seedArray", InstanceFlags)
                ?? throw new MissingFieldException(prngType.FullName, "_seedArray");
            FieldInfo inextField = prngType.GetField("_inext", InstanceFlags)
                ?? throw new MissingFieldException(prngType.FullName, "_inext");
            FieldInfo inextpField = prngType.GetField("_inextp", InstanceFlags)
                ?? throw new MissingFieldException(prngType.FullName, "_inextp");
            if (seedField.GetValue(prng) is not int[] seedArray || seedArray.Length != 56)
                throw new NotSupportedException("CompatPrng seed array is not initialized with 56 entries.");
            int inext = Convert.ToInt32(inextField.GetValue(prng), System.Globalization.CultureInfo.InvariantCulture);
            int inextp = Convert.ToInt32(inextpField.GetValue(prng), System.Globalization.CultureInfo.InvariantCulture);
            if (inext < 0 || inext >= 56 || inextp < 0 || inextp >= 56)
                throw new NotSupportedException("CompatPrng indices are outside the supported range.");
            values["_seedArray"] = seedArray.ToArray();
            values["_inext"] = inext;
            values["_inextp"] = inextp;
        }
        else
        {
            algorithm = "UNSUPPORTED:" + implType.FullName;
            throw new NotSupportedException("Unsupported per-floor System.Random implementation: " + implType.FullName);
        }
        return JsonSerializer.SerializeToUtf8Bytes(new { algorithm, state = values });
    }

    private static bool IsTextureMetadataComplete(string fingerprint)
    {
        if (string.IsNullOrEmpty(fingerprint) || !fingerprint.StartsWith("WSMF2:", StringComparison.Ordinal))
            return false;
        string[] fields = fingerprint.Split(':');
        return fields.Length == 4 && fields[2] == "1" && fields[3].Length == 64;
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static bool SameReferences<T>(IReadOnlyList<T> before, IReadOnlyList<T> after) where T : class
    {
        if (before.Count != after.Count) return false;
        for (int i = 0; i < before.Count; i++)
            if (!ReferenceEquals(before[i], after[i])) return false;
        return true;
    }
}
