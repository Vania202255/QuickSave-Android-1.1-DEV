using System;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Reflection;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Creates only the saved current floor and registers it under its exact vanilla location key.
/// It never routes through Game1.getLocationFromNameInLocationsList.
/// </summary>
internal static class DungeonFloorRuntimeFactory
{
    private static readonly DungeonFloorAdapterRegistry<GameLocation> Registry =
        new DungeonFloorAdapterRegistry<GameLocation>(new IDungeonFloorAdapter<GameLocation>[]
        {
            new MineShaftFloorAdapter(),
            new UnsupportedVolcanoFloorAdapter()
        });

    public static GameLocation CreateAndRegister(DungeonFloorDto saved)
    {
        if (saved == null)
            throw new ArgumentNullException(nameof(saved));

        GameLocation location = Registry.Create(saved);
        string actualName = Convert.ToString(
            DungeonReflection.ReadMember(location, "NameOrUniqueName"),
            CultureInfo.InvariantCulture) ?? string.Empty;
        if (!string.Equals(actualName, saved.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("Direct dungeon factory returned a different location identity: "
                + saved.Name + " != " + actualName);

        GameLocation? duplicate = Game1.locations.FirstOrDefault(existing =>
            string.Equals(Convert.ToString(DungeonReflection.ReadMember(existing, "NameOrUniqueName"),
                CultureInfo.InvariantCulture), saved.Name, StringComparison.Ordinal));
        if (duplicate != null && !ReferenceEquals(duplicate, location))
            throw new InvalidOperationException("A different Game1.locations entry already uses dungeon floor name: " + saved.Name);

        DungeonLocationLookupCache.RegisterRuntime(typeof(Game1), saved.Name, location);
        if (!Game1.locations.Any(existing => ReferenceEquals(existing, location)))
            Game1.locations.Add(location);

        return location;
    }
}

/// <summary>
/// Reconstructs a MineShaft from the exact saved map variant. loadLevel and chooseLevelType
/// initialize the map and floor flags; findLadder and populateLevel are intentionally skipped
/// because their generated state is restored from the DTO.
/// </summary>
internal sealed class MineShaftFloorAdapter : IDungeonFloorAdapter<GameLocation>
{
    private const BindingFlags InstanceMembers =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public string Kind => "mine";

    public GameLocation Create(DungeonFloorDto floor)
    {
        if (floor.Kind != Kind)
            throw new InvalidDataException("MineShaft adapter received a non-mine floor DTO.");

        if (floor.Level <= 0
            || !MineShaft.IsGeneratedLevel(floor.Name, out int parsedLevel)
            || parsedLevel != floor.Level
            || !string.Equals(MineShaft.GetLevelName(floor.Level), floor.Name, StringComparison.Ordinal))
            throw new InvalidDataException("MineShaft floor name/level identity is inconsistent: " + floor.Name);

        if (floor.Scalars == null
            || !floor.Scalars.TryGetValue("loadedMapNumber", out string? mapNumberText)
            || !int.TryParse(mapNumberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int loadedMapNumber)
            || loadedMapNumber < 0)
            throw new InvalidDataException("MineShaft DTO has no valid loadedMapNumber: " + floor.Name);

        string expectedMapPath = "Maps\\Mines\\" + loadedMapNumber.ToString(CultureInfo.InvariantCulture);
        if (!string.Equals(floor.MapPath, expectedMapPath, StringComparison.Ordinal))
            throw new InvalidDataException("MineShaft DTO map path does not match its saved loadedMapNumber: " + floor.Name);

        if (MineShaft.activeMines.Any(existing =>
            string.Equals(Convert.ToString(DungeonReflection.ReadMember(existing, "NameOrUniqueName"),
                CultureInfo.InvariantCulture), floor.Name, StringComparison.Ordinal)))
            throw new InvalidOperationException("A MineShaft with the target name is already active: " + floor.Name);

        // Passing loadedMapNumber as forceLayout makes loadLevel use the exact saved map
        // instead of choosing a new variant from mineRandom. The asset is checked first:
        // if it is absent, vanilla loadLevel falls back to a random map and may use Game1.random.
        var mine = new MineShaft(floor.Level, loadedMapNumber);
        MineShaft.activeMines.Add(mine);

        object mapContent = DungeonReflection.ReadMember(mine, "mapContent")
            ?? throw new InvalidOperationException("New MineShaft has no temporary map content manager.");
        if (!DoesAssetExist(mapContent, typeof(xTile.Map), expectedMapPath))
            throw new NotSupportedException("Saved MineShaft map asset is unavailable; refusing vanilla random-layout fallback: "
                + expectedMapPath);

        mine.loadLevel(floor.Level);
        mine.chooseLevelType();

        int actualMapNumber = Convert.ToInt32(
            DungeonReflection.ReadMember(mine, "loadedMapNumber"),
            CultureInfo.InvariantCulture);
        string actualMapPath = Convert.ToString(
            DungeonReflection.UnwrapNetFieldValue(DungeonReflection.ReadMember(mine, "mapPath")),
            CultureInfo.InvariantCulture) ?? string.Empty;
        object? map = DungeonReflection.ReadMember(mine, "Map")
            ?? DungeonReflection.ReadMember(mine, "map");

        if (actualMapNumber != loadedMapNumber
            || !string.Equals(actualMapPath, expectedMapPath, StringComparison.Ordinal)
            || map == null)
            throw new InvalidOperationException("Direct MineShaft factory did not reproduce the saved map identity: "
                + floor.Name);

        ModLog.Info("Dungeon floor factory: kind=mine name=" + floor.Name
            + " level=" + floor.Level.ToString(CultureInfo.InvariantCulture)
            + " loadedMapNumber=" + loadedMapNumber.ToString(CultureInfo.InvariantCulture)
            + " mapPath=" + expectedMapPath
            + " factory=direct-loadLevel+chooseLevelType"
            + " findLadder=skipped populateLevel=skipped Game1.random=untouched");

        return mine;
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
            throw new InvalidOperationException("Unable to verify saved MineShaft map asset: " + assetName, ex.InnerException);
        }
    }
}

/// <summary>
/// VolcanoDungeon.GenerateLevel invokes GenerateEntities on the master host; that path
/// consumes Game1.random. Until a factory can build the saved layout without that global
/// gameplay RNG, Volcano restoration must fail closed rather than use the vanilla router.
/// </summary>
internal sealed class UnsupportedVolcanoFloorAdapter : IDungeonFloorAdapter<GameLocation>
{
    public string Kind => "volcano";

    public GameLocation Create(DungeonFloorDto floor)
    {
        ModLog.Warn("Dungeon floor restore refused: kind=volcano reason=GenerateLevel calls GenerateEntities on the master host; no safe no-Game1.random factory is available.");
        throw new NotSupportedException(
            "Volcano floor restore is disabled: the current vanilla GenerateLevel path invokes GenerateEntities "
            + "and consumes Game1.random. No safe direct no-global-RNG factory is available yet.");
    }
}
