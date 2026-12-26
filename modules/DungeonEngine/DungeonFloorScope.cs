using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickSave.DungeonEngine;

/// <summary>
/// Enforces the one-current-generated-floor boundary for a single snapshot generation.
/// It accepts only the current location supplied by the runtime adapter; it never enumerates
/// or selects from Stardew's active/cached dungeon-floor collections.
/// </summary>
public static class DungeonFloorScope
{
    /// <summary>
    /// Validates that Game1.currentLocation and the farmer location agree, then returns
    /// the generated-floor descriptor for that exact location. A null descriptor means
    /// the current location is ordinary world state and no dungeon sidecar is required.
    /// </summary>
    public static DungeonFloorDescriptor? SelectCurrentFloor(
        string? gameCurrentLocationName,
        string? farmerCurrentLocationName,
        bool isGeneratedDungeonFloor,
        DungeonFloorDescriptor? currentGeneratedFloor)
    {
        ValidateRuntimeLocationIdentity(gameCurrentLocationName, farmerCurrentLocationName);

        if (!isGeneratedDungeonFloor)
        {
            if (currentGeneratedFloor != null)
                throw new InvalidDataException("An ordinary location cannot carry a generated-floor descriptor.");
            return null;
        }

        if (currentGeneratedFloor == null)
            throw new InvalidDataException("The current generated dungeon floor has no descriptor.");

        if (!string.Equals(currentGeneratedFloor.Name, gameCurrentLocationName, StringComparison.Ordinal))
            throw new InvalidDataException(
                "Generated-floor descriptor does not identify Game1.currentLocation: descriptor="
                + currentGeneratedFloor.Name + ", current=" + gameCurrentLocationName + ".");

        return currentGeneratedFloor;
    }

    /// <summary>
    /// A generated-floor sidecar must contain exactly one floor and it must be the
    /// persisted current floor. Empty, multi-floor, duplicate, or mismatched sidecars fail closed.
    /// </summary>
    public static DungeonFloorDescriptor ValidateSingleCurrentFloor(
        IReadOnlyCollection<DungeonFloorDescriptor> floors,
        string? expectedCurrentFloorName)
    {
        if (floors == null)
            throw new ArgumentNullException(nameof(floors));
        if (string.IsNullOrWhiteSpace(expectedCurrentFloorName))
            throw new InvalidDataException("Expected current generated-floor identity is missing.");
        if (floors.Count != 1)
            throw new InvalidDataException(
                "Dungeon sidecar must contain exactly one generated floor; found " + floors.Count + ".");

        DungeonFloorDescriptor floor = floors.Single()
            ?? throw new InvalidDataException("Dungeon sidecar contains a null floor descriptor.");
        if (!string.Equals(floor.Name, expectedCurrentFloorName, StringComparison.Ordinal))
            throw new InvalidDataException(
                "Dungeon sidecar floor does not match the persisted current floor: saved="
                + floor.Name + ", expected=" + expectedCurrentFloorName + ".");

        return floor;
    }

    /// <summary>
    /// The persisted runtime location name is authoritative during restore. This check
    /// intentionally does not consult Game1.currentLocation, which may still be stale
    /// while Stardew's location-load enumerator is running.
    /// </summary>
    public static void ValidateRestoreTarget(
        DungeonFloorDescriptor savedFloor,
        string? persistedRuntimeLocationName)
    {
        if (savedFloor == null)
            throw new ArgumentNullException(nameof(savedFloor));
        if (string.IsNullOrWhiteSpace(persistedRuntimeLocationName))
            throw new InvalidDataException("Persisted runtime location name is missing.");
        if (!string.Equals(savedFloor.Name, persistedRuntimeLocationName, StringComparison.Ordinal))
            throw new InvalidDataException(
                "Saved dungeon floor does not match the persisted runtime location: saved="
                + savedFloor.Name + ", runtime=" + persistedRuntimeLocationName + ".");
    }

    public static void ValidateRuntimeLocationIdentity(
        string? gameCurrentLocationName,
        string? farmerCurrentLocationName)
    {
        if (string.IsNullOrWhiteSpace(gameCurrentLocationName))
            throw new InvalidDataException("Game1.currentLocation has no trusted location identity.");
        if (string.IsNullOrWhiteSpace(farmerCurrentLocationName))
            throw new InvalidDataException("The farmer's current location has no trusted location identity.");
        if (!string.Equals(gameCurrentLocationName, farmerCurrentLocationName, StringComparison.Ordinal))
            throw new InvalidDataException(
                "Game1.currentLocation does not match the farmer's current location: game="
                + gameCurrentLocationName + ", farmer=" + farmerCurrentLocationName + ".");
    }
}
