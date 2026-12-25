using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace QuickSave.Core;

/// <summary>
/// Applies saved tile-cell deltas to the factory-created xTile map. Existing layers and
/// tilesheets are reused; all new tile instances are built before the first cell is mutated.
/// Rollback restores the exact original tile references.
/// </summary>
internal static class DungeonXTileRestoreAdapter
{
    private const string StaticTileName = "xTile.Tiles.StaticTile";
    private const string AnimatedTileName = "xTile.Tiles.AnimatedTile";
    private const string PropertyValueName = "xTile.ObjectModel.PropertyValue";

    internal sealed class RollbackSnapshot
    {
        internal readonly List<CellSnapshot> Cells = new List<CellSnapshot>();
    }

    internal sealed class CellSnapshot
    {
        internal object Tiles = null!;
        internal PropertyInfo Indexer = null!;
        internal int X;
        internal int Y;
        internal object? Before;
    }

    internal sealed class CellChange
    {
        public object Layer { get; init; } = null!;
        public object Tiles { get; init; } = null!;
        public PropertyInfo Indexer { get; init; } = null!;
        public int X { get; init; }
        public int Y { get; init; }
        public object? Before { get; init; }
        public object? After { get; init; }
        public DungeonTileDeltaDto Expected { get; init; } = null!;
    }

    internal sealed class PreparedRestore
    {
        internal readonly string floorName;
        internal readonly List<CellChange> changes;

        internal PreparedRestore(string floorName, List<CellChange> changes)
        {
            this.floorName = floorName;
            this.changes = changes;
        }
    }

    /// <summary>
    /// Resolves and constructs every replacement cell without mutating the live map.
    /// Call this for every floor before beginning a multi-floor restore transaction.
    /// </summary>
    public static PreparedRestore Prepare(StardewValley.GameLocation location, DungeonFloorDto saved)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (saved == null) throw new ArgumentNullException(nameof(saved));

        DungeonMapCompatibilityResult compatibility = DungeonStateCapture.CompareWithRuntime(saved, location);
        if (!compatibility.IsCompatible)
            throw new InvalidOperationException("Generated floor map is incompatible with saved tile DTO: "
                + string.Join("; ", compatibility.Mismatches.Take(12)));

        object map = DungeonReflection.ReadMember(location, "Map")
            ?? throw new InvalidOperationException("Generated floor map is unavailable: " + saved.Name);
        var layers = IndexById(DungeonReflection.ReadMember(map, "Layers"), "layer");
        var sheets = IndexById(DungeonReflection.ReadMember(map, "TileSheets"), "tilesheet");
        Assembly xTileAssembly = map.GetType().Assembly;
        Type staticTileType = xTileAssembly.GetType(StaticTileName, throwOnError: true)!;
        Type animatedTileType = xTileAssembly.GetType(AnimatedTileName, throwOnError: true)!;
        Type propertyValueType = xTileAssembly.GetType(PropertyValueName, throwOnError: true)!;

        var changes = new List<CellChange>(saved.TileDeltas.Count);
        foreach (DungeonTileDeltaDto delta in saved.TileDeltas)
        {
            if (!layers.TryGetValue(delta.Layer, out object? layer))
                throw new InvalidDataException("Saved tile references missing layer: " + delta.Layer);
            object tiles = DungeonReflection.ReadMember(layer, "Tiles")
                ?? throw new InvalidOperationException("xTile layer has no tile array: " + delta.Layer);
            PropertyInfo indexer = FindCellIndexer(tiles.GetType());
            object? before = indexer.GetValue(tiles, new object[] { delta.X, delta.Y });
            object? after = delta.Removed ? null
                : VerifyTile(before, delta) ? before
                : BuildTile(delta, layer, sheets, staticTileType, animatedTileType, propertyValueType);
            if (ReferenceEquals(before, after))
                continue;
            changes.Add(new CellChange
            {
                Tiles = tiles, Indexer = indexer,
                X = delta.X, Y = delta.Y, Before = before, After = after, Expected = delta
            });
        }

