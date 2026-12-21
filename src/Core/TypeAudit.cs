using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Inventories;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.SpecialOrders;
using StardewValley.TerrainFeatures;

namespace QuickSave.Core;

internal sealed class ExternalTypeFinding
{
    public ExternalTypeFinding(string slot, string typeName, string assembly)
    {
        this.Slot = slot;
        this.TypeName = typeName;
        this.Assembly = assembly;
    }

    public string Slot { get; }

    public string TypeName { get; }

    public string Assembly { get; }
}

internal sealed class TypeAuditResult
{
    public List<ExternalTypeFinding> Findings { get; } = new List<ExternalTypeFinding>();

    public int CheckedObjects { get; set; }

    public bool Ok => this.Findings.Count == 0;
}

/// <summary>An object temporarily removed from the live world while a snapshot is serialized.</summary>
internal sealed class ExtractedObject
{
    public ExtractedObject(GameLocation location, Vector2 tile, StardewValley.Object value)
    {
        this.Location = location;
        this.Tile = tile;
        this.Value = value;
    }

    public GameLocation Location { get; }

    public Vector2 Tile { get; }

    public StardewValley.Object Value { get; }
}

internal sealed class FtmExtraction
{
    public List<ExtractedObject> Objects { get; } = new List<ExtractedObject>();
}

/// <summary>
/// Preflight checks that protect the game's generated XML serializer and the live world.
/// The generated serializer only knows vanilla Stardew Valley / framework types; a runtime
/// object from another mod assembly in a polymorphic save slot makes serialization throw
/// half-way through. Instead of risking that, QuickSave scans the known polymorphic slots
/// first and refuses the save with a precise report. Farm Type Manager's own objects are
/// handled separately: they are temporarily extracted and put back (see below).
/// </summary>
internal static class SaveGraphInspector
{
    private static readonly HashSet<string> TrustedAssemblies = new HashSet<string>(StringComparer.Ordinal)
    {
        "mscorlib",
        "netstandard",
        "System",
        "StardewValley",
        "StardewValley.GameData",
        "MonoGame.Framework",
        "xTile",
        "BmFont",
        "Lidgren.Network",
    };

    public static bool IsTrustedAssembly(Assembly assembly)
    {
        string name = assembly.GetName().Name ?? string.Empty;
        return TrustedAssemblies.Contains(name) || name.StartsWith("System.", StringComparison.Ordinal);
    }

