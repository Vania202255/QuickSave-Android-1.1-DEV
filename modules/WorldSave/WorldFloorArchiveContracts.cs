using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.WorldSave;

public static class WorldFloorArchiveContract
{
    public const int CurrentSchemaVersion = 1;
    public const int MaximumArchiveBytes = 96 * 1024 * 1024;
    public const int MaximumPayloadBytes = 32 * 1024 * 1024;
}

public enum WorldFloorCaptureStatus { RecipeOnly = 0, WorldCaptured = 1, Partial = 2 }
public enum WorldFloorRestoreStatus { Verified = 0, Partial = 1, Failed = 2 }

public sealed class WorldFloorSnapshot
{
    public string FloorKey { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public string RuntimeType { get; set; } = string.Empty;
    public int Level { get; set; }
    public string Variant { get; set; } = string.Empty;
    public string MapPath { get; set; } = string.Empty;
    public string GenerationFingerprint { get; set; } = string.Empty;
    public string RuntimeManifestFingerprint { get; set; } = string.Empty;
    public string MapFingerprint { get; set; } = string.Empty;
    public string TextureManifestFingerprint { get; set; } = string.Empty;
    public long CapturedAtUtcTicks { get; set; }
    public long Revision { get; set; }
    public long MapElapsedTime { get; set; }
    public bool RestoreSupported { get; set; }
    public string IntegritySha256 { get; set; } = string.Empty;
    public string[] CaptureWarnings { get; set; } = Array.Empty<string>();
    public string[] RestoreWarnings { get; set; } = Array.Empty<string>();
    public WorldFloorCaptureStatus CaptureStatus { get; set; }
    public byte[] MapPayload { get; set; } = Array.Empty<byte>();
    public byte[] EntityPayload { get; set; } = Array.Empty<byte>();
    public byte[] NetFieldsPayload { get; set; } = Array.Empty<byte>();
    public byte[] ClrStatePayload { get; set; } = Array.Empty<byte>();
    public byte[] RandomStatePayload { get; set; } = Array.Empty<byte>();
    public byte[] AssetManifestPayload { get; set; } = Array.Empty<byte>();

    public bool HasCompletePayload => MapPayload.Length > 0 && EntityPayload.Length > 0
        && NetFieldsPayload.Length > 0 && ClrStatePayload.Length > 0
        && RandomStatePayload.Length > 0 && AssetManifestPayload.Length > 0
        && !string.IsNullOrWhiteSpace(MapFingerprint)
        && !string.IsNullOrWhiteSpace(TextureManifestFingerprint);

    public string SemanticSha256 => ComputeSemanticSha256(this);

    public static string CreateFloorKey(string kind, string locationName, int level) =>
        Uri.EscapeDataString(kind ?? string.Empty) + "|"
        + Uri.EscapeDataString(locationName ?? string.Empty) + "|"
        + level.ToString(CultureInfo.InvariantCulture);

    public void SealIntegrity() => IntegritySha256 = ComputeIntegritySha256(this);

    private static string ComputeIntegritySha256(WorldFloorSnapshot snapshot)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            WriteString(writer, ComputeSemanticSha256(snapshot));
            writer.Write((int)snapshot.CaptureStatus);
            writer.Write(snapshot.RestoreSupported);
            writer.Write(snapshot.CapturedAtUtcTicks);
            writer.Write(snapshot.Revision);
            writer.Write(snapshot.CaptureWarnings.Length);
            foreach (string warning in snapshot.CaptureWarnings) WriteString(writer, warning);
            writer.Write(snapshot.RestoreWarnings.Length);
            foreach (string warning in snapshot.RestoreWarnings) WriteString(writer, warning);
        }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(FloorKey) || string.IsNullOrWhiteSpace(Kind)
            || string.IsNullOrWhiteSpace(LocationName) || string.IsNullOrWhiteSpace(RuntimeType)
            || string.IsNullOrWhiteSpace(MapPath) || string.IsNullOrWhiteSpace(GenerationFingerprint))
            throw new InvalidDataException("World floor identity or generation provenance is incomplete.");
        if (Level < 0 || CapturedAtUtcTicks < 0 || Revision < 0 || MapElapsedTime < 0 || CaptureWarnings == null || CaptureWarnings.Length > 256 || RestoreWarnings == null || RestoreWarnings.Length > 256)
            throw new InvalidDataException("World floor level, timestamp, revision, map clock, or capture warning list is invalid.");
        if (CaptureWarnings.Any(string.IsNullOrWhiteSpace) || RestoreWarnings.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("World floor capture or restore warnings contain an empty entry.");
        if (!string.Equals(FloorKey, CreateFloorKey(Kind, LocationName, Level), StringComparison.Ordinal))
            throw new InvalidDataException("World floor key is not the canonical stable identity for kind, location and level.");
        if (!Enum.IsDefined(CaptureStatus))
            throw new InvalidDataException("World floor capture status is unknown.");
        ValidatePayload(MapPayload, nameof(MapPayload));
        ValidatePayload(EntityPayload, nameof(EntityPayload));
        ValidatePayload(NetFieldsPayload, nameof(NetFieldsPayload));
        ValidatePayload(ClrStatePayload, nameof(ClrStatePayload));
        ValidatePayload(RandomStatePayload, nameof(RandomStatePayload));
        ValidatePayload(AssetManifestPayload, nameof(AssetManifestPayload));
        if (CaptureStatus == WorldFloorCaptureStatus.WorldCaptured && !HasCompletePayload)
            throw new InvalidDataException("WORLD_CAPTURED requires map, entity, NetFields, CLR, RNG and asset payloads.");
        if (CaptureStatus == WorldFloorCaptureStatus.WorldCaptured && CaptureWarnings.Length > 0)
            throw new InvalidDataException("WORLD_CAPTURED cannot contain unresolved capture warnings.");
        if (CaptureStatus == WorldFloorCaptureStatus.WorldCaptured && string.IsNullOrWhiteSpace(IntegritySha256))
            throw new InvalidDataException("WORLD_CAPTURED requires a sealed SHA-256 integrity value.");
        if (!string.IsNullOrWhiteSpace(IntegritySha256)
            && !string.Equals(IntegritySha256, ComputeIntegritySha256(this), StringComparison.Ordinal))
            throw new InvalidDataException("World floor payload integrity SHA-256 mismatch.");
        if (CaptureStatus == WorldFloorCaptureStatus.RecipeOnly
            && (MapPayload.Length != 0 || EntityPayload.Length != 0 || NetFieldsPayload.Length != 0
                || ClrStatePayload.Length != 0 || RandomStatePayload.Length != 0))
            throw new InvalidDataException("RECIPE_ONLY cannot claim captured mutable world payloads.");
    }

    private static void ValidatePayload(byte[]? payload, string name)
    {
        if (payload == null) throw new InvalidDataException("World floor payload is null: " + name);
        if (payload.Length > WorldFloorArchiveContract.MaximumPayloadBytes)
            throw new InvalidDataException("World floor payload exceeds the size limit: " + name);
    }

    private static string ComputeSemanticSha256(WorldFloorSnapshot snapshot)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            WriteString(writer, snapshot.FloorKey); WriteString(writer, snapshot.Kind);
            WriteString(writer, snapshot.LocationName); WriteString(writer, snapshot.RuntimeType);
            writer.Write(snapshot.Level); WriteString(writer, snapshot.Variant);
            WriteString(writer, snapshot.MapPath); WriteString(writer, snapshot.GenerationFingerprint);
            WriteString(writer, snapshot.MapFingerprint); WriteString(writer, snapshot.TextureManifestFingerprint);
            writer.Write(snapshot.MapElapsedTime);
            WritePayload(writer, snapshot.MapPayload); WritePayload(writer, snapshot.EntityPayload);
            WritePayload(writer, snapshot.NetFieldsPayload); WritePayload(writer, snapshot.ClrStatePayload);
            WritePayload(writer, snapshot.RandomStatePayload); WritePayload(writer, snapshot.AssetManifestPayload);
        }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static void WriteString(BinaryWriter writer, string? value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        writer.Write(bytes.Length); writer.Write(bytes);
    }

    private static void WritePayload(BinaryWriter writer, byte[] payload)
    {
        writer.Write(payload.Length); writer.Write(payload);
    }
}

