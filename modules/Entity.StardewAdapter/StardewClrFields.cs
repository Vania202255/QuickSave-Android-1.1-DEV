using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;

namespace QuickSave.Entity.StardewAdapter;

/// <summary>Version-pinned scalar storage outside NetFields.</summary>
internal static class StardewClrFields
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private sealed record Slot(int Index, string Kind, FieldInfo Field);
    private sealed record Pair(int X, int Y);
    private sealed record Rect(int X, int Y, int Width, int Height);

    private static string? Kind(Type t)
    {
        if (t == typeof(bool)) return "bool";
        if (t == typeof(int)) return "int";
        if (t == typeof(long)) return "long";
        if (t == typeof(uint)) return "uint";
        if (t == typeof(short)) return "short";
        if (t == typeof(byte)) return "byte";
        if (t == typeof(float)) return "float";
        if (t == typeof(double)) return "double";
        if (t == typeof(string)) return "string";
        if (t == typeof(Vector2)) return "vector2";
        if (t == typeof(Point)) return "point";
        if (t == typeof(Rectangle)) return "rectangle";
        if (t == typeof(Color)) return "color";
        if (t.IsEnum && Enum.GetUnderlyingType(t) == typeof(int)
            && (t.Assembly == typeof(StardewValley.Object).Assembly
                || t.Assembly.GetName().Name == "StardewValley.GameData")) return "enum";
        return null;
    }

    private static List<Slot> Slots(Type type)
    {
        if (type != typeof(StardewValley.Object) && type != typeof(NPC) && type != typeof(Monster))
            throw new InvalidDataException("Unregistered CLR owner.");
        var slots = new List<Slot>();
        int index = 0;
        for (Type? t = type; t is not null && t != typeof(object); t = t.BaseType)
            foreach (FieldInfo field in t.GetFields(Flags).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                int position = index++;
                if (field.IsInitOnly || (field.DeclaringType == typeof(StardewValley.Object)
                    && field.Name == "_hasHeldObject")) continue;
                if (Kind(field.FieldType) is { } kind) slots.Add(new Slot(position, kind, field));
            }
        return slots;
    }

    internal static string Layout(Type type)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            foreach (Slot slot in Slots(type))
            {
                writer.Write(slot.Index);
                writer.Write(slot.Field.DeclaringType!.FullName!);
                writer.Write(slot.Field.Name);
                writer.Write(slot.Field.FieldType.FullName!);
                writer.Write(slot.Kind);
            }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static void CheckLayout(Type type)
    {
        string expected = type == typeof(StardewValley.Object) ? "f487208d9fce3b86e2cc7bac506372e1573047b5315045a3b9c5bf20df7b0c39"
            : type == typeof(NPC) ? "46750cfd1d3c390b95002c44fc9e97ce2cdb315b4f4425a5ea80d5afce522db3"
            : type == typeof(Monster) ? "4dda108e673d08df5cf6c08282aa025151cca8fe1f0c17e18ca3bd945576c071"
            : throw new InvalidDataException("Unregistered CLR layout.");
        if (Layout(type) != expected) throw new InvalidDataException("Unreviewed CLR layout.");
    }

    internal static List<NetScalarState> Read(object owner)
    {
        CheckLayout(owner.GetType());
        return Slots(owner.GetType()).Select(slot =>
        {
            object? value = slot.Field.GetValue(owner);
            JsonElement json = value switch
            {
                Vector2 v => JsonSerializer.SerializeToElement(new { v.X, v.Y }),
                Point p => JsonSerializer.SerializeToElement(new Pair(p.X, p.Y)),
                Rectangle r => JsonSerializer.SerializeToElement(new Rect(r.X, r.Y, r.Width, r.Height)),
                Color c => JsonSerializer.SerializeToElement(c.PackedValue),
                Enum e => JsonSerializer.SerializeToElement(Convert.ToInt32(e)),
                _ => JsonSerializer.SerializeToElement(value, slot.Field.FieldType)
            };
            var result = new NetScalarState(slot.Index, slot.Kind, json);
            _ = StardewScalarFields.Decode(result);
            return result;
        }).ToList();
    }

    // Only called on a newly constructed detached instance.
    internal static void Apply(object detached, IReadOnlyList<NetScalarState> states)
    {
        CheckLayout(detached.GetType());
        StardewScalarFields.Validate(states);
        List<Slot> slots = Slots(detached.GetType());
        if (slots.Count != states.Count) throw new InvalidDataException("CLR field coverage differs.");
        var values = new object?[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            Slot slot = slots[i];
            if (slot.Index != states[i].Index || slot.Kind != states[i].Kind)
                throw new InvalidDataException("CLR field schema differs.");
            object? value = StardewScalarFields.Decode(states[i]);
            values[i] = slot.Kind switch
            {
                "enum" => Enum.ToObject(slot.Field.FieldType, (int)value!),
                "color" => new Color((uint)value!),
                _ => value
            };
        }
        for (int i = 0; i < slots.Count; i++)
            if (!Equals(slots[i].Field.GetValue(detached), values[i]))
                slots[i].Field.SetValue(detached, values[i]);
    }
}
