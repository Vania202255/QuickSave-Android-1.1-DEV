using System;
using System.IO;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Debris entities are immutable once matched to factory output. Changed or newly saved
/// Debris is handled by the GUID-keyed NetCollection adapter, never by in-place mutation.
/// </summary>
internal sealed class DungeonDebrisRestoreAdapter : IDungeonEntityRestoreAdapter
{
    private sealed class RollbackState
    {
        public DungeonNetFieldsSnapshot NetFields { get; }
        public string ClrJson { get; }

        public RollbackState(DungeonNetFieldsSnapshot netFields, string clrJson)
        {
            NetFields = netFields;
            ClrJson = clrJson;
        }
    }

    public string Collection => "debris";
    public string RuntimeTypeId => typeof(Debris).AssemblyQualifiedName!;
    public bool AllowsPositionDelta => false;
    public bool AllowsListIndexPayloadDelta => false;

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        if (existing is not Debris debris || debris.GetType() != typeof(Debris))
            throw new NotSupportedException("Debris restore requires the exact vanilla Debris runtime type.");

        if (!DungeonEntityStableIdentity.TryParseDebris(saved.Key, out _, out _))
            throw new InvalidDataException("Matched Debris identity does not contain a canonical order and NetCollection GUID.");
        if (!string.Equals(saved.PayloadFormat, "json", StringComparison.Ordinal))
            throw new NotSupportedException("Matched Debris CLR payload format is not supported.");
        DungeonDebrisNetFieldsCodec.ValidateFor(debris, saved);
        if (!Matches(debris, saved))
            throw new NotSupportedException(
                "In-place Debris state changes are unsupported; restore Debris through its GUID-keyed collection.");
    }

    public object CaptureRollback(object existing)
    {
        if (existing is not Debris debris || debris.GetType() != typeof(Debris))
            throw new NotSupportedException("Debris rollback requires the exact vanilla Debris runtime type.");
        return CaptureState(debris);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        throw new NotSupportedException(
            "In-place Debris mutation is intentionally disabled; the Debris collection adapter owns additions.");
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        return existing is Debris debris && debris.GetType() == typeof(Debris) && Matches(debris, saved);
    }

    public void Rollback(object existing, object rollbackState)
    {
        if (existing is not Debris debris || debris.GetType() != typeof(Debris)
            || rollbackState is not RollbackState snapshot)
            throw new NotSupportedException("Debris rollback snapshot has an unsupported runtime shape.");

        RollbackState current = CaptureState(debris);
        if (!string.Equals(current.NetFields.Schema, snapshot.NetFields.Schema, StringComparison.Ordinal)
            || !string.Equals(current.NetFields.Payload, snapshot.NetFields.Payload, StringComparison.Ordinal)
            || !string.Equals(current.NetFields.Sha256, snapshot.NetFields.Sha256, StringComparison.Ordinal)
            || !string.Equals(current.ClrJson, snapshot.ClrJson, StringComparison.Ordinal))
            throw new InvalidOperationException("Debris changed during a transaction that must not mutate matched Debris.");
    }

    private static bool Matches(Debris debris, DungeonEntityDto saved)
    {
        DungeonNetFieldsSnapshot currentNetFields = DungeonDebrisNetFieldsCodec.Capture(debris);
        DungeonNetFieldsSnapshot savedNetFields = DungeonDebrisNetFieldsCodec.FromDto(saved);
        if (!string.Equals(currentNetFields.Schema, savedNetFields.Schema, StringComparison.Ordinal)
            || !string.Equals(currentNetFields.Payload, savedNetFields.Payload, StringComparison.Ordinal)
            || !string.Equals(currentNetFields.Sha256, savedNetFields.Sha256, StringComparison.Ordinal))
            return false;

        DungeonDebrisClrState currentClr = DungeonDebrisClrStateCodec.Capture(
            debris, typeof(Debris), typeof(Chunk), DungeonDebrisHoverReference.Capture);
        string currentJson = DungeonDebrisClrStateCodec.Serialize(currentClr);
        DungeonDebrisClrStateCodec.Deserialize(saved.Payload);
        return string.Equals(currentJson, saved.Payload, StringComparison.Ordinal);
    }

    private static RollbackState CaptureState(Debris debris)
    {
        DungeonNetFieldsSnapshot netFields = DungeonDebrisNetFieldsCodec.Capture(debris);
        DungeonDebrisClrState clr = DungeonDebrisClrStateCodec.Capture(
            debris, typeof(Debris), typeof(Chunk), DungeonDebrisHoverReference.Capture);
        return new RollbackState(netFields, DungeonDebrisClrStateCodec.Serialize(clr));
    }
}
