using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Read-only capture adapter for generated dungeon floors.
/// It records map topology/tiles, supported scalar state, per-floor RNG state,
/// and an allow-listed entity manifest without serializing live Stardew/xTile objects.
/// Restore is performed by narrow transactional adapters; unsupported deltas fail closed.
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
        "generationSeed", "layoutIndex", "loadedMapNumber", "loadedMapPath",
        "cooledLavaTiles", "dirtTiles", "brownSpots", "shortcutOutUnlocked", "bridgeUnlocked",
        "possibleSwitchPositions", "possibleGatePositions", "startPosition", "endPosition",
        "pixelMap", "heightMap", "waterTiles", "waterColor",
        "fogTime", "fogPos", "fogAlpha", "loadedDarkArea", "ladderHasSpawned", "ghostAdded",
        "isFallingDownShaft", "timeUntilElevatorLightUp", "forceFirstTime",
        "calicoStatueSpot", "recentlyActivatedCalicoStatue",
        "hasAddedDesertFestivalStatue", "recentCalicoStatueEffect", "lastLevelsDownFallen",
        "mapWidth", "mapHeight", "modData"
    };

    private static readonly string[] EntityMembers =
    {
        "QualifiedItemId", "ItemId", "Name", "name", "Stack", "Quality", "Category",
        "ParentSheetIndex", "parentSheetIndex", "bigCraftable", "IsRecipe", "Price",
        "Health", "MaxHealth", "health", "StunTime", "FacingDirection", "facingDirection",
        "isSpawnedObject", "MinutesUntilReady", "minutesUntilReady", "readyForHarvest",
        "growthStage", "daysUntilMature", "daysOfGrowth", "flipped", "showNextIndex",
        "size", "datePlanted", "tileSheetOffset", "townBush", "greenhouseBush", "overrideSeason", "sourceRect", "inPot", "drawShadow",
        "whichFloor", "netName", "triggeredOpen", "opened", "pressedSwitches", "gateIndex",
        "tilePosition", "tile", "localOpened", "localPressedSwitches", "isGlowing", "glowingColor",
        "isHardModeMonster", "isPrismatic", "wasKilled", "isInvincible", "resilience",
        "slipperiness", "Position", "position", "tileLocation", "velocity", "scale",
        "treeType", "stump", "tapped", "fertilized", "hasSeed", "hasMoss",
        "isTemporaryGreenRainTree", "stopGrowingMoss", "xOffset", "yOffset", "state",
        "fertilizer", "wateringCan", "isFertilized", "soilType", "preserve", "preservedType",
        "preservedParentSheetIndex", "preservedItemId", "preservedStack", "furniture_type",
        "rotation", "currentRotation", "x", "y", "X", "Y", "TargetName", "TargetX",
        "TargetY", "npcOnly", "flipFarmer", "locked", "open", "width", "height",
        "type", "isRecipe", "category", "itemId", "isLostItem", "specialVariable",
        "hasBeenInInventory", "specialItem", "SetFlagOnPickup", "modData", "tempData",
        "owner", "questItem", "questId", "isOn", "fragility", "edibility", "setOutdoors",
        "setIndoors", "isLamp", "lastOutputRuleId", "uses", "signText", "orderData",
        "canBeSetDown", "canBeGrabbed", "boundingBox", "destroyOvernight",
        "isTemporarilyInvisible", "shouldShowSign", "_destroyOvernight",
        "_machineAnimationLoop", "_machineAnimationIndex", "_machineAnimationFrame",
        "_machineAnimationInterval", "shakeTimer", "lastNoteBlockSoundTime", "obsolete_honeyType",
        "displayNameFormat", "displayName", "currentLidFrame", "_hasHeldObject", "_hasLightSource", "hovering",
        "NeedsTick", "NeedsUpdate", "_needsUpdate", "textureName", "netTile", "lastToolHitTicker",
        "nearWaterForPaddy", "c", "grassType", "numberOfWeeds", "grassSourceOffset",
        "locationName", "isStructure", "isDestroyedByNPCTrample",
        "debris", "hitSound", "breakSound", "breakDebrisSource", "breakDebrisSource2",
        "grassBladeHealth", "whichWeed", "offset1", "offset2", "offset3", "offset4", "flip",
        "shakeLeft", "shakeRotation", "maxShake", "shakeRate", "whichView", "Offset"
    };

    private static readonly string[] NestedEntityMembers =
    {
        "Items", "items", "heldObject", "heldItems", "lastInputItem", "netLightSource",
        "lightSource", "customBuff", "internalSound", "_machineAnimation", "crop", "queuedActions",
        "pressedSwitches", "localPressedSwitches",
        "inventory", "attachments", "boots", "rings", "item", "Item", "chunks", "Chunks"
    };

    private static readonly string[] CollectionNames =
    {
        "objects", "terrainFeatures", "resourceClumps", "largeTerrainFeatures",
        "characters", "furniture", "debris", "doors", "interiorDoors", "warps", "dwarfGates"
    };

    public static DungeonStateDocument Capture(IEnumerable<GameLocation> locations, DungeonCaptureTrace? trace = null)
    {
        if (locations == null) throw new ArgumentNullException(nameof(locations));
        GameLocation[] selected = locations.Where(IsGenerated).ToArray();
        trace?.Emit("FLOOR_SELECTION_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName,
            outcome: selected.Length == 1 ? "SUCCESS" : "INFO", entityCount: selected.Length,
            reason: "Only locations supplied by the current-floor contract are eligible.");
        var document = new DungeonStateDocument
        {
            GameVersion = Game1.version ?? "unknown",
            SaveUniqueId = (long)Game1.uniqueIDForThisGame,
            CapturedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
        };
        foreach (GameLocation location in selected)
            document.Floors.Add(CaptureFloor(location, trace));
        document.Floors = DungeonFloorOrdering.InFactoryOrder(document.Floors);
        trace?.Emit("FLOOR_ORDERING_COMPLETE", outcome: "SUCCESS", entityCount: document.Floors.Count);
        if (document.Floors.Count == 0)
        {
            trace?.Emit("DOCUMENT_CAPTURE_FAILED", outcome: "FAILED", reason: "No generated dungeon floors were available.");
            throw new InvalidOperationException("No generated dungeon floors were available for DTO capture.");
        }
        trace?.Emit("DOCUMENT_CAPTURE_COMPLETE", outcome: "SUCCESS", entityCount: document.Floors.Count,
            reason: "gameVersion=" + document.GameVersion + "; schemaVersion=" + document.SchemaVersion);
        return document;
    }

    private static bool IsGenerated(GameLocation location)
    {
        return location is MineShaft && MineShaft.IsGeneratedLevel(location.NameOrUniqueName)
            || location is VolcanoDungeon && VolcanoDungeon.IsGeneratedLevel(location.NameOrUniqueName);
    }

    private static DungeonFloorDto CaptureFloor(GameLocation location, DungeonCaptureTrace? trace = null)
    {
        string floorName = location.NameOrUniqueName;
        trace?.Emit("FLOOR_CAPTURE_BEGIN", floorName: floorName, runtimeType: location.GetType().AssemblyQualifiedName,
            outcome: "STARTED", reason: "kind=" + (location is MineShaft ? "mine" : "volcano")
                + "; level=" + ReadInt(location, location is MineShaft ? "mineLevel" : "level")
                + "; mapPath=" + (ReadString(location, "mapPath") ?? string.Empty));
        try
        {
            object? map = ReadMember(location, "Map") ?? ReadMember(location, "map");
            if (map == null) throw new InvalidOperationException("Generated floor has no initialized xTile map: " + floorName);
            var floor = new DungeonFloorDto
            {
                Name = floorName, Kind = location is MineShaft ? "mine" : "volcano",
                Level = ReadInt(location, location is MineShaft ? "mineLevel" : "level"),
                MapPath = ReadString(location, "mapPath") ?? string.Empty,
                MineRandomState = location is MineShaft
                    ? DungeonRandomStateAdapter.Capture((Random)(ReadMember(location, "mineRandom")
                        ?? throw new InvalidOperationException("Generated mine has no accessible mineRandom state.")))
                    : null
            };
            trace?.Emit("SCALAR_CAPTURE_BEGIN", floorName: floorName, outcome: "STARTED");
            CaptureScalars(location, floor);
            trace?.Emit("SCALAR_CAPTURE_COMPLETE", floorName: floorName, outcome: "SUCCESS",
                entityCount: floor.Scalars.Count, reason: "fields=" + string.Join(",", floor.Scalars.Keys.OrderBy(x => x, StringComparer.Ordinal)));
            trace?.Emit("MAP_CAPTURE_BEGIN", floorName: floorName, outcome: "STARTED");
            CaptureMap(map, floor, includeTileCells: true);
            trace?.Emit("MAP_CAPTURE_COMPLETE", floorName: floorName, outcome: "SUCCESS",
                entityCount: floor.TileDeltas.Count, reason: "map=" + floor.MapWidth + "x" + floor.MapHeight
                    + "; layers=" + floor.Layers.Count + "; tilesheets=" + floor.Tilesheets.Count
                    + "; tileDeltas=" + floor.TileDeltas.Count + "; mapProperties=" + floor.MapProperties.Count);
            trace?.Emit("COLLECTIONS_CAPTURE_BEGIN", floorName: floorName, outcome: "STARTED");
            CaptureCollections(location, floor, trace);
            trace?.Emit("COLLECTIONS_CAPTURE_COMPLETE", floorName: floorName, outcome: "SUCCESS",
                entityCount: floor.Collections.Count);
            trace?.Emit("FLOOR_CAPTURE_COMPLETE", floorName: floorName, outcome: "SUCCESS",
                entityCount: floor.Collections.Count, reason: "scalars=" + floor.Scalars.Count
                    + "; layers=" + floor.Layers.Count + "; tilesheets=" + floor.Tilesheets.Count
                    + "; tileDeltas=" + floor.TileDeltas.Count + "; entities=" + floor.Collections.Count);
            return floor;
        }
        catch (Exception ex)
        {
            trace?.Emit("FLOOR_CAPTURE_FAILED", floorName: floorName, outcome: "FAILED",
                reason: ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }

    internal static IReadOnlyList<string> CompareScalarsWithRuntime(DungeonFloorDto saved, GameLocation runtimeLocation)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (runtimeLocation == null) throw new ArgumentNullException(nameof(runtimeLocation));
        var current = new DungeonFloorDto
        {
            Name = runtimeLocation.NameOrUniqueName,
            Kind = runtimeLocation is MineShaft ? "mine" : "volcano",
            Level = ReadInt(runtimeLocation, runtimeLocation is MineShaft ? "mineLevel" : "level"),
            MapPath = ReadString(runtimeLocation, "mapPath") ?? string.Empty
        };
        CaptureScalars(runtimeLocation, current);
        var mismatches = new List<string>();
        foreach (string key in saved.Scalars.Keys.Union(current.Scalars.Keys, StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal))
        {
            // These two volcano values have explicit, type-safe restore logic. The derived
            // localCooledLavaTiles cache is deliberately absent from the DTO.
            if (DungeonVolcanoMutableStateRestoreAdapter.HandlesScalar(key)
                || DungeonMineMutableStateRestoreAdapter.HandlesScalar(key))
                continue;
            bool hasSaved = saved.Scalars.TryGetValue(key, out string? before);
            bool hasCurrent = current.Scalars.TryGetValue(key, out string? after);
            if (!hasSaved || !hasCurrent || !string.Equals(before, after, StringComparison.Ordinal))
                mismatches.Add(key);
        }
        return mismatches;
    }

    private static void CaptureScalars(object location, DungeonFloorDto floor)
    {
        foreach (string name in ScalarNames)
        {
            object? value = ReadMember(location, name);
            string? text;
            if (value == null)
            {
                text = null;
            }
            else if (name == "waterTiles")
            {
                text = JsonSerializer.Serialize(CaptureWaterTiles(value));
            }
            else if (name == "waterColor" || name == "netLighting" || name == "netFogColor")
            {
                text = JsonSerializer.Serialize(CaptureStructuredValue(value, 0));
            }
            else if (value is IEnumerable && value is not string)
            {
                text = JsonSerializer.Serialize(CaptureStructuredValue(value, 0));
            }
            else
            {
                text = ToInvariantString(value);
            }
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

    internal static IReadOnlyList<string> CompareEntitiesWithRuntime(DungeonFloorDto saved, GameLocation runtimeLocation)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (runtimeLocation == null) throw new ArgumentNullException(nameof(runtimeLocation));
        if (!IsGenerated(runtimeLocation) || !string.Equals(saved.Name, runtimeLocation.NameOrUniqueName, StringComparison.Ordinal))
            throw new InvalidOperationException("Saved and runtime generated dungeon floor identities do not match.");

        IReadOnlyList<DungeonEntityRuntimeRecord> records = CaptureEntityRecords(runtimeLocation);
        return DungeonEntityPayloadCompatibility.FindMismatches(
            saved.Collections, records.Select(record => record.State).ToArray());
    }

    internal static string CaptureEntityPayloadJson(object target)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));

        // Debris has a dedicated versioned CLR DTO; its full NetFields graph is captured
        // alongside this JSON payload in CaptureEntityRecords.
        EnsureEntityCaptureSupported(target);
        if (target.GetType() == typeof(StardewValley.Debris))
        {
            DungeonDebrisClrState clr = DungeonDebrisClrStateCodec.Capture(
                (StardewValley.Debris)target, typeof(StardewValley.Debris), typeof(StardewValley.Chunk),
                DungeonDebrisHoverReference.Capture);
            return DungeonDebrisClrStateCodec.Serialize(clr);
        }
        return JsonSerializer.Serialize(CaptureEntityPayload(target, 0));
    }

    internal static void EnsureEntityCaptureSupported(object target)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (target is StardewValley.Debris && target.GetType() != typeof(StardewValley.Debris))
            throw new NotSupportedException("Modded Debris runtime subclasses are not supported by the exact vanilla Debris codec.");
    }

    private static void CaptureCollections(object location, DungeonFloorDto floor, DungeonCaptureTrace? trace = null)
    {
        if (location is not GameLocation gameLocation)
            throw new InvalidOperationException("Dungeon entity capture requires a GameLocation.");
        foreach (DungeonEntityRuntimeRecord record in CaptureEntityRecords(gameLocation, legacyCharacterIdentity: false, trace: trace))
            floor.Collections.Add(record.State);
    }

    internal static IReadOnlyList<DungeonEntityRuntimeRecord> CaptureEntityRecords(
        GameLocation location, bool legacyCharacterIdentity = false, DungeonCaptureTrace? trace = null)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        string locationName = location.NameOrUniqueName;
        var records = new List<DungeonEntityRuntimeRecord>();

        foreach (string collectionName in CollectionNames)
        {
            int recordsBeforeCollection = records.Count;
            trace?.Emit("COLLECTION_CAPTURE_BEGIN", floorName: locationName, collectionName: collectionName, outcome: "STARTED");
            object? collection = ReadMember(location, collectionName);
            if (collection == null && collectionName == "dwarfGates" && location is not VolcanoDungeon)
            {
                trace?.Emit("COLLECTION_SKIPPED", floorName: locationName, collectionName: collectionName,
                    outcome: "SKIPPED", reason: "Not applicable to MineShaft floors.");
                continue;
            }
            if (collection == null)
            {
                string reason = "Dungeon collection is unavailable: " + locationName + "." + collectionName;
                trace?.Emit("COLLECTION_CAPTURE_FAILED", floorName: locationName, collectionName: collectionName, outcome: "FAILED", reason: reason);
                throw new InvalidOperationException(reason);
            }
            IEnumerable entries;
            if (string.Equals(collectionName, "interiorDoors", StringComparison.Ordinal))
            {
                object? fieldDictionary = DungeonReflection.ReadMember(collection, "FieldDict");
                entries = fieldDictionary as IEnumerable
                    ?? throw new InvalidOperationException("Interior door field dictionary is unavailable: " + locationName);
            }
            else
            {
                entries = DungeonCollectionEntryEnumerator.GetEntries(
                    collection, locationName + "." + collectionName);
            }

            var duplicateOrdinals = new Dictionary<string, int>(StringComparer.Ordinal);
            int collectionIndex = 0;
            foreach (object? entry in entries)
            {
                int currentIndex = collectionIndex++;
                if (entry == null)
                {
                    string reason = "Null entry in " + locationName + "." + collectionName;
                    trace?.Emit("ENTITY_CAPTURE_FAILED", floorName: locationName, collectionName: collectionName,
                        outcome: "FAILED", reason: reason, entityIndex: currentIndex);
                    throw new InvalidOperationException(reason);
                }

                object? key = ReadMember(entry, "Key");
                // InteriorDoor is itself a NetField<bool>; retain the exact field object
                // from FieldDict so the adapter can restore its Value without replacing it.
                object? value = string.Equals(collectionName, "interiorDoors", StringComparison.Ordinal)
                    ? DungeonReflection.ReadMember(entry, "Value")
                    : ReadMember(entry, "Value");
                if (key != null && value == null)
                    throw new InvalidOperationException("Null dictionary value in " + locationName + "." + collectionName);
                object target = value ?? entry;
                string runtimeType = target.GetType().AssemblyQualifiedName ?? target.GetType().FullName ?? target.GetType().Name;
                // FTM entities are captured/restored by their own versioned sidecars.
                if (SaveGraphInspector.IsFtmType(target))
                {
                    trace?.Emit("ENTITY_SKIPPED", floorName: locationName, collectionName: collectionName,
                        runtimeType: runtimeType, outcome: "SIDECAR_OWNED",
                        reason: "Farm Type Manager state is captured by its dedicated versioned sidecar.", entityIndex: currentIndex);
                    continue;
                }
                try { EnsureEntityCaptureSupported(target); }
                catch (Exception ex)
                {
                    trace?.Emit("ENTITY_REJECTED", floorName: locationName, collectionName: collectionName,
                        runtimeType: runtimeType, outcome: "REJECTED", reason: ex.GetType().Name + ": " + ex.Message,
                        entityIndex: currentIndex);
                    throw;
                }
                object? position = ReadMember(target, "Position") ?? ReadMember(target, "position");
                bool positionIsTile = target.GetType() == typeof(StardewValley.InteriorDoor);
                if (position == null)
                {
                    position = ReadMember(target, "tileLocation") ?? ReadMember(target, "tile") ?? ReadMember(target, "Tile")
                        ?? ReadMember(target, "tilePosition") ?? ReadMember(target, "netTile");
                    positionIsTile = position != null;
                }
                if (position == null && string.Equals(target.GetType().FullName,
                    "StardewValley.Warp", StringComparison.Ordinal))
                {
                    position = target;
                    positionIsTile = true;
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
                bool isSemanticWarp = string.Equals(collectionName, "warps", StringComparison.Ordinal)
                    && target.GetType() == typeof(StardewValley.Warp);
                bool isSemanticBush = string.Equals(collectionName, "largeTerrainFeatures", StringComparison.Ordinal)
                    && target.GetType() == typeof(StardewValley.TerrainFeatures.Bush);
                bool isSemanticResourceClump = string.Equals(collectionName, "resourceClumps", StringComparison.Ordinal)
                    && target.GetType() == typeof(StardewValley.TerrainFeatures.ResourceClump);
                bool isSemanticDebris = string.Equals(collectionName, "debris", StringComparison.Ordinal)
                    && target.GetType() == typeof(StardewValley.Debris);
                Guid debrisCollectionGuid = Guid.Empty;
                if (isSemanticDebris)
                {
                    debrisCollectionGuid = location.debris.GuidOf((StardewValley.Debris)target);
                    if (debrisCollectionGuid == Guid.Empty)
                        throw new InvalidOperationException("Debris is missing its NetCollection GUID at "
                            + locationName + "/" + currentIndex.ToString(CultureInfo.InvariantCulture));
                }
                bool isSemanticCharacter = !legacyCharacterIdentity
                    && string.Equals(collectionName, "characters", StringComparison.Ordinal)
                    && target is StardewValley.NPC
                    && ReadMember(target, "DefaultPosition") != null
                    && !string.IsNullOrWhiteSpace(ReadString(target, "Name") ?? ReadString(target, "name"));
                string? keyText = ToInvariantString(key);
                if (isSemanticWarp)
                {
                    // Warp is list-backed, but its source tile is its semantic identity.
                    // Destination fields are mutable payload and must not participate in the key.
                    keyText = "warp:" + ReadInt(target, "X").ToString(CultureInfo.InvariantCulture)
                        + "," + ReadInt(target, "Y").ToString(CultureInfo.InvariantCulture);
                }
                else if (isSemanticBush)
                {
                    // Bush is list-backed; its tilePosition is stable while health is mutable.
                    keyText = "bush:" + tileX.ToString(CultureInfo.InvariantCulture)
                        + "," + tileY.ToString(CultureInfo.InvariantCulture);
                }
                else if (isSemanticResourceClump)
                {
                    // ResourceClump list order is not identity; use its fixed tile, kind and dimensions.
                    keyText = "resourceClump:" + tileX.ToString(CultureInfo.InvariantCulture)
                        + "," + tileY.ToString(CultureInfo.InvariantCulture) + ":"
                        + ReadInt(target, "parentSheetIndex").ToString(CultureInfo.InvariantCulture) + ":"
                        + ReadInt(target, "width").ToString(CultureInfo.InvariantCulture) + "x"
                        + ReadInt(target, "height").ToString(CultureInfo.InvariantCulture);
                }
                else if (isSemanticDebris)
                {
                    // NetCollection identity is GUID-based; prefix its original list order because
                    // the membership planner sorts stable keys lexicographically.
                    keyText = "debris:" + currentIndex.ToString("D10", CultureInfo.InvariantCulture)
                        + ":" + debrisCollectionGuid.ToString("N");
                }
                else if (isSemanticCharacter)
                {
                    // Character Position changes during gameplay; DefaultPosition plus exact
                    // runtime type and Name forms a stable spawn/home anchor. Duplicate anchors
                    // are rejected rather than disambiguated by mutable list order.
                    object defaultPosition = ReadMember(target, "DefaultPosition")!;
                    string characterName = ReadString(target, "Name") ?? ReadString(target, "name")!;
                    float spawnX = ReadFloat(defaultPosition, "X");
                    float spawnY = ReadFloat(defaultPosition, "Y");
                    keyText = "character:" + (target.GetType().AssemblyQualifiedName
                        ?? throw new InvalidOperationException("Character has no assembly-qualified type identity."))
                        + ":" + characterName + ":"
                        + spawnX.ToString("R", CultureInfo.InvariantCulture)
                        + "," + spawnY.ToString("R", CultureInfo.InvariantCulture);
                }
                string payloadJson;
                try { payloadJson = CaptureEntityPayloadJson(target); }
                catch (Exception ex)
                {
                    trace?.Emit("ENTITY_PAYLOAD_CAPTURE_FAILED", floorName: locationName, collectionName: collectionName,
                        runtimeType: runtimeType, outcome: "FAILED", reason: ex.GetType().Name + ": " + ex.Message, entityIndex: currentIndex);
                    throw;
                }
                int duplicateOrdinal = 0;
                if (keyText != null)
                {
                    duplicateOrdinals.TryGetValue(keyText, out duplicateOrdinal);
                    duplicateOrdinals[keyText] = duplicateOrdinal + 1;
                    if ((isSemanticCharacter || isSemanticBush || isSemanticResourceClump || isSemanticDebris)
                        && duplicateOrdinal > 0)
                    {
                        string reason = "Ambiguous semantic entity identity at " + locationName + ": " + keyText;
                        trace?.Emit("ENTITY_IDENTITY_REJECTED", floorName: locationName, collectionName: collectionName,
                            runtimeType: runtimeType, stableKey: keyText, outcome: "REJECTED", reason: reason, entityIndex: currentIndex);
                        throw new InvalidOperationException(reason);
                    }
                }
                string stableIdentity = isSemanticWarp
                    ? DungeonEntityStableIdentity.CreateWarp(tileX, tileY, duplicateOrdinal)
                    : isSemanticBush
                        ? DungeonEntityStableIdentity.CreateBush(tileX, tileY, duplicateOrdinal)
                        : isSemanticResourceClump
                            ? DungeonEntityStableIdentity.CreateResourceClump(tileX, tileY,
                                ReadInt(target, "parentSheetIndex"), ReadInt(target, "width"),
                                ReadInt(target, "height"), duplicateOrdinal)
                            : isSemanticDebris
                                ? DungeonEntityStableIdentity.CreateDebris(currentIndex, debrisCollectionGuid)
                                : isSemanticCharacter
                                    ? DungeonEntityStableIdentity.CreateCharacter(target.GetType().AssemblyQualifiedName!,
                                        ReadString(target, "Name") ?? ReadString(target, "name")!,
                                        ReadFloat(ReadMember(target, "DefaultPosition"), "X"),
                                        ReadFloat(ReadMember(target, "DefaultPosition"), "Y"))
                                    : DungeonEntityStableIdentity.Create(keyText, currentIndex, duplicateOrdinal);

                var state = new DungeonEntityDto
                {
                    Collection = collectionName,
                    Key = stableIdentity,
                    TypeId = target.GetType().AssemblyQualifiedName ?? target.GetType().FullName ?? target.GetType().Name,
                    PositionX = px,
                    PositionY = py,
                    TileX = tileX,
                    TileY = tileY,
                    PayloadFormat = "json",
                    Payload = payloadJson
                };
                if (target is StardewValley.Monsters.Monster monster
                    && target.GetType().Assembly == typeof(StardewValley.Monsters.Monster).Assembly)
                {
                    try
                    {
                        DungeonNetFieldsSnapshot network = DungeonMonsterNetFieldsCodec.Capture(monster);
                        state.NetworkStateFormat = DungeonNetFieldsPayloadContract.CurrentFormat;
                        state.NetworkStateSchema = network.Schema;
                        state.NetworkStatePayload = network.Payload;
                        state.NetworkStateSha256 = network.Sha256;
                    }
                    catch (Exception ex) when (ex is NotSupportedException || ex is InvalidDataException)
                    {
                        // Keep the snapshot usable, but do not register a Monster restore adapter;
                        // this exact type remains fail-closed until full state is capturable.
                        ModLog.Warn("Monster NetFields full-state capture unavailable or invalid for "
                            + state.TypeId + " at " + locationName + "/" + stableIdentity
                            + "; full Monster restore remains unsupported for this generation. " + ex.Message);
                    }
                }
                else if (target.GetType() == typeof(StardewValley.Objects.Chest)
                    && target.GetType().Assembly == typeof(StardewValley.Objects.Chest).Assembly)
                {
                    try
                    {
                        DungeonChestNetFieldsSnapshot network =
                            DungeonChestRestoreAdapter.CaptureForSave((StardewValley.Objects.Chest)target);
                        state.NetworkStateFormat = DungeonNetFieldsPayloadContract.CurrentFormat;
                        state.NetworkStateSchema = network.Schema;
                        state.NetworkStatePayload = network.Payload;
                        state.NetworkStateSha256 = network.Sha256;
                    }
                    catch (Exception ex) when (ex is NotSupportedException || ex is InvalidDataException)
                    {
                        ModLog.Warn("Chest NetFields full-state capture unavailable or invalid for "
                            + state.TypeId + " at " + locationName + "/" + stableIdentity
                            + "; full Chest restore remains unsupported for this generation. " + ex.Message);
                    }
                }
                else if (target.GetType() == typeof(StardewValley.Debris))
                {
                    DungeonNetFieldsSnapshot network = DungeonDebrisNetFieldsCodec.Capture(
                        (StardewValley.Debris)target);
                    state.NetworkStateFormat = DungeonNetFieldsPayloadContract.CurrentFormat;
                    state.NetworkStateSchema = network.Schema;
                    state.NetworkStatePayload = network.Payload;
                    state.NetworkStateSha256 = network.Sha256;
                }
                records.Add(new DungeonEntityRuntimeRecord(state, target));
                trace?.Emit("ENTITY_CAPTURED", floorName: locationName, collectionName: collectionName,
                    runtimeType: state.TypeId, stableKey: stableIdentity, outcome: "CAPTURED",
                    payloadFormat: state.PayloadFormat, payloadLength: Encoding.UTF8.GetByteCount(state.Payload),
                    payloadSha256: DungeonCaptureTrace.Sha256(state.Payload), entityIndex: currentIndex);
                if (!string.IsNullOrEmpty(state.NetworkStatePayload))
                    trace?.Emit("ENTITY_NETWORK_STATE_CAPTURED", floorName: locationName, collectionName: collectionName,
                        runtimeType: state.TypeId, stableKey: stableIdentity, outcome: "CAPTURED",
                        payloadFormat: state.NetworkStateFormat,
                        payloadLength: Encoding.UTF8.GetByteCount(state.NetworkStatePayload),
                        payloadSha256: state.NetworkStateSha256, entityIndex: currentIndex);
            }
            trace?.Emit("COLLECTION_CAPTURE_COMPLETE", floorName: locationName, collectionName: collectionName,
                outcome: "SUCCESS", entityIndex: collectionIndex, entityCount: records.Count - recordsBeforeCollection);
        }

        HashSet<string> characterIdentities = records
            .Where(record => string.Equals(record.State.Collection, "characters", StringComparison.Ordinal))
            .Select(record => record.State.Key)
            .ToHashSet(StringComparer.Ordinal);
        DungeonEntityRuntimeRecord[] debrisRecords = records.Where(record =>
            string.Equals(record.State.Collection, "debris", StringComparison.Ordinal)).ToArray();
        foreach (DungeonEntityRuntimeRecord debrisRecord in debrisRecords)
        {
            DungeonDebrisClrState debrisState = DungeonDebrisClrStateCodec.Deserialize(debrisRecord.State.Payload);
            string? hoverReference = debrisState.HoverReference;
            if (hoverReference != null
                && hoverReference.StartsWith("character:", StringComparison.Ordinal)
                && !characterIdentities.Contains(hoverReference))
            {
                string reason = "Debris.toHover references a Character that is not captured in the same generated floor: " + hoverReference;
                trace?.Emit("ENTITY_REFERENCE_REJECTED", floorName: locationName, collectionName: "debris",
                    runtimeType: debrisRecord.State.TypeId, stableKey: debrisRecord.State.Key,
                    outcome: "REJECTED", reason: reason);
                throw new NotSupportedException(reason);
            }
        }
        if (debrisRecords.Length > 0)
            ModLog.Info("Generated-floor Debris capture validated: location=" + locationName
                + ", count=" + debrisRecords.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ", CLR DTO + full NetFields + hover references.");
        trace?.Emit("ENTITY_REFERENCE_VALIDATION_COMPLETE", floorName: locationName, collectionName: "debris",
            outcome: "SUCCESS", entityCount: debrisRecords.Length,
            reason: "Debris hover references were checked against captured same-floor character identities.");

        return records;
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

            object? rawValue = XTilePropertyValueCodec.Unwrap(ReadMember(entry, "Value"));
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

    private static Dictionary<string, object?> CaptureWaterTiles(object waterTiles)
    {
        if (!string.Equals(waterTiles.GetType().FullName, "StardewValley.WaterTiles", StringComparison.Ordinal))
            throw new NotSupportedException("Unsupported water tile grid runtime type: " + waterTiles.GetType().FullName);

        object? rawGrid = ReadMember(waterTiles, "waterTiles");
        if (rawGrid is not Array grid || grid.Rank != 2)
            throw new InvalidOperationException("Volcano water tile grid is missing or is not a two-dimensional array.");

        int width = grid.GetLength(0);
        int height = grid.GetLength(1);
        return DungeonWaterTileSnapshot.Capture(width, height, (x, y) =>
        {
            object? cell = grid.GetValue(x, y);
            if (cell == null)
                throw new InvalidOperationException("Water tile grid contains a null cell at " + x + "," + y);
            object? isWater = ReadMember(cell, "isWater");
            object? isVisible = ReadMember(cell, "isVisible");
            if (isWater is not bool water || isVisible is not bool visible)
                throw new InvalidOperationException("Water tile cell has an unsupported runtime shape at " + x + "," + y);
            return new DungeonWaterTileState(water, visible);
        });
    }

    private static Dictionary<string, object?> CaptureEntityPayload(object target, int depth)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["$type"] = target.GetType().AssemblyQualifiedName ?? target.GetType().FullName ?? target.GetType().Name
        };
        string? rootValue = DungeonEntityRootValue.TryCapture(target);
        if (rootValue != null)
            payload["$value"] = rootValue;
        if (target.GetType() == typeof(StardewValley.InteriorDoor))
        {
            object? doorValue = ReadMember(target, "Value");
            if (doorValue is not bool isOpen)
                throw new InvalidOperationException("InteriorDoor Value is unavailable or has an unexpected type.");
            payload["$value"] = isOpen.ToString(CultureInfo.InvariantCulture);
            payload["$doorTile"] = CaptureInteriorDoorTileSignature(target);
        }

        if (string.Equals(target.GetType().FullName, "StardewValley.Locations.DwarfGate", StringComparison.Ordinal))
        {
            object? locationRef = ReadMember(target, "locationRef");
            if (locationRef != null)
            {
                payload["locationRef"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["$type"] = locationRef.GetType().AssemblyQualifiedName ?? locationRef.GetType().FullName,
                    ["locationName"] = ReadMember(locationRef, "LocationName"),
                    ["isStructure"] = ReadMember(locationRef, "IsStructure")
                };
            }
        }

        foreach (string member in EntityMembers)
        {
            object? value = ReadMember(target, member);
            if (value == null) continue;
            if (member == "c" || member == "color" || member == "glowingColor"
                || value is Array || value is IDictionary)
            {
                payload[member] = CaptureStructuredValue(value, depth + 1);
                continue;
            }
            string? text = ToInvariantString(value);
            if (text != null) payload[member] = text;
        }

        foreach (string dictionaryMember in new[] { "modData", "switches", "localSwitches" })
        {
            object? dictionary = ReadMember(target, dictionaryMember);
            if (dictionary is IEnumerable && dictionary is not string)
                payload[dictionaryMember] = CaptureStructuredValue(dictionary, depth + 1);
        }

        if (depth >= 4)
        {
            foreach (string member in NestedEntityMembers)
            {
                if (ReadMember(target, member) != null)
                    throw new InvalidOperationException("Nested entity payload exceeds the supported depth at " + target.GetType().FullName + "." + member);
            }
            return payload;
        }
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

    private static string CaptureInteriorDoorTileSignature(object door)
    {
        object? tile = ReadMember(door, "Tile");
        if (tile == null)
            return "null";

        object? tileSheet = ReadMember(tile, "TileSheet");
        string? sheetId = ToInvariantString(ReadMember(tileSheet, "Id"));
        string? imageSource = ToInvariantString(ReadMember(tileSheet, "ImageSource"));
        string? tileIndex = ToInvariantString(ReadMember(tile, "TileIndex"));
        if (string.IsNullOrWhiteSpace(sheetId) || string.IsNullOrWhiteSpace(imageSource)
            || !int.TryParse(tileIndex, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
            || index < 0)
            throw new NotSupportedException("InteriorDoor retains a tile reference with an unsupported runtime shape.");

        return (tile.GetType().AssemblyQualifiedName ?? tile.GetType().FullName ?? tile.GetType().Name)
            + "|" + sheetId + "|" + imageSource + "|" + index.ToString(CultureInfo.InvariantCulture);
    }

    private static object? CaptureStructuredValue(object? value, int depth)
    {
        if (value == null) return null;
        if (depth > 5)
            throw new InvalidOperationException("Structured dungeon payload exceeds the supported depth at " + value.GetType().FullName);
        string? scalar = DungeonEntityRootValue.TryCapture(value);
        if (scalar != null) return scalar;

        object? x = ReadMember(value, "X");
        object? y = ReadMember(value, "Y");
        object? r = ReadMember(value, "R");
        object? g = ReadMember(value, "G");
        object? b = ReadMember(value, "B");
        object? a = ReadMember(value, "A");
        if (x != null && y != null)
        {
            object? width = ReadMember(value, "Width");
            object? height = ReadMember(value, "Height");
            if (width != null && height != null)
                return string.Join(",", new[] { x, y, width, height }
                    .Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)));
            return Convert.ToString(x, CultureInfo.InvariantCulture) + "," + Convert.ToString(y, CultureInfo.InvariantCulture);
        }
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

    private static void CaptureProperties(object? properties, Dictionary<string, string?> output, Dictionary<string, string> typeOutput)
    {
        if (properties is not IEnumerable entries) return;
        foreach (object? entry in entries)
        {
            if (entry == null) continue;
            string? key = ToInvariantString(ReadMember(entry, "Key"));
            object? rawValue = XTilePropertyValueCodec.Unwrap(ReadMember(entry, "Value"));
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
        object? value = DungeonReflection.ReadMember(target, name);
        if (value == null || value is string) return value;

        return DungeonReflection.UnwrapNetFieldValue(value);
    }

    private static string? ReadString(object? target, string name) => ToInvariantString(ReadMember(target, name));

    private static int ReadInt(object? target, string name)
    {
        object? value = ReadMember(target, name);
        if (value == null) return 0;
        if (int.TryParse(ToInvariantString(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)) return result;
        throw new InvalidOperationException("Invalid integer dungeon state member " + name + " on " + target?.GetType().FullName);
    }

    private static long ReadLong(object? target, string name)
    {
        object? value = ReadMember(target, name);
        if (value == null) return 0L;
        if (long.TryParse(ToInvariantString(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out long result)) return result;
        throw new InvalidOperationException("Invalid long dungeon state member " + name + " on " + target?.GetType().FullName);
    }

    private static bool ReadBool(object? target, string name, bool fallback)
    {
        object? value = ReadMember(target, name);
        if (value == null) return fallback;
        if (bool.TryParse(ToInvariantString(value), out bool result)) return result;
        throw new InvalidOperationException("Invalid boolean dungeon state member " + name + " on " + target?.GetType().FullName);
    }

    private static float ReadFloat(object? target, string name)
    {
        object? value = ReadMember(target, name);
        if (value == null) return 0f;
        if (float.TryParse(ToInvariantString(value), NumberStyles.Float, CultureInfo.InvariantCulture, out float result)
            && !float.IsNaN(result) && !float.IsInfinity(result)) return result;
        throw new InvalidOperationException("Invalid finite float dungeon state member " + name + " on " + target?.GetType().FullName);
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
