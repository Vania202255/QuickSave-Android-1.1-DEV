using System;
using QuickSave.DungeonEngine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using StardewValley.Locations;
using xTile;

namespace QuickSave.DungeonEngine.StardewAdapter;

internal static class MineShaftFloorFactory
{
    private const BindingFlags InstanceMembers =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static MineShaft Create(DungeonFloorFactoryRequest request)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));
        DungeonFloorDescriptor floor = request.Floor;
        if (!string.Equals(floor.Kind, "mine", StringComparison.Ordinal))
            throw new InvalidDataException("Mine factory received a non-mine descriptor.");
        if (floor.Level <= 0
            || !MineShaft.IsGeneratedLevel(floor.Name, out int parsedLevel)
            || parsedLevel != floor.Level
            || !string.Equals(MineShaft.GetLevelName(floor.Level), floor.Name, StringComparison.Ordinal))
            throw new InvalidDataException("Mine floor name/level identity is inconsistent: " + floor.Name);

        int loadedMapNumber = request.LoadedMapNumber
            ?? throw new InvalidDataException("Mine factory request is missing loadedMapNumber.");
        string expectedMapPath = "Maps\\Mines\\" + loadedMapNumber.ToString(CultureInfo.InvariantCulture);
        if (!string.Equals(floor.MapPath, expectedMapPath, StringComparison.Ordinal))
            throw new InvalidDataException("Mine floor map path does not match its saved loadedMapNumber: " + floor.Name);

        var mine = new MineShaft(floor.Level, loadedMapNumber);
        try
        {
            object? forceLayout = DungeonRuntimeReflection.UnwrapNetFieldValue(
                DungeonRuntimeReflection.ReadMember(mine, "forceLayout"));
            if (forceLayout == null
                || Convert.ToInt32(forceLayout, CultureInfo.InvariantCulture) != loadedMapNumber)
                throw new InvalidOperationException("MineShaft constructor did not preserve the saved forceLayout.");

            object mapContent = DungeonRuntimeReflection.ReadMember(mine, "mapContent")
                ?? throw new InvalidOperationException("New MineShaft has no temporary map content manager.");
            if (!DoesAssetExist(mapContent, typeof(Map), expectedMapPath))
                throw new NotSupportedException("Saved MineShaft map asset is unavailable; refusing vanilla random-layout fallback: "
                    + expectedMapPath);

            // A valid forceLayout plus a successful asset preflight bypasses loadLevel's
            // fallback branch (the only loadLevel branch observed to read Game1.random).
            mine.loadLevel(floor.Level);
            mine.chooseLevelType();

            int actualMapNumber = Convert.ToInt32(
                DungeonRuntimeReflection.ReadMember(mine, "loadedMapNumber"),
                CultureInfo.InvariantCulture);
            string actualMapPath = Convert.ToString(
                DungeonRuntimeReflection.UnwrapNetFieldValue(
                    DungeonRuntimeReflection.ReadMember(mine, "mapPath")),
                CultureInfo.InvariantCulture) ?? string.Empty;
            object? rawMap = DungeonRuntimeReflection.ReadMember(mine, "Map")
                ?? DungeonRuntimeReflection.ReadMember(mine, "map");
            if (rawMap is not Map map || map.Layers.Count == 0)
                throw new InvalidOperationException("Mine factory did not produce a readable xTile map.");

            int width = map.Layers[0].LayerWidth;
            int height = map.Layers[0].LayerHeight;
            if (actualMapNumber != loadedMapNumber
                || !string.Equals(actualMapPath, expectedMapPath, StringComparison.Ordinal)
                || width != request.MapWidth || height != request.MapHeight)
                throw new InvalidOperationException("Mine direct factory did not reproduce the saved map identity/dimensions: "
                    + floor.Name);

            if (mine.mineRandom == null)
                throw new NotSupportedException("MineShaft.mineRandom is unavailable after direct map generation.");
            DungeonRandomStateAdapter.Restore(mine.mineRandom, request.RandomState);
            if (!DungeonRandomStateAdapter.Verify(mine.mineRandom, request.RandomState))
                throw new InvalidOperationException("MineShaft mineRandom state read-back failed: " + floor.Name);

            return mine;
        }
        catch
        {
            try { DungeonRuntimeReflection.DisposeMapContent(mine); }
            catch { /* Preserve the factory failure; the caller records cleanup diagnostics. */ }
            throw;
        }
    }

    private static bool DoesAssetExist(object contentManager, Type assetType, string assetName)
    {
        MethodInfo? method = contentManager.GetType()
            .GetMethods(InstanceMembers)
            .FirstOrDefault(candidate =>
            {
                if (candidate.Name != "DoesAssetExist" || !candidate.IsGenericMethodDefinition
                    || candidate.GetGenericArguments().Length != 1 || candidate.ReturnType != typeof(bool))
                    return false;
                ParameterInfo[] parameters = candidate.GetParameters();
                return parameters.Length == 1 && parameters[0].ParameterType == typeof(string);
            });
        if (method == null)
            throw new MissingMethodException(contentManager.GetType().FullName, "DoesAssetExist<T>(string)");

        try
        {
            return (bool)(method.MakeGenericMethod(assetType).Invoke(contentManager, new object[] { assetName })
                ?? throw new InvalidOperationException("DoesAssetExist returned null."));
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw new InvalidOperationException("Unable to verify saved MineShaft map asset: " + assetName,
                ex.InnerException);
        }
    }
}
