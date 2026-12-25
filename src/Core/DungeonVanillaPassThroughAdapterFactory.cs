using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley.Objects;

namespace QuickSave.Core;

/// <summary>
/// Registers only exact vanilla Furniture runtime types for read-only pass-through.
/// These entities are accepted only when their complete captured payload matches the
/// factory-created instance; this does not restore furniture movement or payload deltas.
/// </summary>
internal static class DungeonVanillaPassThroughAdapterFactory
{
    public static IReadOnlyList<IDungeonEntityRestoreAdapter> Create(
        IEnumerable<DungeonEntityDto> entities)
    {
        if (entities == null) throw new ArgumentNullException(nameof(entities));

        var adapters = new List<IDungeonEntityRestoreAdapter>();
        var registered = new HashSet<string>(StringComparer.Ordinal);
        foreach (IGrouping<string, DungeonEntityDto> group in entities
            .Where(entity => entity != null
                && string.Equals(entity.Collection, "furniture", StringComparison.Ordinal))
            .GroupBy(entity => entity.TypeId, StringComparer.Ordinal))
        {
            Type? runtimeType = Type.GetType(group.Key, throwOnError: false, ignoreCase: false);
            if (runtimeType == null
                || !typeof(Furniture).IsAssignableFrom(runtimeType)
                || runtimeType.Assembly != typeof(Furniture).Assembly)
                continue;

            string registrationKey = "furniture|" + group.Key;
            if (registered.Add(registrationKey))
                adapters.Add(new DungeonExactPassThroughEntityAdapter("furniture", runtimeType));
        }

        return adapters;
    }
}
