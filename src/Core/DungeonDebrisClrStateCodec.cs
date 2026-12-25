using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;

namespace QuickSave.Core;

/// <summary>
/// Versioned, non-NetFields state for Stardew's mixed CLR/NetFields Debris graph.
/// NetFields and Chunk network values are captured separately by the Debris NetFields codec.
/// </summary>
internal sealed class DungeonDebrisClrState
{
    public int Version { get; set; } = DungeonDebrisClrStateCodec.CurrentVersion;
    public float RelativeXPosition { get; set; }
    public float TimeSinceDoneBouncing { get; set; }
    public bool MovingUp { get; set; }
    public bool IsFishable { get; set; }
    public bool MovingFinalYLevel { get; set; }
    public float AnimationTimer { get; set; }
    public int TimeBeforeReturnToDroppingPlayer { get; set; }
    public string? HoverReference { get; set; }
    public List<DungeonChunkClrState> Chunks { get; set; } = new List<DungeonChunkClrState>();
}

internal sealed class DungeonChunkClrState
{
    public int Bounces { get; set; }
    public float Bob { get; set; }
    public bool HitWall { get; set; }
    public float Rotation { get; set; }
    public float RotationVelocity { get; set; }
}

/// <summary>
/// Captures/restores only the CLR fields which Stardew 1.6.15.3 does not include in
/// Debris.NetFields or Chunk.NetFields. Exact runtime types and the Character reference
/// resolver are supplied by the game adapter; this class never resolves DTO type names.
/// </summary>
internal static class DungeonDebrisClrStateCodec
{
    public const int CurrentVersion = 1;
    public const int MaximumChunks = 4096;
    public const int MaximumJsonCharacters = 1024 * 1024;

    private const BindingFlags InstanceFields =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static DungeonDebrisClrState Capture(
        object debris,
        Type exactDebrisType,
        Type exactChunkType,
        Func<object, string?> captureHoverReference)
    {
        if (debris == null) throw new ArgumentNullException(nameof(debris));
        if (exactDebrisType == null) throw new ArgumentNullException(nameof(exactDebrisType));
        if (exactChunkType == null) throw new ArgumentNullException(nameof(exactChunkType));
        if (captureHoverReference == null) throw new ArgumentNullException(nameof(captureHoverReference));
        RequireExactType(debris, exactDebrisType, "Debris");

        object? hover = GetRequiredField(exactDebrisType, "toHover").GetValue(debris);
        string? hoverReference = null;
        if (hover != null)
        {
            hoverReference = captureHoverReference(hover);
            if (string.IsNullOrWhiteSpace(hoverReference))
                throw new NotSupportedException("Debris.toHover has no safe stable Character reference.");
        }

        var state = new DungeonDebrisClrState
        {
            RelativeXPosition = ReadField<float>(debris, exactDebrisType, "relativeXPosition"),
            TimeSinceDoneBouncing = ReadField<float>(debris, exactDebrisType, "timeSinceDoneBouncing"),
            MovingUp = ReadField<bool>(debris, exactDebrisType, "movingUp"),
            IsFishable = ReadField<bool>(debris, exactDebrisType, "isFishable"),
            MovingFinalYLevel = ReadField<bool>(debris, exactDebrisType, "movingFinalYLevel"),
            AnimationTimer = ReadField<float>(debris, exactDebrisType, "animationTimer"),
            TimeBeforeReturnToDroppingPlayer = ReadField<int>(debris, exactDebrisType, "timeBeforeReturnToDroppingPlayer"),
            HoverReference = hoverReference
        };

        foreach (object chunk in GetChunks(debris, exactDebrisType, exactChunkType))
        {
            state.Chunks.Add(new DungeonChunkClrState
            {
                Bounces = ReadField<int>(chunk, exactChunkType, "bounces"),
                Bob = ReadField<float>(chunk, exactChunkType, "bob"),
                HitWall = ReadField<bool>(chunk, exactChunkType, "hitWall"),
                Rotation = ReadField<float>(chunk, exactChunkType, "rotation"),
                RotationVelocity = ReadField<float>(chunk, exactChunkType, "rotationVelocity")
            });
        }

        Validate(state);
        return state;
    }

