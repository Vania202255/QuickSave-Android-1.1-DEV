using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Netcode;
using StardewValley;
using StardewValley.Monsters;
using System.Runtime.CompilerServices;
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
    public static DungeonNetFieldsSnapshot Capture(Monster monster)
    {
        if (monster == null) throw new ArgumentNullException(nameof(monster));
        if (monster.GetType().Assembly != typeof(Monster).Assembly)
            throw new NotSupportedException("NetFields snapshots are restricted to vanilla Monster types.");

        string schema = ComputeSchema(monster.NetFields, monster, out HashSet<string> allowedTypes);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            monster.NetFields.WriteFull(writer);
            writer.Flush();
        }
        byte[] bytes = stream.ToArray();
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(bytes, allowedTypes);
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
        string runtimeSchema = ComputeSchema(monster.NetFields, monster, out HashSet<string> allowedTypes);
        if (!string.Equals(runtimeSchema, saved.NetworkStateSchema, StringComparison.Ordinal))
            throw new NotSupportedException("Monster NetFields schema changed at " + saved.Key + ".");
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(bytes, allowedTypes);
        if (bytes.Length == 0)
            throw new InvalidDataException("Monster NetFields payload is empty at " + saved.Key + ".");
    }

    public static void Restore(Monster monster, DungeonNetFieldsSnapshot snapshot)
    {
        if (monster == null) throw new ArgumentNullException(nameof(monster));
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        if (monster.GetType().Assembly != typeof(Monster).Assembly)
            throw new NotSupportedException("Monster NetFields restore is restricted to vanilla runtime types.");

        string runtimeSchema = ComputeSchema(monster.NetFields, monster, out HashSet<string> allowedTypes);
        if (!string.Equals(runtimeSchema, snapshot.Schema, StringComparison.Ordinal))
            throw new NotSupportedException("Monster NetFields schema mismatch during apply or rollback.");

        byte[] bytes = DungeonNetFieldsPayloadContract.Validate(
            DungeonNetFieldsPayloadContract.CurrentFormat, snapshot.Schema,
            snapshot.Payload, snapshot.Sha256, monster.GetType().FullName ?? "Monster");
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(bytes, allowedTypes);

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

    private static string ComputeSchema(NetFields fields, object owner, out HashSet<string> allowedTypeNames)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        if (!ReferenceEquals(fields.Owner, owner))
            throw new NotSupportedException("Monster NetFields root owner does not match the exact Monster instance.");
        var builder = new StringBuilder();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        allowedTypeNames = new HashSet<string>(StringComparer.Ordinal);
        Visit(fields, builder, visited, allowedTypeNames, owner, 0);
        return DungeonNetFieldsPayloadContract.ComputeSha256(Encoding.UTF8.GetBytes(builder.ToString()));
    }

    private static void Visit(
        INetSerializable node, StringBuilder builder, HashSet<object> visited,
        HashSet<string> allowedTypeNames, object owner, int depth)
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
        ValidateFieldCallbacks(node, owner);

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
            Visit(child, builder, visited, allowedTypeNames, owner, depth + 1);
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

    private static void ValidateFieldCallbacks(INetSerializable node, object owner)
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
                FieldInfo? conflictResolve = type.GetField(
                    "OnConflictResolve", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (conflictResolve == null)
                    throw new NotSupportedException("NetRef conflict callback metadata is unavailable.");
                if (conflictResolve.GetValue(node) is Delegate)
                    throw new NotSupportedException("Monster NetFields contains an unreviewed NetRef conflict callback.");
            }
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(NetFieldBase<,>))
                continue;

            ValidateCallbackField(node, type, "fieldChangeEvent", owner);
            ValidateCallbackField(node, type, "fieldChangeVisibleEvent", owner);
            return;
        }
    }

    /// <summary>
    /// Stardew 1.6.15.3 NetLocationRef callbacks are safe only on the exact
    /// locationName/isStructure NetField owned by the same NetLocationRef instance.
    /// Their IL must only set that instance's _dirty flag to true.
    /// </summary>
    private static bool IsReviewedNetLocationRefCallback(INetSerializable node, Delegate callback)
    {
        if (callback.Target == null || callback.Target.GetType() != typeof(NetLocationRef))
            return false;
        var locationRef = (NetLocationRef)callback.Target;
        bool isLocationName = node.GetType() == typeof(NetString)
            && ReferenceEquals(locationRef.locationName, node);
        bool isStructure = node.GetType() == typeof(NetBool)
            && ReferenceEquals(locationRef.isStructure, node);
        if (!isLocationName && !isStructure)
            return false;

        MethodInfo method = callback.Method;
        if (method.DeclaringType != typeof(NetLocationRef) || method.IsStatic || !method.IsPrivate
            || method.ReturnType != typeof(void)
            || !method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            return false;

        ParameterInfo[] parameters = method.GetParameters();
        Type fieldType = isLocationName ? typeof(NetString) : typeof(NetBool);
        Type valueType = isLocationName ? typeof(string) : typeof(bool);
        if (parameters.Length != 3 || parameters[0].ParameterType != fieldType
            || parameters[1].ParameterType != valueType || parameters[2].ParameterType != valueType)
            return false;

        MethodBody? body = method.GetMethodBody();
        byte[]? il = body?.GetILAsByteArray();
        // ldarg.0; ldc.i4.1; stfld NetLocationRef._dirty; ret.
        if (body == null || body.LocalVariables.Count != 0 || body.ExceptionHandlingClauses.Count != 0
            || il == null || il.Length != 8
            || il[0] != 0x02 || il[1] != 0x17 || il[2] != 0x7d || il[7] != 0x2a)
            return false;

        try
        {
            FieldInfo? dirty = method.Module.ResolveField(BitConverter.ToInt32(il, 3)) as FieldInfo;
            return dirty != null && dirty.DeclaringType == typeof(NetLocationRef)
                && dirty.Name == "_dirty" && dirty.FieldType == typeof(bool) && !dirty.IsStatic;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException
            || ex is BadImageFormatException || ex is NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// The 1.6.15.3 Character sprite callback is safe only for its exact sprite NetRef,
    /// when the compiler-generated delegate is bound to this same Monster instance and
    /// its IL does nothing beyond assigning AnimatedSprite.Owner and clearing that
    /// Character's cached position. A changed method body fails closed until re-audited.
    /// </summary>
    private static bool IsReviewedCharacterSpriteCallback(
        INetSerializable node, Delegate callback, object owner)
    {
        if (owner is not Character character || !ReferenceEquals(callback.Target, character))
            return false;
        if (node.GetType() != typeof(NetRef<AnimatedSprite>))
            return false;

        PropertyInfo? nameProperty = node.GetType().GetProperty(
            "Name", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        string? nodeName = nameProperty?.GetValue(node) as string;
        if (nodeName == null || !nodeName.EndsWith(": sprite", StringComparison.Ordinal))
            return false;

        MethodInfo method = callback.Method;
        if (method.DeclaringType != typeof(Character) || method.IsStatic || !method.IsPrivate
            || method.ReturnType != typeof(void)
            || !method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            return false;

        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length != 3
            || parameters[0].ParameterType != typeof(NetRef<AnimatedSprite>)
            || parameters[1].ParameterType != typeof(AnimatedSprite)
            || parameters[2].ParameterType != typeof(AnimatedSprite))
            return false;

        MethodBody? body = method.GetMethodBody();
        byte[]? il = body?.GetILAsByteArray();
        // IL_0000 ldarg.3; IL_0001 brfalse.s IL_000a; IL_0003 ldarg.3;
        // IL_0004 ldarg.0; IL_0005 callvirt AnimatedSprite.SetOwner(Character);
        // IL_000a ldarg.0; IL_000b call Character.ClearCachedPosition(); IL_0010 ret.
        if (body == null || body.LocalVariables.Count != 0 || body.ExceptionHandlingClauses.Count != 0
            || il == null || il.Length != 17
            || il[0] != 0x05 || il[1] != 0x2c || il[2] != 0x07
            || il[3] != 0x05 || il[4] != 0x02 || il[5] != 0x6f
            || il[10] != 0x02 || il[11] != 0x28 || il[16] != 0x2a)
            return false;

        try
        {
            MethodBase? setOwner = method.Module.ResolveMethod(BitConverter.ToInt32(il, 6));
            MethodBase? clearCachedPosition = method.Module.ResolveMethod(BitConverter.ToInt32(il, 12));
            if (setOwner is not MethodInfo setOwnerMethod
                || setOwnerMethod.DeclaringType != typeof(AnimatedSprite)
                || setOwnerMethod.Name != "SetOwner"
                || setOwnerMethod.ReturnType != typeof(void))
                return false;
            ParameterInfo[] setOwnerParameters = setOwnerMethod.GetParameters();
            if (setOwnerParameters.Length != 1 || setOwnerParameters[0].ParameterType != typeof(Character))
                return false;

            if (clearCachedPosition is not MethodInfo clearMethod
                || clearMethod.DeclaringType != typeof(Character)
                || clearMethod.Name != "ClearCachedPosition"
                || clearMethod.ReturnType != typeof(void)
                || clearMethod.GetParameters().Length != 0)
                return false;

            return true;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException
            || ex is BadImageFormatException || ex is NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Stardew 1.6.15.3 NetPosition callbacks are accepted only when bound to the
    /// exact Character.position instance in the same root graph. Their IL and
    /// field targets are checked, and public forwarding events must have no
    /// external subscribers before a restore is allowed.
    /// </summary>
    private static bool IsReviewedNetPositionCallback(
        INetSerializable node, Delegate callback, object rootOwner, string fieldName)
    {
        Type? netPositionType = typeof(Character).Assembly.GetType(
            "StardewValley.Network.NetPosition", throwOnError: false);
        if (netPositionType == null || rootOwner is not Character character
            || callback.Target == null || callback.Target.GetType() != netPositionType)
            return false;
        object position = callback.Target;
        FieldInfo? characterPosition = character.GetType().GetField(
            "position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (characterPosition == null || !ReferenceEquals(characterPosition.GetValue(character), position))
            return false;

        FieldInfo? changedEvent = netPositionType.GetField(
            "fieldChangeEvent", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        FieldInfo? visibleEvent = netPositionType.GetField(
            "fieldChangeVisibleEvent", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (changedEvent == null || visibleEvent == null
            || changedEvent.GetValue(position) is Delegate
            || visibleEvent.GetValue(position) is Delegate)
            return false;

        FieldInfo? positionField = null;
        for (Type? current = position.GetType(); current != null && positionField == null; current = current.BaseType)
            positionField = current.GetField("Field", BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        object? netVector = positionField?.GetValue(position);
        FieldInfo? movingField = netPositionType.GetField(
            "moving", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        object? moving = movingField?.GetValue(position);
        if (netVector == null || moving == null)
            return false;

        MethodInfo method = callback.Method;
        if (!string.Equals(method.DeclaringType?.FullName, "StardewValley.Network.NetPosition", StringComparison.Ordinal)
            || method.IsStatic || !method.IsPrivate || method.ReturnType != typeof(void)
            || !method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            return false;

        ParameterInfo[] parameters = method.GetParameters();
        bool isPositionVector = string.Equals(node.GetType().FullName, "Netcode.NetVector2", StringComparison.Ordinal) && ReferenceEquals(netVector, node);
        bool isMoving = node.GetType() == typeof(NetBool) && ReferenceEquals(moving, node);

        if (isPositionVector && fieldName == "fieldChangeEvent"
            && method.Name == "<initNetFields>b__21_0"
            && parameters.Length == 3
            && string.Equals(parameters[0].ParameterType.FullName, "Netcode.NetVector2", StringComparison.Ordinal)
            && parameters[1].ParameterType == typeof(Microsoft.Xna.Framework.Vector2)
            && parameters[2].ParameterType == typeof(Microsoft.Xna.Framework.Vector2))
            return HasReviewedNetPositionChangedIl(method);

        if (isPositionVector && fieldName == "fieldChangeVisibleEvent"
            && method.Name == "<initNetFields>b__21_1"
            && parameters.Length == 3
            && string.Equals(parameters[0].ParameterType.FullName, "Netcode.NetVector2", StringComparison.Ordinal)
            && parameters[1].ParameterType == typeof(Microsoft.Xna.Framework.Vector2)
            && parameters[2].ParameterType == typeof(Microsoft.Xna.Framework.Vector2))
            return HasReviewedNetPositionVisibleIl(method);

        if (isMoving && fieldName == "fieldChangeEvent"
            && method.Name == "<initNetFields>b__21_2"
            && parameters.Length == 3
            && parameters[0].ParameterType == typeof(NetBool)
            && parameters[1].ParameterType == typeof(bool)
            && parameters[2].ParameterType == typeof(bool))
            return HasReviewedNetPositionMovingIl(method);

        return false;
    }

    private static bool HasReviewedNetPositionChangedIl(MethodInfo method)
    {
        MethodBody? body = method.GetMethodBody();
        byte[]? il = body?.GetILAsByteArray();
        if (body == null || body.LocalVariables.Count != 0 || body.ExceptionHandlingClauses.Count != 0
            || il == null || il.Length != 40
            || il[0] != 0x02 || il[1] != 0x28 || il[6] != 0x2c || il[8] != 0x02
            || il[9] != 0x7b || il[14] != 0x17 || il[15] != 0x6f
            || il[20] != 0x02 || il[21] != 0x7b || il[26] != 0x25
            || il[27] != 0x2d || il[29] != 0x26 || il[30] != 0x2a
            || il[31] != 0x02 || il[32] != 0x04 || il[33] != 0x05
            || il[34] != 0x6f || il[39] != 0x2a)
            return false;

        try
        {
            MethodBase? isMaster = method.Module.ResolveMethod(BitConverter.ToInt32(il, 2));
            FieldInfo? moving = method.Module.ResolveField(BitConverter.ToInt32(il, 10)) as FieldInfo;
            MethodBase? setValue = method.Module.ResolveMethod(BitConverter.ToInt32(il, 16));
            FieldInfo? forwardingEvent = method.Module.ResolveField(BitConverter.ToInt32(il, 22)) as FieldInfo;
            MethodBase? invoke = method.Module.ResolveMethod(BitConverter.ToInt32(il, 35));
            return isMaster is not null
                && string.Equals(isMaster.DeclaringType?.FullName, "StardewValley.Network.NetPosition", StringComparison.Ordinal)
                && isMaster.Name == "IsMaster" && isMaster.GetParameters().Length == 0
                && moving is not null && moving.DeclaringType == method.DeclaringType
                && moving.Name == "moving" && moving.FieldType == typeof(NetBool)
                && IsNetFieldSetter(setValue, "set_Value", typeof(bool), typeof(NetBool).FullName!, typeof(bool))
                && forwardingEvent is not null && forwardingEvent.DeclaringType == method.DeclaringType
                && forwardingEvent.Name == "fieldChangeEvent"
                && IsNetPositionVectorInvoke(invoke);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException
            || ex is BadImageFormatException || ex is NotSupportedException)
        {
            return false;
        }
    }

    private static bool HasReviewedNetPositionVisibleIl(MethodInfo method)
    {
        MethodBody? body = method.GetMethodBody();
        byte[]? il = body?.GetILAsByteArray();
        if (body == null || body.LocalVariables.Count != 0 || body.ExceptionHandlingClauses.Count != 0
            || il == null || il.Length != 20
            || il[0] != 0x02 || il[1] != 0x7b || il[6] != 0x25
            || il[7] != 0x2d || il[9] != 0x26 || il[10] != 0x2a
            || il[11] != 0x02 || il[12] != 0x04 || il[13] != 0x05
            || il[14] != 0x6f || il[19] != 0x2a)
            return false;

        try
        {
            FieldInfo? forwardingEvent = method.Module.ResolveField(BitConverter.ToInt32(il, 2)) as FieldInfo;
            MethodBase? invoke = method.Module.ResolveMethod(BitConverter.ToInt32(il, 15));
            return forwardingEvent is not null && forwardingEvent.DeclaringType == method.DeclaringType
                && forwardingEvent.Name == "fieldChangeVisibleEvent"
                && IsNetPositionVectorInvoke(invoke);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException
            || ex is BadImageFormatException || ex is NotSupportedException)
        {
            return false;
        }
    }

    private static bool HasReviewedNetPositionMovingIl(MethodInfo method)
    {
        MethodBody? body = method.GetMethodBody();
        byte[]? il = body?.GetILAsByteArray();
        if (body == null || body.LocalVariables.Count != 0 || body.ExceptionHandlingClauses.Count != 0
            || il == null || il.Length != 32
            || il[0] != 0x02 || il[1] != 0x28 || il[6] != 0x2d || il[8] != 0x02
            || il[9] != 0x7b || il[14] != 0x05 || il[15] != 0x2c
            || il[17] != 0x02 || il[18] != 0x7b || il[23] != 0x2b
            || il[25] != 0x16 || il[26] != 0x6f || il[31] != 0x2a)
            return false;

        try
        {
            MethodBase? isMaster = method.Module.ResolveMethod(BitConverter.ToInt32(il, 2));
            FieldInfo? netField = method.Module.ResolveField(BitConverter.ToInt32(il, 10)) as FieldInfo;
            FieldInfo? extrapolation = method.Module.ResolveField(BitConverter.ToInt32(il, 19)) as FieldInfo;
            MethodBase? setter = method.Module.ResolveMethod(BitConverter.ToInt32(il, 27));
            return isMaster is not null
                && string.Equals(isMaster.DeclaringType?.FullName, "StardewValley.Network.NetPosition", StringComparison.Ordinal)
                && isMaster.Name == "IsMaster" && isMaster.GetParameters().Length == 0
                && netField is not null && netField.Name == "Field" && string.Equals(netField.FieldType.FullName, "Netcode.NetVector2", StringComparison.Ordinal)
                && extrapolation is not null && extrapolation.DeclaringType == method.DeclaringType
                && extrapolation.Name == "ExtrapolationEnabled" && extrapolation.FieldType == typeof(bool)
                && IsNetFieldSetter(setter, "set_ExtrapolationEnabled",
                    typeof(Microsoft.Xna.Framework.Vector2), "Netcode.NetVector2", typeof(bool));
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException
            || ex is BadImageFormatException || ex is NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsNetFieldSetter(MethodBase? method, string name, Type valueType, string fieldTypeFullName, Type parameterType)
    {
        if (method is not MethodInfo info || info.Name != name || info.ReturnType != typeof(void)
            || info.DeclaringType == null || !info.DeclaringType.IsGenericType
            || info.DeclaringType.GetGenericTypeDefinition().FullName != "Netcode.NetFieldBase`2")
            return false;
        Type[] generic = info.DeclaringType.GetGenericArguments();
        ParameterInfo[] parameters = info.GetParameters();
        return generic.Length == 2 && generic[0] == valueType && string.Equals(generic[1].FullName, fieldTypeFullName, StringComparison.Ordinal)
            && parameters.Length == 1 && parameters[0].ParameterType == parameterType;
    }

    private static bool IsNetPositionVectorInvoke(MethodBase? method)
    {
        if (method is not MethodInfo info || info.Name != "Invoke"
            || info.ReturnType != typeof(void) || info.DeclaringType == null
            || !info.DeclaringType.IsGenericType
            || info.DeclaringType.GetGenericTypeDefinition().Name != "FieldChange`2")
            return false;
        Type[] generic = info.DeclaringType.GetGenericArguments();
        ParameterInfo[] parameters = info.GetParameters();
        return generic.Length == 2
            && string.Equals(generic[0].FullName, "StardewValley.Network.NetPosition", StringComparison.Ordinal)
            && generic[1] == typeof(Microsoft.Xna.Framework.Vector2)
            && parameters.Length == 3
            && string.Equals(parameters[0].ParameterType.FullName, "StardewValley.Network.NetPosition", StringComparison.Ordinal)
            && parameters[1].ParameterType == typeof(Microsoft.Xna.Framework.Vector2)
            && parameters[2].ParameterType == typeof(Microsoft.Xna.Framework.Vector2);
    }

    private static void ValidateCallbackField(INetSerializable node, Type declaringType, string fieldName, object rootOwner)
    {
        FieldInfo? field = declaringType.GetField(
            fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (field == null)
            throw new NotSupportedException("NetField callback metadata is unavailable: " + fieldName);
        if (field.GetValue(node) is not Delegate callbacks)
            return;

        foreach (Delegate callback in callbacks.GetInvocationList())
        {
            Type? callbackOwner = callback.Method.DeclaringType;
            bool allowed = fieldName == "fieldChangeVisibleEvent"
                && IsReviewedNetLocationRefCallback(node, callback);
            if (!allowed)
                allowed = IsReviewedNetPositionCallback(node, callback, rootOwner, fieldName);
            if (!allowed && fieldName == "fieldChangeEvent")
                allowed = IsReviewedCharacterSpriteCallback(node, callback, rootOwner);
            if (!allowed)
                throw new NotSupportedException("Monster NetFields contains an unreviewed callback: "
                    + (callbackOwner?.FullName ?? "unknown") + "." + callback.Method.Name);
        }
    }
}
