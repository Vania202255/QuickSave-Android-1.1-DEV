using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.Core;

/// <summary>
/// Location-independent data contract for generated dungeon floors.
/// This file intentionally has no Stardew/xTile/Netcode references so its format and
/// validation can be tested without loading game assemblies.
/// Runtime capture/apply adapters are implemented separately.
/// </summary>
internal sealed class DungeonStateDocument
{
    public const int PreviousSchemaVersion = 16;
    public const int LegacySchemaVersion = 17;
    public const int CurrentSchemaVersion = 18;
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string GameVersion { get; set; } = string.Empty;
    public long SaveUniqueId { get; set; }
    public string CapturedUtc { get; set; } = string.Empty;
    public List<DungeonFloorDto> Floors { get; set; } = new List<DungeonFloorDto>();

    public byte[] Serialize()
    {
        SchemaVersion = CurrentSchemaVersion;
        PopulatePayloadHashes();
        Validate();
        return JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
    }

    private void PopulatePayloadHashes()
    {
        if (Floors == null)
            return;

        foreach (DungeonFloorDto floor in Floors)
        {
            if (floor == null)
                continue;

            // A valid floor can contain no entities (for example, an empty generated
            // room). Its floor hash must still cover map/scalar/tile data.
            if (floor.Collections != null)
            {
                foreach (DungeonEntityDto entity in floor.Collections)
                {
                    if (entity == null || entity.Payload == null)
                        continue;

                    entity.PayloadSha256 = ComputePayloadSha256(entity.Payload);
                }
            }

            floor.FloorSha256 = ComputeFloorSha256(floor);
        }
    }

    private static string ComputePayloadSha256(string payload)
    {
        return ComputeBytesSha256(Encoding.UTF8.GetBytes(payload));
    }

    private static string ComputeFloorSha256(DungeonFloorDto floor)
    {
        string previous = floor.FloorSha256;
        try
        {
            floor.FloorSha256 = string.Empty;
            return ComputeBytesSha256(JsonSerializer.SerializeToUtf8Bytes(floor, JsonOptions));
        }
        finally
        {
            floor.FloorSha256 = previous;
        }
    }

