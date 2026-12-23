using System;
using System.Reflection;

namespace QuickSave.Core;

internal static class DungeonReflection
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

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
