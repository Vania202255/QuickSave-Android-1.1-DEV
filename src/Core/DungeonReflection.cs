using System;
using System.Reflection;

namespace QuickSave.Core;

internal static class DungeonReflection
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>
    /// Unwraps Stardew/Netcode NetField instances without confusing an ordinary object
    /// that happens to expose a Value property. A null NetField.Value is a real null value,
    /// not a reason to leak the wrapper object into a persisted DTO.
    /// </summary>
    public static object? UnwrapNetFieldValue(object? value)
    {
        if (value == null)
            return null;

        bool isNetField = false;
        for (Type? current = value.GetType(); current != null; current = current.BaseType)
        {
            string? fullName = current.FullName;
            if (string.Equals(fullName, "Netcode.NetFieldBase", StringComparison.Ordinal)
                || (fullName != null && fullName.StartsWith("Netcode.NetField" + ((char)96), StringComparison.Ordinal)))
            {
                isNetField = true;
                break;
            }
        }

        if (!isNetField)
            return value;

        PropertyInfo? valueProperty = value.GetType().GetProperty("Value", Members);
        if (valueProperty == null || valueProperty.GetIndexParameters().Length != 0
            || valueProperty.GetGetMethod(nonPublic: true) == null)
            throw new InvalidOperationException("NetField runtime type has no readable Value property: " + value.GetType().FullName);

        try
        {
            return valueProperty.GetValue(value);
        }
        catch (Exception ex)
        {
            Exception cause = ex is TargetInvocationException invocation && invocation.InnerException != null
                ? invocation.InnerException : ex;
            throw new InvalidOperationException("Unable to read NetField.Value on " + value.GetType().FullName, cause);
        }
    }

    public static object? ReadMember(object? target, string name)
    {
        if (target == null) return null;
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A member name is required.", nameof(name));

        Type type = target.GetType();
        PropertyInfo? property = type.GetProperty(name, Members);
        if (property != null && property.GetIndexParameters().Length == 0)
        {
            MethodInfo? getter = property.GetGetMethod(nonPublic: true);
            if (getter != null)
            {
                try
                {
                    return property.GetValue(target);
                }
                catch (Exception ex)
                {
                    FieldInfo? fallback = type.GetField(name, Members);
                    if (fallback != null)
                    {
                        try { return fallback.GetValue(target); }
                        catch (Exception fieldError)
                        {
                            throw new InvalidOperationException("Unable to read dungeon member " + type.FullName + "." + name, fieldError);
                        }
                    }
                    Exception cause = ex is TargetInvocationException invocation && invocation.InnerException != null
                        ? invocation.InnerException : ex;
                    throw new InvalidOperationException("Unable to read dungeon member " + type.FullName + "." + name, cause);
                }
            }
        }

        FieldInfo? field = type.GetField(name, Members);
        if (field == null) return null;
        try
        {
            return field.GetValue(target);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Unable to read dungeon member " + type.FullName + "." + name, ex);
        }
    }
}
