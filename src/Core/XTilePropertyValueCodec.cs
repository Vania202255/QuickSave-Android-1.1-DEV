using System;
using System.Globalization;
using System.Reflection;

namespace QuickSave.Core;

/// <summary>Converts xTile PropertyValue wrappers to their native CLR values without referencing game assemblies.</summary>
internal static class XTilePropertyValueCodec
{
    public static object? Unwrap(object? value)
    {
        if (value == null || !string.Equals(value.GetType().FullName, "xTile.ObjectModel.PropertyValue", StringComparison.Ordinal))
            return value;

        // xTile exposes the native Type publicly but keeps its boxed value private.
        // Read the backing field so capture records System.Boolean/Int32/Single/String,
        // not the wrapper type xTile.ObjectModel.PropertyValue.
        FieldInfo? field = value.GetType().GetField("m_value", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field != null)
        {
            object? nativeValue = field.GetValue(value);
            if (nativeValue == null || nativeValue is string || nativeValue is bool || nativeValue is int || nativeValue is float)
                return nativeValue;
            throw new InvalidOperationException("Unsupported xTile PropertyValue native type: " + nativeValue.GetType().FullName);
        }

        PropertyInfo? typeProperty = value.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
        Type? nativeType = typeProperty?.GetValue(value) as Type;
        string? text = value.ToString();
        if (nativeType == typeof(string)) return text;
        if (nativeType == typeof(bool) && bool.TryParse(text, out bool boolean)) return boolean;
        if (nativeType == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer)) return integer;
        if (nativeType == typeof(float) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float single) && !float.IsNaN(single) && !float.IsInfinity(single)) return single;
        throw new InvalidOperationException("Unsupported or unreadable xTile PropertyValue native type: " + (nativeType?.FullName ?? "unknown"));
    }
}