    public static bool IsFtmType(object? value)
    {
        if (value == null)
        {
            return false;
        }

        string assembly = value.GetType().Assembly.GetName().Name ?? string.Empty;
        return assembly.StartsWith("FarmTypeManager", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Audits the runtime types reachable from the polymorphic slots of the save graph.</summary>
    public static TypeAuditResult Audit(bool diagnostics)
    {
        var result = new TypeAuditResult();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in EnumerateSerializedLocations())
        {
            AuditLocation(location, result, visited);
        }

        Farm? farm = Game1.getFarm();
        if (farm != null)
        {
            string farmName = SafeLocationName(farm);
            foreach (FarmAnimal animal in farm.getAllFarmAnimals())
            {
                Check(result, farmName + ".farmAnimals", animal);
            }
        }

        foreach (Farmer farmer in Game1.getAllFarmers())
        {
            string prefix = "farmer[" + SafeFarmerName(farmer) + "]";
            Check(result, prefix, farmer);
            CheckItems(result, prefix + ".Items", farmer.Items);
            CheckItems(result, prefix + ".trinketItems", farmer.trinketItems);
            Check(result, prefix + ".hat", farmer.hat?.Value);
            Check(result, prefix + ".boots", farmer.boots?.Value);
            Check(result, prefix + ".leftRing", farmer.leftRing?.Value);
            Check(result, prefix + ".rightRing", farmer.rightRing?.Value);
            Check(result, prefix + ".shirtItem", farmer.shirtItem?.Value);
            Check(result, prefix + ".pantsItem", farmer.pantsItem?.Value);
            Check(result, prefix + ".toolBeingUpgraded", farmer.toolBeingUpgraded?.Value);
            Check(result, prefix + ".recoveredItem", farmer.recoveredItem);
            Check(result, prefix + ".cursorSlotItem", farmer.CursorSlotItem);
        }

        FarmerTeam? team = Game1.player?.team;
        if (team != null)
        {
            foreach (var pair in team.globalInventories.FieldDict)
            {
                if (pair.Value?.Value != null)
                {
                    CheckItems(result, "team.globalInventories[" + pair.Key + "]", pair.Value.Value);
                }
            }

            CheckItems(result, "team.returnedDonations", team.returnedDonations);
            foreach (SpecialOrder order in team.specialOrders)
            {
                Check(result, "team.specialOrders", order);
                CheckOrderContents(result, order, "team.specialOrders");
            }

            foreach (SpecialOrder order in team.availableSpecialOrders)
            {
                Check(result, "team.availableSpecialOrders", order);
                CheckOrderContents(result, order, "team.availableSpecialOrders");
            }
        }

        if (farm != null && Game1.player != null)
        {
            IInventory shippingBin = farm.getShippingBin(Game1.player);
            CheckItems(result, "farm.shippingBin", shippingBin);
        }

        if (diagnostics)
        {
            ModLog.Info("Type audit: checked " + result.CheckedObjects + " object(s), findings: " + result.Findings.Count + ".");
            foreach (ExternalTypeFinding finding in result.Findings.Take(25))
            {
                ModLog.Error("Type audit finding: " + finding.Slot + " -> " + finding.TypeName + " [" + finding.Assembly + "]");
            }
        }

        return result;
    }

    private static void CheckOrderContents(TypeAuditResult result, SpecialOrder order, string prefix)
    {
        if (order == null)
        {
            return;
        }

        CheckItems(result, prefix + ".donatedItems", order.donatedItems);
        if (order.rewards != null)
        {
            foreach (var reward in order.rewards)
            {
                Check(result, prefix + ".rewards", reward);
            }
        }
    }

    private static void CheckItems(TypeAuditResult result, string slot, System.Collections.IEnumerable? items)
    {
        if (items == null)
        {
            return;
        }

        foreach (object? item in items)
        {
            Check(result, slot, item);
        }
    }

    private static void Check(TypeAuditResult result, string slot, object? value)
    {
        if (value == null)
        {
            return;
        }

        result.CheckedObjects++;
        Type type = value.GetType();
        if (!IsTrustedAssembly(type.Assembly))
        {
            result.Findings.Add(new ExternalTypeFinding(slot, type.FullName ?? type.Name, type.Assembly.GetName().Name ?? "?"));
        }
    }

    private static void AuditLocation(GameLocation location, TypeAuditResult result, HashSet<GameLocation> visited)
    {
        if (location == null || !visited.Add(location))
        {
            return;
        }

        string locationName = SafeLocationName(location);
        // The location itself is serialized as part of SaveGame.locations (polymorphic GameLocation).
        Check(result, "locations", location);

        if (location.characters != null)
        {
            foreach (NPC npc in location.characters)
            {
                Check(result, locationName + ".characters", npc);
            }
        }

        if (location.objects != null)
        {
            foreach (var pair in location.objects.Pairs)
            {
                Check(result, locationName + ".objects[" + pair.Key.X + "," + pair.Key.Y + "]", pair.Value);
                CheckPlacedObjectContents(result, locationName + ".objects[" + pair.Key.X + "," + pair.Key.Y + "]", pair.Value);
            }
        }

        if (location.terrainFeatures != null)
        {
            foreach (var pair in location.terrainFeatures.Pairs)
            {
                Check(result, locationName + ".terrainFeatures[" + pair.Key.X + "," + pair.Key.Y + "]", pair.Value);
            }
        }

        if (location.largeTerrainFeatures != null)
        {
            foreach (LargeTerrainFeature feature in location.largeTerrainFeatures)
            {
                Check(result, locationName + ".largeTerrainFeatures", feature);
            }
        }

        if (location.resourceClumps != null)
        {
            foreach (ResourceClump clump in location.resourceClumps)
            {
                Check(result, locationName + ".resourceClumps", clump);
            }
        }

        if (location.furniture != null)
        {
            foreach (Furniture furniture in location.furniture)
            {
                Check(result, locationName + ".furniture", furniture);
                if (furniture is StorageFurniture storage)
                {
                    CheckItems(result, locationName + ".furniture.storage", storage.heldItems);
                }
            }
        }

        if (location.buildings != null)
        {
            foreach (Building building in location.buildings)
            {
                Check(result, locationName + ".buildings", building);
                GameLocation? indoors = building.indoors?.Value;
                if (indoors != null)
                {
                    AuditLocation(indoors, result, visited);
                }
            }
        }
    }

    /// <summary>Checks item contents of common world containers (chests, auto-grabbers, machines with held output).</summary>
    private static void CheckPlacedObjectContents(TypeAuditResult result, string slot, StardewValley.Object? obj)
    {
        if (obj == null)
        {
            return;
        }

        if (obj is Chest chest)
        {
            CheckItems(result, slot + ".chest.Items", chest.Items);
        }

        // Many machines store a held output object (already checked as a field only by the serializer
        // when it walks the object graph; we check the held object type here as a defensive preflight).
        StardewValley.Object? held = obj.heldObject?.Value;
        if (held != null)
        {
            Check(result, slot + ".heldObject", held);
            if (held is Chest heldChest)
            {
                CheckItems(result, slot + ".heldObject.chest.Items", heldChest.Items);
            }
        }
    }

    private static string SafeLocationName(GameLocation location)
    {
        try
        {
            return location.NameOrUniqueName ?? location.Name ?? "location";
        }
        catch
        {
            return "location";
        }
    }

    private static string SafeFarmerName(Farmer farmer)
    {
        try
        {
            return farmer.Name ?? "farmer";
        }
        catch
        {
            return "farmer";
        }
    }

    /// <summary>
    /// Returns every location that is part of the serialized world: the top-level locations
    /// plus interiors of buildings on them (which the serializer reaches through
    /// <c>Building.indoors</c>).
    /// </summary>
    public static List<GameLocation> EnumerateSerializedLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
            AddLocations(location, result, visited);
        // Generated floors live in separate static caches, not Game1.locations.
        foreach (MineShaft mine in MineShaft.activeMines)
            AddLocations(mine, result, visited);
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
            AddLocations(level, result, visited);
        if (Game1.currentLocation is MineShaft || Game1.currentLocation is VolcanoDungeon)
            AddLocations(Game1.currentLocation, result, visited);
        return result;
    }

