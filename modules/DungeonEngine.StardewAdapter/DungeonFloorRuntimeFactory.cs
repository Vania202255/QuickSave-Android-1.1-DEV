using System;
using System.Globalization;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Standalone generated-floor factory. It creates exactly one saved floor but deliberately
/// does not register it in Game1.locations, activeMines, activeLevels, or _locationLookup.
/// Registration belongs to the later integration transaction.
/// </summary>
public static class DungeonFloorRuntimeFactory
{
    public static GameLocation CreateUnregistered(DungeonFloorFactoryRequest request)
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
                if (!string.Equals(actualName, request.Floor.Name, StringComparison.Ordinal)
                    || !string.Equals(actualMapPath, request.Floor.MapPath, StringComparison.Ordinal))
                    throw new InvalidOperationException("Dungeon factory result does not match the saved floor identity/map path.");

                if (created is not MineShaft && created is not VolcanoDungeon)
                    throw new InvalidOperationException("Dungeon factory returned an unsupported runtime location type.");

                return created;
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
