using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Adds saved Debris to the current generated floor using the original NetCollection GUIDs.
/// The adapter deliberately rejects factory Debris removals/replacements and any mixed
/// matched-plus-added collection, so rollback can restore the original empty collection exactly.
/// </summary>
internal static class DungeonDebrisCollectionRestoreAdapter
{
    internal sealed class PreparedEntry
    {
        public int Order { get; }
        public Guid Guid { get; }
        public string Identity { get; }
        public Debris Entity { get; }

        public PreparedEntry(int order, Guid guid, string identity, Debris entity)
        {
            Order = order;
            Guid = guid;
            Identity = identity;
            Entity = entity;
        }
    }

    internal sealed class PreparedRestore
    {
        public GameLocation Location { get; }
        public IReadOnlyList<PreparedEntry> Entries { get; }
        public FieldInfo? ElementsField { get; }
        public object? Elements { get; }
        public MethodInfo? AddMethod { get; }
        public MethodInfo? ElementsCountMethod { get; }
        public int AttemptedCount { get; set; }
        public bool HasChanges => Entries.Count > 0;

        public PreparedRestore(
            GameLocation location,
            IReadOnlyList<PreparedEntry> entries,
            FieldInfo? elementsField,
            object? elements,
            MethodInfo? addMethod,
            MethodInfo? elementsCountMethod)
        {
            Location = location ?? throw new ArgumentNullException(nameof(location));
            Entries = entries ?? throw new ArgumentNullException(nameof(entries));
            ElementsField = elementsField;
            Elements = elements;
            AddMethod = addMethod;
            ElementsCountMethod = elementsCountMethod;
        }
    }

    public static PreparedRestore Prepare(
        GameLocation location,
        DungeonEntityCollectionDeltaPlan membership,
        DungeonEntityAdapterRegistry registry,
        IReadOnlyList<DungeonEntityRuntimeRecord> factoryRecords)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (membership == null) throw new ArgumentNullException(nameof(membership));
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (factoryRecords == null) throw new ArgumentNullException(nameof(factoryRecords));

        DungeonEntityMembershipEntry[] debrisEntries = membership.Entries
            .Where(entry => string.Equals(
                entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                "debris", StringComparison.Ordinal))
            .ToArray();

        DungeonEntityMembershipEntry[] additions = debrisEntries
            .Where(entry => entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot)
            .ToArray();
        DungeonEntityMembershipEntry[] removals = debrisEntries
            .Where(entry => entry.Change == DungeonEntityMembershipChange.RemovedFromSnapshot)
            .ToArray();
        DungeonEntityMembershipEntry[] matched = debrisEntries
            .Where(entry => entry.Change == DungeonEntityMembershipChange.Matched)
            .ToArray();

        // Validate every saved Debris hover reference, including matched Debris that need no
        // collection mutation. A referenced NPC must survive in the saved character collection.
        var hoverTargets = new Dictionary<string, Character>(StringComparer.Ordinal);
        foreach (DungeonEntityMembershipEntry debrisEntry in debrisEntries.Where(entry => entry.Saved != null))
        {
            DungeonEntityDto savedDebris = debrisEntry.Saved!;
            if (!string.Equals(savedDebris.PayloadFormat, "json", StringComparison.Ordinal))
                throw new NotSupportedException("Saved Debris CLR payload format is not supported.");
            DungeonDebrisClrState hoverState = DungeonDebrisClrStateCodec.Deserialize(savedDebris.Payload);
            Character? hoverTarget = null;
            if (hoverState.HoverReference != null)
            {
                if (!hoverTargets.TryGetValue(hoverState.HoverReference, out hoverTarget))
                {
                    hoverTarget = DungeonDebrisHoverReference.Resolve(
                        hoverState.HoverReference, factoryRecords, membership);
                    hoverTargets.Add(hoverState.HoverReference, hoverTarget);
                }
            }

            if (debrisEntry.Change == DungeonEntityMembershipChange.Matched)
            {
                if (debrisEntry.Generated?.Target is not Debris generatedDebris
                    || !ReferenceEquals(generatedDebris.toHover, hoverTarget))
                    throw new NotSupportedException(
                        "Matched Debris.toHover does not reference the exact retained factory Character/Farmer object.");
            }
        }

        if (removals.Length > 0)
            throw new NotSupportedException("Factory-generated Debris removal is not supported.");
        if (additions.Length == 0)
            return new PreparedRestore(location, Array.Empty<PreparedEntry>(), null, null, null, null);
        if (matched.Length > 0)
            throw new NotSupportedException(
                "Debris additions cannot be mixed with factory-matched Debris in one collection restore.");
        if (location.debris.Count != 0)
            throw new NotSupportedException(
                "Debris snapshot additions require an empty factory-generated NetCollection.");

