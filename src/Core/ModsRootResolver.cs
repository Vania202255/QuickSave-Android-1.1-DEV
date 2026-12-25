using System;
using System.Collections.Generic;
using System.IO;

namespace QuickSave.Core;

/// <summary>
/// Selects the actual SMAPI Mods root when a mod is installed under an additional nested
/// folder (for example Mods/Mods/QuickSave). Candidate roots must be supplied nearest first.
/// A root is preferred only when the existing FTM manifest scanner finds owners there.
/// </summary>
internal static class ModsRootResolver
{
    public static string? Resolve(IEnumerable<string> candidateRoots, bool diagnostics)
    {
        if (candidateRoots == null)
            throw new ArgumentNullException(nameof(candidateRoots));

        string? nearestExisting = null;
        string? bestRoot = null;
        int bestOwnerCount = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (string candidate in candidateRoots)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(candidate);
            }
            catch (Exception ex)
            {
                ModLog.Warn("Ignoring invalid Mods root candidate '" + candidate + "': " + ex.Message);
                continue;
            }

            if (!seen.Add(fullPath) || !Directory.Exists(fullPath))
                continue;

            if (nearestExisting == null)
                nearestExisting = fullPath;

            List<string> owners = FtmSidecarStore.FindFtmOwners(fullPath, diagnostics);
            ModLog.Debug(diagnostics, "Mods root candidate='" + fullPath + "' FTM owners=" + owners.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

            // Candidate order is nearest-to-farthest. Replace only when a candidate
            // discovers strictly more owners, preserving nearest-root tie-breaking.
            if (owners.Count > bestOwnerCount)
            {
                bestRoot = fullPath;
                bestOwnerCount = owners.Count;
            }
        }

        if (bestRoot != null)
        {
            ModLog.Info("Mods root selected by FTM manifest coverage: '" + bestRoot + "' (owners=" + bestOwnerCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ").");
            return bestRoot;
        }

        if (nearestExisting != null)
            ModLog.Warn("No FTM owner manifests were found in any Mods root candidate; retaining nearest existing candidate for the existing fail-closed FTM guard: '" + nearestExisting + "'.");

        return nearestExisting;
    }
}
