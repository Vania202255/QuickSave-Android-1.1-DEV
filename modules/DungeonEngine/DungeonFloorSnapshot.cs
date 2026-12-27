using System;
using System.IO;

namespace QuickSave.DungeonEngine;

/// <summary>
/// Versioned, single-floor snapshot contract. Map tile mutations and entity payloads
/// remain owned by their independent kernels; this DTO records the generated-floor
/// identity, deterministic factory inputs, map dimensions, and complete local RNG state.
/// </summary>
public sealed class DungeonFloorSnapshot
{
    public const int CurrentSchemaVersion = 1;
    public const string MineMapPrefix = "Maps\\Mines\\";
    public const string VolcanoTemplateMapPath = "Maps\\Mines\\VolcanoTemplate";

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DungeonFloorDescriptor Floor { get; set; } = null!;
    public int? LoadedMapNumber { get; set; }
    public int? GenerationSeed { get; set; }
    public int? LayoutIndex { get; set; }
    public int MapWidth { get; set; }
    public int MapHeight { get; set; }
    public DungeonRandomStateDto RandomState { get; set; } = null!;

    public void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            throw new NotSupportedException("Unsupported Dungeon floor snapshot schema version: " + SchemaVersion + ".");
        if (Floor == null)
            throw new InvalidDataException("Dungeon floor snapshot descriptor is missing.");
        if (RandomState == null)
            throw new InvalidDataException("Dungeon floor snapshot local RNG state is missing.");
        if (MapWidth <= 0 || MapHeight <= 0)
            throw new InvalidDataException("Dungeon floor snapshot map dimensions must be positive.");

        try { RandomState.Validate(); }
        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
        {
            throw new InvalidDataException("Dungeon floor snapshot contains an invalid local RNG state.", ex);
        }

        if (string.Equals(Floor.Kind, "mine", StringComparison.Ordinal))
        {
            if (Floor.Level <= 0 || !LoadedMapNumber.HasValue || LoadedMapNumber.Value < 0
                || GenerationSeed.HasValue || LayoutIndex.HasValue)
                throw new InvalidDataException("Mine snapshot must contain only a valid loadedMapNumber factory input.");
            string expectedPath = MineMapPrefix + LoadedMapNumber.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(Floor.MapPath, expectedPath, StringComparison.Ordinal))
                throw new InvalidDataException("Mine snapshot map path does not match loadedMapNumber.");
            return;
        }

        if (string.Equals(Floor.Kind, "volcano", StringComparison.Ordinal))
        {
            if (Floor.Level < 0 || Floor.Level > 9 || LoadedMapNumber.HasValue
                || !GenerationSeed.HasValue || !LayoutIndex.HasValue
                || LayoutIndex.Value < 0 || LayoutIndex.Value > 57)
                throw new InvalidDataException("Volcano snapshot must contain a valid generationSeed/layoutIndex pair.");
            if (!string.Equals(Floor.MapPath, VolcanoTemplateMapPath, StringComparison.Ordinal))
                throw new InvalidDataException("Volcano snapshot map path does not match the audited template map.");
            if (MapWidth != 64 || MapHeight != 64)
                throw new InvalidDataException("Volcano snapshot map dimensions must be 64x64.");
            return;
        }

        throw new NotSupportedException("Unsupported generated dungeon floor kind: " + Floor.Kind);
    }
}
