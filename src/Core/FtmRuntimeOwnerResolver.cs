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

internal static class FtmRuntimeOwnerResolver
{
    private const string FtmAssemblyName = "FarmTypeManager";
    private const string UtilityTypeName = "FarmTypeManager.ModEntry+Utility";
    private const string FarmDataListFieldName = "FarmDataList";

    public static FtmRuntimeOwnerResolution Resolve(string modsRoot, IReadOnlyList<string> discoveredOwnerPaths, bool diagnostics)
    {
        var result = new FtmRuntimeOwnerResolution();
        try
        {
            if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
                throw new InvalidOperationException("Mods root is unavailable.");

            Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(candidate => string.Equals(candidate.GetName().Name, FtmAssemblyName, StringComparison.Ordinal));
            if (assembly == null)
                throw new InvalidOperationException("FarmTypeManager assembly is not loaded.");

            Type utilityType = assembly.GetType(UtilityTypeName, false, false)
                ?? throw new MissingMemberException("FTM Utility runtime type was not found.");
            FieldInfo field = utilityType.GetField(FarmDataListFieldName, BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingFieldException(UtilityTypeName, FarmDataListFieldName);
            if (field.GetValue(null) is not IEnumerable farmDataList)
                throw new InvalidOperationException("FTM FarmDataList is null or is not enumerable.");

            var ownerByUniqueId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string owner in discoveredOwnerPaths.Distinct(StringComparer.Ordinal))
            {
                string directory = owner == FtmSidecarStore.OwnerRoot
                    ? Path.GetFullPath(modsRoot)
                    : Path.GetFullPath(Path.Combine(modsRoot, owner.Replace('/', Path.DirectorySeparatorChar)));
                string manifestPath = Path.Combine(directory, "manifest.json");
                if (!File.Exists(manifestPath))
                    throw new InvalidDataException("FTM owner manifest disappeared: " + owner);
                using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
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
                PropertyInfo packProperty = farmData.GetType().GetProperty("Pack", BindingFlags.Public | BindingFlags.Instance)
                    ?? throw new MissingMemberException(farmData.GetType().FullName, "Pack");
                object? pack = packProperty.GetValue(farmData);
                if (pack == null)
                {
                    if (!ownerByUniqueId.TryGetValue(FtmSidecarStore.FtmUniqueId, out string? rootOwner)
                        || rootOwner != FtmSidecarStore.OwnerRoot)
                        throw new InvalidDataException("Active FTM local FarmData has no matching root manifest.");
                    result.ActiveOwnerPaths.Add(rootOwner);
                    continue;
                }

                PropertyInfo manifestProperty = pack.GetType().GetProperty("Manifest", BindingFlags.Public | BindingFlags.Instance)
                    ?? throw new MissingMemberException(pack.GetType().FullName, "Manifest");
                object manifestObject = manifestProperty.GetValue(pack)
                    ?? throw new InvalidDataException("Active FTM content pack has no manifest.");
                PropertyInfo uniqueIdProperty = manifestObject.GetType().GetProperty("UniqueID", BindingFlags.Public | BindingFlags.Instance)
                    ?? throw new MissingMemberException(manifestObject.GetType().FullName, "UniqueID");
                string uniqueId = uniqueIdProperty.GetValue(manifestObject) as string
                    ?? throw new InvalidDataException("Active FTM content pack has an invalid UniqueID.");
                if (!ownerByUniqueId.TryGetValue(uniqueId, out string? ownerPath))
                    throw new InvalidDataException("Active FTM content pack has no installed owner manifest: " + uniqueId);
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