public sealed class WorldFloorArchiveDocument
{
    public int SchemaVersion { get; set; } = WorldFloorArchiveContract.CurrentSchemaVersion;
    public ulong SaveUniqueId { get; set; }
    public string SaveName { get; set; } = string.Empty;
    public string GameVersion { get; set; } = string.Empty;
    public long ArchiveRevision { get; set; }
    public long UpdatedAtUtcTicks { get; set; }
    public List<WorldFloorSnapshot> Floors { get; set; } = new List<WorldFloorSnapshot>();
    public string ArchiveIntegritySha256 { get; set; } = string.Empty;

    public void Validate()
    {
        if (SchemaVersion != WorldFloorArchiveContract.CurrentSchemaVersion)
            throw new NotSupportedException("Unsupported World Floor Archive schema: " + SchemaVersion);
        if (SaveUniqueId == 0 || string.IsNullOrWhiteSpace(SaveName) || string.IsNullOrWhiteSpace(GameVersion))
            throw new InvalidDataException("World Floor Archive save identity or game version is incomplete.");
        if (ArchiveRevision < 0 || UpdatedAtUtcTicks < 0 || Floors == null)
            throw new InvalidDataException("World Floor Archive revision, timestamp, or floor list is invalid.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (WorldFloorSnapshot floor in Floors)
        {
            if (floor == null) throw new InvalidDataException("World Floor Archive contains a null floor record.");
            floor.Validate();
            if (!keys.Add(floor.FloorKey))
                throw new InvalidDataException("World Floor Archive contains duplicate floor key: " + floor.FloorKey);
        }
        if (string.IsNullOrWhiteSpace(ArchiveIntegritySha256)
            || !string.Equals(ArchiveIntegritySha256, ComputeArchiveIntegritySha256(this), StringComparison.Ordinal))
            throw new InvalidDataException("World Floor Archive integrity SHA-256 mismatch.");
    }

    public void SealIntegrity()
    {
        if (Floors == null) throw new InvalidDataException("World Floor Archive floor list is null.");
        foreach (WorldFloorSnapshot floor in Floors)
        {
            if (floor == null) throw new InvalidDataException("World Floor Archive contains a null floor record.");
            if (string.IsNullOrWhiteSpace(floor.IntegritySha256)) floor.SealIntegrity();
            floor.Validate();
        }
        ArchiveIntegritySha256 = ComputeArchiveIntegritySha256(this);
    }

    private static string ComputeArchiveIntegritySha256(WorldFloorArchiveDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(document.SchemaVersion);
            writer.Write(document.SaveUniqueId);
            WriteString(writer, document.SaveName);
            WriteString(writer, document.GameVersion);
            writer.Write(document.ArchiveRevision);
            writer.Write(document.UpdatedAtUtcTicks);
            WorldFloorSnapshot[] ordered = document.Floors.OrderBy(floor => floor.FloorKey, StringComparer.Ordinal).ToArray();
            writer.Write(ordered.Length);
            foreach (WorldFloorSnapshot floor in ordered)
            {
                WriteString(writer, floor.FloorKey);
                WriteString(writer, floor.IntegritySha256);
                writer.Write((int)floor.CaptureStatus);
                writer.Write(floor.RestoreSupported);
                writer.Write(floor.CapturedAtUtcTicks);
                writer.Write(floor.Revision);
            }
        }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static void WriteString(BinaryWriter writer, string? value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }
}

public sealed class WorldFloorArchiveRestorePlan
{
    private readonly WorldFloorSnapshot[] floors;
    internal WorldFloorArchiveRestorePlan(ulong saveUniqueId, string saveName, string gameVersion, IEnumerable<WorldFloorSnapshot> floors)
    {
        SaveUniqueId = saveUniqueId; SaveName = saveName; GameVersion = gameVersion;
        this.floors = floors.Select(Clone).ToArray();
    }
    public ulong SaveUniqueId { get; }
    public string SaveName { get; }
    public string GameVersion { get; }
    public IReadOnlyList<WorldFloorSnapshot> Floors => Array.AsReadOnly(floors.Select(Clone).ToArray());
    internal IReadOnlyList<WorldFloorSnapshot> FloorsUnsafe => floors;

