using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Netcode;
using StardewValley.Monsters;
using StardewValley.Network;

namespace QuickSave.Core;

internal sealed class DungeonNetFieldsSnapshot
{
    public DungeonNetFieldsSnapshot(string schema, string payload, string sha256)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        Payload = payload ?? throw new ArgumentNullException(nameof(payload));
        Sha256 = sha256 ?? throw new ArgumentNullException(nameof(sha256));
    }

    public string Schema { get; }
    public string Payload { get; }
    public string Sha256 { get; }
}

/// <summary>
/// Full-state snapshot for exact vanilla Monster NetFields. It fingerprints the ordered
/// NetFields object graph, rejects unknown field-change callbacks, and applies only to an
/// existing factory-created object of the exact same runtime type.
/// </summary>
internal static class DungeonMonsterNetFieldsCodec
{
    private static readonly string[] AllowedFieldChangeHandlers =
    {
        "OnLocationNameChanged",
        "OnStructureValueChanged"
    };

    public static DungeonNetFieldsSnapshot Capture(Monster monster)
    {
        if (monster == null) throw new ArgumentNullException(nameof(monster));
        if (monster.GetType().Assembly != typeof(Monster).Assembly)
            throw new NotSupportedException("NetFields snapshots are restricted to vanilla Monster types.");

        string schema = ComputeSchema(monster.NetFields, out HashSet<string> allowedTypes);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            monster.NetFields.WriteFull(writer);
            writer.Flush();
        }
        byte[] bytes = stream.ToArray();
        ValidatePayloadTypeNames(bytes, allowedTypes);
        if (bytes.Length == 0 || bytes.Length > DungeonNetFieldsPayloadContract.MaximumPayloadBytes)
            throw new NotSupportedException("Monster NetFields payload size is outside the supported bounds.");

