# Integrity Engine — design (2026-12-27)

## Intent
Provide an autonomous, deterministic, fail-closed validation kernel for QuickSave snapshots. It is a read-only policy engine: it must decide whether a snapshot is internally complete and whether a proposed restore target matches the captured evidence, without touching files, game objects, caches, RNG, lifecycle, or other kernels.

## Goals
- Validate snapshot schema and required component inventory against an explicit allowed-component policy.
- Recompute payload sizes and SHA-256 hashes.
- Verify exact entity identity coverage and reject unsupported entities.
- Verify ordinary location identity separately from the single current generated floor.
- Verify installed/active/captured/restored mod-owner sets exactly.
- Apply explicit source-to-target version compatibility rules.
- Produce an immutable restore preflight plan only when all gates pass.
- Validate post-restore observed state against the preflight plan.

## Non-goals
- No file IO, compression, encryption, backup rotation, staging, commit, rollback, quarantine, or generation management (Transaction Engine owns those).
- No Stardew/SMAPI/FTM runtime references or reflection.
- No capture/restore of game state; no calls to World Save, FTM, Dungeon, Entity, QuickSaveCore, ModEntry, SaveService, or lifecycle.
- No automatic acceptance of unknown schemas, types, locations, owners, or compatibility ranges.

## Approaches
1. Reuse existing Core hashing/type-audit helpers: rejected because it would bind this kernel to the mod runtime and violate autonomous module boundaries.
2. Make Integrity Engine a thin coordinator over other kernels: rejected because other kernels are not complete and cross-kernel calls are prohibited until final integration.
3. Standalone pure .NET 9 policy library with primitive immutable evidence DTOs and explicit adapters: selected. It owns only integrity decisions and accepts evidence projected by future adapters.

## Evidence-informed constraints
- Current World Save schema v3 stores ordinary locations and loaded-map fingerprints; unloaded maps have no fingerprint. Integrity therefore requires a fingerprint only when MapLoaded=true.
- Generated MineShaft/Volcano floors are excluded from ordinary World Save location graph. Integrity keeps one current generated floor as a separate optional identity and rejects generated floors in the ordinary location list.
- The 2026-12-25 archive forensics found a saved game at 1.6.15.2 while the target runtime is 1.6.15.3; compatibility must be policy-driven and must not require blindly equal patch versions.
- The archived FTM evidence shows three active owners in the user's setup (FarmTypeManager, SVE, Grandpa's Farm), while Content Patcher is not an FTM sidecar owner. Integrity compares owner IDs, not folder-name guesses.
- Entity Engine only accepts a reviewed subset. Any unsupported entity evidence must reject the snapshot rather than silently lower coverage.

## Data and behavior
- Snapshot evidence consists of identity, source versions, required component payloads, entity coverage, ordinary locations, optional current floor, and installed/active/captured mod-owner sets.
- IntegrityPolicy carries explicit inclusive version ranges and exact target versions.
- ValidateSnapshot runs schema, hash, entity, location, owner, and compatibility checks.
- PrepareRestore repeats snapshot validation, then compares save identity, runtime versions, locations, entity coverage, current floor, and active owners. It returns no plan on any finding.
- CompleteRestore compares post-restore identity, runtime versions, locations, entity coverage, current floor, active owners, and restored owner set. It is observational only.

## Constraints and defaults
- SHA-256 is lowercase hexadecimal; comparisons are constant-time.
- Bounded aggregate payload bytes, entity identity counts, collection counts, IDs, owner names, and location descriptors prevent unbounded input.
- Version parsing uses numeric System.Version values and explicit per-product min/max/target rules.
- No module dependencies; no runtime-specific adapters in this first kernel slice.
- Build target: .NET 9; warnings are errors in the isolated project.

## Acceptance
- Isolated tests cover valid paths and every fail-closed gate, including tampered hashes, missing payloads, incomplete entity coverage, duplicate locations, generated-floor leakage, owner mismatch, incompatible versions, wrong save identity, preflight drift, and post-restore drift.
- A dedicated GitHub Actions workflow builds and runs the isolated suite on the task branch.
- Android validation is not claimed by Linux CI.
