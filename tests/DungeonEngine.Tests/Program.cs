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
