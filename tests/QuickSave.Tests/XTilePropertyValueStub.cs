using System;
using System.Globalization;

namespace xTile.ObjectModel;

/// <summary>Minimal test double matching xTile's public type name and private backing field shape.</summary>
public sealed class PropertyValue
{
    private readonly object m_value;

    public Type Type => this.m_value.GetType();

    public PropertyValue(string value) => this.m_value = value;
    public PropertyValue(bool value) => this.m_value = value;
    public PropertyValue(int value) => this.m_value = value;
    public PropertyValue(float value) => this.m_value = value;
    public PropertyValue(object value) => this.m_value = value;

    public override string ToString() => Convert.ToString(this.m_value, CultureInfo.InvariantCulture) ?? string.Empty;
}