    /// <summary>
    /// Validates every value and resolves the Character reference before changing any field.
    /// The NetFields restore must already have materialized the exact saved Chunk count.
    /// </summary>
    public static void Restore(
        object debris,
        Type exactDebrisType,
        Type exactChunkType,
        DungeonDebrisClrState state,
        Func<string, object?> resolveHoverReference)
    {
        if (debris == null) throw new ArgumentNullException(nameof(debris));
        if (exactDebrisType == null) throw new ArgumentNullException(nameof(exactDebrisType));
        if (exactChunkType == null) throw new ArgumentNullException(nameof(exactChunkType));
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (resolveHoverReference == null) throw new ArgumentNullException(nameof(resolveHoverReference));
        RequireExactType(debris, exactDebrisType, "Debris");
        Validate(state);

        object[] chunks = GetChunks(debris, exactDebrisType, exactChunkType);
        if (chunks.Length != state.Chunks.Count)
            throw new InvalidDataException("Debris CLR Chunk count differs from the restored NetFields collection.");

        FieldInfo relativeXPosition = GetRequiredField(exactDebrisType, "relativeXPosition");
        FieldInfo timeSinceDoneBouncing = GetRequiredField(exactDebrisType, "timeSinceDoneBouncing");
        FieldInfo movingUp = GetRequiredField(exactDebrisType, "movingUp");
        FieldInfo isFishable = GetRequiredField(exactDebrisType, "isFishable");
        FieldInfo movingFinalYLevel = GetRequiredField(exactDebrisType, "movingFinalYLevel");
        FieldInfo animationTimer = GetRequiredField(exactDebrisType, "animationTimer");
        FieldInfo timeBeforeReturn = GetRequiredField(exactDebrisType, "timeBeforeReturnToDroppingPlayer");
        FieldInfo toHover = GetRequiredField(exactDebrisType, "toHover");

        object? resolvedHover = null;
        if (state.HoverReference != null)
        {
            resolvedHover = resolveHoverReference(state.HoverReference)
                ?? throw new NotSupportedException("Debris.toHover reference could not be resolved: " + state.HoverReference);
            if (!toHover.FieldType.IsInstanceOfType(resolvedHover))
                throw new NotSupportedException("Resolved Debris.toHover reference has an incompatible Character type.");
        }

        var chunkFields = new (FieldInfo Bounces, FieldInfo Bob, FieldInfo HitWall, FieldInfo Rotation, FieldInfo RotationVelocity)[chunks.Length];
        for (int i = 0; i < chunks.Length; i++)
        {
            RequireExactType(chunks[i], exactChunkType, "Chunk[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]");
            chunkFields[i] = (
                GetRequiredField(exactChunkType, "bounces"),
                GetRequiredField(exactChunkType, "bob"),
                GetRequiredField(exactChunkType, "hitWall"),
                GetRequiredField(exactChunkType, "rotation"),
                GetRequiredField(exactChunkType, "rotationVelocity"));
        }

        relativeXPosition.SetValue(debris, state.RelativeXPosition);
        timeSinceDoneBouncing.SetValue(debris, state.TimeSinceDoneBouncing);
        movingUp.SetValue(debris, state.MovingUp);
        isFishable.SetValue(debris, state.IsFishable);
        movingFinalYLevel.SetValue(debris, state.MovingFinalYLevel);
        animationTimer.SetValue(debris, state.AnimationTimer);
        timeBeforeReturn.SetValue(debris, state.TimeBeforeReturnToDroppingPlayer);

        for (int i = 0; i < chunks.Length; i++)
        {
            DungeonChunkClrState saved = state.Chunks[i];
            var fields = chunkFields[i];
            fields.Bounces.SetValue(chunks[i], saved.Bounces);
            fields.Bob.SetValue(chunks[i], saved.Bob);
            fields.HitWall.SetValue(chunks[i], saved.HitWall);
            fields.Rotation.SetValue(chunks[i], saved.Rotation);
            fields.RotationVelocity.SetValue(chunks[i], saved.RotationVelocity);
        }

        // Bind this last: updateHoverPosition can use the target immediately after restore.
        toHover.SetValue(debris, resolvedHover);
    }

