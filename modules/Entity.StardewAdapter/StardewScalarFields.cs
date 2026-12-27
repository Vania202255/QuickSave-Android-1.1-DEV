using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewValley;

namespace QuickSave.Entity.StardewAdapter;

/// <summary>A typed scalar at a reviewed position in the pinned NetFields schema.</summary>
public sealed record NetScalarState(int Index, string Kind, JsonElement Value);

/// <summary>
/// Supports only explicitly named vanilla scalar fields. The enclosing codec pins
/// the graph and callback schema. Unknown fields remain subject to full-state
/// verification. References, collections, events and enum wrappers are never
/// deserialized by this class.
/// </summary>
internal static class StardewScalarFields
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static readonly Assembly Game = typeof(StardewValley.Object).Assembly;
    private sealed record Slot(int Index, string Kind, object Node, FieldInfo Value);
    private sealed record VectorState(float X, float Y);
    private sealed record RectangleState(int X, int Y, int Width, int Height);

    private static FieldInfo? Find(Type type, string name)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            FieldInfo? field = t.GetField(name, Flags);
            if (field is not null) return field;
        }
        return null;
    }

    private static (string Kind, Type ValueType)? Kind(Type t)
    {
        if (t.Assembly != Game) return null;
        if (t.IsGenericType && t.GetGenericTypeDefinition().FullName is "Netcode.NetEnum`1" or "Netcode.NetNullableEnum`1")
        {
            Type e = t.GetGenericArguments()[0];
            if (!e.IsEnum || Enum.GetUnderlyingType(e) != typeof(int)
                || e.Assembly != Game && e.Assembly.GetName().Name != "StardewValley.GameData")
                return null;
            return (t.GetGenericTypeDefinition().FullName == "Netcode.NetEnum`1" ? "enum" : "nullable-enum", typeof(int));
        }
        return t.FullName switch
        {
            "Netcode.NetBool" => ("bool", typeof(bool)),
            "Netcode.NetInt" or "Netcode.NetIntDelta" => ("int", typeof(int)),
            "Netcode.NetLong" => ("long", typeof(long)),
            "Netcode.NetFloat" => ("float", typeof(float)),
            "Netcode.NetDouble" => ("double", typeof(double)),
            "Netcode.NetString" => ("string", typeof(string)),
            "Netcode.NetVector2" => ("vector2", typeof(Vector2)),
            "Netcode.NetRectangle" => ("rectangle", typeof(Rectangle)),
            _ => null
        };
    }

    private static List<Slot> Slots(object owner)
    {
        Type t = owner.GetType();
        if (t != typeof(StardewValley.Object) && t != typeof(NPC)
            && t != typeof(StardewValley.Monsters.Monster))
            throw new InvalidDataException("Unregistered scalar owner.");
        object root = t.GetProperty("NetFields", BindingFlags.Public | BindingFlags.Instance)?.GetValue(owner)
            ?? throw new InvalidDataException("Missing NetFields.");
        object? held = t == typeof(StardewValley.Object) ? StardewRawFields.HeldSlot((StardewValley.Object)owner) : null;
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var slots = new List<Slot>();
        int index = 0;
        Visit(root, 0);
        return slots;

        void Visit(object node, int depth)
        {
            Type type = node.GetType();
            if (depth > 64 || index >= 10_000 || type.Assembly != Game || !seen.Add(node))
                throw new InvalidDataException("Invalid scalar graph.");
            int position = index++;
            if (ReferenceEquals(node, held) || StardewModData.IsNode(node)) return;
            if (Kind(type) is { } kind)
            {
                FieldInfo value = Find(type, "value") ?? throw new InvalidDataException("Missing scalar storage.");
                bool enumKind = kind.Kind is "enum" or "nullable-enum";
                Type storage = Nullable.GetUnderlyingType(value.FieldType) ?? value.FieldType;
                if (value.FieldType != kind.ValueType && !(enumKind && (storage == typeof(int)
                    || storage.IsEnum && Enum.GetUnderlyingType(storage) == typeof(int))))
                    throw new InvalidDataException("Scalar storage type mismatch.");
                slots.Add(new Slot(position, kind.Kind, node, value));
            }
            MethodInfo? each = null;
            for (Type? c = type; c is not null && each is null; c = c.BaseType)
                each = c.GetMethod("ForEachChild", Flags);
            if (each is null) return;
            var children = new List<object>();
            Action<object> add = child => children.Add(child ?? throw new InvalidDataException("Null scalar child."));
            if (each.GetParameters().Length != 1 || !each.GetParameters()[0].ParameterType.IsInstanceOfType(add))
                throw new InvalidDataException("Unsupported scalar traversal.");
            each.Invoke(node, new object[] { add });
            foreach (object child in children) Visit(child, depth + 1);
        }
    }

    internal static List<NetScalarState> Read(object owner) => Slots(owner).Select(slot =>
    {
        object? value = slot.Value.GetValue(slot.Node);
        JsonElement json = value switch
        {
            Vector2 v => JsonSerializer.SerializeToElement(new VectorState(v.X, v.Y)),
            Rectangle r => JsonSerializer.SerializeToElement(new RectangleState(r.X, r.Y, r.Width, r.Height)),
            Enum e => JsonSerializer.SerializeToElement(Convert.ToInt32(e)),
            _ => JsonSerializer.SerializeToElement(value, slot.Value.FieldType)
        };
        var state = new NetScalarState(slot.Index, slot.Kind, json);
        _ = Decode(state);
        return state;
    }).ToList();

    internal static void Validate(IReadOnlyList<NetScalarState>? states)
    {
        if (states is null || states.Count == 0 || states.Count > 512)
            throw new InvalidDataException("Missing or excessive scalar fields.");
        int previous = -1;
        foreach (NetScalarState state in states)
        {
            if (state is null || state.Index <= previous || state.Index >= 10_000)
                throw new InvalidDataException("Duplicate or unordered scalar field.");
            _ = Decode(state);
            previous = state.Index;
        }
    }

    // The caller passes a newly constructed detached entity only.
    internal static void Apply(object detached, IReadOnlyList<NetScalarState> states)
    {
        Validate(states);
        List<Slot> slots = Slots(detached);
        if (slots.Count != states.Count) throw new InvalidDataException("Scalar coverage differs.");
        var values = new object?[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Index != states[i].Index || slots[i].Kind != states[i].Kind)
                throw new InvalidDataException("Scalar schema differs.");
            object? value = Decode(states[i]);
            Type storage = Nullable.GetUnderlyingType(slots[i].Value.FieldType) ?? slots[i].Value.FieldType;
            values[i] = value is int n && storage.IsEnum ? Enum.ToObject(storage, n) : value;
        }
        for (int i = 0; i < slots.Count; i++)
        {
            Slot slot = slots[i];
            if (Equals(slot.Value.GetValue(slot.Node), values[i])) continue;
            foreach (string name in new[] { "value", "previousValue", "targetValue" })
            {
                FieldInfo field = Find(slot.Node.GetType(), name)
                    ?? throw new InvalidDataException("Missing scalar storage.");
                if (field.FieldType != slot.Value.FieldType) throw new InvalidDataException("Scalar storage changed.");
                field.SetValue(slot.Node, values[i]);
            }
        }
    }

    internal static object? Decode(NetScalarState state)
    {
        JsonElement v = state.Value;
        try
        {
            switch (state.Kind)
            {
                case "bool": return v.GetBoolean();
                case "int": return v.GetInt32();
                case "long": return v.GetInt64();
                case "float":
                    float f = v.GetSingle();
                    if (!float.IsFinite(f)) throw new InvalidDataException("Nonfinite scalar.");
                    return f;
                case "double":
                    double d = v.GetDouble();
                    if (!double.IsFinite(d)) throw new InvalidDataException("Nonfinite scalar.");
                    return d;
                case "string":
                    if (v.ValueKind == JsonValueKind.Null) return null;
                    string? text = v.GetString();
                    if (text is null || text.Length > 4096) throw new InvalidDataException("Invalid scalar string.");
                    return text;
                case "vector2":
                    CheckProperties(v, "X", "Y");
                    float x = v.GetProperty("X").GetSingle(), y = v.GetProperty("Y").GetSingle();
                    if (!float.IsFinite(x) || !float.IsFinite(y)) throw new InvalidDataException("Nonfinite vector.");
                    return new Vector2(x, y);
                case "point":
                    CheckProperties(v, "X", "Y");
                    return new Point(v.GetProperty("X").GetInt32(), v.GetProperty("Y").GetInt32());
                case "color": return v.GetUInt32();
                case "enum": return v.GetInt32();
                case "nullable-enum": return v.ValueKind == JsonValueKind.Null ? null : v.GetInt32();
                case "uint": return v.GetUInt32();
                case "short": return v.GetInt16();
                case "byte": return v.GetByte();
                case "rectangle":
                    CheckProperties(v, "X", "Y", "Width", "Height");
                    return new Rectangle(v.GetProperty("X").GetInt32(), v.GetProperty("Y").GetInt32(),
                        v.GetProperty("Width").GetInt32(), v.GetProperty("Height").GetInt32());
                default: throw new InvalidDataException("Unknown scalar kind.");
            }
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
        {
            throw new InvalidDataException("Invalid scalar value.", error);
        }
    }

    private static void CheckProperties(JsonElement value, params string[] names)
    {
        if (value.ValueKind != JsonValueKind.Object
            || !value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
                .SequenceEqual(names.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            throw new InvalidDataException("Invalid scalar structure.");
    }
}
