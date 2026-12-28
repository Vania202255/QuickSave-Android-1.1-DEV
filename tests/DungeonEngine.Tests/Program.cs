using System;
using System.Collections.Generic;
using System.IO;
using QuickSave.DungeonEngine;

namespace QuickSave.DungeonEngine.Tests;

internal static class Program
{
    private static int passed;
    private static int failed;

    private static int Main()
    {
        Run("ordinary current location produces no dungeon descriptor", OrdinaryLocationHasNoDungeonSidecar);
        Run("generated current location without a descriptor fails closed", RejectsMissingGeneratedDescriptor);
        Run("ordinary location cannot be assigned a generated descriptor", RejectsUnexpectedGeneratedDescriptor);
        Run("only the current generated floor is selected", SelectsOnlyCurrentFloor);
        Run("game and farmer location mismatch is rejected", RejectsRuntimeLocationMismatch);
        Run("generated descriptor for another floor is rejected", RejectsDescriptorForDifferentFloor);
        Run("sidecar requires exactly one floor", RejectsEmptyAndMultiFloorSidecars);
        Run("sidecar must match the persisted current floor", RejectsMismatchedSidecar);
        Run("restore uses persisted runtime location identity", ValidatesPersistedRestoreTarget);
        Run("floor descriptors reject unknown kinds and invalid levels", RejectsInvalidDescriptors);
        Run("Volcano floor zero is a valid generated floor", AcceptsVolcanoFloorZero);
        Run("snapshot round-trips with strict schema", SnapshotRoundTrips);
        Run("snapshot rejects unknown schema versions", RejectsUnknownSnapshotVersion);
        Run("snapshot rejects duplicate and unknown JSON properties", RejectsAmbiguousSnapshotJson);
        Run("snapshot rejects malformed local RNG state", RejectsInvalidRandomState);
        Run("snapshot validates floor-specific factory inputs", ValidatesFloorSpecificInputs);
        Run("factory request isolates mutable RNG payload arrays", FactoryRequestOwnsRandomState);

        Console.WriteLine("Dungeon Engine tests: PASSED=" + passed + " FAILED=" + failed);
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine("FAIL " + name + ": " + ex);
        }
    }

    private static DungeonFloorDescriptor Mine(string name = "UndergroundMine_45")
        => new DungeonFloorDescriptor(name, "mine", 45, "Maps\\Mines\\45");

    private static void OrdinaryLocationHasNoDungeonSidecar()
    {
        DungeonFloorDescriptor? selected = DungeonFloorScope.SelectCurrentFloor(
            "Farm", "Farm", false, null);
        Assert(selected == null, "Ordinary location unexpectedly selected a generated floor.");
    }

    private static void RejectsMissingGeneratedDescriptor()
    {
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.SelectCurrentFloor("UndergroundMine_45", "UndergroundMine_45", true, null));
    }

    private static void RejectsUnexpectedGeneratedDescriptor()
    {
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.SelectCurrentFloor("Farm", "Farm", false, Mine()));
    }

    private static void SelectsOnlyCurrentFloor()
    {
        DungeonFloorDescriptor expected = Mine();
        DungeonFloorDescriptor? selected = DungeonFloorScope.SelectCurrentFloor(
            expected.Name, expected.Name, true, expected);
        Assert(ReferenceEquals(expected, selected), "Current floor descriptor was not preserved.");
    }

    private static void RejectsRuntimeLocationMismatch()
    {
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.SelectCurrentFloor("UndergroundMine_45", "Farm", true, Mine()));
    }

    private static void RejectsDescriptorForDifferentFloor()
    {
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.SelectCurrentFloor("UndergroundMine_45", "UndergroundMine_45",
                true, Mine("UndergroundMine_46")));
    }

    private static void RejectsEmptyAndMultiFloorSidecars()
    {
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.ValidateSingleCurrentFloor(
                Array.Empty<DungeonFloorDescriptor>(), "UndergroundMine_45"));

        Expect<InvalidDataException>(() =>
            DungeonFloorScope.ValidateSingleCurrentFloor(
                new[] { Mine(), Mine("UndergroundMine_46") }, "UndergroundMine_45"));
    }

    private static void RejectsMismatchedSidecar()
    {
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.ValidateSingleCurrentFloor(
                new[] { Mine("UndergroundMine_46") }, "UndergroundMine_45"));
    }

    private static void ValidatesPersistedRestoreTarget()
    {
        DungeonFloorDescriptor saved = Mine();
        DungeonFloorScope.ValidateRestoreTarget(saved, "UndergroundMine_45");
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.ValidateRestoreTarget(saved, "UndergroundMine_46"));
        Expect<InvalidDataException>(() =>
            DungeonFloorScope.ValidateRestoreTarget(saved, null));
    }

    private static void AcceptsVolcanoFloorZero()
    {
        var floor = new DungeonFloorDescriptor(
            "VolcanoDungeon0", "volcano", 0, "Maps\\Mines\\VolcanoTemplate");
        Assert(floor.Level == 0 && floor.Kind == "volcano",
            "Volcano level zero was not preserved as a valid generated floor.");
    }

    private static DungeonRandomStateDto ValidRandomState()
    {
        var values = new int[56];
        for (int i = 0; i < values.Length; i++)
            values[i] = (i * 7919) % int.MaxValue;
        values[0] = 1;
        return new DungeonRandomStateDto
        {
            Algorithm = DungeonRandomStateDto.Net5CompatAlgorithm,
            Inext = 17,
            Inextp = 41,
            SeedArray = values
        };
    }

    private static DungeonFloorSnapshot MineSnapshot()
        => new DungeonFloorSnapshot
        {
            Floor = Mine(),
            LoadedMapNumber = 45,
            MapWidth = 100,
            MapHeight = 100,
            RandomState = ValidRandomState()
        };

    private static void SnapshotRoundTrips()
    {
        DungeonFloorSnapshot expected = MineSnapshot();
        string json = DungeonFloorSnapshotCodec.Serialize(expected);
        DungeonFloorSnapshot actual = DungeonFloorSnapshotCodec.Deserialize(json);
        Assert(actual.SchemaVersion == DungeonFloorSnapshot.CurrentSchemaVersion,
            "Snapshot schema version changed during round-trip.");
        Assert(actual.Floor.Name == expected.Floor.Name
            && actual.LoadedMapNumber == 45
            && actual.MapWidth == 100 && actual.MapHeight == 100,
            "Snapshot floor/map identity changed during round-trip.");
        Assert(actual.RandomState.Algorithm == expected.RandomState.Algorithm
            && actual.RandomState.SeedArray.Length == 56
            && actual.RandomState.SeedArray[17] == expected.RandomState.SeedArray[17],
            "Snapshot local RNG state changed during round-trip.");
        var request = new DungeonFloorFactoryRequest(actual);
        Assert(request.Floor.Name == "UndergroundMine_45" && request.LoadedMapNumber == 45,
            "Snapshot did not produce the matching runtime factory request.");
    }

    private static void RejectsUnknownSnapshotVersion()
    {
        DungeonFloorSnapshot snapshot = MineSnapshot();
        snapshot.SchemaVersion = DungeonFloorSnapshot.CurrentSchemaVersion + 1;
        Expect<NotSupportedException>(() => DungeonFloorSnapshotCodec.Serialize(snapshot));
    }

    private static void RejectsAmbiguousSnapshotJson()
    {
        string json = DungeonFloorSnapshotCodec.Serialize(MineSnapshot());
        string duplicate = json.Replace("\"SchemaVersion\":1", "\"SchemaVersion\":1,\"SchemaVersion\":1");
        Expect<InvalidDataException>(() => DungeonFloorSnapshotCodec.Deserialize(duplicate));
        string unknown = json.Replace("\"SchemaVersion\":1", "\"SchemaVersion\":1,\"Unexpected\":true");
        Expect<InvalidDataException>(() => DungeonFloorSnapshotCodec.Deserialize(unknown));
    }

    private static void RejectsInvalidRandomState()
    {
        DungeonFloorSnapshot snapshot = MineSnapshot();
        snapshot.RandomState.Algorithm = "unknown-rng";
        Expect<InvalidDataException>(() => DungeonFloorSnapshotCodec.Serialize(snapshot));
    }

    private static void ValidatesFloorSpecificInputs()
    {
        DungeonFloorSnapshot volcano = new DungeonFloorSnapshot
        {
            Floor = new DungeonFloorDescriptor(
                "VolcanoDungeon0", "volcano", 0, DungeonFloorSnapshot.VolcanoTemplateMapPath),
            GenerationSeed = 7123,
            LayoutIndex = 31,
            MapWidth = 64,
            MapHeight = 64,
            RandomState = ValidRandomState()
        };
        volcano.Validate();

        volcano.LayoutIndex = 58;
        Expect<InvalidDataException>(() => volcano.Validate());

        DungeonFloorSnapshot mine = MineSnapshot();
        mine.GenerationSeed = 1;
        Expect<InvalidDataException>(() => mine.Validate());

        mine = MineSnapshot();
        mine.Floor = new DungeonFloorDescriptor(
            "UndergroundMine_45", "mine", 45, "Maps\\Mines\\46");
        Expect<InvalidDataException>(() => mine.Validate());
    }

    private static void FactoryRequestOwnsRandomState()
    {
        DungeonRandomStateDto source = ValidRandomState();
        int expected = source.SeedArray[17];
        var request = new DungeonFloorFactoryRequest(
            Mine(), 45, null, null, 100, 100, source);

        source.SeedArray[17] = expected + 1;
        Assert(request.RandomState.SeedArray[17] == expected,
            "Mutating the caller's original RNG array changed the validated factory request.");

        DungeonRandomStateDto exposed = request.RandomState;
        exposed.SeedArray[17] = expected + 2;
        Assert(request.RandomState.SeedArray[17] == expected,
            "Mutating a returned RNG DTO changed the validated factory request.");

        DungeonRandomStateDto clone = request.RandomState.DeepClone();
        clone.SeedArray[17] = expected + 3;
        Assert(request.RandomState.SeedArray[17] == expected,
            "DeepClone returned an array shared with the factory request.");
    }

    private static void RejectsInvalidDescriptors()
    {
        Expect<NotSupportedException>(() =>
            new DungeonFloorDescriptor("CustomCave", "custom", 1, "Maps/CustomCave"));
        Expect<InvalidDataException>(() =>
            new DungeonFloorDescriptor("UndergroundMine_0", "mine", 0, "Maps/Mines/0"));
        Expect<InvalidDataException>(() =>
            new DungeonFloorDescriptor("UndergroundMine_1", "mine", 1, " "));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Expect<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException("Expected exception: " + typeof(TException).Name);
    }
}
