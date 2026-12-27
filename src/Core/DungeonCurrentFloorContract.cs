using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Enforces the product invariant that a QuickSave dungeon sidecar contains exactly the
/// single generated floor occupied by the player, never the set of cached floors.
/// </summary>
internal static class DungeonCurrentFloorContract
{
    /// <summary>
    /// Verifies that the game-level current location and the farmer's location identify
    /// the same live location before deciding whether a generated-floor sidecar is needed.
    /// Missing location context is not treated as an ordinary-world save.
    /// </summary>
    public static void ValidateRuntimeLocationIdentity(string? gameCurrentLocationName, string? playerCurrentLocationName)
    {
        if (string.IsNullOrWhiteSpace(gameCurrentLocationName))
            throw new InvalidDataException("Game1.currentLocation has no trusted location identity.");
        if (string.IsNullOrWhiteSpace(playerCurrentLocationName))
            throw new InvalidDataException("The farmer's current location has no trusted location identity.");
        if (!string.Equals(gameCurrentLocationName, playerCurrentLocationName, StringComparison.Ordinal))
            throw new InvalidDataException("Game1.currentLocation does not match the farmer's current location: game="
                + gameCurrentLocationName + ", farmer=" + playerCurrentLocationName + ".");
    }

    public static void ValidateSingleFloor(
        IReadOnlyCollection<string> floorNames, string currentFloorName, string context)
    {
        if (floorNames == null) throw new ArgumentNullException(nameof(floorNames));
        if (string.IsNullOrWhiteSpace(currentFloorName))
            throw new InvalidDataException(context + " has no trusted current-floor identity.");
        if (floorNames.Count != 1)
            throw new InvalidDataException(context + " must contain exactly one generated floor; found "
                + floorNames.Count + ".");
        string onlyName = floorNames.Single();
        if (string.IsNullOrWhiteSpace(onlyName)
            || !string.Equals(onlyName, currentFloorName, StringComparison.Ordinal))
            throw new InvalidDataException(context + " does not match the player's current floor: saved="
                + onlyName + ", current=" + currentFloorName + ".");
    }
}
