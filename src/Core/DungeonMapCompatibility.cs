using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Fail-closed structural compatibility check for a saved generated floor and a
/// freshly-created runtime floor. This check is read-only and performs no mutation.
/// </summary>
internal sealed class DungeonMapCompatibilityResult
{
    public IReadOnlyList<string> Mismatches { get; }
    public bool IsCompatible => Mismatches.Count == 0;

    public DungeonMapCompatibilityResult(IEnumerable<string> mismatches)
    {
        Mismatches = mismatches?.ToArray() ?? throw new ArgumentNullException(nameof(mismatches));
    }
}

internal static class DungeonMapCompatibility
{
    public static DungeonMapCompatibilityResult CompareDocuments(DungeonStateDocument saved, DungeonStateDocument current)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (current == null) throw new ArgumentNullException(nameof(current));

        var mismatches = new List<string>();
        CompareValue("document.schemaVersion", saved.SchemaVersion, current.SchemaVersion, mismatches);
        CompareValue("document.gameVersion", saved.GameVersion, current.GameVersion, mismatches);
        CompareValue("document.saveUniqueId", saved.SaveUniqueId, current.SaveUniqueId, mismatches);

        if (saved.Floors == null || current.Floors == null)
        {
            mismatches.Add("document.floor collection missing");
            return new DungeonMapCompatibilityResult(mismatches);
        }

