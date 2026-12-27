using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StardewValley;

namespace QuickSave.Core;

internal static class DungeonLocationLookupCache
{
    public static Dictionary<string, TValue> Capture<TValue>(Dictionary<string, TValue> lookup)
        where TValue : class
    {
        if (lookup == null)
            throw new ArgumentNullException(nameof(lookup));
        return new Dictionary<string, TValue>(lookup, lookup.Comparer);
    }

    public static void Restore<TValue>(Dictionary<string, TValue> lookup, Dictionary<string, TValue> snapshot)
        where TValue : class
    {
        if (lookup == null)
            throw new ArgumentNullException(nameof(lookup));
        if (snapshot == null)
            throw new ArgumentNullException(nameof(snapshot));
        if (!lookup.Comparer.Equals(snapshot.Comparer))
            throw new InvalidOperationException("Location lookup comparer changed during factory transaction.");

        lookup.Clear();
        foreach (KeyValuePair<string, TValue> entry in snapshot)
            lookup.Add(entry.Key, entry.Value);
    }

    public static int RemoveTargetEntries<TValue>(
        Dictionary<string, TValue> lookup,
        string targetFloorName,
        IEnumerable<TValue> targetInstances)
        where TValue : class
    {
        if (lookup == null)
            throw new ArgumentNullException(nameof(lookup));
        if (string.IsNullOrWhiteSpace(targetFloorName))
            throw new ArgumentException("A target floor name is required.", nameof(targetFloorName));

        var instances = new HashSet<TValue>(
            targetInstances ?? Enumerable.Empty<TValue>(),
            ReferenceEqualityComparer.Instance);
        string[] keys = lookup
            .Where(entry => instances.Contains(entry.Value)
                || string.Equals(entry.Key, targetFloorName, StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Key)
            .ToArray();

        foreach (string key in keys)
            lookup.Remove(key);
        return keys.Length;
    }

    public static Dictionary<string, GameLocation> CaptureRuntime(Type game1Type)
    {
        return Capture(GetRuntimeLookup(game1Type));
    }

    public static void RegisterRuntime(Type game1Type, string name, GameLocation location)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A location lookup key is required.", nameof(name));
        if (location == null)
            throw new ArgumentNullException(nameof(location));

        Dictionary<string, GameLocation> lookup = GetRuntimeLookup(game1Type);
        if (lookup.TryGetValue(name, out GameLocation? existing))
        {
            if (ReferenceEquals(existing, location))
                return;
            throw new InvalidOperationException("A different runtime location is already registered under " + name);
        }
        lookup.Add(name, location);
    }

    public static void RestoreRuntime(Type game1Type, Dictionary<string, GameLocation> snapshot)
    {
        Restore(GetRuntimeLookup(game1Type), snapshot);
    }

    public static int RemoveRuntimeTargetEntries(
        Type game1Type,
        string targetFloorName,
        IEnumerable<GameLocation> targetInstances)
    {
        return RemoveTargetEntries(GetRuntimeLookup(game1Type), targetFloorName, targetInstances);
    }

    private static Dictionary<string, GameLocation> GetRuntimeLookup(Type game1Type)
    {
        if (game1Type == null)
            throw new ArgumentNullException(nameof(game1Type));
        FieldInfo field = game1Type.GetField("_locationLookup",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(game1Type.FullName, "_locationLookup");
        if (field.FieldType != typeof(Dictionary<string, GameLocation>))
            throw new InvalidOperationException("Game1._locationLookup has an unsupported runtime type: "
                + field.FieldType.FullName);
        return field.GetValue(null) as Dictionary<string, GameLocation>
            ?? throw new InvalidOperationException("Game1._locationLookup is null or unavailable.");
    }
}
