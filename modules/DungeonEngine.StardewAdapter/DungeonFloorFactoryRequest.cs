using System;
using System.IO;
using QuickSave.DungeonEngine;

namespace QuickSave.DungeonEngine;

/// <summary>
/// Immutable input to the exact-build runtime floor factory. Random state is required:
/// a seed alone cannot resume a consumed per-floor random stream.
/// </summary>
public sealed class DungeonFloorFactoryRequest
{
    public DungeonFloorDescriptor Floor { get; }
    public int? LoadedMapNumber { get; }
    public int? GenerationSeed { get; }
    public int? LayoutIndex { get; }
    public int MapWidth { get; }
    public int MapHeight { get; }
    public DungeonRandomStateDto RandomState { get; }

    public DungeonFloorFactoryRequest(DungeonFloorSnapshot snapshot)
        : this(
            (snapshot ?? throw new ArgumentNullException(nameof(snapshot))).Floor,
            snapshot.LoadedMapNumber,
            snapshot.GenerationSeed,
            snapshot.LayoutIndex,
            snapshot.MapWidth,
            snapshot.MapHeight,
            snapshot.RandomState)
    {
        snapshot.Validate();
    }

    public DungeonFloorFactoryRequest(
        DungeonFloorDescriptor floor,
        int? loadedMapNumber,
        int? generationSeed,
        int? layoutIndex,
        int mapWidth,
        int mapHeight,
        DungeonRandomStateDto randomState)
    {
        Floor = floor ?? throw new ArgumentNullException(nameof(floor));
        RandomState = randomState ?? throw new ArgumentNullException(nameof(randomState));
        if (mapWidth <= 0 || mapHeight <= 0)
            throw new InvalidDataException("Saved dungeon map dimensions must be positive.");

        randomState.Validate();

        if (string.Equals(floor.Kind, "mine", StringComparison.Ordinal))
        {
            if (!loadedMapNumber.HasValue || loadedMapNumber.Value < 0
                || generationSeed.HasValue || layoutIndex.HasValue)
                throw new InvalidDataException("Mine factory request must contain only a valid loadedMapNumber.");
        }
        else if (string.Equals(floor.Kind, "volcano", StringComparison.Ordinal))
        {
            if (loadedMapNumber.HasValue || !generationSeed.HasValue
                || !layoutIndex.HasValue || layoutIndex.Value < 0 || layoutIndex.Value > 57)
                throw new InvalidDataException("Volcano factory request must contain generationSeed and a supported layoutIndex.");
            if (mapWidth != 64 || mapHeight != 64)
                throw new InvalidDataException("The audited VolcanoDungeon generator requires a 64x64 saved map.");
        }
        else
        {
            throw new NotSupportedException("Unsupported generated dungeon floor kind: " + floor.Kind);
        }

        LoadedMapNumber = loadedMapNumber;
        GenerationSeed = generationSeed;
        LayoutIndex = layoutIndex;
        MapWidth = mapWidth;
        MapHeight = mapHeight;
    }
}