        var parsed = new List<(int Order, Guid Guid, DungeonEntityDto Saved)>(additions.Length);
        foreach (DungeonEntityMembershipEntry entry in additions)
        {
            DungeonEntityDto saved = entry.Saved
                ?? throw new InvalidDataException("Debris addition is missing its saved DTO.");
            if (!string.Equals(saved.Collection, "debris", StringComparison.Ordinal)
                || !string.Equals(saved.TypeId, typeof(Debris).AssemblyQualifiedName, StringComparison.Ordinal)
                || !string.Equals(saved.PayloadFormat, "json", StringComparison.Ordinal))
                throw new NotSupportedException("Saved Debris DTO has an unsupported collection, type, or payload format.");
            if (!DungeonEntityStableIdentity.TryParseDebris(saved.Key, out int order, out Guid guid))
                throw new InvalidDataException("Saved Debris identity does not contain a canonical order and NetCollection GUID.");

            _ = registry.GetRequired(saved);
            parsed.Add((order, guid, saved));
        }

        parsed.Sort((left, right) => left.Order.CompareTo(right.Order));
        var seenGuids = new HashSet<Guid>();
        for (int i = 0; i < parsed.Count; i++)
        {
            if (parsed[i].Order != i)
                throw new InvalidDataException("Saved Debris collection order is not contiguous from zero.");
            if (!seenGuids.Add(parsed[i].Guid))
                throw new InvalidDataException("Saved Debris collection contains a duplicate NetCollection GUID.");
        }

        (FieldInfo elementsField, object elements, MethodInfo addMethod, MethodInfo elementsCountMethod) =
            ResolveAddWithGuid(location.debris);
        if ((int)(elementsCountMethod.Invoke(elements, null)
            ?? throw new NotSupportedException("NetGuidDictionary.Count() returned null.")) != 0)
            throw new NotSupportedException("Debris NetCollection dictionary is not empty although its public list is empty.");
        var prepared = new List<PreparedEntry>(parsed.Count);
        foreach ((int order, Guid guid, DungeonEntityDto saved) in parsed)
        {
            var debris = new Debris();
            DungeonDebrisNetFieldsCodec.ValidateFor(debris, saved);
            DungeonDebrisClrState clrState = DungeonDebrisClrStateCodec.Deserialize(saved.Payload);

            DungeonDebrisNetFieldsCodec.Restore(debris, DungeonDebrisNetFieldsCodec.FromDto(saved));
            DungeonDebrisClrStateCodec.Restore(
                debris,
                typeof(Debris),
                typeof(Chunk),
                clrState,
                token => hoverTargets.TryGetValue(token, out Character? target)
                    ? target
                    : throw new InvalidDataException("Debris.toHover token was not pre-resolved: " + token));

            // CLR setters may touch NetFields-backed Chunk members; keep the prepared object clean.
            debris.NetFields.MarkClean();
            DungeonNetFieldsSnapshot restoredNetFields = DungeonDebrisNetFieldsCodec.Capture(debris);
            DungeonNetFieldsSnapshot expectedNetFields = DungeonDebrisNetFieldsCodec.FromDto(saved);
            if (!string.Equals(restoredNetFields.Schema, expectedNetFields.Schema, StringComparison.Ordinal)
                || !string.Equals(restoredNetFields.Payload, expectedNetFields.Payload, StringComparison.Ordinal)
                || !string.Equals(restoredNetFields.Sha256, expectedNetFields.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("Prepared Debris NetFields state differs from the saved payload.");

            DungeonDebrisClrState restoredClr = DungeonDebrisClrStateCodec.Capture(
                debris, typeof(Debris), typeof(Chunk), DungeonDebrisHoverReference.Capture);
            if (!string.Equals(DungeonDebrisClrStateCodec.Serialize(restoredClr), saved.Payload, StringComparison.Ordinal))
                throw new InvalidDataException("Prepared Debris CLR state differs from the saved payload.");

            prepared.Add(new PreparedEntry(order, guid, saved.Key, debris));
        }

        return new PreparedRestore(location, Array.AsReadOnly(prepared.ToArray()),
            elementsField, elements, addMethod, elementsCountMethod);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (!prepared.HasChanges) return;
        if (prepared.Location.debris.Count != 0)
            throw new InvalidOperationException("Debris NetCollection changed after preflight.");
        if (prepared.ElementsCountMethod == null || prepared.Elements == null
            || (int)(prepared.ElementsCountMethod.Invoke(prepared.Elements, null) ?? -1) != 0)
            throw new InvalidOperationException("Debris NetGuidDictionary changed after preflight.");

        for (int i = 0; i < prepared.Entries.Count; i++)
        {
            PreparedEntry entry = prepared.Entries[i];
            prepared.AttemptedCount = i + 1;
            AddWithGuid(prepared, entry.Guid, entry.Entity);

            if (!prepared.Location.debris.ContainsGuid(entry.Guid)
                || prepared.Location.debris.GuidOf(entry.Entity) != entry.Guid
                || !ReferenceEquals(prepared.Location.debris[i], entry.Entity))
                throw new InvalidOperationException("Debris NetCollection did not preserve the saved GUID and order.");
        }

        if (!Verify(prepared))
            throw new InvalidOperationException("Debris NetCollection membership verification failed.");
    }

    public static int CountAdditions(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.Entries.Count;
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (!prepared.HasChanges) return true;
        if (prepared.Location.debris.Count != prepared.Entries.Count)
            return false;
        MethodInfo elementsCountMethod = prepared.ElementsCountMethod
            ?? throw new InvalidOperationException("Debris NetGuidDictionary.Count() metadata was not preflighted.");
        object elements = prepared.Elements
            ?? throw new InvalidOperationException("Debris NetGuidDictionary was not preflighted.");
        if ((int)(elementsCountMethod.Invoke(elements, null)
            ?? throw new InvalidOperationException("Debris NetGuidDictionary.Count() returned null.")) != prepared.Entries.Count)
            return false;

        for (int i = 0; i < prepared.Entries.Count; i++)
        {
            PreparedEntry entry = prepared.Entries[i];
            if (!ReferenceEquals(prepared.Location.debris[i], entry.Entity)
                || !prepared.Location.debris.ContainsGuid(entry.Guid)
                || prepared.Location.debris.GuidOf(entry.Entity) != entry.Guid)
                return false;
        }
        return true;
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (!prepared.HasChanges) return;

        int lastAttempted = Math.Min(prepared.AttemptedCount, prepared.Entries.Count) - 1;
        for (int i = lastAttempted; i >= 0; i--)
        {
            Guid guid = prepared.Entries[i].Guid;
            if (prepared.Location.debris.ContainsGuid(guid))
            {
                prepared.Location.debris.Remove(guid);
                if (prepared.Location.debris.ContainsGuid(guid))
                    throw new InvalidOperationException("Debris NetCollection rollback could not remove GUID " + guid.ToString("N"));
            }
        }

        if (prepared.Location.debris.Count != 0)
            throw new InvalidOperationException("Debris NetCollection rollback did not restore the original empty collection.");
        MethodInfo elementsCountMethod = prepared.ElementsCountMethod
            ?? throw new InvalidOperationException("Debris NetGuidDictionary.Count() metadata was not preflighted.");
        object elements = prepared.Elements
            ?? throw new InvalidOperationException("Debris NetGuidDictionary was not preflighted.");
        if ((int)(elementsCountMethod.Invoke(elements, null)
            ?? throw new InvalidOperationException("Debris NetGuidDictionary.Count() returned null.")) != 0)
            throw new InvalidOperationException("Debris NetGuidDictionary rollback left hidden entries behind.");
        foreach (PreparedEntry entry in prepared.Entries)
        {
            if (prepared.Location.debris.ContainsGuid(entry.Guid))
                throw new InvalidOperationException("Debris NetCollection rollback left a saved GUID behind.");
        }
        prepared.AttemptedCount = 0;
    }

    public static bool VerifyRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (!prepared.HasChanges) return true;
        if (prepared.Location.debris.Count != 0) return false;
        if (prepared.ElementsCountMethod == null || prepared.Elements == null) return false;
        if ((int)(prepared.ElementsCountMethod.Invoke(prepared.Elements, null) ?? -1) != 0) return false;
        return prepared.Entries.All(entry => !prepared.Location.debris.ContainsGuid(entry.Guid));
    }

