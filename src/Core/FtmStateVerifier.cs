using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

internal sealed class FtmStateAssessment
{
    public bool IsComplete { get; set; }

    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Fail-closed assessment for FTM snapshot completeness. A vanilla XML load must not be
/// reported as a fully successful QuickLoad when FTM owners existed but no sidecar was
/// captured or restored.
/// </summary>
internal static class FtmStateVerifier
{
    public static FtmStateAssessment Assess(
        bool enabled,
        bool modsRootAvailable,
        IReadOnlyList<string> savedOwnerPaths,
        int savedOwnerCount,
        int expectedSidecarCount,
        IReadOnlyList<string> currentOwnerPaths,
        int restoredSidecarCount,
        int skippedSidecarCount,
        bool ftmRuntimeLoaded = true,
        IReadOnlyList<string>? currentActiveOwnerPaths = null,
        bool activeOwnersResolved = true,
        bool compareOwnerPaths = true)
    {
        var reasons = new List<string>();

        if (!modsRootAvailable)
        {
            reasons.Add("Mods root is unavailable; FTM owner/sidecar state cannot be verified.");
        }

        bool hasFtmOwners = currentOwnerPaths.Count > 0 || savedOwnerCount > 0;
        bool hasFtmSidecars = expectedSidecarCount > 0;

        if (savedOwnerCount >= 0 && savedOwnerPaths.Count != savedOwnerCount)
        {
            reasons.Add("FTM owner manifest count does not match the saved owner path list.");
        }

        if (savedOwnerCount >= 0 && expectedSidecarCount != savedOwnerCount)
        {
            reasons.Add("FTM sidecar coverage is incomplete: owner manifests=" + savedOwnerCount + ", sidecars=" + expectedSidecarCount + ".");
        }

        if (ftmRuntimeLoaded && modsRootAvailable && currentOwnerPaths.Count == 0)
        {
            reasons.Add("Farm Type Manager is loaded, but no FTM owner manifests were discovered.");
        }

        if (hasFtmOwners && !ftmRuntimeLoaded)
        {
            reasons.Add("FTM owner manifests exist, but Farm Type Manager is not loaded in the current session.");
        }

        if (!enabled && (hasFtmOwners || hasFtmSidecars))
        {
            reasons.Add("FTM sidecar snapshots are disabled, but this generation or current Mods has FTM state.");
        }

        if (hasFtmOwners && !hasFtmSidecars)
        {
            reasons.Add("FTM owner(s) exist, but this generation contains zero FTM sidecar files.");
        }

        if (enabled && restoredSidecarCount != expectedSidecarCount)
        {
            reasons.Add("FTM sidecar restore mismatch: expected=" + expectedSidecarCount + ", restored=" + restoredSidecarCount + ".");
        }

        if (skippedSidecarCount > 0)
        {
            reasons.Add("FTM sidecar restore skipped " + skippedSidecarCount + " file(s).");
        }

        if (expectedSidecarCount > 0 && currentOwnerPaths.Count == 0)
        {
            reasons.Add("generation contains FTM sidecars, but no FTM owners are installed at load time.");
        }

        if (!activeOwnersResolved)
        {
            reasons.Add("FTM active owners could not be verified from the runtime FarmDataList.");
        }

        IReadOnlyList<string> ownersToCompare = currentActiveOwnerPaths ?? currentOwnerPaths;
        if (compareOwnerPaths && activeOwnersResolved && savedOwnerCount >= 0
            && !savedOwnerPaths.SequenceEqual(ownersToCompare, StringComparer.Ordinal))
        {
            reasons.Add("FTM active owner paths changed: saved=[" + string.Join(",", savedOwnerPaths)
                + "], currentActive=[" + string.Join(",", ownersToCompare) + "].");
        }

        return new FtmStateAssessment
        {
            IsComplete = reasons.Count == 0,
            Reason = string.Join(" ", reasons),
        };
    }
}