    public static string Serialize(DungeonDebrisClrState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        Validate(state);
        string json = JsonSerializer.Serialize(state);
        if (json.Length > MaximumJsonCharacters)
            throw new InvalidDataException("Debris CLR state exceeds the supported JSON size.");
        return json;
    }

    public static DungeonDebrisClrState Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Debris CLR state JSON is empty.");
        if (json.Length > MaximumJsonCharacters)
            throw new InvalidDataException("Debris CLR state JSON exceeds the supported size.");
        DungeonDebrisClrState state;
        try
        {
            state = JsonSerializer.Deserialize<DungeonDebrisClrState>(json)
                ?? throw new InvalidDataException("Debris CLR state JSON produced a null DTO.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Debris CLR state JSON is malformed.", ex);
        }
        Validate(state);
        return state;
    }

    public static void Validate(DungeonDebrisClrState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (state.Version != CurrentVersion)
            throw new InvalidDataException("Unsupported Debris CLR state version: "
                + state.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (state.Chunks == null || state.Chunks.Count > MaximumChunks)
            throw new InvalidDataException("Debris CLR Chunk count is outside the supported bounds.");
        if (state.HoverReference != null && string.IsNullOrWhiteSpace(state.HoverReference))
            throw new InvalidDataException("Debris.toHover reference token is empty.");
        RequireFinite(state.RelativeXPosition, "relativeXPosition");
        RequireFinite(state.TimeSinceDoneBouncing, "timeSinceDoneBouncing");
        RequireFinite(state.AnimationTimer, "animationTimer");
        for (int i = 0; i < state.Chunks.Count; i++)
        {
            DungeonChunkClrState chunk = state.Chunks[i]
                ?? throw new InvalidDataException("Debris CLR state contains a null Chunk record.");
            RequireFinite(chunk.Bob, "chunks[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].bob");
            RequireFinite(chunk.Rotation, "chunks[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].rotation");
            RequireFinite(chunk.RotationVelocity, "chunks[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].rotationVelocity");
        }
    }

    private static object[] GetChunks(object debris, Type exactDebrisType, Type exactChunkType)
    {
        PropertyInfo property = exactDebrisType.GetProperty(
            "Chunks", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            ?? throw new NotSupportedException("Exact Debris.Chunks property is unavailable.");
        object collection = property.GetValue(debris)
            ?? throw new NotSupportedException("Debris.Chunks collection is null.");
        if (collection is not IEnumerable entries)
            throw new NotSupportedException("Debris.Chunks is not enumerable.");

        var result = new List<object>();
        foreach (object? entry in entries)
        {
            if (entry == null)
                throw new NotSupportedException("Debris.Chunks contains a null Chunk.");
            RequireExactType(entry, exactChunkType, "Chunk");
            result.Add(entry);
            if (result.Count > MaximumChunks)
                throw new NotSupportedException("Debris contains more Chunk entries than the supported limit.");
        }
        return result.ToArray();
    }

    private static T ReadField<T>(object target, Type exactType, string name)
    {
        object? value = GetRequiredField(exactType, name).GetValue(target);
        if (value is not T typed)
            throw new NotSupportedException("Debris CLR field has an unexpected type: " + exactType.FullName + "." + name);
        return typed;
    }

    private static FieldInfo GetRequiredField(Type exactType, string name)
    {
        return exactType.GetField(name, InstanceFields)
            ?? throw new NotSupportedException("Required CLR field is unavailable: " + exactType.FullName + "." + name);
    }

    private static void RequireExactType(object value, Type exactType, string context)
    {
        if (value.GetType() != exactType)
            throw new NotSupportedException(context + " requires exact vanilla runtime type "
                + exactType.FullName + "; observed " + value.GetType().FullName + ".");
    }

    private static void RequireFinite(float value, string field)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new InvalidDataException("Debris CLR state contains a non-finite " + field + ".");
    }
}
