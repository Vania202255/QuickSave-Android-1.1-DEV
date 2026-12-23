using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Read-only first-pass capture adapter for generated dungeon floors.
/// It records map topology/tiles and an allow-listed entity manifest without
/// serializing any Stardew location, NetField, xTile object, or mod object.
/// Restore is intentionally a separate gate until a transactional apply adapter exists.
/// </summary>
internal static class DungeonStateCapture
{
    private static readonly string[] ScalarNames =
    {
        "mineLevel", "netStonesLeftOnThisLevel", "netTileBeneathLadder", "netTileBeneathElevator",
        "netTileBeneathMushroomTree", "netIsSlimeArea", "netIsMonsterArea", "netIsTreasureRoom",
        "netIsDinoArea", "netIsQuarryArea", "netAmbientFog", "netLighting", "netFogColor",
        "netElevatorLightSpot", "mapImageSource", "rainbowLights", "isLightingDark", "isFogUp",
        "elevatorShouldDing", "createLadderAtEvent", "createLadderDownEvent", "level",
        "generationSeed", "layoutIndex", "cooledLavaTiles", "dirtTiles", "shortcutOutUnlocked",
        "bridgeUnlocked", "possibleSwitchPositions", "possibleGatePositions", "startPosition", "endPosition",
        "localCooledLavaTiles", "pixelMap", "heightMap", "waterTiles", "mapWidth", "mapHeight", "modData"
    };

    private static readonly string[] EntityMembers =
    {
        "QualifiedItemId", "ItemId", "Name", "name", "Stack", "Quality", "Category",
        "ParentSheetIndex", "parentSheetIndex", "bigCraftable", "IsRecipe", "Price",
        "Health", "MaxHealth", "health", "StunTime", "FacingDirection", "facingDirection",
        "isSpawnedObject", "MinutesUntilReady", "minutesUntilReady", "readyForHarvest",
        "growthStage", "daysUntilMature", "daysOfGrowth", "flipped", "showNextIndex",
        "whichFloor", "netName", "triggeredOpen", "opened", "pressedSwitches", "gateIndex",
        "tilePosition", "localOpened", "localPressedSwitches", "isGlowing", "glowingColor",
        "isHardModeMonster", "isPrismatic", "wasKilled", "isInvincible", "resilience",
        "slipperiness", "Position", "position", "tileLocation", "velocity", "scale",
        "treeType", "stump", "tapped", "fertilized", "hasSeed", "state",
        "fertilizer", "wateringCan", "isFertilized", "soilType", "preserve", "preservedType",
        "preservedParentSheetIndex", "preservedItemId", "preservedStack", "furniture_type",
        "rotation", "currentRotation", "x", "y", "X", "Y", "TargetName", "TargetX",
        "TargetY", "npcOnly", "flipFarmer", "locked", "open", "width", "height"
    };

    private static readonly string[] NestedEntityMembers =
    {
        "Items", "items", "heldObject", "heldItems", "inventory", "attachments", "boots", "rings",
        "item", "Item", "chunks", "Chunks"
    };

    private static readonly string[] CollectionNames =
    {
        "objects", "terrainFeatures", "resourceClumps", "largeTerrainFeatures",
        "characters", "furniture", "debris", "doors", "interiorDoors", "warps", "dwarfGates"
    };

    public static DungeonStateDocument Capture(IEnumerable<GameLocation> locations)
    {
        var document = new DungeonStateDocument
        {
            GameVersion = Game1.version ?? "unknown",
            SaveUniqueId = (long)Game1.uniqueIDForThisGame,
            CapturedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
        };

        foreach (GameLocation location in locations.Where(IsGenerated).OrderBy(p => p.NameOrUniqueName, StringComparer.Ordinal))
            document.Floors.Add(CaptureFloor(location));

        if (document.Floors.Count == 0)
            throw new InvalidOperationException("No generated dungeon floors were available for DTO capture.");

        return document;
    }

