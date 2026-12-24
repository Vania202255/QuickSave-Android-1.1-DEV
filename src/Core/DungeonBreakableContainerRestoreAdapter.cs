using System;
using System.Reflection;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for exact BreakableContainer instances. It restores only remaining health.
/// </summary>
internal sealed class DungeonBreakableContainerRestoreAdapter : IDungeonEntityRestoreAdapter
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public string Collection => "objects";
    public string RuntimeTypeId => typeof(StardewValley.Objects.BreakableContainer).AssemblyQualifiedName
        ?? throw new InvalidOperationException("BreakableContainer has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        _ = RequireExactContainer(existing, saved);
        _ = DungeonBreakableContainerPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(existing), saved.Key);
        _ = ReadHealthField(existing);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Objects.BreakableContainer))
            throw new NotSupportedException("BreakableContainer adapter received a derived runtime type.");
        return ReadHealthValue(existing);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        _ = RequireExactContainer(existing, saved);
        DungeonBreakableContainerMutableValues values = DungeonBreakableContainerPayloadDelta.Preflight(
            saved.Payload, DungeonStateCapture.CaptureEntityPayloadJson(existing), saved.Key);
        WriteHealthValue(existing, values.Health);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.Objects.BreakableContainer))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Objects.BreakableContainer))
            throw new NotSupportedException("BreakableContainer adapter received a derived runtime type during rollback.");
        if (snapshot is not int health || health <= 0)
            throw new ArgumentException("Invalid BreakableContainer rollback snapshot.", nameof(snapshot));
        WriteHealthValue(existing, health);
    }

    private StardewValley.Objects.BreakableContainer RequireExactContainer(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.Objects.BreakableContainer)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("BreakableContainer adapter identity or payload format mismatch.");
        return (StardewValley.Objects.BreakableContainer)existing;
    }

    private static object ReadHealthField(object existing)
    {
        object? field = DungeonReflection.ReadMember(existing, "health");
        if (field == null || field.GetType().GetProperty("Value", InstanceMembers)?.PropertyType != typeof(int))
            throw new NotSupportedException("BreakableContainer health NetField is unavailable or has an unexpected type.");
        return field;
    }

    private static int ReadHealthValue(object existing)
    {
        object field = ReadHealthField(existing);
        object? value = DungeonReflection.ReadMember(field, "Value");
        if (value is not int health || health <= 0)
            throw new InvalidOperationException("BreakableContainer health is outside the supported range.");
        return health;
    }

    private static void WriteHealthValue(object existing, int value)
    {
        object field = ReadHealthField(existing);
        PropertyInfo property = field.GetType().GetProperty("Value", InstanceMembers)
            ?? throw new NotSupportedException("BreakableContainer health NetField has no Value property.");
        MethodInfo? setter = property.GetSetMethod(nonPublic: true);
        if (setter == null)
            throw new NotSupportedException("BreakableContainer health NetField Value is not writable.");
        property.SetValue(field, value);
    }
}
