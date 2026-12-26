using System.Reflection;
using StardewValley;
using StardewValley.Monsters;

namespace QuickSave.Entity.StardewAdapter;

public sealed record ModDataEntry(string Key, string Value);

/// <summary>Explicit string dictionary projection. Entries are ordered by ordinal key.</summary>
internal static class StardewModData
{
    internal static bool IsNode(object node) => node.GetType().Assembly == typeof(StardewValley.Object).Assembly
        && node.GetType().FullName == "StardewValley.Mods.ModDataDictionary";

    private static IDictionary<string, string> Dictionary(object owner)
    {
        Type type = owner.GetType();
        if (type != typeof(StardewValley.Object) && type != typeof(NPC) && type != typeof(Monster))
            throw new InvalidDataException("Unregistered mod-data owner.");
        object root = type.GetProperty("NetFields", BindingFlags.Public | BindingFlags.Instance)?.GetValue(owner)
            ?? throw new InvalidDataException("Missing NetFields.");
        MethodInfo each = root.GetType().GetMethod("ForEachChild", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidDataException("Missing NetFields traversal.");
        IDictionary<string, string>? result = null;
        Action<object> visit = node =>
        {
            if (!IsNode(node)) return;
            if (result is not null || node is not IDictionary<string, string> dictionary)
                throw new InvalidDataException("Unsupported mod-data dictionary.");
            result = dictionary;
        };
        if (!each.GetParameters()[0].ParameterType.IsInstanceOfType(visit))
            throw new InvalidDataException("Unsupported mod-data traversal.");
        each.Invoke(root, new object[] { visit });
        return result ?? throw new InvalidDataException("Missing mod-data dictionary.");
    }

    internal static List<ModDataEntry> Read(object owner) => ReadNode(Dictionary(owner));

    internal static List<ModDataEntry> ReadNode(IDictionary<string, string> dictionary)
    {
        var result = dictionary.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new ModDataEntry(p.Key, p.Value)).ToList();
        Validate(result);
        return result;
    }

    internal static void Validate(IReadOnlyList<ModDataEntry>? entries)
    {
        if (entries is null || entries.Count > 1024) throw new InvalidDataException("Invalid mod-data count.");
        string? previous = null;
        foreach (ModDataEntry entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Key) || entry.Key.Length > 512
                || entry.Key.Any(char.IsControl) || entry.Value is null || entry.Value.Length > 4096
                || previous is not null && StringComparer.Ordinal.Compare(previous, entry.Key) >= 0)
                throw new InvalidDataException("Invalid or duplicate mod-data entry.");
            previous = entry.Key;
        }
    }

    // Only called for a newly constructed detached owner.
    internal static void Apply(object detached, IReadOnlyList<ModDataEntry> entries)
    {
        Validate(entries);
        IDictionary<string, string> dictionary = Dictionary(detached);
        if (ReadNode(dictionary).SequenceEqual(entries)) return;
        if (dictionary.Count != 0) throw new InvalidDataException("Unexpected factory mod-data.");
        foreach (ModDataEntry entry in entries) dictionary.Add(entry.Key, entry.Value);
    }
}