    private static bool IsGenerated(GameLocation location)
    {
        return location is MineShaft && MineShaft.IsGeneratedLevel(location.NameOrUniqueName)
            || location is VolcanoDungeon && VolcanoDungeon.IsGeneratedLevel(location.NameOrUniqueName);
    }

    private static DungeonFloorDto CaptureFloor(GameLocation location)
    {
        object? map = ReadMember(location, "Map") ?? ReadMember(location, "map");
        if (map == null)
            throw new InvalidOperationException("Generated floor has no initialized xTile map: " + location.NameOrUniqueName);

        var floor = new DungeonFloorDto
        {
            Name = location.NameOrUniqueName,
            Kind = location is MineShaft ? "mine" : "volcano",
            Level = ReadInt(location, location is MineShaft ? "mineLevel" : "level"),
            MapPath = ReadString(location, "mapPath") ?? string.Empty
        };

        CaptureScalars(location, floor);
        CaptureMap(map, floor, includeTileCells: true);
        CaptureCollections(location, floor);
        return floor;
    }

    private static void CaptureScalars(object location, DungeonFloorDto floor)
    {
        foreach (string name in ScalarNames)
        {
            object? value = ReadMember(location, name);
            string? text = value is IEnumerable && value is not string
                ? JsonSerializer.Serialize(CaptureStructuredValue(value, 0))
                : ToInvariantString(value);
            if (text != null)
                floor.Scalars[name] = text;
        }
    }

    internal static DungeonMapCompatibilityResult CompareWithRuntime(DungeonFloorDto saved, GameLocation runtimeLocation)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (runtimeLocation == null) throw new ArgumentNullException(nameof(runtimeLocation));
        if (!IsGenerated(runtimeLocation))
            throw new InvalidOperationException("Runtime location is not a generated mine or volcano floor.");

        object? map = ReadMember(runtimeLocation, "Map") ?? ReadMember(runtimeLocation, "map");
        if (map == null)
            throw new InvalidOperationException("Runtime dungeon floor has no initialized xTile map: " + runtimeLocation.NameOrUniqueName);

