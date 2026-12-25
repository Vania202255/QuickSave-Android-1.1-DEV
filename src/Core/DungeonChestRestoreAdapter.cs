using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;

namespace QuickSave.Core;

/// <summary>
/// Exact vanilla Chest adapter. Full NetFields are restored on a scratch Chest during
/// preflight; only a closed, unlocked, ordinary chest with no pending event is supported.
/// </summary>
internal sealed class DungeonChestRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "objects";
    public string RuntimeTypeId => typeof(Chest).AssemblyQualifiedName
        ?? throw new InvalidOperationException("StardewValley.Objects.Chest has no assembly-qualified identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        Chest chest = RequireExactChest(existing, saved);
        ValidateSafeChestState(chest);
        DungeonChestNetFieldsCodec.ValidateFor(chest, saved);

        var scratch = new Chest();
        DungeonChestNetFieldsSnapshot snapshot = DungeonChestNetFieldsCodec.FromDto(saved);
        DungeonChestNetFieldsCodec.Restore(scratch, snapshot);
        SetCurrentLidFrame(scratch, ReadSavedCurrentLidFrame(saved.Payload));
        ValidateSafeChestState(scratch);
        DungeonChestNetFieldsSnapshot restoredNetwork = DungeonChestNetFieldsCodec.Capture(scratch);
        if (!string.Equals(restoredNetwork.Schema, snapshot.Schema, StringComparison.Ordinal)
            || !string.Equals(restoredNetwork.Payload, snapshot.Payload, StringComparison.Ordinal)
            || !string.Equals(restoredNetwork.Sha256, snapshot.Sha256, StringComparison.Ordinal))
            throw new NotSupportedException("Chest NetFields payload failed scratch restore verification: " + saved.Key);

        string scratchPayload = DungeonStateCapture.CaptureEntityPayloadJson(scratch);
        if (!string.Equals(scratchPayload, saved.Payload, StringComparison.Ordinal))
            throw new NotSupportedException(
                "Chest snapshot contains mutable fields outside the reviewed NetFields/currentLidFrame contract: " + saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing is not Chest chest || chest.GetType() != typeof(Chest))
            throw new NotSupportedException("Chest adapter received a non-exact runtime type.");
        ValidateSafeChestState(chest);
        return new ChestMutableSnapshot(
            DungeonChestNetFieldsCodec.Capture(chest),
            ReadCurrentLidFrame(chest),
            DungeonStateCapture.CaptureEntityPayloadJson(chest));
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Chest chest = RequireExactChest(existing, saved);
        ValidateSafeChestState(chest);
        DungeonChestNetFieldsCodec.Restore(chest, DungeonChestNetFieldsCodec.FromDto(saved));
        SetCurrentLidFrame(chest, ReadSavedCurrentLidFrame(saved.Payload));
        ValidateSafeChestState(chest);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing is not Chest chest || chest.GetType() != typeof(Chest))
            return false;
        try
        {
            ValidateSafeChestState(chest);
            DungeonChestNetFieldsSnapshot actual = DungeonChestNetFieldsCodec.Capture(chest);
            return string.Equals(actual.Schema, saved.NetworkStateSchema, StringComparison.Ordinal)
                && string.Equals(actual.Payload, saved.NetworkStatePayload, StringComparison.Ordinal)
                && string.Equals(actual.Sha256, saved.NetworkStateSha256, StringComparison.Ordinal)
                && ReadCurrentLidFrame(chest) == ReadSavedCurrentLidFrame(saved.Payload)
                && string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(chest),
                    saved.Payload, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing is not Chest chest || chest.GetType() != typeof(Chest))
            throw new NotSupportedException("Chest adapter received a non-exact runtime type during rollback.");
        if (snapshot is not ChestMutableSnapshot state)
            throw new ArgumentException("Invalid Chest rollback snapshot.", nameof(snapshot));
        DungeonChestNetFieldsCodec.Restore(chest, state.Network);
        SetCurrentLidFrame(chest, state.CurrentLidFrame);
        ValidateSafeChestState(chest);
        DungeonChestNetFieldsSnapshot verified = DungeonChestNetFieldsCodec.Capture(chest);
        if (!string.Equals(verified.Schema, state.Network.Schema, StringComparison.Ordinal)
            || !string.Equals(verified.Payload, state.Network.Payload, StringComparison.Ordinal)
            || !string.Equals(verified.Sha256, state.Network.Sha256, StringComparison.Ordinal)
            || ReadCurrentLidFrame(chest) != state.CurrentLidFrame
            || !string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(chest),
                state.Payload, StringComparison.Ordinal))
            throw new InvalidOperationException("Chest rollback verification failed.");
    }

    internal static DungeonChestNetFieldsSnapshot CaptureForSave(Chest chest)
    {
        if (chest == null) throw new ArgumentNullException(nameof(chest));
        ValidateSafeChestState(chest);
        DungeonChestNetFieldsSnapshot snapshot = DungeonChestNetFieldsCodec.Capture(chest);

        // Prove that the captured state can be restored into a fresh vanilla Chest before
        // allowing the save generation to commit.
        var scratch = new Chest();
        DungeonChestNetFieldsCodec.Restore(scratch, snapshot);
        SetCurrentLidFrame(scratch, ReadCurrentLidFrame(chest));
        ValidateSafeChestState(scratch);
        DungeonChestNetFieldsSnapshot restored = DungeonChestNetFieldsCodec.Capture(scratch);
        if (!string.Equals(restored.Schema, snapshot.Schema, StringComparison.Ordinal)
            || !string.Equals(restored.Payload, snapshot.Payload, StringComparison.Ordinal)
            || !string.Equals(restored.Sha256, snapshot.Sha256, StringComparison.Ordinal))
            throw new NotSupportedException("Chest NetFields capture failed scratch restore verification.");
        if (!string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(scratch),
            DungeonStateCapture.CaptureEntityPayloadJson(chest), StringComparison.Ordinal))
            throw new NotSupportedException("Chest NetFields snapshot failed scratch round-trip verification.");

        return snapshot;
    }

    internal static void ValidateForRemoval(Chest chest)
    {
        if (chest == null) throw new ArgumentNullException(nameof(chest));
        ValidateSafeChestState(chest);
        _ = DungeonChestNetFieldsCodec.Capture(chest);
    }

    private Chest RequireExactChest(object existing, DungeonEntityDto saved)
    {
        if (existing is not Chest chest
            || existing.GetType() != typeof(Chest)
            || existing.GetType().Assembly != typeof(Chest).Assembly
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Chest adapter identity or payload format mismatch.");
        return chest;
    }

    private static void ValidateSafeChestState(Chest chest)
    {
        if (chest.GetType() != typeof(Chest) || chest.GetType().Assembly != typeof(Chest).Assembly)
            throw new NotSupportedException("Only the exact vanilla Chest runtime type is supported.");
        if (chest.SpecialChestType != Chest.SpecialChestTypes.None
            || chest.playerChest.Value || chest.fridge.Value || chest.giftbox.Value
            || chest.separateWalletItems.Any() || chest.dropContents.Value
            || chest.synchronized.Value)
            throw new NotSupportedException("Special, player-owned, synchronized, or wallet Chest variants are unsupported.");
        if (chest.GetMutex().IsLocked())
            throw new NotSupportedException("Locked Chest state cannot be safely restored.");
        if (HasPendingNetEvent(chest.openChestEvent)
            || HasPendingNetEvent(ReadMemberNormalized(chest.GetMutex(), "lockRequest")))
            throw new NotSupportedException("Chest has a pending open or mutex event.");
        if (chest.kickStartTile.Value != new Vector2(-1000f, -1000f)
            || chest.localKickStartTile.HasValue || chest.kickProgress != -1f)
            throw new NotSupportedException("Chest kick animation is active and cannot be restored transactionally.");
        if (chest.frameCounter.Value != -1)
            throw new NotSupportedException("Chest lid animation is active and cannot be restored transactionally.");

        int start = chest.startingLidFrame.Value;
        int count = chest.lidFrameCount.Value;
        int current = ReadCurrentLidFrame(chest);
        if (count <= 0 || current < start || current >= start + count)
            throw new InvalidDataException("Chest currentLidFrame is outside its configured frame range.");
    }

    private static bool HasPendingNetEvent(object? netEvent)
    {
        if (netEvent == null)
            throw new NotSupportedException("Chest NetEvent metadata is unavailable.");

        bool isNetEvent1 = false;
        for (Type? current = netEvent.GetType(); current != null; current = current.BaseType)
        {
            if (current.Name.StartsWith("AbstractNetEvent1", StringComparison.Ordinal))
            {
                isNetEvent1 = true;
                break;
            }
        }

        if (isNetEvent1)
        {
            object? outgoing = ReadMemberNormalized(netEvent, "outgoingEvents");
            object? incoming = ReadMemberNormalized(netEvent, "incomingEvents");
            if (outgoing == null || incoming == null)
                throw new NotSupportedException("Chest mutex event queue metadata is unavailable.");
            return GetCollectionCount(outgoing) > 0 || GetCollectionCount(incoming) > 0;
        }

        object? counter = ReadMemberNormalized(netEvent, "counter");
        object? counterValue = counter == null ? null : ReadMemberNormalized(counter, "value");
        if (counterValue == null && counter is IConvertible)
            counterValue = counter;
        FieldInfo? currentCountField = FindFieldNormalized(netEvent.GetType(), "currentCount");
        if (counterValue == null || currentCountField == null)
            throw new NotSupportedException("Chest NetEvent pending-state metadata is unavailable: counter="
                + (counter != null).ToString() + ", value=" + (counterValue != null).ToString()
                + ", currentCount=" + (currentCountField != null).ToString() + ".");

        long currentCount = Convert.ToInt64(currentCountField.GetValue(netEvent),
            System.Globalization.CultureInfo.InvariantCulture);
        long value = Convert.ToInt64(counterValue, System.Globalization.CultureInfo.InvariantCulture);
        return currentCount != value;
    }

    private static int GetCollectionCount(object collection)
    {
        if (collection is ICollection nonGeneric)
            return nonGeneric.Count;
        object? count = ReadMemberNormalized(collection, "Count");
        if (count != null)
            return Convert.ToInt32(count, System.Globalization.CultureInfo.InvariantCulture);
        if (collection is IEnumerable enumerable)
        {
            int result = 0;
            foreach (object? _ in enumerable)
                result++;
            return result;
        }
        throw new NotSupportedException("Chest NetEvent queue does not expose a verifiable count.");
    }

    private static object? ReadMemberNormalized(object target, string name)
    {
        string normalized = name.TrimStart('_');
        for (Type? current = target.GetType(); current != null; current = current.BaseType)
        {
            FieldInfo? field = current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(candidate => string.Equals(candidate.Name.TrimStart('_'), normalized,
                    StringComparison.OrdinalIgnoreCase));
            if (field != null)
                return field.GetValue(target);
            PropertyInfo? property = current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(candidate => string.Equals(candidate.Name.TrimStart('_'), normalized,
                    StringComparison.OrdinalIgnoreCase));
            if (property != null && property.GetIndexParameters().Length == 0)
                return property.GetValue(target);
        }
        return null;
    }

    private static FieldInfo? FindFieldNormalized(Type type, string name)
    {
        string normalized = name.TrimStart('_');
        for (Type? current = type; current != null; current = current.BaseType)
        {
            FieldInfo? field = current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(candidate => string.Equals(candidate.Name.TrimStart('_'), normalized,
                    StringComparison.OrdinalIgnoreCase));
            if (field != null)
                return field;
        }
        return null;
    }

    private static FieldInfo? FindField(Type type, string name)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            FieldInfo? field = current.GetField(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field != null)
                return field;
        }
        return null;
    }

    private static int ReadCurrentLidFrame(Chest chest)
    {
        FieldInfo field = FindField(typeof(Chest), "currentLidFrame")
            ?? throw new MissingFieldException(typeof(Chest).FullName, "currentLidFrame");
        return Convert.ToInt32(field.GetValue(chest), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void SetCurrentLidFrame(Chest chest, int value)
    {
        FieldInfo field = FindField(typeof(Chest), "currentLidFrame")
            ?? throw new MissingFieldException(typeof(Chest).FullName, "currentLidFrame");
        field.SetValue(chest, value);
    }

    private static int ReadSavedCurrentLidFrame(string payload)
    {
        using JsonDocument document = JsonDocument.Parse(payload);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("currentLidFrame", out JsonElement value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out int result))
            throw new InvalidDataException("Chest payload is missing a valid currentLidFrame.");
        return result;
    }

    private sealed class ChestMutableSnapshot
    {
        public ChestMutableSnapshot(DungeonChestNetFieldsSnapshot network, int currentLidFrame, string payload)
        {
            Network = network;
            CurrentLidFrame = currentLidFrame;
            Payload = payload;
        }

        public DungeonChestNetFieldsSnapshot Network { get; }
        public int CurrentLidFrame { get; }
        public string Payload { get; }
    }
}
