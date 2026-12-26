using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;
using System.Reflection;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Entity.StardewProbe")]

namespace QuickSave.Entity.StardewAdapter;

/// <summary>
/// Version-specific storage access. Writes are used only on newly constructed,
/// detached instances. Game property setters can call Game1 or trigger callbacks.
/// The enclosing codec verifies the full audited state after each construction.
/// </summary>
internal static class StardewRawFields
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static FieldInfo Field(Type type, string name)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            FieldInfo? field = t.GetField(name, Flags);
            if (field is not null) return field;
        }
        throw new InvalidDataException("Missing reviewed field: " + type.FullName + "." + name);
    }

    private static object Slot(object owner, Type declaring, string name) =>
        Field(declaring, name).GetValue(owner)
        ?? throw new InvalidDataException("Missing reviewed network field: " + name);

    private static T Read<T>(object slot)
    {
        FieldInfo field = Field(slot.GetType(), "value");
        if (field.FieldType != typeof(T)) throw new InvalidDataException("Unexpected network field type.");
        return (T)field.GetValue(slot)!;
    }

    private static void Write<T>(object slot, T value)
    {
        foreach (string name in new[] { "value", "previousValue", "targetValue" })
        {
            FieldInfo field = Field(slot.GetType(), name);
            if (field.FieldType != typeof(T)) throw new InvalidDataException("Unexpected network field type.");
            field.SetValue(slot, value);
        }
    }

    private static object PositionSlot(Character actor)
    {
        object wrapper = Slot(actor, typeof(Character), "position");
        if (wrapper.GetType().FullName != "StardewValley.Network.NetPosition")
            throw new InvalidDataException("Unexpected position wrapper.");
        return Slot(wrapper, wrapper.GetType(), "Field");
    }

    internal static string? ItemId(StardewValley.Object o) => Read<string?>(Slot(o, typeof(Item), "itemId"));
    internal static int Stack(StardewValley.Object o) => Read<int>(Slot(o, typeof(Item), "stack"));
    internal static int Quality(StardewValley.Object o) => Read<int>(Slot(o, typeof(Item), "quality"));
    internal static Vector2 ObjectPosition(StardewValley.Object o) => Read<Vector2>(Slot(o, typeof(StardewValley.Object), "tileLocation"));
    internal static string? ActorName(NPC o) => Read<string?>(Slot(o, typeof(Character), "name"));
    internal static Vector2 ActorPosition(NPC o)
    {
        object slot = PositionSlot(o);
        Vector2 current = Read<Vector2>(slot);
        if (!Equals(Field(slot.GetType(), "previousValue").GetValue(slot), current)
            || !Equals(Field(slot.GetType(), "targetValue").GetValue(slot), current))
            throw new InvalidDataException("Interpolated actor position is unsupported.");
        return current;
    }
    internal static int Health(Monster o) => Read<int>(Slot(o, typeof(Monster), "health"));

    internal static void SetObject(StardewValley.Object o, string? id, int stack, int quality, Vector2 pos)
    {
        if (id is not null && id.Length > 512) throw new InvalidDataException("Invalid item ID.");
        if (ItemId(o) != id) Write(Slot(o, typeof(Item), "itemId"), id);
        if (Stack(o) != stack) Write(Slot(o, typeof(Item), "stack"), stack);
        if (Quality(o) != quality) Write(Slot(o, typeof(Item), "quality"), quality);
        if (ObjectPosition(o) != pos) Write(Slot(o, typeof(StardewValley.Object), "tileLocation"), pos);
    }
    internal static void SetActor(NPC o, string? name, Vector2 pos)
    {
        if (ActorName(o) != name) Write(Slot(o, typeof(Character), "name"), name);
        if (ActorPosition(o) != pos) Write(PositionSlot(o), pos);
    }
    internal static object HeldSlot(StardewValley.Object o) => Slot(o, typeof(StardewValley.Object), "heldObject");
    internal static StardewValley.Object? Held(StardewValley.Object o) => Read<StardewValley.Object?>(HeldSlot(o));
    internal static void CheckHeldFlag(StardewValley.Object o)
    {
        bool flag = (bool)(Field(typeof(StardewValley.Object), "_hasHeldObject").GetValue(o)
            ?? throw new InvalidDataException("Missing held-object flag."));
        if (flag != (Held(o) is not null)) throw new InvalidDataException("Inconsistent held-object state.");
    }
    internal static void SetHeld(StardewValley.Object o, StardewValley.Object? held)
    {
        object slot = HeldSlot(o);
        if (!ReferenceEquals(Held(o), held)) Write(slot, held);
        Field(typeof(StardewValley.Object), "_hasHeldObject").SetValue(o, held is not null);
    }

    internal static void SetHealth(Monster o, int health)
    {
        if (Health(o) != health) Write(Slot(o, typeof(Monster), "health"), health);
    }
}