        var savedFloors = BuildIndex(saved.Floors, x => x.Name, "saved floors", mismatches);
        var currentFloors = BuildIndex(current.Floors, x => x.Name, "runtime floors", mismatches);
        foreach (string name in savedFloors.Keys.Except(currentFloors.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            mismatches.Add("floor[" + name + "] missing from runtime document");
        foreach (string name in currentFloors.Keys.Except(savedFloors.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            mismatches.Add("floor[" + name + "] is unexpected in runtime document");
        foreach (string name in savedFloors.Keys.Intersect(currentFloors.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            DungeonMapCompatibilityResult floorResult = Compare(savedFloors[name], currentFloors[name]);
            foreach (string mismatch in floorResult.Mismatches)
                mismatches.Add("floor[" + name + "]." + mismatch);
        }

        return new DungeonMapCompatibilityResult(mismatches);
    }

    public static DungeonMapCompatibilityResult Compare(DungeonFloorDto saved, DungeonFloorDto current)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (current == null) throw new ArgumentNullException(nameof(current));

        var mismatches = new List<string>();
        CompareValue("floor.name", saved.Name, current.Name, mismatches);
        CompareValue("floor.kind", saved.Kind, current.Kind, mismatches);
        CompareValue("floor.level", saved.Level, current.Level, mismatches);
        CompareValue("map.path", saved.MapPath, current.MapPath, mismatches);
        CompareValue("map.width", saved.MapWidth, current.MapWidth, mismatches);
        CompareValue("map.height", saved.MapHeight, current.MapHeight, mismatches);
        // Map-level xTile properties affect collision/actions too; compare both values and native CLR types.
        CompareDictionary("map.properties", saved.MapProperties, current.MapProperties, mismatches);
        CompareDictionary("map.propertyTypes", saved.MapPropertyTypes, current.MapPropertyTypes, mismatches);

        CompareById("layer", saved.Layers, current.Layers, x => x.Id, mismatches,
            (a, b, path) =>
            {
                CompareValue(path + ".width", a.Width, b.Width, mismatches);
                CompareValue(path + ".height", a.Height, b.Height, mismatches);
                CompareValue(path + ".tileWidth", a.TileWidth, b.TileWidth, mismatches);
                CompareValue(path + ".tileHeight", a.TileHeight, b.TileHeight, mismatches);
                CompareValue(path + ".visible", a.Visible, b.Visible, mismatches);
                CompareDictionary(path + ".properties", a.Properties, b.Properties, mismatches);
                CompareDictionary(path + ".propertyTypes", a.PropertyTypes, b.PropertyTypes, mismatches);
            });

        CompareById("tilesheet", saved.Tilesheets, current.Tilesheets, x => x.Id, mismatches,
            (a, b, path) =>
            {
                CompareValue(path + ".imageSource", a.ImageSource, b.ImageSource, mismatches);
                CompareValue(path + ".sheetWidth", a.SheetWidth, b.SheetWidth, mismatches);
                CompareValue(path + ".sheetHeight", a.SheetHeight, b.SheetHeight, mismatches);
                CompareValue(path + ".tileWidth", a.TileWidth, b.TileWidth, mismatches);
                CompareValue(path + ".tileHeight", a.TileHeight, b.TileHeight, mismatches);
                CompareValue(path + ".marginWidth", a.MarginWidth, b.MarginWidth, mismatches);
                CompareValue(path + ".marginHeight", a.MarginHeight, b.MarginHeight, mismatches);
                CompareValue(path + ".spacingWidth", a.SpacingWidth, b.SpacingWidth, mismatches);
                CompareValue(path + ".spacingHeight", a.SpacingHeight, b.SpacingHeight, mismatches);
                CompareDictionary(path + ".properties", a.Properties, b.Properties, mismatches);
                CompareDictionary(path + ".propertyTypes", a.PropertyTypes, b.PropertyTypes, mismatches);
                CompareNestedDictionary(path + ".tileIndexProperties", a.TileIndexProperties, b.TileIndexProperties, mismatches);
                CompareNestedDictionary(path + ".tileIndexPropertyTypes", a.TileIndexPropertyTypes, b.TileIndexPropertyTypes, mismatches);
            });

        return new DungeonMapCompatibilityResult(mismatches);
    }

    private static void CompareById<T>(
        string label, IList<T> saved, IList<T> current, Func<T, string> getId,
        List<string> mismatches, Action<T, T, string> compare)
    {
        if (saved == null || current == null)
        {
            mismatches.Add(label + ".collection missing");
            return;
        }

        var savedById = BuildIndex(saved, getId, label + ".saved", mismatches);
        var currentById = BuildIndex(current, getId, label + ".runtime", mismatches);

        foreach (string id in savedById.Keys.Except(currentById.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            mismatches.Add(label + "[" + id + "] missing from runtime map");
        foreach (string id in currentById.Keys.Except(savedById.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            mismatches.Add(label + "[" + id + "] is unexpected in runtime map");
        foreach (string id in savedById.Keys.Intersect(currentById.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            compare(savedById[id], currentById[id], label + "[" + id + "]");
    }

    private static Dictionary<string, T> BuildIndex<T>(IList<T> items, Func<T, string> getId, string path, List<string> mismatches)
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (T item in items)
        {
            if (item == null)
            {
                mismatches.Add(path + " contains a null entry");
                continue;
            }

            string id = getId(item);
            if (string.IsNullOrWhiteSpace(id))
            {
                mismatches.Add(path + " contains an empty identity");
                continue;
            }
            if (!result.TryAdd(id, item))
                mismatches.Add(path + " contains duplicate identity '" + id + "'");
        }
        return result;
    }

    private static void CompareDictionary<T>(string path, IDictionary<string, T> saved, IDictionary<string, T> current, List<string> mismatches)
    {
        if (saved == null || current == null)
        {
            mismatches.Add(path + " missing");
            return;
        }

        foreach (string key in saved.Keys.Union(current.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            bool hasSaved = saved.TryGetValue(key, out T? a);
            bool hasCurrent = current.TryGetValue(key, out T? b);
            if (!hasSaved || !hasCurrent || !EqualityComparer<T>.Default.Equals(a!, b!))
                mismatches.Add(path + "[" + key + "] differs");
        }
    }

    private static void CompareNestedDictionary<T>(
        string path, IDictionary<int, Dictionary<string, T>> saved,
        IDictionary<int, Dictionary<string, T>> current, List<string> mismatches)
    {
        if (saved == null || current == null)
        {
            mismatches.Add(path + " missing");
            return;
        }

        foreach (int index in saved.Keys.Union(current.Keys).OrderBy(x => x))
        {
            bool hasSaved = saved.TryGetValue(index, out Dictionary<string, T>? a);
            bool hasCurrent = current.TryGetValue(index, out Dictionary<string, T>? b);
            if (!hasSaved || !hasCurrent)
            {
                mismatches.Add(path + "[" + index + "] differs");
                continue;
            }
            CompareDictionary(path + "[" + index + "]", a!, b!, mismatches);
        }
    }

    private static void CompareValue<T>(string path, T saved, T current, List<string> mismatches)
    {
        if (!EqualityComparer<T>.Default.Equals(saved, current))
            mismatches.Add(path + " differs (saved='" + saved + "', runtime='" + current + "')");
    }
}
