using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>Captures primitive root values which otherwise have no named members.</summary>
internal static class DungeonEntityRootValue
{
    public static string? TryCapture(object value)
    {
        if (value == null) return null;
        Type type = value.GetType();
        if (value is string || type.IsPrimitive || value is decimal || value is Enum)
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        return null;
    }
}
