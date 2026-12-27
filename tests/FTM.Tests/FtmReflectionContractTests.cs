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
    }

    private static void ReflectionSourceResolvesFtm1261Shape()
    {
        string root = Path.Combine(Path.GetTempPath(), "QuickSave-FtmReflection-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string ftm = Path.Combine(mods, "FarmTypeManager");
        string grandpas = Path.Combine(mods, "Grandpa's Farm", "[FTM] Grandpa's Farm");
        string sve = Path.Combine(mods, "Stardew Valley Expanded", "[FTM] Stardew Valley Expanded");
        Directory.CreateDirectory(ftm);
        Directory.CreateDirectory(grandpas);
        Directory.CreateDirectory(sve);

        File.WriteAllText(Path.Combine(ftm, "manifest.json"),
            """{"UniqueID":"Esca.FarmTypeManager"}""");
        File.WriteAllText(Path.Combine(grandpas, "manifest.json"),
            """{"UniqueID":"FlashShifter.GrandpasFarmFTM","ContentPackFor":{"UniqueID":"Esca.FarmTypeManager"}}""");
        File.WriteAllText(Path.Combine(sve, "manifest.json"),
            """{"UniqueID":"FlashShifter.SVE-FTM","ContentPackFor":{"UniqueID":"Esca.FarmTypeManager"}}""");

        ModEntry.SetFarmDataList(
            ModEntry.CreateLocalFarmData(),
            ModEntry.CreatePackFarmData("FlashShifter.GrandpasFarmFTM"),
            ModEntry.CreatePackFarmData("FlashShifter.SVE-FTM"));
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, diagnostics: false);
        FtmRuntimeOwnerResolution result = FtmRuntimeOwnerResolver.Resolve(mods, owners, diagnostics: false);

        if (!result.IsResolved)
            throw new Exception("reflection resolver rejected the FTM runtime shape: " + result.Error);
        string[] expected =
        {
            "FarmTypeManager",
            "Grandpa's Farm/[FTM] Grandpa's Farm",
            "Stardew Valley Expanded/[FTM] Stardew Valley Expanded",
        };
        if (!result.ActiveOwnerPaths.SequenceEqual(expected, StringComparer.Ordinal))
            throw new Exception("unexpected active owner mapping: " + string.Join(",", result.ActiveOwnerPaths));
    }
}
