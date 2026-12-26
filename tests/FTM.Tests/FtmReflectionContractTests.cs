using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FarmTypeManager;
using QuickSave.Core;

namespace QuickSave.Tests;

internal static class FtmReflectionContractTests
{
    public static void Register(Action<string, Action> run)
    {
        run("source-mirrored FTM 1.26.1 Utility/FarmDataList and SMAPI interface shape resolves local and content-pack owners",
            ReflectionSourceResolvesFtm1261Shape);
        run("source-mirrored FTM FarmDataList rejects duplicate local owner entries", ReflectionSourceRejectsDuplicateLocalOwners);
    }

    private static void ReflectionSourceRejectsDuplicateLocalOwners()
    {
        string root = Path.Combine(Path.GetTempPath(), "QuickSave-FtmDuplicateReflection-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string ftm = Path.Combine(mods, "FarmTypeManager");
        Directory.CreateDirectory(ftm);
        File.WriteAllText(Path.Combine(ftm, "manifest.json"),
            """{"UniqueID":"Esca.FarmTypeManager"}""");

        ModEntry.SetFarmDataList(ModEntry.CreateLocalFarmData(), ModEntry.CreateLocalFarmData());
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, diagnostics: false);
        FtmRuntimeOwnerResolution result = FtmRuntimeOwnerResolver.Resolve(mods, owners, diagnostics: false);
        if (result.IsResolved
            || !result.Error.Contains("duplicate active runtime owner", StringComparison.Ordinal))
        {
            throw new Exception("duplicate source-mirrored FarmDataList owners must fail closed: " + result.Error);
        }
    }

    private static void ReflectionSourceResolvesFtm1261Shape()
    {
        string root = Path.Combine(Path.GetTempPath(), "QuickSave-FtmReflection-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string ftm = Path.Combine(mods, "FarmTypeManager");
        string active = Path.Combine(mods, "Packs", "Active");
        Directory.CreateDirectory(ftm);
        Directory.CreateDirectory(active);

        File.WriteAllText(Path.Combine(ftm, "manifest.json"),
            """{"UniqueID":"Esca.FarmTypeManager"}""");
        File.WriteAllText(Path.Combine(active, "manifest.json"),
            """{"UniqueID":"tester.Active","ContentPackFor":{"UniqueID":"Esca.FarmTypeManager"}}""");

        ModEntry.SetFarmDataList(ModEntry.CreateLocalFarmData(), ModEntry.CreatePackFarmData("tester.Active"));
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, diagnostics: false);
        FtmRuntimeOwnerResolution result = FtmRuntimeOwnerResolver.Resolve(mods, owners, diagnostics: false);

        if (!result.IsResolved)
            throw new Exception("reflection resolver rejected the FTM runtime shape: " + result.Error);
        string[] expected = { "FarmTypeManager", "Packs/Active" };
        if (!result.ActiveOwnerPaths.SequenceEqual(expected, StringComparer.Ordinal))
            throw new Exception("unexpected active owner mapping: " + string.Join(",", result.ActiveOwnerPaths));
    }
}
