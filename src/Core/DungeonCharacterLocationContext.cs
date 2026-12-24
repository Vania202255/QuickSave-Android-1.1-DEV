using System;
using System.IO;
using System.Text.Json;

namespace QuickSave.Core;

/// <summary>
/// Validates the location reference embedded in a Character payload before NetFields restore.
/// A generated-floor character must remain bound to that same floor, never to a structure
/// or a different location.
/// </summary>
internal static class DungeonCharacterLocationContext
{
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