    private static string ComputeBytesSha256(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] digest = sha.ComputeHash(bytes);
            return BitConverter.ToString(digest).Replace("-", string.Empty).ToLowerInvariant();
        }
    }

    public static DungeonStateDocument Deserialize(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
            throw new InvalidDataException("dungeon DTO document is empty");
        DungeonStateDocument? document = JsonSerializer.Deserialize<DungeonStateDocument>(bytes, JsonOptions);
        if (document == null)
            throw new InvalidDataException("dungeon DTO document deserialized to null");
        document.Validate();
        if (document.SchemaVersion != CurrentSchemaVersion)
        {
            document.MigrateToCurrent();
            document.PopulatePayloadHashes();
            document.Validate();
        }
        return document;
    }


    internal void MigrateToCurrent()
    {
        if (SchemaVersion == CurrentSchemaVersion)
            return;
        if (SchemaVersion != PreviousSchemaVersion && SchemaVersion != LegacySchemaVersion)
            throw new InvalidDataException("unsupported dungeon DTO migration source schema: "
                + SchemaVersion.ToString(CultureInfo.InvariantCulture));

        foreach (DungeonFloorDto floor in Floors)
        {
            var nextIndexByCollection = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (DungeonEntityDto entity in floor.Collections)
            {
                if (!nextIndexByCollection.TryGetValue(entity.Collection, out int nextIndex))
                    nextIndex = 0;
                if (!entity.CollectionIndex.HasValue)
                    entity.CollectionIndex = nextIndex;
                if (entity.CollectionIndex.Value == int.MaxValue)
                    throw new InvalidDataException("legacy entity collection index overflows at " + floor.Name + "/" + entity.Key);
                nextIndexByCollection[entity.Collection] = Math.Max(nextIndex, entity.CollectionIndex.Value + 1);
            }
        }
        SchemaVersion = CurrentSchemaVersion;
    }

    private static void ValidateTypedProperties(
        IDictionary<string, string?> values,
        IDictionary<string, string> types,
        string path)
    {
        if (values == null || types == null)
            throw new InvalidDataException("property values or type metadata are null at " + path);

        foreach (string key in values.Keys)
        {
            if (string.IsNullOrWhiteSpace(key) || !types.TryGetValue(key, out string? typeName)
                || string.IsNullOrWhiteSpace(typeName))
                throw new InvalidDataException("property type metadata is missing at " + path + "/" + key);
            if (typeName != "System.Boolean" && typeName != "System.Int32"
                && typeName != "System.Single" && typeName != "System.String")
                throw new InvalidDataException("unsupported xTile property value type at " + path + "/" + key + ": " + typeName);
            string? value = values[key];
            if (value == null)
            {
                if (typeName != "System.String")
                    throw new InvalidDataException("only System.String xTile properties may have a null value at " + path + "/" + key);
                continue;
            }

            // The DTO stores xTile values as invariant text plus their original CLR type.
            // Validate the text against that type before accepting or hashing the document.
            bool validValue = typeName switch
            {
                "System.String" => true,
                "System.Boolean" => bool.TryParse(value, out _),
                "System.Int32" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
                "System.Single" => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    && !float.IsNaN(number) && !float.IsInfinity(number),
                _ => false
            };
            if (!validValue)
                throw new InvalidDataException("xTile property value does not match its declared type at " + path + "/" + key + " (" + typeName + ")");
        }

        foreach (string key in types.Keys)
        {
            if (!values.ContainsKey(key))
                throw new InvalidDataException("orphan property type metadata at " + path + "/" + key);
        }
    }

    public void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion && SchemaVersion != LegacySchemaVersion
            && SchemaVersion != PreviousSchemaVersion)
            throw new InvalidDataException("unsupported dungeon DTO schema version: " + SchemaVersion.ToString(CultureInfo.InvariantCulture));
        if (string.IsNullOrWhiteSpace(GameVersion))
            throw new InvalidDataException("dungeon DTO game version is missing");
        if (SaveUniqueId == 0)
            throw new InvalidDataException("dungeon DTO save unique ID is missing");
        if (!DateTimeOffset.TryParse(CapturedUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
            throw new InvalidDataException("dungeon DTO capture timestamp is invalid");
        if (Floors == null || Floors.Count == 0)
            throw new InvalidDataException("dungeon DTO contains no floors");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (DungeonFloorDto floor in Floors)
        {
            if (floor == null || string.IsNullOrWhiteSpace(floor.Name) || !names.Add(floor.Name))
                throw new InvalidDataException("dungeon DTO has an empty or duplicate floor name");
            if (floor.Kind != "mine" && floor.Kind != "volcano")
                throw new InvalidDataException("unsupported dungeon floor kind at " + floor.Name);
            if (floor.Level < 0 || floor.MapWidth <= 0 || floor.MapHeight <= 0
                || string.IsNullOrWhiteSpace(floor.MapPath))
                throw new InvalidDataException("invalid floor level, map dimensions, or map asset path at " + floor.Name);

            if (floor.MineRandomState != null)
            {
                if (floor.Kind != "mine")
                    throw new InvalidDataException("non-mine floor contains a mine Random state at " + floor.Name);
                try { DungeonRandomStateAdapter.Validate(floor.MineRandomState); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                    throw new InvalidDataException("invalid mine Random state at " + floor.Name, ex);
                }
            }
            if (floor.VolcanoRandomState != null)
            {
                if (floor.Kind != "volcano")
                    throw new InvalidDataException("non-volcano floor contains a Volcano generationRandom state at " + floor.Name);
                try { DungeonRandomStateAdapter.Validate(floor.VolcanoRandomState); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                    throw new InvalidDataException("invalid Volcano generationRandom state at " + floor.Name, ex);
                }
            }
            if (floor.Layers == null || floor.Tilesheets == null || floor.Scalars == null || floor.Collections == null
                || floor.TileDeltas == null || floor.MapProperties == null || floor.MapPropertyTypes == null)
                throw new InvalidDataException("dungeon DTO contains a null collection at " + floor.Name);

            ValidateTypedProperties(floor.MapProperties, floor.MapPropertyTypes, floor.Name + "/map");

            if (floor.Layers.Count == 0)
                throw new InvalidDataException("dungeon DTO contains no layers at " + floor.Name);
            var layerSizes = new Dictionary<string, DungeonLayerDto>(StringComparer.Ordinal);
            foreach (DungeonLayerDto layer in floor.Layers)
            {
                if (layer == null || string.IsNullOrWhiteSpace(layer.Id) || layer.Width <= 0 || layer.Height <= 0
                    || layer.TileWidth <= 0 || layer.TileHeight <= 0 || layer.Properties == null || layer.PropertyTypes == null || layerSizes.ContainsKey(layer.Id))
                    throw new InvalidDataException("invalid or duplicate layer metadata at " + floor.Name);
                ValidateTypedProperties(layer.Properties, layer.PropertyTypes, floor.Name + "/layer/" + layer.Id);
                layerSizes.Add(layer.Id, layer);
            }
            if (floor.MapWidth != layerSizes.Values.Max(layer => layer.Width)
                || floor.MapHeight != layerSizes.Values.Max(layer => layer.Height))
                throw new InvalidDataException("floor dimensions do not match its layer dimensions at " + floor.Name);

            if (floor.Tilesheets.Count == 0)
                throw new InvalidDataException("dungeon DTO contains no tilesheets at " + floor.Name);
            var tilesheetIds = new HashSet<string>(StringComparer.Ordinal);
            var tilesheetsById = new Dictionary<string, DungeonTilesheetDto>(StringComparer.Ordinal);
            foreach (DungeonTilesheetDto sheet in floor.Tilesheets)
            {
                if (sheet == null || string.IsNullOrWhiteSpace(sheet.Id) || !tilesheetIds.Add(sheet.Id))
                    throw new InvalidDataException("invalid or duplicate tilesheet identity at " + floor.Name);
                if (sheet.SheetWidth <= 0 || sheet.SheetHeight <= 0 || sheet.TileWidth <= 0 || sheet.TileHeight <= 0
                    || sheet.MarginWidth < 0 || sheet.MarginHeight < 0 || sheet.SpacingWidth < 0 || sheet.SpacingHeight < 0)
                    throw new InvalidDataException("invalid tilesheet dimensions, margin, or spacing at " + floor.Name + "/" + sheet.Id);
                if (sheet.TileIndexProperties == null || sheet.TileIndexPropertyTypes == null || sheet.Properties == null || sheet.PropertyTypes == null)
                    throw new InvalidDataException("tilesheet properties are null at " + floor.Name + "/" + sheet.Id);
                ValidateTypedProperties(sheet.Properties, sheet.PropertyTypes, floor.Name + "/tilesheet/" + sheet.Id);
                foreach (KeyValuePair<int, Dictionary<string, string?>> typedIndex in sheet.TileIndexProperties)
                {
                    if (!sheet.TileIndexPropertyTypes.TryGetValue(typedIndex.Key, out Dictionary<string, string>? indexTypes))
                        throw new InvalidDataException("tile-index property types are missing at " + floor.Name + "/" + sheet.Id + "/" + typedIndex.Key.ToString(CultureInfo.InvariantCulture));
                    ValidateTypedProperties(typedIndex.Value, indexTypes, floor.Name + "/tilesheet/" + sheet.Id + "/tile-index/" + typedIndex.Key.ToString(CultureInfo.InvariantCulture));
                }
                foreach (int typedIndex in sheet.TileIndexPropertyTypes.Keys)
                {
                    if (!sheet.TileIndexProperties.ContainsKey(typedIndex))
                        throw new InvalidDataException("orphan tile-index property types at " + floor.Name + "/" + sheet.Id);
                }
                tilesheetsById.Add(sheet.Id, sheet);
                foreach (KeyValuePair<int, Dictionary<string, string?>> indexProperties in sheet.TileIndexProperties)
                {
                    if (indexProperties.Key < 0 || indexProperties.Key >= sheet.SheetWidth * sheet.SheetHeight
                        || indexProperties.Value == null || indexProperties.Value.Keys.Any(string.IsNullOrWhiteSpace))
                        throw new InvalidDataException("invalid tile-index properties at " + floor.Name + "/" + sheet.Id);
                }
            }

            var entityKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (DungeonEntityDto entity in floor.Collections)
            {
                if (entity == null || string.IsNullOrWhiteSpace(entity.Collection)
                    || string.IsNullOrWhiteSpace(entity.TypeId) || string.IsNullOrWhiteSpace(entity.Key)
                    || !entityKeys.Add(entity.Collection.Length.ToString(CultureInfo.InvariantCulture) + ":" + entity.Collection + entity.Key))
                    throw new InvalidDataException("invalid or duplicate entity record at " + floor.Name);
                if (SchemaVersion == CurrentSchemaVersion
                    && (!entity.CollectionIndex.HasValue || entity.CollectionIndex.Value < 0))
                    throw new InvalidDataException("entity collection index is missing or invalid at " + floor.Name + "/" + entity.Key);
                if (entity.CollectionIndex.HasValue && entity.CollectionIndex.Value < 0)
                    throw new InvalidDataException("entity collection index is negative at " + floor.Name + "/" + entity.Key);
                if (entity.Payload == null || entity.PayloadFormat != "xml-fragment" && entity.PayloadFormat != "json")
                    throw new InvalidDataException("invalid entity payload at " + floor.Name + "/" + entity.Key);
                if (entity.PayloadSha256 == null || entity.PayloadSha256.Length != 64
                    || !string.Equals(entity.PayloadSha256, ComputePayloadSha256(entity.Payload), StringComparison.Ordinal))
                    throw new InvalidDataException("entity payload hash mismatch at " + floor.Name + "/" + entity.Key);
                if (entity.PayloadFormat == "json")
                {
                    try
                    {
                        using (JsonDocument.Parse(entity.Payload))
                        {
                        }
                    }
                    catch (JsonException ex)
                    {
                        throw new InvalidDataException("entity JSON payload is malformed at " + floor.Name + "/" + entity.Key, ex);
                    }
                }
                bool hasNetworkState = !string.IsNullOrEmpty(entity.NetworkStateFormat)
                    || !string.IsNullOrEmpty(entity.NetworkStateSchema)
                    || !string.IsNullOrEmpty(entity.NetworkStatePayload)
                    || !string.IsNullOrEmpty(entity.NetworkStateSha256);
                if (hasNetworkState)
                {
                    _ = DungeonNetFieldsPayloadContract.Validate(
                        entity.NetworkStateFormat, entity.NetworkStateSchema,
                        entity.NetworkStatePayload, entity.NetworkStateSha256,
                        floor.Name + "/" + entity.Key);
                    if (!string.Equals(entity.Collection, "characters", StringComparison.Ordinal))
                        throw new InvalidDataException("NetFields state is only valid for character entities at " + floor.Name + "/" + entity.Key);
                }
                if (float.IsNaN(entity.PositionX) || float.IsInfinity(entity.PositionX)
                    || float.IsNaN(entity.PositionY) || float.IsInfinity(entity.PositionY))
                    throw new InvalidDataException("non-finite entity position at " + floor.Name + "/" + entity.Key);
            }

            var tileKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (DungeonTileDeltaDto tile in floor.TileDeltas)
            {
                if (tile == null || string.IsNullOrWhiteSpace(tile.Layer) || !layerSizes.TryGetValue(tile.Layer, out DungeonLayerDto? layer)
                    || tile.X < 0 || tile.Y < 0 || tile.X >= layer.Width || tile.Y >= layer.Height)
                    throw new InvalidDataException("invalid map tile delta at " + floor.Name);
                string key = tile.Layer + "|" + tile.X.ToString(CultureInfo.InvariantCulture) + "|" + tile.Y.ToString(CultureInfo.InvariantCulture);
                if (!tileKeys.Add(key))
                    throw new InvalidDataException("duplicate map tile delta at " + floor.Name + ": " + key);
                if (tile.Frames == null || tile.Properties == null || tile.PropertyTypes == null)
                    throw new InvalidDataException("tile delta frame/property collection is null at " + floor.Name + ": " + key);
                ValidateTypedProperties(tile.Properties, tile.PropertyTypes, floor.Name + "/tile/" + key);
                if (tile.Removed)
                {
                    // Empty-cell deltas are explicit removals, not partially populated tiles.
                    if (!string.IsNullOrEmpty(tile.TileSheetId) || !string.IsNullOrEmpty(tile.TileType)
                        || !string.IsNullOrEmpty(tile.BlendMode) || tile.TileIndex != 0
                        || tile.FrameInterval != 0 || tile.Frames.Count != 0
                        || tile.Properties.Count != 0 || tile.PropertyTypes.Count != 0
                        || tile.FlipHorizontal || tile.FlipVertical || tile.FlipDiagonal)
                        throw new InvalidDataException("removed tile delta contains tile payload at " + floor.Name + ": " + key);
                }
                else
                {
                    const string staticTileType = "xTile.Tiles.StaticTile";
                    const string animatedTileType = "xTile.Tiles.AnimatedTile";
                    if (string.IsNullOrWhiteSpace(tile.TileSheetId) || !tilesheetIds.Contains(tile.TileSheetId)
                        || (tile.TileType != staticTileType && tile.TileType != animatedTileType)
                        || string.IsNullOrWhiteSpace(tile.BlendMode)
                        || tile.TileIndex < 0 || tile.TileIndex >= tilesheetsById[tile.TileSheetId].SheetWidth * tilesheetsById[tile.TileSheetId].SheetHeight)
                        throw new InvalidDataException("tile delta has unsupported runtime type, tilesheet identity, blend mode, or index at " + floor.Name + ": " + key);

                    if (tile.TileType == staticTileType && (tile.Frames.Count != 0 || tile.FrameInterval != 0))
                        throw new InvalidDataException("static tile contains animated frame data at " + floor.Name + ": " + key);
                    if (tile.TileType == animatedTileType)
                    {
                        if (tile.Frames.Count == 0 || tile.FrameInterval <= 0)
                            throw new InvalidDataException("animated tile has no valid frames or interval at " + floor.Name + ": " + key);
                        foreach (DungeonTileFrameDto frame in tile.Frames)
                        {
                            if (frame == null || string.IsNullOrWhiteSpace(frame.TileSheetId)
                                || !tilesheetIds.Contains(frame.TileSheetId) || frame.TileIndex < 0
                                || frame.TileIndex >= tilesheetsById[frame.TileSheetId].SheetWidth * tilesheetsById[frame.TileSheetId].SheetHeight
                                || string.IsNullOrWhiteSpace(frame.BlendMode) || frame.Properties == null || frame.PropertyTypes == null)
                                throw new InvalidDataException("animated tile frame has invalid tilesheet identity, index, or properties at " + floor.Name + ": " + key);
                            ValidateTypedProperties(frame.Properties, frame.PropertyTypes, floor.Name + "/tile-frame/" + key);
                        }
                    }
                    ValidateTypedProperties(tile.Properties, tile.PropertyTypes, floor.Name + "/tile/" + key);
                }
            }
            if (floor.FloorSha256 == null || floor.FloorSha256.Length != 64
                || !string.Equals(floor.FloorSha256, ComputeFloorSha256(floor), StringComparison.Ordinal))
                throw new InvalidDataException("dungeon floor hash mismatch at " + floor.Name);
        }
    }
}


