using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Disposes cached runtime resources without invoking gameplay cleanup callbacks.
/// The owner decides which resource is safe to dispose; the collection is always cleared.
/// </summary>
internal static class DungeonCacheDisposal
{
    public static void DisposeAndClear<T>(
        IEnumerable<T> items,
        Action<T> disposeResource,
        Action clearCollection,
        Action<Exception> reportError)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        if (disposeResource == null) throw new ArgumentNullException(nameof(disposeResource));
        if (clearCollection == null) throw new ArgumentNullException(nameof(clearCollection));
        if (reportError == null) throw new ArgumentNullException(nameof(reportError));

        T[] snapshot = items.ToArray();
        try
        {
            foreach (T item in snapshot)
            {
                try
                {
                    disposeResource(item);
                }
                catch (Exception ex)
                {
                    try { reportError(ex); }
                    catch { /* Diagnostics must not prevent cache invalidation. */ }
                }
            }
        }
        finally
        {
            clearCollection();
        }
    }
}