    private static (FieldInfo ElementsField, object Elements, MethodInfo AddMethod, MethodInfo ElementsCountMethod) ResolveAddWithGuid(
        Netcode.NetCollection<Debris> collection)
    {
        Type collectionType = collection.GetType();
        FieldInfo elementsField = collectionType.GetField(
            "elements", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            ?? throw new NotSupportedException("NetCollection.elements field metadata is unavailable.");
        object elements = elementsField.GetValue(collection)
            ?? throw new NotSupportedException("NetCollection.elements dictionary is null.");
        MethodInfo add = elements.GetType().GetMethod(
            "Add", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(Guid), typeof(Debris) }, null)
            ?? throw new NotSupportedException("NetGuidDictionary.Add(Guid, Debris) method metadata is unavailable.");
        MethodInfo elementsCount = elements.GetType().GetMethod(
            "Count", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, Type.EmptyTypes, null)
            ?? throw new NotSupportedException("NetGuidDictionary.Count() method metadata is unavailable.");
        if (elementsCount.ReturnType != typeof(int))
            throw new NotSupportedException("NetGuidDictionary.Count() return type changed.");
        return (elementsField, elements, add, elementsCount);
    }

    private static void AddWithGuid(PreparedRestore prepared, Guid guid, Debris debris)
    {
        FieldInfo elementsField = prepared.ElementsField
            ?? throw new InvalidOperationException("Debris NetCollection Add metadata was not preflighted.");
        object elements = prepared.Elements
            ?? throw new InvalidOperationException("Debris NetCollection elements dictionary was not preflighted.");
        MethodInfo add = prepared.AddMethod
            ?? throw new InvalidOperationException("Debris NetCollection Add method was not preflighted.");
        object? currentElements = elementsField.GetValue(prepared.Location.debris);
        if (!ReferenceEquals(currentElements, elements))
            throw new InvalidOperationException("Debris NetCollection elements dictionary changed after preflight.");

        try
        {
            add.Invoke(elements, new object[] { guid, debris });
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }
}
