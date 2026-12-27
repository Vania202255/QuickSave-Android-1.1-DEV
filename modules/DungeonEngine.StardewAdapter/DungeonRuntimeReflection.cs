using System;
using System.Reflection;

namespace QuickSave.DungeonEngine.StardewAdapter;

internal static class DungeonRuntimeReflection
{
    private const BindingFlags Members =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static object? ReadMember(object? target, string name)
    {
        if (target == null)
            return null;
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A member name is required.", nameof(name));

        for (Type? current = target.GetType(); current != null; current = current.BaseType)
        {
            PropertyInfo? property = current.GetProperty(name, Members | BindingFlags.DeclaredOnly);
            if (property != null && property.GetIndexParameters().Length == 0)
            {
                MethodInfo? getter = property.GetGetMethod(nonPublic: true);
                if (getter != null)
                    return property.GetValue(target);
            }

            FieldInfo? field = current.GetField(name, Members | BindingFlags.DeclaredOnly);
            if (field != null)
                return field.GetValue(target);
        }
        return null;
    }

    public static object? UnwrapNetFieldValue(object? value)
    {
        if (value == null)
            return null;

        bool isNetField = false;
        for (Type? current = value.GetType(); current != null; current = current.BaseType)
        {
            string? name = current.FullName;
            if (string.Equals(name, "Netcode.NetFieldBase", StringComparison.Ordinal)
                || (name != null && name.StartsWith("Netcode.NetField", StringComparison.Ordinal)))
            {
                isNetField = true;
                break;
            }
        }

        if (!isNetField)
            return value;

        PropertyInfo property = value.GetType().GetProperty("Value", Members)
            ?? throw new MissingMemberException(value.GetType().FullName, "Value");
        return property.GetValue(value);
    }

    public static FieldInfo FindField(Type type, string name)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            FieldInfo? field = current.GetField(name, Members | BindingFlags.DeclaredOnly);
            if (field != null)
                return field;
        }
        throw new MissingFieldException(type.FullName, name);
    }

    public static void DisposeMapContent(object location)
    {
        object? content = ReadMember(location, "mapContent");
        if (content == null)
            return;
        if (content is IDisposable disposable)
        {
            disposable.Dispose();
            return;
        }

        MethodInfo? dispose = content.GetType().GetMethod("Dispose", Members,
            binder: null, types: Type.EmptyTypes, modifiers: null);
        if (dispose == null)
            throw new MissingMethodException(content.GetType().FullName, "Dispose()");
        dispose.Invoke(content, null);
    }
}
