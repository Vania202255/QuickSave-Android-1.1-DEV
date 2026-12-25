using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.ExceptionServices;
using Netcode;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Full-state snapshot for exact vanilla Debris NetFields. It fingerprints the ordered
/// NetFields object graph, rejects unknown field-change callbacks, and applies only to an
/// fresh object of the exact vanilla runtime type during preflight.
/// </summary>
internal static class DungeonDebrisNetFieldsCodec
{
    public static DungeonNetFieldsSnapshot Capture(Debris debris)
    {
        if (debris == null) throw new ArgumentNullException(nameof(debris));
        if (debris.GetType() != typeof(Debris))
            throw new NotSupportedException("NetFields snapshots are restricted to the exact vanilla Debris type.");

        string schema = ComputeSchema(debris.NetFields, out HashSet<string> allowedTypes);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            debris.NetFields.WriteFull(writer);
            writer.Flush();
        }
        byte[] bytes = stream.ToArray();
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(bytes, allowedTypes);
        if (bytes.Length == 0 || bytes.Length > DungeonNetFieldsPayloadContract.MaximumPayloadBytes)
            throw new NotSupportedException("Debris NetFields payload size is outside the supported bounds.");

        return new DungeonNetFieldsSnapshot(
            schema,
            Convert.ToBase64String(bytes),
            DungeonNetFieldsPayloadContract.ComputeSha256(bytes));
    }

    public static void ValidateFor(Debris debris, DungeonEntityDto saved)
    {
        if (debris == null) throw new ArgumentNullException(nameof(debris));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (debris.GetType() != typeof(Debris)
            || !string.Equals(saved.Collection, "debris", StringComparison.Ordinal)
            || !string.Equals(saved.TypeId, debris.GetType().AssemblyQualifiedName, StringComparison.Ordinal))
            throw new NotSupportedException("Debris NetFields restore requires the exact vanilla runtime type and debris collection.");

        byte[] bytes = DungeonNetFieldsPayloadContract.Validate(
            saved.NetworkStateFormat, saved.NetworkStateSchema,
            saved.NetworkStatePayload, saved.NetworkStateSha256,
            saved.Collection + "/" + saved.Key);
        string runtimeSchema = ComputeSchema(debris.NetFields, out HashSet<string> allowedTypes);
        if (!string.Equals(runtimeSchema, saved.NetworkStateSchema, StringComparison.Ordinal))
            throw new NotSupportedException("Debris NetFields schema changed at " + saved.Key + ".");
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(bytes, allowedTypes);
        if (bytes.Length == 0)
            throw new InvalidDataException("Debris NetFields payload is empty at " + saved.Key + ".");
    }

    public static void Restore(Debris debris, DungeonNetFieldsSnapshot snapshot)
    {
        if (debris == null) throw new ArgumentNullException(nameof(debris));
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        if (debris.GetType() != typeof(Debris))
            throw new NotSupportedException("Debris NetFields restore is restricted to vanilla runtime types.");

        string runtimeSchema = ComputeSchema(debris.NetFields, out HashSet<string> allowedTypes);
        if (!string.Equals(runtimeSchema, snapshot.Schema, StringComparison.Ordinal))
            throw new NotSupportedException("Debris NetFields schema mismatch during apply or rollback.");

        byte[] bytes = DungeonNetFieldsPayloadContract.Validate(
            DungeonNetFieldsPayloadContract.CurrentFormat, snapshot.Schema,
            snapshot.Payload, snapshot.Sha256, debris.GetType().FullName ?? "Debris");
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(bytes, allowedTypes);

        ReadFullPreservingGlobalRandom(debris, bytes);
        NormalizeChunkAppendPosition(debris);
        debris.NetFields.MarkClean();

        DungeonNetFieldsSnapshot roundTrip = Capture(debris);
        if (!string.Equals(roundTrip.Schema, snapshot.Schema, StringComparison.Ordinal)
            || !string.Equals(roundTrip.Payload, snapshot.Payload, StringComparison.Ordinal)
            || !string.Equals(roundTrip.Sha256, snapshot.Sha256, StringComparison.Ordinal))
            throw new InvalidDataException("Debris NetFields full-state round-trip changed the saved payload.");
    }

    public static DungeonNetFieldsSnapshot FromDto(DungeonEntityDto saved)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        _ = DungeonNetFieldsPayloadContract.Validate(
            saved.NetworkStateFormat, saved.NetworkStateSchema,
            saved.NetworkStatePayload, saved.NetworkStateSha256,
            saved.Collection + "/" + saved.Key);
        return new DungeonNetFieldsSnapshot(
            saved.NetworkStateSchema, saved.NetworkStatePayload, saved.NetworkStateSha256);
    }

    private static string ComputeSchema(NetFields fields, out HashSet<string> allowedTypeNames)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        var builder = new StringBuilder();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        allowedTypeNames = new HashSet<string>(StringComparer.Ordinal);
        AddAssemblyAllowedTypes(typeof(Debris).Assembly, builder, allowedTypeNames);
        AddAssemblyAllowedTypes(typeof(NetFields).Assembly, builder, allowedTypeNames);
        Visit(fields, builder, visited, allowedTypeNames, 0, includeInSchema: true);
        return DungeonNetFieldsPayloadContract.ComputeSha256(Encoding.UTF8.GetBytes(builder.ToString()));
    }

    private static void AddAssemblyAllowedTypes(
        Assembly assembly, StringBuilder builder, HashSet<string> allowedTypeNames)
    {
        try
        {
            foreach (Type type in assembly.GetTypes())
                AddAllowedType(type, builder, allowedTypeNames, includeInSchema: false);
        }
        catch (ReflectionTypeLoadException ex)
        {
            foreach (Type? type in ex.Types)
            {
                if (type != null)
                    AddAllowedType(type, builder, allowedTypeNames, includeInSchema: false);
            }
        }
        catch (FileNotFoundException)
        {
            // The probe runner may not have Android-only reference assemblies. Runtime capture
            // still validates every type actually present in the Debris NetFields graph.
        }
        catch (FileLoadException)
        {
            // Same conservative fallback as above; actual nested graph validation remains strict.
        }
    }

    private static void Visit(
        INetSerializable node, StringBuilder builder, HashSet<object> visited,
        HashSet<string> allowedTypeNames, int depth, bool includeInSchema)
    {
        if (node == null) throw new NotSupportedException("Debris NetFields graph contains a null child.");
        if (depth > 64)
            throw new NotSupportedException("Debris NetFields graph exceeds the supported depth.");
        if (!visited.Add(node))
            throw new NotSupportedException("Debris NetFields graph contains a shared or cyclic node.");

        Type nodeType = node.GetType();
        if (nodeType.Assembly != typeof(Debris).Assembly
            && nodeType.Assembly != typeof(NetFields).Assembly)
            throw new NotSupportedException("Debris NetFields graph contains a non-vanilla runtime node: "
                + (nodeType.AssemblyQualifiedName ?? nodeType.FullName ?? nodeType.Name));
        AddAllowedType(nodeType, builder, allowedTypeNames, includeInSchema);
        if (IsNetRefBase(nodeType))
        {
            PropertyInfo? valueProperty = nodeType.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
            object? targetValue = valueProperty?.GetValue(node);
            if (targetValue != null)
            {
                if (targetValue.GetType().Assembly != typeof(Debris).Assembly)
                    throw new NotSupportedException("Debris NetFields contains a modded or non-vanilla NetRef target: "
                        + targetValue.GetType().AssemblyQualifiedName);
                if (targetValue.GetType().GetConstructor(Type.EmptyTypes) == null)
                    throw new NotSupportedException("Debris NetFields target cannot be created by NetRef.ReadFull: "
                        + targetValue.GetType().FullName);
                AddAllowedType(targetValue.GetType(), builder, allowedTypeNames, includeInSchema: false);
            }
        }
        if (includeInSchema)
            builder.Append(depth.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(':').Append(nodeType.AssemblyQualifiedName ?? nodeType.FullName ?? nodeType.Name)
                .Append(';');
        ValidateFieldCallbacks(node);

        MethodInfo? forEachChild = FindForEachChild(nodeType);
        if (forEachChild == null)
        {
            if (includeInSchema)
                builder.Append("[]");
            return;
        }

        var children = new List<INetSerializable>();
        try
        {
            forEachChild.Invoke(node, new object[] { new Action<INetSerializable>(children.Add) });
        }
        catch (TargetInvocationException ex)
        {
            throw new NotSupportedException("Unable to inspect Debris NetFields child graph.", ex.InnerException ?? ex);
        }

        // A referenced Item's NetObjectList<Item> is variable in count and item type. Keep the collection
        // contract in the schema, but validate nested item graphs without hashing their contents.
        if (IsItemCollectionNode(nodeType))
        {
            if (includeInSchema)
                builder.Append("[item-collection]");
            foreach (INetSerializable child in children)
                Visit(child, builder, visited, allowedTypeNames, depth + 1, includeInSchema: false);
            return;
        }

        if (IsDebrisChunkCollectionNode(nodeType))
        {
            if (includeInSchema)
                builder.Append("[debris-chunk-collection]");
            foreach (INetSerializable child in children)
                Visit(child, builder, visited, allowedTypeNames, depth + 1, includeInSchema: false);
            return;
        }

        if (IsNetRefBase(nodeType))
        {
            if (includeInSchema)
                builder.Append("[dynamic-netref]");
            foreach (INetSerializable child in children)
                Visit(child, builder, visited, allowedTypeNames, depth + 1, includeInSchema: false);
            return;
        }

        if (includeInSchema)
            builder.Append('[').Append(children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(']');
        foreach (INetSerializable child in children)
            Visit(child, builder, visited, allowedTypeNames, depth + 1, includeInSchema);
    }

    private static bool IsDebrisChunkCollectionNode(Type type)
    {
        if (!type.IsGenericType
            || !type.GetGenericTypeDefinition().Name.StartsWith("NetObjectShrinkList", StringComparison.Ordinal))
            return false;
        Type[] arguments = type.GetGenericArguments();
        return arguments.Length == 1 && arguments[0] == typeof(Chunk);
    }

    private static bool IsItemCollectionNode(Type type)
    {
        if (!type.IsGenericType
            || !type.GetGenericTypeDefinition().Name.StartsWith("NetObjectList", StringComparison.Ordinal))
            return false;
        Type[] arguments = type.GetGenericArguments();
        return arguments.Length == 1 && typeof(Item).IsAssignableFrom(arguments[0]);
    }

    private static void AddAllowedType(
        Type type, StringBuilder builder, HashSet<string> allowedTypeNames, bool includeInSchema)
    {
        string? fullName = type.FullName;
        if (!string.IsNullOrEmpty(fullName))
        {
            allowedTypeNames.Add(fullName);
            if (includeInSchema)
                builder.Append("type:").Append(fullName).Append(';');
        }
        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            string? definitionName = definition.FullName;
            if (!string.IsNullOrEmpty(definitionName))
            {
                allowedTypeNames.Add(definitionName);
                if (includeInSchema)
                    builder.Append("generic-definition:").Append(definitionName).Append(';');
            }
            foreach (Type argument in type.GetGenericArguments())
                AddAllowedType(argument, builder, allowedTypeNames, includeInSchema);
        }
    }

    private static bool IsNetRefBase(Type type)
    {
        for (Type? current = type; current != null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(NetRefBase<,>))
                return true;
        return false;
    }

    private static void ReadFullPreservingGlobalRandom(Debris debris, byte[] bytes)
    {
        Random random = Game1.random ?? throw new NotSupportedException("Game1.random is unavailable during Debris restore.");
        Random? recentRandom = Game1.recentMultiplayerRandom;
        DungeonRandomStateDto randomSnapshot = DungeonRandomStateAdapter.Capture(random);
        DungeonRandomStateDto? recentRandomSnapshot = recentRandom != null && !ReferenceEquals(recentRandom, random)
            ? DungeonRandomStateAdapter.Capture(recentRandom)
            : null;
        Exception? readFailure = null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            NetVersion version = debris.NetFields.Root == null
                ? new NetClock().netVersion
                : debris.NetFields.Root.Clock.netVersion;
            debris.NetFields.ReadFull(reader, version);
            if (stream.Position != stream.Length)
                throw new InvalidDataException("Debris NetFields reader did not consume the complete payload.");
        }
        catch (Exception ex)
        {
            readFailure = ex;
        }

        Exception? randomFailure = null;
        try
        {
            // Restore the original RNG objects even if a constructor unexpectedly replaced
            // a static reference; then fail closed on any reference change.
            DungeonRandomStateAdapter.Restore(random, randomSnapshot);
            if (recentRandom != null && !ReferenceEquals(recentRandom, random))
            {
                DungeonRandomStateDto savedRecentRandom = recentRandomSnapshot
                    ?? throw new InvalidOperationException("recentMultiplayerRandom snapshot is missing.");
                DungeonRandomStateAdapter.Restore(recentRandom, savedRecentRandom);
            }

            if (!ReferenceEquals(Game1.random, random))
                throw new InvalidOperationException("Game1.random reference changed during Debris NetFields restore.");
            if (!ReferenceEquals(Game1.recentMultiplayerRandom, recentRandom))
                throw new InvalidOperationException("Game1.recentMultiplayerRandom reference changed during Debris NetFields restore.");
            if (!DungeonRandomStateAdapter.Verify(random, randomSnapshot))
                throw new InvalidOperationException("Game1.random state changed after Debris NetFields restore.");

            if (recentRandom != null && !ReferenceEquals(recentRandom, random)
                && !DungeonRandomStateAdapter.Verify(recentRandom, recentRandomSnapshot!))
                throw new InvalidOperationException("Game1.recentMultiplayerRandom state changed after Debris NetFields restore.");
        }
        catch (Exception ex)
        {
            randomFailure = ex;
        }

        if (readFailure != null && randomFailure != null)
            throw new AggregateException("Debris NetFields read failed and Game1.random rollback also failed.",
                readFailure, randomFailure);
        if (readFailure != null)
            ExceptionDispatchInfo.Capture(readFailure).Throw();
        if (randomFailure != null)
            ExceptionDispatchInfo.Capture(randomFailure).Throw();
    }

    private static void NormalizeChunkAppendPosition(Debris debris)
    {
        PropertyInfo chunksProperty = typeof(Debris).GetProperty(
            "Chunks", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            ?? throw new NotSupportedException("Debris.Chunks property metadata is unavailable.");
        Type shrinkListType = chunksProperty.PropertyType;
        if (!shrinkListType.IsGenericType
            || shrinkListType.GetGenericTypeDefinition().Name != "NetObjectShrinkList`1"
            || shrinkListType.GetGenericArguments()[0] != typeof(Chunk))
            throw new NotSupportedException("Debris.Chunks runtime collection type changed.");

        object chunks = chunksProperty.GetValue(debris)
            ?? throw new NotSupportedException("Debris.Chunks collection is null.");
        FieldInfo arrayField = shrinkListType.GetField(
            "array", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            ?? throw new NotSupportedException("Debris Chunk NetArray field metadata is unavailable.");
        object array = arrayField.GetValue(chunks)
            ?? throw new NotSupportedException("Debris Chunk NetArray is null.");
        Type arrayType = array.GetType();
        if (!arrayType.IsGenericType || arrayType.GetGenericTypeDefinition().Name != "NetArray`2")
            throw new NotSupportedException("Debris Chunk NetArray runtime type changed.");
        Type[] arrayArguments = arrayType.GetGenericArguments();
        if (arrayArguments.Length != 2 || arrayArguments[0] != typeof(Chunk)
            || !arrayArguments[1].IsGenericType
            || arrayArguments[1].GetGenericTypeDefinition().Name != "NetRef`1"
            || arrayArguments[1].GetGenericArguments()[0] != typeof(Chunk))
            throw new NotSupportedException("Debris Chunk NetArray generic arguments changed.");

        FieldInfo appendPosition = arrayType.GetField(
            "appendPosition", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            ?? throw new NotSupportedException("NetArray appendPosition metadata is unavailable.");
        if (appendPosition.FieldType != typeof(int) || appendPosition.IsInitOnly)
            throw new NotSupportedException("NetArray appendPosition field layout changed.");
        PropertyInfo countProperty = arrayType.GetProperty(
            "Count", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new NotSupportedException("NetArray physical Count property is unavailable.");
        int physicalSlotCount = (int)(countProperty.GetValue(array)
            ?? throw new NotSupportedException("NetArray physical Count is null."));
        if (physicalSlotCount < 0)
            throw new InvalidDataException("NetArray physical slot count is negative.");

        appendPosition.SetValue(array, physicalSlotCount);
        if (!Equals(appendPosition.GetValue(array), physicalSlotCount))
            throw new InvalidOperationException("NetArray appendPosition normalization did not stick.");
    }

    private static MethodInfo? FindForEachChild(Type nodeType)
    {
        for (Type? type = nodeType; type != null; type = type.BaseType)
        {
            MethodInfo? method = type.GetMethod(
                "ForEachChild", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (method != null)
                return method;
        }
        return null;
    }

    private static void ValidateFieldCallbacks(INetSerializable node)
    {
        for (Type? type = node.GetType(); type != null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(NetRefBase<,>))
            {
                FieldInfo? serializer = type.GetField(
                    "Serializer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (serializer == null)
                    throw new NotSupportedException("NetRef serializer metadata is unavailable.");
                if (serializer.GetValue(node) != null)
                    throw new NotSupportedException("Debris NetFields contains an XML-backed NetRef serializer.");
                FieldInfo? conflictResolve = type.GetField(
                    "OnConflictResolve", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (conflictResolve == null)
                    throw new NotSupportedException("NetRef conflict callback metadata is unavailable.");
                if (conflictResolve.GetValue(node) is Delegate)
                    throw new NotSupportedException("Debris NetFields contains an unreviewed NetRef conflict callback.");
            }
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(NetFieldBase<,>))
                continue;

            ValidateCallbackField(node, type, "fieldChangeEvent");
            ValidateCallbackField(node, type, "fieldChangeVisibleEvent");
            return;
        }
    }

    private static bool IsNetRefTo(INetSerializable node, Type targetType)
    {
        Type nodeType = node.GetType();
        return IsNetRefBase(nodeType)
            && nodeType.IsGenericType
            && nodeType.GetGenericArguments().Length == 1
            && nodeType.GetGenericArguments()[0] == targetType;
    }

    private static void ValidateCallbackField(INetSerializable node, Type declaringType, string fieldName)
    {
        FieldInfo? field = declaringType.GetField(
            fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (field == null)
            throw new NotSupportedException("NetField callback metadata is unavailable: " + fieldName);
        if (field.GetValue(node) is not Delegate callbacks)
            return;

        object? nodeName = node.GetType().GetProperty("Name",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(node);
        Type? itemClosure = typeof(Item).GetNestedType("<>c", BindingFlags.Public | BindingFlags.NonPublic);
        foreach (Delegate callback in callbacks.GetInvocationList())
        {
            Type? owner = callback.Method.DeclaringType;
            bool allowedDebrisCallback = owner == typeof(Debris)
                && callback.Method.Name.StartsWith("<initNetFields>", StringComparison.Ordinal);
            // Stardew's Item.initNetFields attaches this exact fallback to Item.netName:
            // if the incoming value is null, it changes it to "Error Item"; otherwise it
            // leaves the value untouched. Scratch restore + payload equality rejects the
            // fallback case, so it cannot silently replace a valid saved item name.
            bool allowedNullNameFallback = owner == itemClosure
                && string.Equals(callback.Method.Name, "<initNetFields>b__56_1", StringComparison.Ordinal)
                && node is NetString
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: netName", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            // Item.itemId changes invalidate only derived QualifiedItemId/context-tag caches.
            bool allowedItemIdCacheInvalidation = owner == typeof(Item)
                && string.Equals(callback.Method.Name, "<initNetFields>b__56_0", StringComparison.Ordinal)
                && node is NetString
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: itemId", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            // Item.quality changes only invalidate the derived context-tag cache.
            bool allowedQualityCacheInvalidation = owner == typeof(Item)
                && string.Equals(callback.Method.Name, "<initNetFields>b__56_2", StringComparison.Ordinal)
                && node is NetInt
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: quality", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            // Object.bigCraftable changes invalidate only the derived qualified-ID/context-tag caches.
            bool allowedBigCraftableCacheInvalidation = owner == typeof(StardewValley.Object)
                && string.Equals(callback.Method.Name, "<initNetFields>b__246_2", StringComparison.Ordinal)
                && node is NetBool
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: bigCraftable", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            // These Object callbacks maintain only derived presence flags/caches.
            bool allowedHeldObjectPresenceCache = owner == typeof(StardewValley.Object)
                && string.Equals(callback.Method.Name, "<initNetFields>b__246_0", StringComparison.Ordinal)
                && IsNetRefTo(node, typeof(StardewValley.Object))
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: heldObject", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            bool allowedLightSourcePresenceCache = owner == typeof(StardewValley.Object)
                && string.Equals(callback.Method.Name, "<initNetFields>b__246_1", StringComparison.Ordinal)
                && IsNetRefTo(node, typeof(StardewValley.LightSource))
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: netLightSource", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            bool allowedPreserveTagInvalidation = owner == typeof(StardewValley.Object)
                && string.Equals(callback.Method.Name, "<initNetFields>b__246_4", StringComparison.Ordinal)
                && node.GetType().Name.StartsWith("NetNullableEnum", StringComparison.Ordinal)
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: preserve", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            bool allowedPreservedParentTagInvalidation = owner == typeof(StardewValley.Object)
                && string.Equals(callback.Method.Name, "<initNetFields>b__246_5", StringComparison.Ordinal)
                && node is NetString
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: preservedParentSheetIndex", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            object? signTextValue = node.GetType().GetProperty("Value",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(node);
            bool allowedEmptySignTextSanitizer = owner == typeof(StardewValley.Object)
                && string.Equals(callback.Method.Name, "<initNetFields>b__246_3", StringComparison.Ordinal)
                && node is NetString
                && string.Equals(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture), "Item: signText", StringComparison.Ordinal)
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal)
                && (signTextValue == null || string.IsNullOrEmpty(Convert.ToString(signTextValue,
                    System.Globalization.CultureInfo.InvariantCulture)));
            // Netcode.NetList uses these two callbacks to re-hook its backing NetArray and
            // forward element changes to its own collection events. They are required
            // collection bookkeeping, not gameplay callbacks.
            bool allowedNetListArrayHook = owner != null
                && owner.Assembly == typeof(NetFields).Assembly
                && owner.Name.StartsWith("NetList", StringComparison.Ordinal)
                && string.Equals(callback.Method.Name, "<.ctor>b__21_0", StringComparison.Ordinal)
                && node.GetType().Name.StartsWith("NetRef", StringComparison.Ordinal)
                && string.IsNullOrEmpty(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture))
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            bool allowedNetListElementHook = owner != null
                && owner.Assembly == typeof(NetFields).Assembly
                && owner.Name == "<>c__DisplayClass24_0"
                && owner.DeclaringType?.Name.StartsWith("NetList", StringComparison.Ordinal) == true
                && string.Equals(callback.Method.Name, "<hookField>b__0", StringComparison.Ordinal)
                && node.GetType().Name.StartsWith("NetRef", StringComparison.Ordinal)
                && string.IsNullOrEmpty(Convert.ToString(nodeName,
                    System.Globalization.CultureInfo.InvariantCulture))
                && string.Equals(fieldName, "fieldChangeVisibleEvent", StringComparison.Ordinal);
            if (!allowedDebrisCallback && !allowedNullNameFallback
                && !allowedItemIdCacheInvalidation && !allowedQualityCacheInvalidation
                && !allowedBigCraftableCacheInvalidation && !allowedHeldObjectPresenceCache
                && !allowedLightSourcePresenceCache && !allowedPreserveTagInvalidation
                && !allowedPreservedParentTagInvalidation && !allowedEmptySignTextSanitizer
                && !allowedNetListArrayHook && !allowedNetListElementHook)
                throw new NotSupportedException("Debris NetFields contains an unreviewed callback on "
                    + node.GetType().FullName + "[" + Convert.ToString(nodeName,
                        System.Globalization.CultureInfo.InvariantCulture) + "]." + fieldName + ": "
                    + (owner?.FullName ?? "unknown") + "." + callback.Method.Name);
        }
    }

}
