using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Produces one deterministic coverage report for all entity types in a generated-floor
/// restore preflight. This is diagnostic only: it never authorizes an unsupported adapter.
/// </summary>
internal static class DungeonEntityCoverageReport
{
    public static IReadOnlyList<string> FindUnsupported(
        IEnumerable<DungeonEntityDto> entities,
        DungeonEntityAdapterRegistry registry)
    {
        if (entities == null) throw new ArgumentNullException(nameof(entities));
        if (registry == null) throw new ArgumentNullException(nameof(registry));

        return entities
            .Where(entity => entity != null && !registry.TryGet(entity, out _))
            .GroupBy(entity => new { entity.Collection, entity.TypeId })
            .OrderBy(group => group.Key.Collection, StringComparer.Ordinal)
            .ThenBy(group => group.Key.TypeId, StringComparer.Ordinal)
            .Select(group => group.Key.Collection + " | " + group.Key.TypeId + " | count="
                + group.Count().ToString(CultureInfo.InvariantCulture))
            .ToArray();
    }

    public static string Format(IReadOnlyList<string> unsupported)
    {
        if (unsupported == null) throw new ArgumentNullException(nameof(unsupported));
        if (unsupported.Count == 0) return "all entity types have registered adapters";
        return string.Join("; ", unsupported);
    }
}