/// <summary>Decodes xTile's reserved tile-index property keys stored in TileSheet.Properties.</summary>
internal static class DungeonTileIndexPropertyKey
{
    private const string Prefix = "@TileIndex@";

    public static bool TryParse(string? key, out int tileIndex, out string propertyName)
    {
        tileIndex = -1;
        propertyName = string.Empty;
        if (string.IsNullOrEmpty(key) || !key.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        string remainder = key.Substring(Prefix.Length);
        int separator = remainder.IndexOf('@');
        if (separator <= 0 || separator == remainder.Length - 1
            || remainder.IndexOf('@', separator + 1) >= 0)
            return false;

        if (!int.TryParse(remainder.Substring(0, separator), NumberStyles.None,
                CultureInfo.InvariantCulture, out tileIndex) || tileIndex < 0)
            return false;

        propertyName = remainder.Substring(separator + 1);
        return propertyName.Length > 0;
    }
}

internal sealed class DungeonFloorDto
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public int Level { get; set; }
    public string MapPath { get; set; } = string.Empty;
    public List<DungeonLayerDto> Layers { get; set; } = new List<DungeonLayerDto>();
    public string FloorSha256 { get; set; } = string.Empty;
    public int MapWidth { get; set; }
    public int MapHeight { get; set; }
    public List<DungeonTilesheetDto> Tilesheets { get; set; } = new List<DungeonTilesheetDto>();
    public Dictionary<string, string> Scalars { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public List<DungeonEntityDto> Collections { get; set; } = new List<DungeonEntityDto>();
    public List<DungeonTileDeltaDto> TileDeltas { get; set; } = new List<DungeonTileDeltaDto>();
    public Dictionary<string, string?> MapProperties { get; set; } = new Dictionary<string, string?>(StringComparer.Ordinal);
    public Dictionary<string, string> MapPropertyTypes { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public DungeonRandomStateDto? MineRandomState { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonRandomStateDto? VolcanoRandomState { get; set; }
}

internal sealed class DungeonLayerDto
{
    public string Id { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public int TileWidth { get; set; }
    public int TileHeight { get; set; }
    public bool Visible { get; set; } = true;
    public Dictionary<string, string?> Properties { get; set; } = new Dictionary<string, string?>(StringComparer.Ordinal);
    public Dictionary<string, string> PropertyTypes { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

internal sealed class DungeonTilesheetDto
{
    public string Id { get; set; } = string.Empty;
    public string ImageSource { get; set; } = string.Empty;
    public int SheetWidth { get; set; }
    public int SheetHeight { get; set; }
    public int TileWidth { get; set; }
    public int TileHeight { get; set; }
    public int MarginWidth { get; set; }
    public int MarginHeight { get; set; }
    public int SpacingWidth { get; set; }
    public int SpacingHeight { get; set; }
    public Dictionary<string, string?> Properties { get; set; } = new Dictionary<string, string?>(StringComparer.Ordinal);
    public Dictionary<string, string> PropertyTypes { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public Dictionary<int, Dictionary<string, string>> TileIndexPropertyTypes { get; set; } = new Dictionary<int, Dictionary<string, string>>();
    public Dictionary<int, Dictionary<string, string?>> TileIndexProperties { get; set; }
        = new Dictionary<int, Dictionary<string, string?>>();
}

internal sealed class DungeonEntityDto
{
    public string Collection { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public float PositionX { get; set; }
    public float PositionY { get; set; }
    public int TileX { get; set; }
    public int TileY { get; set; }
    public string PayloadFormat { get; set; } = "json";
    public string Payload { get; set; } = string.Empty;
    public string PayloadSha256 { get; set; } = string.Empty;
    public string NetworkStateFormat { get; set; } = string.Empty;
    public string NetworkStateSchema { get; set; } = string.Empty;
    public string NetworkStatePayload { get; set; } = string.Empty;
    public string NetworkStateSha256 { get; set; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CollectionIndex { get; set; }
}

internal sealed class DungeonTileDeltaDto
{
    public string Layer { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public string TileSheetId { get; set; } = string.Empty;
    public string TileType { get; set; } = string.Empty;
    public string BlendMode { get; set; } = string.Empty;
    public int TileIndex { get; set; }
    public long FrameInterval { get; set; }
    public List<DungeonTileFrameDto> Frames { get; set; } = new List<DungeonTileFrameDto>();
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }
    public bool FlipDiagonal { get; set; }
    public bool Removed { get; set; }
    public Dictionary<string, string?> Properties { get; set; } = new Dictionary<string, string?>(StringComparer.Ordinal);
    public Dictionary<string, string> PropertyTypes { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

internal sealed class DungeonTileFrameDto
{
    public string TileSheetId { get; set; } = string.Empty;
    public int TileIndex { get; set; }
    public string BlendMode { get; set; } = string.Empty;
    public Dictionary<string, string?> Properties { get; set; } = new Dictionary<string, string?>(StringComparer.Ordinal);
    public Dictionary<string, string> PropertyTypes { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
}
