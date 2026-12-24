using System;
using System.Collections;

namespace QuickSave.Core;

/// <summary>
/// Exact-only DwarfGate pass-through. It refuses to run while either network event has
/// pending work; gate switches, open state, tile position and location reference must match.
/// </summary>
internal sealed class DungeonDwarfGatePassThroughAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "dwarfGates";
    public string RuntimeTypeId => typeof(StardewValley.Locations.DwarfGate).AssemblyQualifiedName
        ?? throw new InvalidOperationException("DwarfGate has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        RequireIdentity(existing, saved);
        EnsureLocationReference(existing);
        EnsureNoPendingEvents(existing);
        string current = DungeonStateCapture.CaptureEntityPayloadJson(existing);
        if (!string.Equals(current, saved.Payload, StringComparison.Ordinal))
            throw new NotSupportedException("DwarfGate state differs from the generated floor at " + saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Locations.DwarfGate))
            throw new NotSupportedException("DwarfGate runtime type mismatch.");
        EnsureLocationReference(existing);
        EnsureNoPendingEvents(existing);
        return DungeonStateCapture.CaptureEntityPayloadJson(existing);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Preflight(existing, saved);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.Locations.DwarfGate))
            return false;
        EnsureLocationReference(existing);
        EnsureNoPendingEvents(existing);
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Locations.DwarfGate))
            throw new NotSupportedException("DwarfGate runtime type mismatch during rollback.");
        if (snapshot is not string payload)
            throw new ArgumentException("Invalid DwarfGate rollback snapshot.", nameof(snapshot));
        EnsureLocationReference(existing);
        EnsureNoPendingEvents(existing);
        if (!string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            payload, StringComparison.Ordinal))
            throw new InvalidOperationException("DwarfGate changed during a pass-through transaction.");
    }

    private void RequireIdentity(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.Locations.DwarfGate)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("DwarfGate identity or payload format mismatch.");
    }

    private static void EnsureNoPendingEvents(object gate)
    {
        object? openEvent = ReadMember(gate, "openEvent")
            ?? throw new NotSupportedException("DwarfGate open event state is unavailable.");
        object? counterValue = ReadMember(openEvent, "Counter");
        object? currentCount = ReadMember(openEvent, "currentCount");
        if (counterValue is not int openCounter || currentCount is not int openCurrentCount)
            throw new NotSupportedException("DwarfGate open event counters are unavailable or have unexpected types.");

        object pressEvent = ReadMember(gate, "pressEvent")
            ?? throw new NotSupportedException("DwarfGate press event state is unavailable.");
        object? incoming = ReadMember(pressEvent, "incomingEvents");
        object? outgoing = ReadMember(pressEvent, "outgoingEvents");
        object? interpolationWait = ReadMember(pressEvent, "InterpolationWait");
        if (incoming == null || outgoing == null || interpolationWait is not bool waiting)
            throw new NotSupportedException("DwarfGate press event state is unavailable or has unexpected types.");
        if (waiting)
            throw new NotSupportedException("DwarfGate press event is waiting for interpolation.");

        DungeonDwarfGateEventSafety.Validate(openCounter, openCurrentCount, Count(incoming), Count(outgoing));
    }

    private static void EnsureLocationReference(object gate)
    {
        object? locationRef = ReadMember(gate, "locationRef");
        if (locationRef == null || ReadMember(locationRef, "LocationName") is not string
            || ReadMember(locationRef, "IsStructure") is not bool)
            throw new NotSupportedException("DwarfGate location reference is incomplete or has unexpected field types.");
    }

    private static int Count(object? value)
    {
        if (value == null) return 0;
        if (value is ICollection collection) return collection.Count;
        if (value is IEnumerable enumerable)
        {
            int count = 0;
            foreach (object? _ in enumerable) count++;
            return count;
        }
        throw new NotSupportedException("DwarfGate event queue is not enumerable.");
    }

    private static object? ReadMember(object? target, string name)
    {
        return DungeonReflection.UnwrapNetFieldValue(DungeonReflection.ReadMember(target, name));
    }
}