    private static void AddLocations(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
    {
        if (location == null || !visited.Add(location))
        {
            return;
        }

        result.Add(location);
        if (location.buildings == null)
        {
            return;
        }

        foreach (Building building in location.buildings)
        {
            GameLocation? indoors = building.indoors?.Value;
            if (indoors != null)
            {
                AddLocations(indoors, result, visited);
            }
        }
    }

    /// <summary>
    /// Temporarily removes Farm Type Manager's own object instances from
    /// <c>location.objects</c>. FTM stores its <c>BuriedItems</c> there; the vanilla
    /// serializer cannot serialize that mod type. The objects stay alive in memory and are
    /// put back right after the snapshot has been serialized.
    /// </summary>
    public static FtmExtraction ExtractFtmObjects()
    {
        var extraction = new FtmExtraction();
        foreach (GameLocation location in EnumerateSerializedLocations())
        {
            if (location.objects == null)
            {
                continue;
            }

            List<KeyValuePair<Vector2, StardewValley.Object>> pairs;
            try
            {
                pairs = location.objects.Pairs.ToList();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("cannot enumerate objects of location '" + SafeLocationName(location) + "': " + ex.Message, ex);
            }

            foreach (var pair in pairs)
            {
                StardewValley.Object value = pair.Value;
                if (value == null || !IsFtmType(value))
                {
                    continue;
                }

                try
                {
                    location.objects.Remove(pair.Key);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("cannot extract Farm Type Manager object at " + pair.Key + " in '" + SafeLocationName(location) + "': " + ex.Message, ex);
                }

                if (location.objects.ContainsKey(pair.Key))
                {
                    throw new InvalidOperationException("Farm Type Manager object at " + pair.Key + " in '" + SafeLocationName(location) + "' is still present after removal");
                }

                extraction.Objects.Add(new ExtractedObject(location, pair.Key, value));
            }
        }

        return extraction;
    }

    /// <summary>Puts extracted objects back and verifies each one by reference. Retries per object.</summary>
    public static bool RestoreFtmObjects(FtmExtraction extraction, out string error)
    {
        error = string.Empty;
        int failed = 0;
        foreach (ExtractedObject item in extraction.Objects)
        {
            bool restored = false;
            string? lastError = null;
            for (int attempt = 0; attempt < 3 && !restored; attempt++)
            {
                try
                {
                    item.Location.objects[item.Tile] = item.Value;
                    restored = item.Location.objects.TryGetValue(item.Tile, out StardewValley.Object? present) && ReferenceEquals(present, item.Value);
                    if (!restored)
                    {
                        lastError = "object not found at its tile after restoring";
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            if (!restored)
            {
                failed++;
                ModLog.Error("Could not restore extracted Farm Type Manager object at " + item.Tile + " in '" + SafeLocationName(item.Location) + "': " + lastError);
            }
        }

        if (failed > 0)
        {
            error = failed + " of " + extraction.Objects.Count + " extracted Farm Type Manager object(s) could not be restored";
            return false;
        }

        return true;
    }
}
