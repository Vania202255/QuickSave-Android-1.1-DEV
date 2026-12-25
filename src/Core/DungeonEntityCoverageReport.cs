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

        DungeonEntityDto[] validated = entities.ToArray();
        for (int i = 0; i < validated.Length; i++)
        {
            DungeonEntityDto entity = validated[i]
                ?? throw new InvalidOperationException("Dungeon entity coverage input contains a null entry.");
            if (string.IsNullOrWhiteSpace(entity.Collection) || string.IsNullOrWhiteSpace(entity.TypeId))
                throw new InvalidOperationException("Dungeon entity coverage input contains an incomplete collection/type identity.");
        }

        var unsupported = new List<(string Collection, string TypeId, string Reason)>();
        foreach (DungeonEntityDto entity in validated)
        {
            bool missingAdapter = !registry.TryGet(entity, out _);
            bool unverifiedCharacterIdentity = string.Equals(entity.Collection, "characters", StringComparison.Ordinal)
                && (DungeonEntityStableIdentity.IsListIndex(entity.Key)
                    || DungeonEntityStableIdentity.IsUnverifiedCharacterComposite(entity.Key));
            if (!missingAdapter && !unverifiedCharacterIdentity)
                continue;
            string reason = missingAdapter && unverifiedCharacterIdentity
                ? "adapter-missing+identity-unverified"
                : unverifiedCharacterIdentity ? "identity-unverified" : "adapter-missing";
            unsupported.Add((entity.Collection, entity.TypeId, reason));
        }

        return unsupported
            .GroupBy(item => new { item.Collection, item.TypeId, item.Reason })
            .OrderBy(group => group.Key.Collection, StringComparer.Ordinal)
            .ThenBy(group => group.Key.TypeId, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Reason, StringComparer.Ordinal)
            .Select(group => group.Key.Collection + " | " + group.Key.TypeId + " | reason="
                + group.Key.Reason + " | count=" + group.Count().ToString(CultureInfo.InvariantCulture))
            .ToArray();
    }


    public static string DescribeEntityTypes(IEnumerable<DungeonEntityDto> entities)
    {
        if (entities == null) throw new ArgumentNullException(nameof(entities));
        DungeonEntityDto[] validated = entities.ToArray();
        for (int i = 0; i < validated.Length; i++)
        {
            DungeonEntityDto entity = validated[i]
                ?? throw new InvalidOperationException("Dungeon entity inventory contains a null entry.");
            if (string.IsNullOrWhiteSpace(entity.Collection) || string.IsNullOrWhiteSpace(entity.TypeId))
                throw new InvalidOperationException("Dungeon entity inventory contains an incomplete collection/type identity.");
        }

        if (validated.Length == 0)
            return "none";

        return string.Join("; ", validated
            .GroupBy(entity => new { entity.Collection, entity.TypeId })
            .OrderBy(group => group.Key.Collection, StringComparer.Ordinal)
            .ThenBy(group => group.Key.TypeId, StringComparer.Ordinal)
            .Select(group => group.Key.Collection + " | " + group.Key.TypeId + " | count="
                + group.Count().ToString(CultureInfo.InvariantCulture)));
    }

    public static string Format(IReadOnlyList<string> unsupported)
    {
        if (unsupported == null) throw new ArgumentNullException(nameof(unsupported));
        if (unsupported.Count == 0) return "all entity types have registered adapters and stable identities";
        return string.Join("; ", unsupported);
    }
}
