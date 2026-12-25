using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace QuickSave.Core;

internal sealed class FtmRuntimeOwnerResolution
{
    public bool IsResolved { get; set; }
    public List<string> ActiveOwnerPaths { get; } = new List<string>();
    public string Error { get; set; } = string.Empty;
}

/// <summary>
/// Supplies FTM's live FarmDataList. Kept behind a narrow boundary so owner mapping
/// and the reflected FarmData/Pack/Manifest shape can be tested without loading FTM.
/// </summary>
internal interface IFtmRuntimeOwnerSource
{
    IEnumerable? GetFarmDataList();
}

internal sealed class FtmReflectionRuntimeOwnerSource : IFtmRuntimeOwnerSource
{
    private const string FtmAssemblyName = "FarmTypeManager";
    private const string UtilityTypeName = "FarmTypeManager.ModEntry+Utility";
    private const string FarmDataListFieldName = "FarmDataList";

    public IEnumerable? GetFarmDataList()
    {
        Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(candidate => string.Equals(candidate.GetName().Name, FtmAssemblyName, StringComparison.Ordinal));
        if (assembly == null)
            throw new InvalidOperationException("FarmTypeManager assembly is not loaded.");

        Type utilityType = assembly.GetType(UtilityTypeName, false, false)
            ?? throw new MissingMemberException("FTM Utility runtime type was not found.");
        FieldInfo field = utilityType.GetField(FarmDataListFieldName, BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingFieldException(UtilityTypeName, FarmDataListFieldName);
        return field.GetValue(null) as IEnumerable
            ?? throw new InvalidOperationException("FTM FarmDataList is null or is not enumerable.");
    }
}

internal static class FtmRuntimeOwnerResolver
{
    private static object? ReadProperty(object instance, string name)
    {
        Type type = instance.GetType();
        PropertyInfo? property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property != null)
            return property.GetValue(instance);

        foreach (Type contract in type.GetInterfaces())
        {
            property = contract.GetProperty(name);
            if (property != null)
                return property.GetValue(instance);
        }

        throw new MissingMemberException(type.FullName, name);
    }

    public static FtmRuntimeOwnerResolution Resolve(
        string modsRoot,
        IReadOnlyList<string> discoveredOwnerPaths,
        bool diagnostics)
    {
        return Resolve(modsRoot, discoveredOwnerPaths, new FtmReflectionRuntimeOwnerSource(), diagnostics);
    }

    internal static FtmRuntimeOwnerResolution Resolve(
        string modsRoot,
        IReadOnlyList<string> discoveredOwnerPaths,
        IFtmRuntimeOwnerSource runtimeSource,
        bool diagnostics)
    {
        var result = new FtmRuntimeOwnerResolution();
        try
        {
            if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
                throw new InvalidOperationException("Mods root is unavailable.");
            if (discoveredOwnerPaths == null)
                throw new ArgumentNullException(nameof(discoveredOwnerPaths));
            if (runtimeSource == null)
                throw new ArgumentNullException(nameof(runtimeSource));

            IEnumerable? farmDataList = runtimeSource.GetFarmDataList();
            if (farmDataList == null)
                throw new InvalidOperationException("FTM FarmDataList is null or is not enumerable.");

            var ownerByUniqueId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string owner in discoveredOwnerPaths.Distinct(StringComparer.Ordinal))
            {
                if (!FtmSidecarStore.IsValidOwner(owner))
                    throw new InvalidDataException("FTM owner path is unsafe: " + owner);

                string directory = owner == FtmSidecarStore.OwnerRoot
                    ? Path.GetFullPath(modsRoot)
                    : Path.GetFullPath(Path.Combine(modsRoot, owner.Replace('/', Path.DirectorySeparatorChar)));
                string manifestPath = Path.Combine(directory, "manifest.json");
                if (!File.Exists(manifestPath))
                    throw new InvalidDataException("FTM owner manifest disappeared: " + owner);
                using JsonDocument manifest = FtmSidecarStore.ReadManifest(manifestPath);
                if (!manifest.RootElement.TryGetProperty("UniqueID", out JsonElement idElement)
                    || idElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idElement.GetString()))
                    throw new InvalidDataException("FTM owner manifest has no valid UniqueID: " + owner);

                string id = idElement.GetString()!;
                if (ownerByUniqueId.ContainsKey(id))
                    throw new InvalidDataException("Multiple FTM owner manifests share UniqueID '" + id + "'.");
                ownerByUniqueId.Add(id, owner);
            }

            foreach (object? farmData in farmDataList)
            {
                if (farmData == null)
                    throw new InvalidDataException("FTM FarmDataList contains a null entry.");

                object? pack = ReadProperty(farmData, "Pack");
                string uniqueId;
                if (pack == null)
                {
                    uniqueId = FtmSidecarStore.FtmUniqueId;
                }
                else
                {
                    object manifestObject = ReadProperty(pack, "Manifest")
                        ?? throw new InvalidDataException("Active FTM content pack has no manifest.");
                    uniqueId = ReadProperty(manifestObject, "UniqueID") as string
                        ?? throw new InvalidDataException("Active FTM content pack has an invalid UniqueID.");
                    if (string.IsNullOrWhiteSpace(uniqueId))
                        throw new InvalidDataException("Active FTM content pack has an empty UniqueID.");
                }

                if (!ownerByUniqueId.TryGetValue(uniqueId, out string? ownerPath))
                {
                    throw new InvalidDataException(
                        "Active FTM " + (pack == null ? "local runtime" : "content pack")
                        + " has no installed owner manifest: " + uniqueId);
                }

                result.ActiveOwnerPaths.Add(ownerPath);
            }

            List<string> distinct = result.ActiveOwnerPaths.Distinct(StringComparer.Ordinal)
                .OrderBy(owner => owner, StringComparer.Ordinal).ToList();
            result.ActiveOwnerPaths.Clear();
            result.ActiveOwnerPaths.AddRange(distinct);
            result.IsResolved = true;
            ModLog.Debug(diagnostics, "FTM runtime active owners resolved from FarmDataList: "
                + (distinct.Count == 0 ? "<none>" : string.Join(",", distinct)) + ".");
        }
        catch (Exception ex)
        {
            result.ActiveOwnerPaths.Clear();
            result.IsResolved = false;
            result.Error = ex.GetType().Name + ": " + ex.Message;
            ModLog.Warn("FTM active-owner runtime resolution failed closed: " + result.Error);
        }
        return result;
    }
}