        return new PreparedRestore(saved.Name, changes);
    }

    /// <summary>
    /// Describes which prepared cells will actually replace a live tile reference.
    /// A cell already matching the saved DTO reuses its original instance.
    /// </summary>
    public static IReadOnlyList<DungeonTileCellReplacement> DescribeCellReplacements(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.changes.Select(change => new DungeonTileCellReplacement(
            change.Expected.Layer, change.X, change.Y,
            !ReferenceEquals(change.Before, change.After))).ToArray();
    }

    /// <summary>Apply a previously prepared map only after all floors have passed preflight.</summary>
    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        List<CellChange> changes = prepared.changes;
        var touched = new List<CellChange>(changes.Count);
        try
        {
            foreach (CellChange change in changes)
            {
                touched.Add(change);
                change.Indexer.SetValue(change.Tiles, change.After, new object[] { change.X, change.Y });
            }

            foreach (CellChange change in changes)
            {
                DungeonTileDeltaDto expected = change.Expected;
                object? actual = change.Indexer.GetValue(change.Tiles, new object[] { change.X, change.Y });
                if (!VerifyTile(actual, expected))
                    throw new InvalidOperationException("xTile cell verification failed at "
                        + prepared.floorName + "/" + expected.Layer + "/" + expected.X + "," + expected.Y);
            }
        }
        catch (Exception applyError)
        {
            var rollbackErrors = new List<Exception>();
            for (int i = touched.Count - 1; i >= 0; i--)
            {
                CellChange change = touched[i];
                try { change.Indexer.SetValue(change.Tiles, change.Before, new object[] { change.X, change.Y }); }
                catch (Exception rollbackError) { rollbackErrors.Add(rollbackError); }
            }
            if (rollbackErrors.Count > 0)
                throw new AggregateException("xTile apply failed and one or more original map cells could not be restored.", new[] { applyError }.Concat(rollbackErrors));
            throw new InvalidOperationException("xTile tile-cell apply failed; all touched cells were restored.", applyError);
        }
    }

    public static void Apply(StardewValley.GameLocation location, DungeonFloorDto saved)
    {
        Apply(Prepare(location, saved));
    }

    /// <summary>Compatibility wrapper for callers that only need a read-only preflight.</summary>
    public static void Preflight(StardewValley.GameLocation location, DungeonFloorDto saved)
    {
        _ = Prepare(location, saved);
    }

    /// <summary>Capture original cell references for a multi-floor transaction before any apply.</summary>
    public static RollbackSnapshot CaptureRollback(StardewValley.GameLocation location, DungeonFloorDto saved)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        object map = DungeonReflection.ReadMember(location, "Map")
            ?? throw new InvalidOperationException("Generated floor map is unavailable: " + saved.Name);
        var layers = IndexById(DungeonReflection.ReadMember(map, "Layers"), "layer");
        var snapshot = new RollbackSnapshot();
        foreach (DungeonTileDeltaDto delta in saved.TileDeltas)
        {
            object layer = layers[delta.Layer];
            object tiles = DungeonReflection.ReadMember(layer, "Tiles")
                ?? throw new InvalidOperationException("xTile layer has no tile array: " + delta.Layer);
            PropertyInfo indexer = FindCellIndexer(tiles.GetType());
            snapshot.Cells.Add(new CellSnapshot
            {
                Tiles = tiles, Indexer = indexer, X = delta.X, Y = delta.Y,
                Before = indexer.GetValue(tiles, new object[] { delta.X, delta.Y })
            });
        }
        return snapshot;
    }

    public static RollbackSnapshot CaptureRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        var snapshot = new RollbackSnapshot();
        foreach (CellChange change in prepared.changes)
        {
            snapshot.Cells.Add(new CellSnapshot
            {
                Tiles = change.Tiles,
                Indexer = change.Indexer,
                X = change.X,
                Y = change.Y,
                Before = change.Before
            });
        }
        return snapshot;
    }

    public static void RestoreRollback(RollbackSnapshot snapshot)
    {
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        var errors = new List<Exception>();
        for (int i = snapshot.Cells.Count - 1; i >= 0; i--)
        {
            CellSnapshot cell = snapshot.Cells[i];
            try { cell.Indexer.SetValue(cell.Tiles, cell.Before, new object[] { cell.X, cell.Y }); }
            catch (Exception ex) { errors.Add(ex); }
        }
        if (errors.Count > 0)
            throw new AggregateException("One or more xTile map cells could not be rolled back.", errors);
    }

    private static object BuildTile(
        DungeonTileDeltaDto dto, object layer, Dictionary<string, object> sheets,
        Type staticTileType, Type animatedTileType, Type propertyValueType)
    {
        if (dto.TileType == StaticTileName)
        {
            object tile = CreateStatic(dto.TileSheetId, dto.TileIndex, dto.BlendMode, layer, sheets, staticTileType);
            ApplyProperties(tile, dto.Properties, dto.PropertyTypes, propertyValueType);
            return tile;
        }
        if (dto.TileType != AnimatedTileName)
            throw new InvalidDataException("Unsupported xTile runtime tile type: " + dto.TileType);

        Type staticArrayType = staticTileType.MakeArrayType();
        var frames = Array.CreateInstance(staticTileType, dto.Frames.Count);
        for (int i = 0; i < dto.Frames.Count; i++)
        {
            DungeonTileFrameDto frame = dto.Frames[i];
            object frameTile = CreateStatic(frame.TileSheetId, frame.TileIndex, frame.BlendMode, layer, sheets, staticTileType);
            ApplyProperties(frameTile, frame.Properties, frame.PropertyTypes, propertyValueType);
            frames.SetValue(frameTile, i);
        }

        ConstructorInfo constructor = animatedTileType.GetConstructor(new[]
        {
            layer.GetType(), staticArrayType, typeof(long)
        }) ?? animatedTileType.GetConstructors().FirstOrDefault(candidate =>
            candidate.GetParameters().Length == 3
            && candidate.GetParameters()[0].ParameterType.IsInstanceOfType(layer)
            && candidate.GetParameters()[1].ParameterType == staticArrayType
            && candidate.GetParameters()[2].ParameterType == typeof(long))
            ?? throw new MissingMethodException(animatedTileType.FullName, ".ctor(Layer, StaticTile[], Int64)");
        object animated = constructor.Invoke(new object[] { layer, frames, dto.FrameInterval });
        ApplyProperties(animated, dto.Properties, dto.PropertyTypes, propertyValueType);
        return animated;
    }

    private static object CreateStatic(
        string sheetId, int tileIndex, string blendMode, object layer,
        Dictionary<string, object> sheets, Type staticTileType)
    {
        if (!sheets.TryGetValue(sheetId, out object? sheet))
            throw new InvalidDataException("Saved tile references an unknown runtime tilesheet: " + sheetId);
        ConstructorInfo constructor = staticTileType.GetConstructors().FirstOrDefault(candidate =>
        {
            ParameterInfo[] p = candidate.GetParameters();
            return p.Length == 4 && p[0].ParameterType.IsInstanceOfType(layer)
                && p[1].ParameterType.IsInstanceOfType(sheet)
                && p[2].ParameterType.IsEnum && p[3].ParameterType == typeof(int);
        }) ?? throw new MissingMethodException(staticTileType.FullName, ".ctor(Layer, TileSheet, BlendMode, Int32)");
        Type blendType = constructor.GetParameters()[2].ParameterType;
        object blend = Enum.Parse(blendType, blendMode, ignoreCase: false);
        return constructor.Invoke(new[] { layer, sheet, blend, (object)tileIndex });
    }

    private static void ApplyProperties(
        object tile, IDictionary<string, string?> values,
        IDictionary<string, string> types, Type propertyValueType)
    {
        object properties = DungeonReflection.ReadMember(tile, "Properties")
            ?? throw new InvalidOperationException("xTile tile properties are unavailable.");
        if (properties is not IDictionary dictionary)
            throw new InvalidOperationException("xTile property collection doesn't expose IDictionary semantics.");

        foreach (KeyValuePair<string, string?> pair in values)
        {
            if (!types.TryGetValue(pair.Key, out string? typeName))
                throw new InvalidDataException("Missing property type metadata: " + pair.Key);
            Type nativeType = typeName switch
            {
                "System.Boolean" => typeof(bool),
                "System.Int32" => typeof(int),
                "System.Single" => typeof(float),
                "System.String" => typeof(string),
                _ => throw new InvalidDataException("Unsupported xTile property type: " + typeName)
            };
            if (pair.Value == null && typeName != "System.String")
                throw new InvalidDataException("Only System.String xTile properties may have a null value: " + pair.Key);
            object? native = pair.Value == null ? null : typeName switch
            {
                "System.Boolean" => bool.Parse(pair.Value),
                "System.Int32" => int.Parse(pair.Value, CultureInfo.InvariantCulture),
                "System.Single" => float.Parse(pair.Value, NumberStyles.Float, CultureInfo.InvariantCulture),
                "System.String" => pair.Value,
                _ => throw new InvalidDataException("Unsupported xTile property type: " + typeName)
            };
            ConstructorInfo valueConstructor = propertyValueType.GetConstructor(new[] { nativeType })
                ?? throw new MissingMethodException(propertyValueType.FullName, ".ctor(" + nativeType.FullName + ")");
            dictionary[pair.Key] = valueConstructor.Invoke(new object?[] { native });
        }
    }

    private static bool VerifyTile(object? actual, DungeonTileDeltaDto expected)
    {
        if (expected.Removed) return actual == null;
        if (actual == null || actual.GetType().FullName != expected.TileType) return false;
        object? properties = DungeonReflection.ReadMember(actual, "Properties");
        if (!PropertiesMatch(properties, expected.Properties, expected.PropertyTypes)) return false;

        if (expected.TileType == StaticTileName)
            return ReadId(DungeonReflection.ReadMember(actual, "TileSheet")) == expected.TileSheetId
                && Convert.ToInt32(DungeonReflection.ReadMember(actual, "TileIndex"), CultureInfo.InvariantCulture) == expected.TileIndex
                && string.Equals(Convert.ToString(DungeonReflection.ReadMember(actual, "BlendMode"), CultureInfo.InvariantCulture),
                    expected.BlendMode, StringComparison.Ordinal);

        if (expected.TileType != AnimatedTileName) return false;
        object? framesValue = DungeonReflection.ReadMember(actual, "TileFrames");
        if (framesValue is not IEnumerable frames) return false;
        var actualFrames = frames.Cast<object?>().ToArray();
        if (actualFrames.Length != expected.Frames.Count) return false;
        long interval = Convert.ToInt64(DungeonReflection.ReadMember(actual, "FrameInterval"), CultureInfo.InvariantCulture);
        if (interval != expected.FrameInterval) return false;
        for (int i = 0; i < actualFrames.Length; i++)
        {
            object? frame = actualFrames[i];
            DungeonTileFrameDto frameDto = expected.Frames[i];
            if (frame == null || ReadId(DungeonReflection.ReadMember(frame, "TileSheet")) != frameDto.TileSheetId
                || Convert.ToInt32(DungeonReflection.ReadMember(frame, "TileIndex"), CultureInfo.InvariantCulture) != frameDto.TileIndex
                || !string.Equals(Convert.ToString(DungeonReflection.ReadMember(frame, "BlendMode"), CultureInfo.InvariantCulture),
                    frameDto.BlendMode, StringComparison.Ordinal)
                || !PropertiesMatch(DungeonReflection.ReadMember(frame, "Properties"), frameDto.Properties, frameDto.PropertyTypes))
                return false;
        }
        return true;
    }

    private static bool PropertiesMatch(object? properties, IDictionary<string, string?> expected, IDictionary<string, string> types)
    {
        if (properties is not IEnumerable entries) return expected.Count == 0;
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (object? entry in entries)
        {
            if (entry == null) continue;
            string? key = Convert.ToString(DungeonReflection.ReadMember(entry, "Key"), CultureInfo.InvariantCulture);
            object? value = XTilePropertyValueCodec.Unwrap(DungeonReflection.ReadMember(entry, "Value"));
            if (key != null)
            {
                if (!types.TryGetValue(key, out string? expectedType))
                    return false;
                string actualType = value?.GetType().FullName ?? "System.String";
                if (!string.Equals(actualType, expectedType, StringComparison.Ordinal))
                    return false;
                actual[key] = value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }
        if (actual.Count != expected.Count) return false;
        foreach (KeyValuePair<string, string?> pair in expected)
        {
            if (!actual.TryGetValue(pair.Key, out string? value) || value != pair.Value) return false;
        }
        return true;
    }

    private static Dictionary<string, object> IndexById(object? values, string kind)
    {
        if (values is not IEnumerable entries)
            throw new InvalidOperationException("xTile " + kind + " collection is unavailable.");
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (object? entry in entries)
        {
            if (entry == null) throw new InvalidOperationException("Null xTile " + kind + " entry.");
            string id = ReadId(entry);
            if (string.IsNullOrWhiteSpace(id) || !result.TryAdd(id, entry))
                throw new InvalidDataException("Empty or duplicate xTile " + kind + " ID: " + id);
        }
        return result;
    }

    private static string ReadId(object? value)
    {
        return Convert.ToString(DungeonReflection.ReadMember(value, "Id"), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static PropertyInfo FindCellIndexer(Type type)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            PropertyInfo? property = current.GetProperty("Item", BindingFlags.Instance | BindingFlags.Public,
                binder: null, returnType: null, types: new[] { typeof(int), typeof(int) }, modifiers: null);
            if (property?.GetMethod != null && property.SetMethod != null) return property;
        }
        throw new MissingMemberException(type.FullName, "Item[Int32,Int32]");
    }
}
