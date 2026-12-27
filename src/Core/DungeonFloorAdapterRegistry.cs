using System;
using System.Collections.Generic;
using System.IO;

namespace QuickSave.Core;

/// <summary>
/// A floor adapter creates one exact runtime floor type from a validated saved-floor DTO.
/// Adapters must not generate unrelated floors or mutate Game1.random.
/// </summary>
internal interface IDungeonFloorAdapter<TLocation> where TLocation : class
{
    string Kind { get; }
    TLocation Create(DungeonFloorDto floor);
}

/// <summary>
/// Exact kind-to-factory dispatch. Ambiguous or unknown floor kinds fail closed.
/// </summary>
internal sealed class DungeonFloorAdapterRegistry<TLocation> where TLocation : class
{
    private readonly Dictionary<string, IDungeonFloorAdapter<TLocation>> adapters;

    public DungeonFloorAdapterRegistry(IEnumerable<IDungeonFloorAdapter<TLocation>> adapters)
    {
        if (adapters == null)
            throw new ArgumentNullException(nameof(adapters));

        this.adapters = new Dictionary<string, IDungeonFloorAdapter<TLocation>>(StringComparer.Ordinal);
        foreach (IDungeonFloorAdapter<TLocation> adapter in adapters)
        {
            if (adapter == null)
                throw new ArgumentException("A dungeon floor adapter cannot be null.", nameof(adapters));
            if (string.IsNullOrWhiteSpace(adapter.Kind))
                throw new ArgumentException("A dungeon floor adapter must declare a kind.", nameof(adapters));
            if (!this.adapters.TryAdd(adapter.Kind, adapter))
                throw new InvalidOperationException("Duplicate dungeon floor adapter kind: " + adapter.Kind);
        }
    }

    public TLocation Create(DungeonFloorDto floor)
    {
        if (floor == null)
            throw new ArgumentNullException(nameof(floor));
        if (string.IsNullOrWhiteSpace(floor.Kind))
            throw new InvalidDataException("A dungeon floor DTO has no kind.");

        if (!this.adapters.TryGetValue(floor.Kind, out IDungeonFloorAdapter<TLocation>? adapter))
            throw new NotSupportedException("No safe direct factory is registered for dungeon floor kind: " + floor.Kind);

        TLocation location = adapter.Create(floor);
        if (location == null)
            throw new InvalidOperationException("Dungeon floor adapter returned null for kind: " + floor.Kind);
        return location;
    }
}
