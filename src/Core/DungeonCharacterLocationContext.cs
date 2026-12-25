using System;
using System.IO;
using System.Text.Json;
using System.Linq;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Validates the location reference embedded in a Character payload before NetFields restore.
/// A generated-floor character must remain bound to that same floor, never to a structure
/// or a different location.
/// </summary>
internal static class DungeonCharacterLocationContext
{
    /// <summary>
    /// Factory-created characters are present in GameLocation.characters before their first
    /// update tick. Bind their NetLocationRef to the owning floor before capturing or validating
    /// monster NetFields; reject cross-floor references and roll back partial binding failures.
    /// </summary>
    public static void BindFactoryCharacters(GameLocation location)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        NPC[] characters = location.characters.ToArray();
        GameLocation?[] previous = characters.Select(character => character.currentLocation).ToArray();

        for (int i = 0; i < characters.Length; i++)
        {
            if (previous[i] != null && !ReferenceEquals(previous[i], location))
                throw new NotSupportedException("Factory character is already bound to a different location: "
                    + location.NameOrUniqueName);
        }

        try
        {
            for (int i = 0; i < characters.Length; i++)
            {
                if (previous[i] == null)
                    characters[i].currentLocation = location;
                if (!ReferenceEquals(characters[i].currentLocation, location))
                    throw new InvalidOperationException("Factory character location binding did not persist: "
                        + location.NameOrUniqueName);
            }
        }
        catch (Exception bindError)
        {
            var rollbackErrors = new System.Collections.Generic.List<Exception>();
            for (int i = characters.Length - 1; i >= 0; i--)
            {
                try
                {
                    if (!ReferenceEquals(characters[i].currentLocation, previous[i]))
                        characters[i].currentLocation = previous[i];
                }
                catch (Exception rollbackError) { rollbackErrors.Add(rollbackError); }
            }
            if (rollbackErrors.Count > 0)
                throw new AggregateException("Factory character binding failed and rollback was incomplete.",
                    new[] { bindError }.Concat(rollbackErrors));
            throw;
        }
    }

    public static void ValidateCurrentLocation(string? currentLocationName, string expectedFloorName)
    {
        if (string.IsNullOrWhiteSpace(expectedFloorName))
            throw new ArgumentException("Expected generated floor name is required.", nameof(expectedFloorName));
        if (!string.Equals(currentLocationName, expectedFloorName, StringComparison.Ordinal))
            throw new NotSupportedException("Character current location does not match the generated floor: "
                + expectedFloorName);
    }

    public static void ValidateSavedPayload(string payload, string expectedFloorName)
    {
        if (payload == null) throw new ArgumentNullException(nameof(payload));
        if (string.IsNullOrWhiteSpace(expectedFloorName))
            throw new ArgumentException("Expected generated floor name is required.", nameof(expectedFloorName));

        JsonDocument document;
        try { document = JsonDocument.Parse(payload); }
        catch (JsonException ex) { throw new InvalidDataException("Character payload JSON is invalid.", ex); }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("currentLocationRef", out JsonElement locationRef)
                || locationRef.ValueKind != JsonValueKind.Object
                || !locationRef.TryGetProperty("locationName", out JsonElement locationName)
                || locationName.ValueKind != JsonValueKind.String
                || !string.Equals(locationName.GetString(), expectedFloorName, StringComparison.Ordinal)
                || !locationRef.TryGetProperty("isStructure", out JsonElement isStructure)
                || isStructure.ValueKind != JsonValueKind.False)
                throw new NotSupportedException("Saved Character NetLocationRef context does not match the generated floor: "
                    + expectedFloorName);
        }
    }
}
