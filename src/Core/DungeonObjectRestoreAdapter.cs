using System;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for the exact base StardewValley.Object type. It can restore only Stack
/// and Quality; identity, item data, modData, nested items and every other payload field
/// must already match the factory-created object exactly.
/// </summary>
internal sealed class DungeonObjectRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "objects";
    public string RuntimeTypeId => typeof(StardewValley.Object).AssemblyQualifiedName
        ?? throw new InvalidOperationException("StardewValley.Object has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.Object item = RequireExactObject(existing, saved);
        _ = DungeonObjectPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(item), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Object))
            throw new NotSupportedException("Base object adapter received a derived runtime type.");
        var item = (StardewValley.Object)existing;
        return new ObjectMutableSnapshot(item.Stack, item.Quality);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.Object item = RequireExactObject(existing, saved);
        DungeonObjectMutableValues values = DungeonObjectPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(item), saved.Key);
        item.Stack = values.Stack;
        item.Quality = values.Quality;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.Object))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Object))
            throw new NotSupportedException("Base object adapter received a derived runtime type during rollback.");
        if (snapshot is not ObjectMutableSnapshot state)
            throw new ArgumentException("Invalid base object rollback snapshot.", nameof(snapshot));
        var item = (StardewValley.Object)existing;
        item.Stack = state.Stack;
        item.Quality = state.Quality;
    }

    private StardewValley.Object RequireExactObject(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.Object)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Base object adapter identity or payload format mismatch.");
        return (StardewValley.Object)existing;
    }

    private sealed class ObjectMutableSnapshot
    {
        public ObjectMutableSnapshot(int stack, int quality)
        {
            Stack = stack;
            Quality = quality;
        }

        public int Stack { get; }
        public int Quality { get; }
    }
}
