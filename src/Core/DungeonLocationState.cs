using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Read-only integrity manifest for generated mine and volcano locations.
/// It observes objects, terrain, clumps, large features, characters, furniture and
/// debris without invoking gameplay actions. Vanilla XML remains authoritative; this
/// manifest is diagnostic evidence, not a restoration mechanism.
/// </summary>
internal sealed class DungeonLocationState
{
    private static readonly string[] Collections =
    {
        "objects", "terrainFeatures", "resourceClumps", "largeTerrainFeatures", "characters", "furniture", "debris", "doors", "interiorDoors", "warps", "dwarfGates"
    };

    public string LocationName { get; private set; } = string.Empty;
    public string RuntimeType { get; private set; } = string.Empty;
    public string MapPath { get; private set; } = string.Empty;
    public string Level { get; private set; } = string.Empty;
    public Dictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>(StringComparer.Ordinal);
    public string Digest { get; private set; } = string.Empty;

    public string ToAuditRecord()
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(this.LocationName)) + ":" + this.Digest;
    }

    public static bool VerifyAuditRecords(IReadOnlyList<string> expectedRecords, IReadOnlyList<DungeonLocationState> actual, out string error)
    {
        error = string.Empty;
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string record in expectedRecords)
        {
            int separator = record.IndexOf(':');
            if (separator <= 0 || separator == record.Length - 1)
            {
                error = "dungeon audit record is malformed";
                return false;
            }
            string name;
            try { name = Encoding.UTF8.GetString(Convert.FromBase64String(record.Substring(0, separator))); }
            catch { error = "dungeon audit location name is malformed"; return false; }
            string digest = record.Substring(separator + 1);
            if (string.IsNullOrWhiteSpace(name) || digest.Length != 64 || !digest.All(Uri.IsHexDigit) || expected.ContainsKey(name))
            {
                error = "dungeon audit record has an invalid name, digest, or duplicate";
                return false;
            }
            expected.Add(name, digest);
        }

        var actualByName = actual.ToDictionary(state => state.LocationName, StringComparer.Ordinal);
        if (expected.Count != actualByName.Count)
        {
            error = "dungeon audit location count mismatch: expected=" + expected.Count + ", actual=" + actualByName.Count;
            return false;
        }
        foreach (var pair in expected)
        {
            if (!actualByName.TryGetValue(pair.Key, out DungeonLocationState? state))
            {
                error = "dungeon audit location missing after load: " + pair.Key;
                return false;
            }
            if (!string.Equals(pair.Value, state.Digest, StringComparison.OrdinalIgnoreCase))
            {
                error = "dungeon audit fingerprint mismatch at " + pair.Key + " (before=" + pair.Value + ", after=" + state.Digest + ")";
                return false;
            }
        }
        return true;
    }

    public static List<DungeonLocationState> Capture(IEnumerable<GameLocation> locations)
    {
        var result = new List<DungeonLocationState>();
        foreach (GameLocation location in locations)
        {
            if (location is not MineShaft && location is not VolcanoDungeon)
                continue;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var tokens = new List<string>();
            foreach (string collectionName in Collections)
            {
                object? collection = ReadMember(location, collectionName);
                if (collection == null && collectionName == "dwarfGates" && location is not VolcanoDungeon)
                    continue;
                if (collection == null)
                    throw new InvalidOperationException("Dungeon state collection is unavailable: " + location.NameOrUniqueName + "." + collectionName);

                int count = 0;
                if (collection is IEnumerable enumerable)
                {
                    foreach (object? entry in enumerable)
                    {
                        if (entry == null)
                            throw new InvalidOperationException("Null entry in " + location.NameOrUniqueName + "." + collectionName);
                        object? entryValue = ReadMember(entry, "Value");
                        object target = entryValue ?? entry;
                        // FTM-managed entities are persisted by FTM's own _QuickSave sidecar.
                        // Exclude them from this independent dungeon fingerprint on both save and post-DayStarted audit.
                        if (SaveGraphInspector.IsFtmType(target))
                            continue;
                        count++;
                        tokens.Add(collectionName + "|" + DescribeEntry(entry));
                    }
                }
                else
                {
                    throw new InvalidOperationException("Dungeon state member is not enumerable: " + location.NameOrUniqueName + "." + collectionName);
                }
                counts[collectionName] = count;
            }

            object? mapPathValue = ReadMember(location, "mapPath");
            string mapPath = mapPathValue == null ? string.Empty : DescribeScalar(mapPathValue);
            string level = Convert.ToString(ReadMember(location, "mineLevel"), CultureInfo.InvariantCulture)
                ?? Convert.ToString(ReadMember(location, "level"), CultureInfo.InvariantCulture) ?? string.Empty;
            tokens.Sort(StringComparer.Ordinal);
            string canonical = location.NameOrUniqueName + "\n" + location.GetType().FullName + "\n" + mapPath + "\n" + level
                + "\n" + string.Join("\n", counts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value.ToString(CultureInfo.InvariantCulture)))
                + "\nlocation.modData=" + DescribeModData(ReadMember(location, "modData"))
                + "\n" + string.Join("\n", tokens);
            result.Add(new DungeonLocationState
            {
                LocationName = location.NameOrUniqueName,
                RuntimeType = location.GetType().FullName ?? location.GetType().Name,
                MapPath = mapPath,
                Level = level,
                Counts = counts,
                Digest = Hashing.Sha256Hex(canonical)
            });
        }

        return result.OrderBy(p => p.LocationName, StringComparer.Ordinal).ToList();
    }

    public static void Verify(IReadOnlyList<DungeonLocationState> expected, IReadOnlyList<DungeonLocationState> actual)
    {
        if (expected.Count != actual.Count)
            throw new InvalidOperationException("Dungeon round-trip location count mismatch: expected=" + expected.Count + ", actual=" + actual.Count);

        var actualByName = actual.ToDictionary(p => p.LocationName, StringComparer.Ordinal);
        foreach (DungeonLocationState before in expected)
        {
            if (!actualByName.TryGetValue(before.LocationName, out DungeonLocationState? after))
                throw new InvalidOperationException("Dungeon round-trip location missing: " + before.LocationName);
            if (!string.Equals(before.Digest, after.Digest, StringComparison.Ordinal))
            {
                string differences = string.Join(", ", before.Counts.Keys.OrderBy(k => k, StringComparer.Ordinal)
                    .Where(k => !after.Counts.TryGetValue(k, out int value) || value != before.Counts[k])
                    .Select(k => k + ":" + before.Counts[k].ToString(CultureInfo.InvariantCulture) + "->"
                        + (after.Counts.TryGetValue(k, out int value) ? value.ToString(CultureInfo.InvariantCulture) : "missing")));
                throw new InvalidOperationException("Dungeon round-trip state mismatch at " + before.LocationName
                    + " (" + before.RuntimeType + "); collection differences=[" + differences + "]; before=" + before.Digest + "; after=" + after.Digest);
            }
        }
    }

    private static string DescribeEntry(object entry)
    {
        Type type = entry.GetType();
        object? key = ReadMember(entry, "Key");
        object? value = ReadMember(entry, "Value");
        object target = value ?? entry;
        object? wrapped = ReadMember(target, "Value");
        if (wrapped != null) target = wrapped;
        string keyToken = key == null ? string.Empty : DescribeScalar(key);
        string[] members = { "QualifiedItemId", "Name", "name", "tileLocation", "Tile", "Position", "position", "Health", "health", "MaxHealth", "StunTime", "FacingDirection", "facingDirection", "Stack", "ParentSheetIndex", "ItemId", "ItemId", "isSpawnedObject", "MinutesUntilReady", "readyForHarvest", "growthStage", "daysUntilMature", "flipped", "showNextIndex" };
        var values = new List<string>();
        foreach (string member in members.Distinct(StringComparer.Ordinal))
        {
            object? memberValue = ReadMember(target, member);
            if (memberValue != null)
                values.Add(member + "=" + DescribeScalar(memberValue));
        }
        // Include mod-owned metadata because it can be the only durable state for custom entities.
        string entityModData = DescribeModData(ReadMember(target, "modData"));
        if (entityModData.Length > 0)
            values.Add("modData=" + entityModData);

        // Debris is excluded from vanilla GameLocation XML. Record its item identity,
        // stack, modData and visible position in the read-only audit; never mutate or collect it.
        object? item = ReadMember(target, "item");
        if (item == null) item = ReadMember(target, "Item");
        if (item != null)
        {
            string[] itemMembers = { "QualifiedItemId", "Name", "Stack", "ParentSheetIndex", "ItemId", "Quality", "Category" };
            foreach (string member in itemMembers)
            {
                object? itemValue = ReadMember(item, member);
                if (itemValue != null)
                    values.Add("item." + member + "=" + DescribeScalar(itemValue));
            }
            string itemModData = DescribeModData(ReadMember(item, "modData"));
            if (itemModData.Length > 0)
                values.Add("item.modData=" + itemModData);
        }
        return type.FullName + "|key=" + keyToken + "|" + string.Join("|", values);
    }

    private static string DescribeModData(object? dictionary)
    {
        if (dictionary is not IEnumerable entries || dictionary is string)
            return string.Empty;
        var pairs = new List<string>();
        foreach (object? entry in entries)
        {
            if (entry == null) continue;
            object? key = ReadMember(entry, "Key");
            object? value = ReadMember(entry, "Value");
            if (key == null) continue;
            pairs.Add(DescribeScalar(key) + "=" + (value == null ? "<null>" : DescribeScalar(value)));
        }
        pairs.Sort(StringComparer.Ordinal);
        return string.Join(";", pairs);
    }

    private static string DescribeScalar(object value)
    {
        object? unwrapped = ReadMember(value, "Value");
        if (unwrapped != null && !ReferenceEquals(unwrapped, value))
            value = unwrapped;
        Type type = value.GetType();
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum || type == typeof(decimal))
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        object? x = ReadMember(value, "X");
        object? y = ReadMember(value, "Y");
        if (x != null && y != null)
            return Convert.ToString(x, CultureInfo.InvariantCulture) + "," + Convert.ToString(y, CultureInfo.InvariantCulture);
        return type.FullName ?? type.Name;
    }

    private static object? ReadMember(object instance, string name)
    {
        Type type = instance.GetType();
        PropertyInfo? property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property != null && property.GetIndexParameters().Length == 0)
        {
            try { return property.GetValue(instance); }
            catch { }
        }
        FieldInfo? field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (field != null)
        {
            try { return field.GetValue(instance); }
            catch { }
        }
        return null;
    }
}
