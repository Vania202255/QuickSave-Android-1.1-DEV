using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Stable, preflight-only resolver for Debris.toHover. Character references are bound
/// against the factory-generated character graph before membership removals are applied.
/// </summary>
internal static class DungeonDebrisHoverReference
{
    public static string Capture(object target)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (target is Farmer farmer)
            return "farmer:" + farmer.UniqueMultiplayerID.ToString(CultureInfo.InvariantCulture);

        if (target is NPC npc)
        {
            if (npc.GetType().Assembly != typeof(NPC).Assembly)
                throw new NotSupportedException("Debris.toHover references a modded NPC runtime type.");
            return DungeonEntityStableIdentity.CreateCharacter(
                npc.GetType().AssemblyQualifiedName
                    ?? throw new NotSupportedException("Debris.toHover NPC has no assembly-qualified type identity."),
                npc.Name,
                npc.DefaultPosition.X,
                npc.DefaultPosition.Y);
        }

        throw new NotSupportedException("Debris.toHover target is not a supported vanilla Farmer or NPC.");
    }

    public static Character Resolve(
        string token,
        IReadOnlyList<DungeonEntityRuntimeRecord> factoryCharacters,
        DungeonEntityCollectionDeltaPlan membership)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("Debris.toHover token is empty.", nameof(token));
        if (factoryCharacters == null)
            throw new ArgumentNullException(nameof(factoryCharacters));
        if (membership == null)
            throw new ArgumentNullException(nameof(membership));

        if (token.StartsWith("farmer:", StringComparison.Ordinal))
        {
            string idText = token.Substring("farmer:".Length);
            if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
                || idText != id.ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("Debris.toHover Farmer token is not canonical.");

            Farmer[] farmers = Game1.getAllFarmers()
                .Where(candidate => candidate.UniqueMultiplayerID == id)
                .ToArray();
            if (farmers.Length != 1)
                throw new NotSupportedException("Debris.toHover Farmer UID did not resolve to exactly one player.");
            return farmers[0];
        }

        bool isInSavedCharacterCollection = membership.Entries.Any(entry =>
            entry.Saved != null
            && string.Equals(entry.Saved.Collection, "characters", StringComparison.Ordinal)
            && string.Equals(entry.Saved.Key, token, StringComparison.Ordinal));
        if (!isInSavedCharacterCollection)
            throw new NotSupportedException(
                "Debris.toHover NPC is not part of the saved character collection and cannot be rebound safely.");

        DungeonEntityRuntimeRecord[] matches = factoryCharacters
            .Where(record => string.Equals(record.State.Collection, "characters", StringComparison.Ordinal)
                && string.Equals(record.State.Key, token, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1 || matches[0].Target is not Character character
            || character.GetType().Assembly != typeof(NPC).Assembly)
            throw new NotSupportedException(
                "Debris.toHover Character token did not resolve to exactly one factory-generated vanilla Character: "
                + token);
        return character;
    }
}