        var current = new DungeonFloorDto
        {
            Name = runtimeLocation.NameOrUniqueName,
            Kind = runtimeLocation is MineShaft ? "mine" : "volcano",
            Level = ReadInt(runtimeLocation, runtimeLocation is MineShaft ? "mineLevel" : "level"),
            MapPath = ReadString(runtimeLocation, "mapPath") ?? string.Empty
        };
        CaptureMap(map, current, includeTileCells: false);
        return DungeonMapCompatibility.Compare(saved, current);
    }

    private static void CaptureMap(object map, DungeonFloorDto floor, bool includeTileCells)
    {
        object? sheets = ReadMember(map, "TileSheets") ?? ReadMember(map, "Tilesheets");
        if (sheets is IEnumerable sheetList)
        {
            foreach (object? sheet in sheetList)
            {
                if (sheet == null) continue;
                object? sheetSize = ReadMember(sheet, "SheetSize");
                object? tileSize = ReadMember(sheet, "TileSize");
                var sheetDto = new DungeonTilesheetDto
                {
                    Id = ReadString(sheet, "Id") ?? string.Empty,
                    ImageSource = ReadString(sheet, "ImageSource") ?? string.Empty,
                    SheetWidth = ReadInt(sheetSize, "Width"),
                    SheetHeight = ReadInt(sheetSize, "Height"),
                    TileWidth = ReadInt(tileSize, "Width"),
                    TileHeight = ReadInt(tileSize, "Height"),
                    MarginWidth = ReadInt(sheet, "MarginWidth"),
                    MarginHeight = ReadInt(sheet, "MarginHeight"),
                    SpacingWidth = ReadInt(sheet, "SpacingWidth"),
                    SpacingHeight = ReadInt(sheet, "SpacingHeight")
                };
                CaptureProperties(ReadMember(sheet, "Properties"), sheetDto.Properties, sheetDto.PropertyTypes);
                CaptureTileIndexProperties(ReadMember(sheet, "Properties"), sheetDto.TileIndexProperties, sheetDto.TileIndexPropertyTypes);
                floor.Tilesheets.Add(sheetDto);
            }
        }

        CaptureProperties(ReadMember(map, "Properties"), floor.MapProperties, floor.MapPropertyTypes);

        object? layers = ReadMember(map, "Layers");
        if (layers is not IEnumerable layerList)
            throw new InvalidOperationException("xTile map has no enumerable layers.");

        var layerRecords = new List<(object Layer, string Id, int Width, int Height)>();
        foreach (object? layer in layerList)
        {
            if (layer == null) continue;
            string id = ReadString(layer, "Id") ?? string.Empty;
            int width = ReadInt(layer, "LayerWidth");
            int height = ReadInt(layer, "LayerHeight");
            int tileWidth = ReadInt(layer, "TileWidth");
            int tileHeight = ReadInt(layer, "TileHeight");
            bool visible = ReadBool(layer, "Visible", true);
            if (string.IsNullOrWhiteSpace(id) || width <= 0 || height <= 0 || tileWidth <= 0 || tileHeight <= 0)
                throw new InvalidOperationException("Invalid xTile layer metadata at " + floor.Name);
            floor.MapWidth = Math.Max(floor.MapWidth, width);
            floor.MapHeight = Math.Max(floor.MapHeight, height);
            var layerDto = new DungeonLayerDto { Id = id, Width = width, Height = height, TileWidth = tileWidth, TileHeight = tileHeight, Visible = visible };
            CaptureProperties(ReadMember(layer, "Properties"), layerDto.Properties, layerDto.PropertyTypes);
            floor.Layers.Add(layerDto);
            layerRecords.Add((layer, id, width, height));
        }

        if (!includeTileCells)
            return;

        foreach (var record in layerRecords)
        {
            object? tiles = ReadMember(record.Layer, "Tiles");
            if (tiles == null)
                throw new InvalidOperationException("xTile layer has no tile array: " + record.Id);

            for (int x = 0; x < record.Width; x++)
            for (int y = 0; y < record.Height; y++)
            {
                object? tile = ReadTile(tiles, x, y);
                var delta = new DungeonTileDeltaDto { Layer = record.Id, X = x, Y = y };
                if (tile == null)
                {
                    delta.Removed = true;
                }
                else
                {
                    object? sheet = ReadMember(tile, "TileSheet");
                    delta.TileSheetId = ReadString(sheet, "Id") ?? string.Empty;
                    delta.TileType = tile.GetType().FullName ?? tile.GetType().Name;
                    delta.BlendMode = ReadString(tile, "BlendMode") ?? string.Empty;
                    delta.TileIndex = ReadInt(tile, "TileIndex");
                    object? frames = ReadMember(tile, "TileFrames");
                    if (frames is IEnumerable frameList)
                    {
                        delta.FrameInterval = ReadLong(tile, "FrameInterval");
                        foreach (object? frame in frameList)
                        {
                            if (frame == null) continue;
                            object? frameSheet = ReadMember(frame, "TileSheet");
                            var frameDto = new DungeonTileFrameDto
                            {
                                TileSheetId = ReadString(frameSheet, "Id") ?? string.Empty,
                                TileIndex = ReadInt(frame, "TileIndex"),
                                BlendMode = ReadString(frame, "BlendMode") ?? string.Empty
                            };
                            CaptureProperties(ReadMember(frame, "Properties"), frameDto.Properties, frameDto.PropertyTypes);
                            delta.Frames.Add(frameDto);
                        }
                    }
                    CaptureProperties(ReadMember(tile, "Properties"), delta.Properties, delta.PropertyTypes);
                    floor.TileDeltas.Add(delta);
                    continue;
                }
                floor.TileDeltas.Add(delta);
            }
        }
    }

    private static object? ReadTile(object tiles, int x, int y)
    {
        if (tiles is Array array && array.Rank == 2)
            return array.GetValue(x, y);

        PropertyInfo? indexer = tiles.GetType().GetProperty("Item", BindingFlags.Instance | BindingFlags.Public, null,
            null, new[] { typeof(int), typeof(int) }, null);
        return indexer?.GetValue(tiles, new object[] { x, y });
    }

    private static void CaptureCollections(object location, DungeonFloorDto floor)
    {
        foreach (string collectionName in CollectionNames)
        {
            object? collection = ReadMember(location, collectionName);
            if (collection == null && collectionName == "dwarfGates" && location is not VolcanoDungeon)
                continue;
            if (collection is not IEnumerable entries)
                throw new InvalidOperationException("Dungeon collection is unavailable: " + floor.Name + "." + collectionName);

            var duplicateOrdinals = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (object? entry in entries)
            {
                if (entry == null)
                    throw new InvalidOperationException("Null entry in " + floor.Name + "." + collectionName);

                object? key = ReadMember(entry, "Key");
                object? value = ReadMember(entry, "Value");
                object target = value ?? entry;
                // FTM entities are captured/restored by their own versioned sidecars.
                if (TypeAudit.IsFtmType(target))
                    continue;
                object? position = ReadMember(target, "Position") ?? ReadMember(target, "position");
                bool positionIsTile = false;
                if (position == null)
                {
                    position = ReadMember(target, "tileLocation") ?? ReadMember(target, "Tile") ?? ReadMember(target, "tilePosition");
                    positionIsTile = position != null;
                }
                float rawX = ReadFloat(position, "X");
                float rawY = ReadFloat(position, "Y");
                if (position == null && key != null)
                {
                    rawX = ReadFloat(key, "X");
                    rawY = ReadFloat(key, "Y");
                    positionIsTile = true;
                }
                float px = positionIsTile ? rawX * 64f : rawX;
                float py = positionIsTile ? rawY * 64f : rawY;
                int tileX = (int)Math.Floor(positionIsTile ? rawX : rawX / 64f);
                int tileY = (int)Math.Floor(positionIsTile ? rawY : rawY / 64f);
                string keyText = ToInvariantString(key)
                    ?? (target.GetType().Name + "@" + tileX.ToString(CultureInfo.InvariantCulture) + "," + tileY.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, object?> payload = CaptureEntityPayload(target, 0);
                string payloadJson = JsonSerializer.Serialize(payload);
                string stableIdentity = key != null
                    ? keyText
                    : keyText + ":" + Hashing.Sha256Hex(System.Text.Encoding.UTF8.GetBytes(payloadJson));
                duplicateOrdinals.TryGetValue(stableIdentity, out int duplicateOrdinal);
                duplicateOrdinals[stableIdentity] = duplicateOrdinal + 1;

                floor.Collections.Add(new DungeonEntityDto
                {
                    Collection = collectionName,
                    Key = stableIdentity + "#" + duplicateOrdinal.ToString(CultureInfo.InvariantCulture),
                    TypeId = target.GetType().AssemblyQualifiedName ?? target.GetType().FullName ?? target.GetType().Name,
                    PositionX = px,
                    PositionY = py,
                    TileX = tileX,
                    TileY = tileY,
                    PayloadFormat = "json",
                    Payload = payloadJson
                });
            }
        }
    }

    private static void CaptureTileIndexProperties(object? source, Dictionary<int, Dictionary<string, string?>> output, Dictionary<int, Dictionary<string, string>> typeOutput)
    {
        if (source is not IEnumerable entries) return;
        foreach (object? entry in entries)
        {
            if (entry == null) continue;
            string? encodedKey = ToInvariantString(ReadMember(entry, "Key"));
            if (!DungeonTileIndexPropertyKey.TryParse(encodedKey, out int tileIndex, out string propertyName))
                continue;

            object? rawValue = UnwrapXTilePropertyValue(ReadMember(entry, "Value"));
            string? propertyValue = ToInvariantString(rawValue);
            if (!output.TryGetValue(tileIndex, out Dictionary<string, string?>? properties))
            {
                properties = new Dictionary<string, string?>(StringComparer.Ordinal);
                output.Add(tileIndex, properties);
            }
            properties[propertyName] = propertyValue;
            string? typeName = rawValue?.GetType().FullName ?? "System.String";
            if (rawValue != null && string.IsNullOrWhiteSpace(typeName))
                throw new InvalidOperationException("Unable to determine xTile property type at tile index " + tileIndex.ToString(CultureInfo.InvariantCulture));
            if (!typeOutput.TryGetValue(tileIndex, out Dictionary<string, string>? propertyTypes))
            {
                propertyTypes = new Dictionary<string, string>(StringComparer.Ordinal);
                typeOutput.Add(tileIndex, propertyTypes);
            }
            propertyTypes[propertyName] = typeName;
        }
    }

    private static Dictionary<string, object?> CaptureEntityPayload(object target, int depth)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (string member in EntityMembers)
        {
            object? value = ReadMember(target, member);
            if (value == null) continue;
            string? text = ToInvariantString(value);
            if (text != null) payload[member] = text;
        }

        foreach (string dictionaryMember in new[] { "modData", "switches", "localSwitches" })
        {
            object? dictionary = ReadMember(target, dictionaryMember);
            if (dictionary is IEnumerable && dictionary is not string)
                payload[dictionaryMember] = CaptureStructuredValue(dictionary, depth + 1);
        }

        if (depth >= 4) return payload;
        foreach (string member in NestedEntityMembers)
        {
            object? nested = ReadMember(target, member);
            if (nested == null || nested is string) continue;
            if (nested is IEnumerable list)
            {
                var captured = new List<object?>();
                foreach (object? item in list)
                {
                    if (item == null) { captured.Add(null); continue; }
                    captured.Add(CaptureEntityPayload(item, depth + 1));
                }
                if (captured.Count > 0) payload[member] = captured;
            }
            else
            {
                payload[member] = CaptureEntityPayload(nested, depth + 1);
            }
        }
        return payload;
    }

    private static object? CaptureStructuredValue(object? value, int depth)
    {
        if (value == null) return null;
        if (depth > 5) return "<depth-limit>";
        string? scalar = value is string || value.GetType().IsPrimitive || value is decimal || value is Enum
            ? Convert.ToString(value, CultureInfo.InvariantCulture)
            : null;
        if (scalar != null) return scalar;

        object? x = ReadMember(value, "X");
        object? y = ReadMember(value, "Y");
        object? r = ReadMember(value, "R");
        object? g = ReadMember(value, "G");
        object? b = ReadMember(value, "B");
        object? a = ReadMember(value, "A");
        if (x != null && y != null)
            return Convert.ToString(x, CultureInfo.InvariantCulture) + "," + Convert.ToString(y, CultureInfo.InvariantCulture);
        if (r != null && g != null && b != null && a != null)
            return string.Join(",", new[] { r, g, b, a }.Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)));

        if (value is Array array)
        {
            var values = new List<object?>();
            foreach (object? item in array)
                values.Add(CaptureStructuredValue(item, depth + 1));
            return new Dictionary<string, object?>
            {
                ["rank"] = array.Rank,
                ["lengths"] = Enumerable.Range(0, array.Rank).Select(array.GetLength).ToArray(),
                ["values"] = values
            };
        }

        if (value is IEnumerable enumerable && value is not string)
        {
            var dictionary = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            var list = new List<object?>();
            bool sawPair = false;
            foreach (object? entry in enumerable)
            {
                if (entry == null) { list.Add(null); continue; }
                object? key = ReadMember(entry, "Key");
                object? itemValue = ReadMember(entry, "Value");
                if (key != null)
                {
                    sawPair = true;
                    dictionary[ToInvariantString(key) ?? dictionary.Count.ToString(CultureInfo.InvariantCulture)]
                        = CaptureStructuredValue(itemValue, depth + 1);
                }
                else
                {
                    list.Add(CaptureStructuredValue(entry, depth + 1));
                }
            }
            return sawPair ? dictionary : list;
        }

        return ToInvariantString(value);
    }

    internal static object? UnwrapXTilePropertyValue(object? value)
    {
        if (value == null || !string.Equals(value.GetType().FullName, "xTile.ObjectModel.PropertyValue", StringComparison.Ordinal))
            return value;

        // xTile stores native bool/int/float/string values inside PropertyValue. Its public
        // Type property exposes the native type, but the value itself is private; read the
        // backing field so DTO metadata records System.Boolean/Int32/Single/String rather
        // than the wrapper type xTile.ObjectModel.PropertyValue.
        FieldInfo? field = value.GetType().GetField("m_value", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field != null)
            return field.GetValue(value);

        PropertyInfo? typeProperty = value.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
        Type? nativeType = typeProperty?.GetValue(value) as Type;
        string? text = value.ToString();
        if (nativeType == typeof(string)) return text;
        if (nativeType == typeof(bool) && bool.TryParse(text, out bool boolean)) return boolean;
        if (nativeType == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer)) return integer;
        if (nativeType == typeof(float) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float single) && !float.IsNaN(single) && !float.IsInfinity(single)) return single;
        throw new InvalidOperationException("Unsupported or unreadable xTile PropertyValue native type: " + (nativeType?.FullName ?? "unknown"));
    }
    internal static void CaptureProperties(object? properties, Dictionary<string, string?> output, Dictionary<string, string> typeOutput)
    {
        if (properties is not IEnumerable entries) return;
        foreach (object? entry in entries)
        {
            if (entry == null) continue;
            string? key = ToInvariantString(ReadMember(entry, "Key"));
            object? rawValue = UnwrapXTilePropertyValue(ReadMember(entry, "Value"));
            string? value = ToInvariantString(rawValue);
            if (key != null && !key.StartsWith("@TileIndex@", StringComparison.Ordinal))
            {
                // xTile PropertyValue permits a null string. Preserve a present-null key.
                string? typeName = rawValue?.GetType().FullName ?? "System.String";
                if (rawValue != null && string.IsNullOrWhiteSpace(typeName))
                    throw new InvalidOperationException("Unable to determine xTile property type for " + key);
                output[key] = value;
                typeOutput[key] = typeName;
            }
        }
    }

    private static object? ReadMember(object? target, string name)
    {
        if (target == null) return null;
        Type type = target.GetType();
        object? value = null;
        try
        {
            PropertyInfo? property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property != null && property.GetIndexParameters().Length == 0)
                value = property.GetValue(target);
            else
            {
                FieldInfo? field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null) value = field.GetValue(target);
            }
        }
        catch { return null; }

        if (value == null || value is string) return value;
        try
        {
            PropertyInfo? wrapped = value.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
            if (wrapped != null && wrapped.GetIndexParameters().Length == 0)
            {
                object? inner = wrapped.GetValue(value);
                if (inner != null) return inner;
            }
        }
        catch { }
        return value;
    }

    private static string? ReadString(object? target, string name) => ToInvariantString(ReadMember(target, name));

    private static int ReadInt(object? target, string name)
    {
        object? value = ReadMember(target, name);
        return int.TryParse(ToInvariantString(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : 0;
    }

    private static long ReadLong(object? target, string name)
    {
        object? value = ReadMember(target, name);
        return long.TryParse(ToInvariantString(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out long result) ? result : 0L;
    }

    private static bool ReadBool(object? target, string name, bool fallback)
    {
        object? value = ReadMember(target, name);
        return bool.TryParse(ToInvariantString(value), out bool result) ? result : fallback;
    }

    private static float ReadFloat(object? target, string name)
    {
        object? value = ReadMember(target, name);
        return float.TryParse(ToInvariantString(value), NumberStyles.Float, CultureInfo.InvariantCulture, out float result)
            && !float.IsNaN(result) && !float.IsInfinity(result) ? result : 0f;
    }

    private static string? ToInvariantString(object? value)
    {
        if (value == null) return null;
        if (value is string text) return text;
        Type type = value.GetType();
        if (type.IsPrimitive || value is decimal || value is Enum)
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        object? x = ReadMember(value, "X");
        object? y = ReadMember(value, "Y");
        if (x != null && y != null)
            return Convert.ToString(x, CultureInfo.InvariantCulture) + "," + Convert.ToString(y, CultureInfo.InvariantCulture);
        return value.ToString();
    }

}
