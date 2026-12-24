using System;

namespace QuickSave.Core;

/// <summary>Validates that a DwarfGate has no unprocessed network events.</summary>
internal static class DungeonDwarfGateEventSafety
{
    public static void Validate(
        int? openCounter, int? openCurrentCount, int incomingCount, int outgoingCount)
    {
        if (incomingCount < 0) throw new ArgumentOutOfRangeException(nameof(incomingCount));
        if (outgoingCount < 0) throw new ArgumentOutOfRangeException(nameof(outgoingCount));
        if (openCounter.HasValue != openCurrentCount.HasValue)
            throw new NotSupportedException("DwarfGate open event counters are incomplete.");
        if (openCounter.HasValue && openCounter.Value != openCurrentCount!.Value)
            throw new NotSupportedException("DwarfGate open event has pending work.");
        if (incomingCount != 0 || outgoingCount != 0)
            throw new NotSupportedException("DwarfGate press event has pending work.");
    }
}
