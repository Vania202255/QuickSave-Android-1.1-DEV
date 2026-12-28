using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Xml.Serialization;
using QuickSave.WorldSave;
using StardewValley;
using xTile;

namespace QuickSave.WorldSave.StardewAdapter;

public sealed class WorldFloorClrAuditResult
{
    public byte[] Payload { get; init; } = Array.Empty<byte>();
    public int PublicMemberCount { get; init; }
    public int UnverifiedMemberCount { get; init; }
}

public static class StardewWorldFloorClrAudit
{
    private const BindingFlags PublicInstance = BindingFlags.Instance | BindingFlags.Public;
    private const BindingFlags DeclaredInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static WorldFloorClrAuditResult Capture(GameLocation location, byte[] serializedState,
        byte[] netFieldsPayload, WorldFloorMapPayload? mapPayload, byte[] randomStatePayload)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        var members = new List<object>();
        int unverified = 0;

        for (Type? type = location.GetType(); type != null && typeof(GameLocation).IsAssignableFrom(type); type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(PublicInstance | BindingFlags.DeclaredOnly)
                .Where(field => !field.IsStatic && !field.IsLiteral)
                .OrderBy(field => field.Name, StringComparer.Ordinal))
            {
                object? value = null;
                try { value = field.GetValue(location); }
                catch { members.Add(new { declaringType=type.FullName, name=field.Name, memberKind="field", memberType=field.FieldType.FullName, route="READ_FAILED" }); unverified++; continue; }
                string route = Classify(field.FieldType, field.GetCustomAttribute<XmlIgnoreAttribute>() != null, value, out string? scalar, !field.IsInitOnly);
                if (route.StartsWith("UNVERIFIED", StringComparison.Ordinal)) unverified++;
                members.Add(new
                {
                    declaringType=type.FullName, name=field.Name, memberKind="field",
                    memberType=field.FieldType.FullName, writable=!field.IsInitOnly,
                    xmlIgnored=field.GetCustomAttribute<XmlIgnoreAttribute>() != null,
                    route, scalarValue=scalar
                });
            }

            foreach (PropertyInfo property in type.GetProperties(PublicInstance | BindingFlags.DeclaredOnly)
                .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod?.IsPublic == true)
                .OrderBy(property => property.Name, StringComparer.Ordinal))
            {
                bool writable = property.SetMethod?.IsPublic == true;
                bool xmlIgnored = property.GetCustomAttribute<XmlIgnoreAttribute>() != null;
                object? value = null;
                if (IsScalarType(property.PropertyType))
                {
                    FieldInfo? backing = type.GetField("<" + property.Name + ">k__BackingField", DeclaredInstance);
                    if (backing != null && backing.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
                        value = backing.GetValue(location);
                    else if (writable && !xmlIgnored)
                    {
                        // XmlSerializer covers this public property; do not invoke an arbitrary getter.
                    }
                }
                string route;
                string? scalar = null;
                if (IsSpecialType(property.PropertyType, out route))
                {
                    // Map, RNG and NetFields are captured through dedicated payloads.
                }
                else if (IsScalarType(property.PropertyType))
                {
                    FieldInfo? backing = type.GetField("<" + property.Name + ">k__BackingField", DeclaredInstance);
                    if (backing != null && backing.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
                    {
                        scalar = Convert.ToString(value, CultureInfo.InvariantCulture);
                        route = writable ? "SCALAR" : "READONLY_SCALAR";
                    }
                    else if (!writable)
                    {
                        route = "READONLY_DERIVED";
                    }
                    else if (!xmlIgnored)
                    {
                        route = "SERIALIZED_XML";
                    }
                    else
                    {
                        route = "UNVERIFIED_XML_IGNORED";
                    }
                }
                else if (!writable && typeof(ICollection).IsAssignableFrom(property.PropertyType) && !xmlIgnored)
                {
                    route = "SERIALIZED_XML_COLLECTION";
                }
                else if (!writable && !xmlIgnored)
                {
                    route = "READONLY_DERIVED";
                }
                else if (!xmlIgnored)
                {
                    route = "SERIALIZED_XML";
                }
                else
                {
                    route = "UNVERIFIED_XML_IGNORED";
                }
                if (route.StartsWith("UNVERIFIED", StringComparison.Ordinal)) unverified++;
                members.Add(new
                {
                    declaringType=type.FullName, name=property.Name, memberKind="property",
                    memberType=property.PropertyType.FullName, writable,
                    xmlIgnored, route, scalarValue=scalar
                });
            }
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema="WorldFloorClrAudit-v1",
            runtimeType=location.GetType().FullName,
            serializedStateSha256=Sha256(serializedState),
            netFieldsSha256=Sha256(netFieldsPayload),
            mapPayloadSha256=mapPayload == null ? string.Empty : mapPayload.TbinSha256,
            randomStateSha256=Sha256(randomStatePayload),
            members
        });
        return new WorldFloorClrAuditResult
        {
            Payload=payload,
            PublicMemberCount=members.Count,
            UnverifiedMemberCount=unverified
        };
    }

    private static string Classify(Type memberType, bool xmlIgnored, object? value, out string? scalar, bool writable)
    {
        scalar = null;
        if (IsSpecialType(memberType, out string route)) return route;
        if (IsScalarType(memberType))
        {
            scalar = Convert.ToString(value, CultureInfo.InvariantCulture);
            return writable ? "SCALAR" : "READONLY_SCALAR";
        }
        if (!writable) return "UNVERIFIED_READONLY_COMPLEX";
        return xmlIgnored ? "UNVERIFIED_XML_IGNORED" : "SERIALIZED_XML";
    }

    private static bool IsSpecialType(Type type, out string route)
    {
        Type effective = Nullable.GetUnderlyingType(type) ?? type;
        if (typeof(Map).IsAssignableFrom(effective)) { route="MAP_PAYLOAD"; return true; }
        if (typeof(Random).IsAssignableFrom(effective)) { route="RNG_PAYLOAD"; return true; }
        string? ns = effective.Namespace;
        if (ns != null && ns.Contains("Netcode", StringComparison.Ordinal))
        { route="NETFIELDS_PAYLOAD"; return true; }
        if (effective.Name.Contains("NetField", StringComparison.Ordinal))
        { route="NETFIELDS_PAYLOAD"; return true; }
        route=string.Empty;
        return false;
    }

    private static bool IsScalarType(Type type)
    {
        Type effective = Nullable.GetUnderlyingType(type) ?? type;
        return effective.IsPrimitive || effective.IsEnum || effective == typeof(string)
            || effective == typeof(decimal) || effective == typeof(DateTime)
            || effective == typeof(DateTimeOffset) || effective == typeof(Guid);
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
}
