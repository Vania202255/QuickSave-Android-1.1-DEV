# Integrity Engine Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox syntax for tracking.

**Goal:** Build an autonomous, fail-closed integrity policy kernel for QuickSave snapshots.

**Architecture:** Pure .NET 9 library with primitive evidence DTOs and independent validators. No runtime adapters, file IO, or calls into other QuickSave kernels. The engine validates snapshot evidence, creates a restore plan only after clean preflight, and checks observed post-restore state.

**Tech Stack:** C# / .NET 9.0.321, BCL only, GitHub Actions.

**Spec:** docs/superpowers/specs/2026-12-27-integrity-engine-design.md

## Global Constraints
- Keep modules isolated; no dependencies on QuickSaveCore, WorldSave, FTM, Dungeon, Entity, Transaction, Diagnostics, Stardew, or SMAPI.
- Never change the vanilla save path, saveWholeBackup, or emergencyBackup.
- No file IO, runtime mutation, cache/RNG/lifecycle interaction, PR, merge, or release.
- Fail closed on unknown components, unsupported entities, incomplete owner coverage, incompatible versions, and post-restore mismatch.
- Linux CI is not Android acceptance; Android R1–R12 remain BLOCKED.

## Review Focus
- Unknown or duplicate payload components must be rejected by the explicit component allowlist — covered by unknown-component and inventory tests.
- Very large payload or entity inventories must be bounded before expensive processing — covered by aggregate payload/entity limit tests.
- Unloaded maps must not be assigned fabricated fingerprints — exercised by the SVE Highlands Cavern fixture.
- Generated mine/volcano floors must not leak into ordinary world locations — covered by generated-floor isolation.
- Runtime/owner drift after preflight must reject post-restore validation — covered by location and owner mismatch tests.

---

### Task 1: Snapshot contracts and validation gates

**Files:**
- Create: modules/IntegrityEngine/QuickSave.IntegrityEngine.csproj
- Create: modules/IntegrityEngine/IntegrityEngine.cs
- Create: tests/IntegrityEngine.Tests/QuickSave.IntegrityEngine.Tests.csproj
- Create: tests/IntegrityEngine.Tests/Program.cs
- Create: .github/workflows/integrity-engine-tests.yml

**Interfaces:**
- Consumes: IntegritySnapshot, IntegrityPolicy, primitive payload, version, entity, location, and mod-owner evidence.
- Produces: IntegrityEngine.ValidateSnapshot(snapshot), IntegrityValidationResult, and stable IntegrityFinding codes.

- [x] Write failing tests for schema, component allowlist, payload hashes/sizes, entity coverage, locations, mod ownership, and version policy.
- [x] Run the isolated workflow and observe the expected RED compile failure before implementation.
- [x] Implement the standalone DTOs and validators with explicit bounds and fail-closed behavior.
- [x] Run the isolated workflow; 22/22 tests pass on source/test commit 6b9f728dacd3b73d49ba17ddfdceb5a4b98d00bd.

### Task 2: Restore preflight and post-restore validation

**Files:**
- Modify: modules/IntegrityEngine/IntegrityEngine.cs
- Modify: tests/IntegrityEngine.Tests/Program.cs

**Interfaces:**
- Consumes: IntegrityRestoreTarget and IntegrityRestoredState.
- Produces: IntegrityEngine.PrepareRestore(snapshot, target), IntegrityRestorePlan, and IntegrityEngine.CompleteRestore(plan, observedState).

- [x] Test wrong save identity, version drift, location drift, entity coverage drift, and owner mismatch.
- [x] Implement a read-only plan returned only when every preflight gate passes.
- [x] Implement post-restore comparison against the immutable cloned plan.
- [x] Verify accepted and rejected paths in the isolated CI suite.

### Task 3: Review and evidence

**Files:**
- Create: docs/superpowers/specs/2026-12-27-integrity-engine-design.md
- Modify: docs/superpowers/plans/2026-12-27-integrity-engine.md
- Create: reports/INTEGRITY_ENGINE_20261227_RU.md
- Modify: .state/PROJECT_STATUS.md
- Modify: docs/CORE_ARCHITECTURE_1.5.1_RU.md
- Modify: docs/DOCUMENTATION_INDEX_RU.md

- [x] Self-review implementation against the spec; no subagents used.
- [x] Verify isolated CI run 52110078023 and main CI run 52110078003 on the exact source/test commit.
- [x] Record Android-only checks as BLOCKED, not PASS.
- [x] Keep branch isolated; do not create PR, merge, tag, or release.
