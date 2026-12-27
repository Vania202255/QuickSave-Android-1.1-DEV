using System;
using QuickSave.DungeonEngine;
using System.Globalization;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Reconstructs only the deterministic base map for the one saved current floor.
/// The returned location remains unregistered until World Save and Entity Engine have
/// applied the saved map mutations and entity payloads in the final integration stage.
/// </summary>
public static class DungeonFloorRuntimeFactory
{
    public static DungeonFloorRuntimeResult CreateMapOnlyUnregistered(DungeonFloorFactoryRequest request)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        GameLocation? created = null;
        try
        {
            return DungeonFloorFactorySideEffectScope.Execute(() =>
            {
                created = string.Equals(request.Floor.Kind, "mine", StringComparison.Ordinal)
                    ? MineShaftFloorFactory.Create(request)
                    : VolcanoDungeonFloorFactory.Create(request);

                string actualName = created.NameOrUniqueName;
                string actualMapPath = Convert.ToString(
                    DungeonRuntimeReflection.UnwrapNetFieldValue(
                        DungeonRuntimeReflection.ReadMember(created, "mapPath")),
                    CultureInfo.InvariantCulture) ?? string.Empty;
                object? rawMap = DungeonRuntimeReflection.ReadMember(created, "Map")
                    ?? DungeonRuntimeReflection.ReadMember(created, "map");
                if (rawMap is not xTile.Map map || map.Layers.Count == 0)
                    throw new InvalidOperationException("Dungeon map-only factory did not produce a readable xTile map.");

                int width = map.Layers[0].LayerWidth;
                int height = map.Layers[0].LayerHeight;
                if (!string.Equals(actualName, request.Floor.Name, StringComparison.Ordinal)
                    || !string.Equals(actualMapPath, request.Floor.MapPath, StringComparison.Ordinal)
                    || width != request.MapWidth || height != request.MapHeight)
                    throw new InvalidOperationException("Dungeon map-only factory result does not match the saved floor identity/map contract.");

                if (created is not MineShaft && created is not VolcanoDungeon)
                    throw new InvalidOperationException("Dungeon factory returned an unsupported runtime location type.");

                return new DungeonFloorRuntimeResult(
                    created, actualName, actualMapPath, width, height);
            });
        }
        catch
        {
            if (created != null)
            {
                try { DungeonRuntimeReflection.DisposeMapContent(created); }
                catch { /* Preserve the primary factory/rollback error. */ }
            }
            throw;
        }
    }
}
