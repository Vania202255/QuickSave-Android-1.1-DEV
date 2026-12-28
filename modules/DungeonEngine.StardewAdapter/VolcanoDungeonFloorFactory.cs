using System;
using QuickSave.DungeonEngine;
using System.Globalization;
using System.IO;
using System.Reflection;
using StardewValley.Locations;
using xTile;

namespace QuickSave.DungeonEngine.StardewAdapter;

internal static class VolcanoDungeonFloorFactory
{
    private const string TemplateMapPath = "Maps\\Mines\\VolcanoTemplate";

    public static VolcanoDungeon Create(DungeonFloorFactoryRequest request)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));
        DungeonFloorDescriptor floor = request.Floor;
        if (!string.Equals(floor.Kind, "volcano", StringComparison.Ordinal))
            throw new InvalidDataException("Volcano factory received a non-volcano descriptor.");
        if (floor.Level < 0 || floor.Level > 9
            || !VolcanoDungeon.IsGeneratedLevel(floor.Name, out int parsedLevel)
            || parsedLevel != floor.Level
            || !string.Equals(VolcanoDungeon.GetLevelName(floor.Level), floor.Name, StringComparison.Ordinal))
            throw new InvalidDataException("Volcano floor name/level identity is inconsistent: " + floor.Name);
        if (!string.Equals(floor.MapPath, TemplateMapPath, StringComparison.Ordinal))
            throw new InvalidDataException("Volcano floor DTO does not identify the audited template map: " + floor.Name);

        var location = new FactoryVolcanoDungeon(floor.Level);
        try
        {
            location.generationSeed.Value = request.GenerationSeed!.Value;
            location.layoutIndex.Value = request.LayoutIndex!.Value;

            // Exact Android 1.6.15.3 IL confirms GenerateLevel calls GenerateEntities
            // with callvirt. The subclass suppresses only that call; all map/layout
            // generation continues to use the floor-local generationRandom.
            location.GenerateLevel(use_level_level_as_layout: false);

            FieldInfo generatedField = DungeonRuntimeReflection.FindField(typeof(VolcanoDungeon), "generated");
            if (generatedField.FieldType != typeof(bool))
                throw new NotSupportedException("VolcanoDungeon.generated changed runtime type.");
            generatedField.SetValue(location, true);

            string actualName = location.NameOrUniqueName;
            string actualMapPath = Convert.ToString(
                DungeonRuntimeReflection.UnwrapNetFieldValue(
                    DungeonRuntimeReflection.ReadMember(location, "mapPath")),
                CultureInfo.InvariantCulture) ?? string.Empty;
            object? rawMap = DungeonRuntimeReflection.ReadMember(location, "Map")
                ?? DungeonRuntimeReflection.ReadMember(location, "map");
            if (rawMap is not Map map || map.Layers.Count == 0)
                throw new InvalidOperationException("Volcano factory did not produce a readable xTile map.");

            int width = map.Layers[0].LayerWidth;
            int height = map.Layers[0].LayerHeight;
            if (!string.Equals(actualName, floor.Name, StringComparison.Ordinal)
                || location.generationSeed.Value != request.GenerationSeed.Value
                || location.layoutIndex.Value != request.LayoutIndex.Value
                || !string.Equals(actualMapPath, TemplateMapPath, StringComparison.Ordinal)
                || width != request.MapWidth || height != request.MapHeight)
                throw new InvalidOperationException("Volcano direct factory did not reproduce the saved floor identity/map contract: "
                    + floor.Name);

            if (location.generationRandom == null)
                throw new NotSupportedException("Volcano generationRandom is unavailable after direct map generation.");

            // GenerateEntities is intentionally skipped, so the generator's local RNG
            // stops before vanilla entity/chest population. Restore the exact saved stream
            // position now; entity/object payloads are applied by the independent restore stage.
            DungeonRandomStateAdapter.Restore(location.generationRandom, request.RandomState);
            if (!DungeonRandomStateAdapter.Verify(location.generationRandom, request.RandomState))
                throw new InvalidOperationException("Volcano generationRandom state read-back failed: " + floor.Name);

            // The subclass is a temporary generation guard only. Once the deterministic
            // map is built and the saved RNG stream is restored, re-enable vanilla methods
            // before the location can be returned to any later restore stage.
            location.CompleteFactoryGeneration();
            return location;
        }
        catch
        {
            try { DungeonRuntimeReflection.DisposeMapContent(location); }
            catch { /* Preserve the factory failure; the caller records cleanup diagnostics. */ }
            throw;
        }
    }
}
