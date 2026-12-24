using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Immutable snapshot of a mutable collection used as temporary factory scratch state.
/// Restore replaces the target contents without retaining aliases to the original list.
/// </summary>
internal sealed class DungeonCollectionSnapshot<T>
{
    private readonly T[] values;

    private DungeonCollectionSnapshot(IEnumerable<T> source)
    {
        values = source.ToArray();
    }

    public static DungeonCollectionSnapshot<T> Capture(IEnumerable<T> source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        return new DungeonCollectionSnapshot<T>(source);
    }

    public void Restore(ICollection<T> target)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        target.Clear();
        for (int i = 0; i < values.Length; i++)
            target.Add(values[i]);
    }
}