    internal static WorldFloorSnapshot Clone(WorldFloorSnapshot s) => new WorldFloorSnapshot
    {
        FloorKey=s.FloorKey, Kind=s.Kind, LocationName=s.LocationName, RuntimeType=s.RuntimeType,
        Level=s.Level, Variant=s.Variant, MapPath=s.MapPath, GenerationFingerprint=s.GenerationFingerprint,
        MapFingerprint=s.MapFingerprint, TextureManifestFingerprint=s.TextureManifestFingerprint,
        CapturedAtUtcTicks=s.CapturedAtUtcTicks, Revision=s.Revision, MapElapsedTime=s.MapElapsedTime,
        RestoreSupported=s.RestoreSupported, IntegritySha256=s.IntegritySha256, CaptureWarnings=(string[])s.CaptureWarnings.Clone(), RestoreWarnings=(string[])s.RestoreWarnings.Clone(), CaptureStatus=s.CaptureStatus,
        MapPayload=(byte[])s.MapPayload.Clone(), EntityPayload=(byte[])s.EntityPayload.Clone(),
        NetFieldsPayload=(byte[])s.NetFieldsPayload.Clone(), ClrStatePayload=(byte[])s.ClrStatePayload.Clone(),
        RandomStatePayload=(byte[])s.RandomStatePayload.Clone(), AssetManifestPayload=(byte[])s.AssetManifestPayload.Clone()
    };
}

public sealed class WorldFloorArchiveResult
{
    private WorldFloorArchiveResult(bool success, WorldFloorArchiveDocument? document, WorldFloorArchiveRestorePlan? plan,
        WorldFloorRestoreStatus status, string message)
    { Success=success; Document=document; Plan=plan; Status=status; Message=message; }
    public bool Success { get; }
    public WorldFloorArchiveDocument? Document { get; }
    public WorldFloorArchiveRestorePlan? Plan { get; }
    public WorldFloorRestoreStatus Status { get; }
    public string Message { get; }
    internal static WorldFloorArchiveResult Ok(WorldFloorArchiveDocument document) =>
        new WorldFloorArchiveResult(true, document, null, WorldFloorRestoreStatus.Verified, string.Empty);
    internal static WorldFloorArchiveResult PlanReady(WorldFloorArchiveRestorePlan plan) =>
        new WorldFloorArchiveResult(true, null, plan, WorldFloorRestoreStatus.Verified, string.Empty);
    internal static WorldFloorArchiveResult Fail(WorldFloorRestoreStatus status, string message) =>
        new WorldFloorArchiveResult(false, null, null, status, message);
}

public static class WorldFloorArchiveCodec
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive=false, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        MaxDepth=96, WriteIndented=false
    };

    public static byte[] Serialize(WorldFloorArchiveDocument document)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        if (string.IsNullOrWhiteSpace(document.ArchiveIntegritySha256)) document.SealIntegrity();
        document.Validate();
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(document,Options);
        if (bytes.Length>WorldFloorArchiveContract.MaximumArchiveBytes)
            throw new InvalidDataException("World Floor Archive exceeds the maximum encoded size.");
        return bytes;
    }

    public static WorldFloorArchiveDocument Deserialize(byte[] bytes)
    {
        if (bytes==null || bytes.Length==0) throw new InvalidDataException("World Floor Archive payload is empty.");
        if (bytes.Length>WorldFloorArchiveContract.MaximumArchiveBytes)
            throw new InvalidDataException("World Floor Archive exceeds the maximum encoded size.");
        try
        {
            using JsonDocument parsed=JsonDocument.Parse(bytes,new JsonDocumentOptions
            { AllowTrailingCommas=false, CommentHandling=JsonCommentHandling.Disallow, MaxDepth=96 });
            EnsureNoDuplicateProperties(parsed.RootElement,"$");
            WorldFloorArchiveDocument document=JsonSerializer.Deserialize<WorldFloorArchiveDocument>(bytes,Options)
                ?? throw new InvalidDataException("World Floor Archive JSON produced null.");
            document.Validate(); return document;
        }
        catch(JsonException ex)
        { throw new InvalidDataException("World Floor Archive JSON is malformed or contains unknown fields.",ex); }
    }

    private static void EnsureNoDuplicateProperties(JsonElement element,string path)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(JsonProperty property in element.EnumerateObject())
            {
                if(!names.Add(property.Name)) throw new InvalidDataException("Duplicate JSON property at "+path+"."+property.Name+".");
                EnsureNoDuplicateProperties(property.Value,path+"."+property.Name);
            }
        }
        else if(element.ValueKind==JsonValueKind.Array)
        {
            int index=0; foreach(JsonElement item in element.EnumerateArray())
                EnsureNoDuplicateProperties(item,path+"["+(index++)+"]");
        }
    }
}