        return new DungeonNetFieldsSnapshot(
            schema,
            Convert.ToBase64String(bytes),
            DungeonNetFieldsPayloadContract.ComputeSha256(bytes));
    }

    public static void ValidateFor(Monster monster, DungeonEntityDto saved)
    {
        if (monster == null) throw new ArgumentNullException(nameof(monster));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (monster.GetType().Assembly != typeof(Monster).Assembly
            || !string.Equals(saved.Collection, "characters", StringComparison.Ordinal)
            || !string.Equals(saved.TypeId, monster.GetType().AssemblyQualifiedName, StringComparison.Ordinal))
            throw new NotSupportedException("Monster NetFields restore requires the exact vanilla runtime type and characters collection.");

        byte[] bytes = DungeonNetFieldsPayloadContract.Validate(
            saved.NetworkStateFormat, saved.NetworkStateSchema,
            saved.NetworkStatePayload, saved.NetworkStateSha256,
            saved.Collection + "/" + saved.Key);
        string runtimeSchema = ComputeSchema(monster.NetFields, out HashSet<string> allowedTypes);
        if (!string.Equals(runtimeSchema, saved.NetworkStateSchema, StringComparison.Ordinal))
            throw new NotSupportedException("Monster NetFields schema changed at " + saved.Key + ".");
        ValidatePayloadTypeNames(bytes, allowedTypes);
        if (bytes.Length == 0)
            throw new InvalidDataException("Monster NetFields payload is empty at " + saved.Key + ".");
    }

    public static void Restore(Monster monster, DungeonNetFieldsSnapshot snapshot)
    {
        if (monster == null) throw new ArgumentNullException(nameof(monster));
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        if (monster.GetType().Assembly != typeof(Monster).Assembly)
            throw new NotSupportedException("Monster NetFields restore is restricted to vanilla runtime types.");

        string runtimeSchema = ComputeSchema(monster.NetFields, out HashSet<string> allowedTypes);
        if (!string.Equals(runtimeSchema, snapshot.Schema, StringComparison.Ordinal))
            throw new NotSupportedException("Monster NetFields schema mismatch during apply or rollback.");

        byte[] bytes = DungeonNetFieldsPayloadContract.Validate(
            DungeonNetFieldsPayloadContract.CurrentFormat, snapshot.Schema,
            snapshot.Payload, snapshot.Sha256, monster.GetType().FullName ?? "Monster");
        ValidatePayloadTypeNames(bytes, allowedTypes);

        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        NetVersion version = monster.NetFields.Root == null
            ? new NetClock().netVersion
            : monster.NetFields.Root.Clock.netVersion;
        monster.NetFields.ReadFull(reader, version);
        if (stream.Position != stream.Length)
            throw new InvalidDataException("Monster NetFields reader did not consume the complete payload.");
        monster.NetFields.MarkClean();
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
        Visit(fields, builder, visited, allowedTypeNames, 0);
        return DungeonNetFieldsPayloadContract.ComputeSha256(Encoding.UTF8.GetBytes(builder.ToString()));
    }

    private static void Visit(
        INetSerializable node, StringBuilder builder, HashSet<object> visited,
        HashSet<string> allowedTypeNames, int depth)
    {
        if (node == null) throw new NotSupportedException("Monster NetFields graph contains a null child.");
        if (depth > 64)
            throw new NotSupportedException("Monster NetFields graph exceeds the supported depth.");
        if (!visited.Add(node))
            throw new NotSupportedException("Monster NetFields graph contains a shared or cyclic node.");

        Type nodeType = node.GetType();
        if (nodeType.Assembly != typeof(Monster).Assembly
            && nodeType.Assembly != typeof(NetFields).Assembly)
            throw new NotSupportedException("Monster NetFields graph contains a non-vanilla runtime node: "
                + (nodeType.AssemblyQualifiedName ?? nodeType.FullName ?? nodeType.Name));
        AddAllowedType(nodeType, builder, allowedTypeNames);
        if (IsNetRefBase(nodeType))
        {
            PropertyInfo? valueProperty = nodeType.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
            object? targetValue = valueProperty?.GetValue(node);
            if (targetValue != null)
                AddAllowedType(targetValue.GetType(), builder, allowedTypeNames);
        }
        builder.Append(depth.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(':').Append(nodeType.AssemblyQualifiedName ?? nodeType.FullName ?? nodeType.Name)
            .Append(';');
        ValidateFieldCallbacks(node);

        MethodInfo? forEachChild = FindForEachChild(nodeType);
        if (forEachChild == null)
        {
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
            throw new NotSupportedException("Unable to inspect Monster NetFields child graph.", ex.InnerException ?? ex);
        }
        builder.Append('[').Append(children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(']');
        foreach (INetSerializable child in children)
            Visit(child, builder, visited, allowedTypeNames, depth + 1);
    }

    private static void AddAllowedType(Type type, StringBuilder builder, HashSet<string> allowedTypeNames)
    {
        string? fullName = type.FullName;
        if (!string.IsNullOrEmpty(fullName))
        {
            allowedTypeNames.Add(fullName);
            builder.Append("type:").Append(fullName).Append(';');
        }
        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            string? definitionName = definition.FullName;
            if (!string.IsNullOrEmpty(definitionName))
            {
                allowedTypeNames.Add(definitionName);
                builder.Append("generic-definition:").Append(definitionName).Append(';');
            }
            foreach (Type argument in type.GetGenericArguments())
                AddAllowedType(argument, builder, allowedTypeNames);
        }
    }

    private static bool IsNetRefBase(Type type)
    {
        for (Type? current = type; current != null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(NetRefBase<,>))
                return true;
        return false;
    }

    private static void ValidatePayloadTypeNames(byte[] bytes, HashSet<string> allowedTypeNames)
    {
        // Netcode writes Type.FullName strings with BinaryWriter.Write(string). Scan every
        // possible 7-bit string boundary and reject type-shaped strings not present in the
        // factory-created NetFields graph before ReadFull can resolve/instantiate them.
        for (int index = 0; index < bytes.Length; index++)
        {
            if (!TryRead7BitLength(bytes, index, out int length, out int prefixLength)
                || length <= 0 || length > 512 || index + prefixLength + length > bytes.Length)
                continue;
            string candidate;
            try { candidate = Encoding.UTF8.GetString(bytes, index + prefixLength, length); }
            catch { continue; }
            if (!LooksLikeTypeName(candidate))
                continue;
            if (!allowedTypeNames.Contains(candidate))
                throw new NotSupportedException("Monster NetFields payload contains a type outside the factory allow-list: " + candidate);
        }
    }

    private static bool TryRead7BitLength(byte[] bytes, int offset, out int value, out int bytesRead)
    {
        value = 0;
        bytesRead = 0;
        int shift = 0;
        while (shift < 35 && offset + bytesRead < bytes.Length)
        {
            byte current = bytes[offset + bytesRead++];
            value |= (current & 0x7F) << shift;
            if ((current & 0x80) == 0)
                return true;
            shift += 7;
        }
        return false;
    }

    private static bool LooksLikeTypeName(string value)
    {
        if (value.Length < 4 || value.Length > 512 || value.IndexOf('.') < 0)
            return false;
        foreach (char c in value)
            if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '+' || c == '`' || c == '[' || c == ']'))
                return false;
        return true;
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
                    throw new NotSupportedException("Monster NetFields contains an XML-backed NetRef serializer.");
            }
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(NetFieldBase<,>))
                continue;

            ValidateCallbackField(node, type, "fieldChangeEvent");
            ValidateCallbackField(node, type, "fieldChangeVisibleEvent");
            return;
        }
    }

    private static void ValidateCallbackField(INetSerializable node, Type declaringType, string fieldName)
    {
        FieldInfo? field = declaringType.GetField(
            fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (field == null)
            throw new NotSupportedException("NetField callback metadata is unavailable: " + fieldName);
        if (field.GetValue(node) is not Delegate callbacks)
            return;

        foreach (Delegate callback in callbacks.GetInvocationList())
        {
            Type? owner = callback.Method.DeclaringType;
            bool allowed = owner == typeof(NetLocationRef)
                && Array.IndexOf(AllowedFieldChangeHandlers, callback.Method.Name) >= 0;
            if (!allowed)
                throw new NotSupportedException("Monster NetFields contains an unreviewed callback: "
                    + (owner?.FullName ?? "unknown") + "." + callback.Method.Name);
        }
    }
}
