# Dungeon State Capture Implementation Plan

> For agentic workers: execute task-by-task with test-first changes and verify the full build before claiming completion.

**Goal:** Add a deterministic location-state manifest and round-trip comparison to QuickSave 1.4.6 so dungeon floors and their entities are checked before a save generation is committed.

**Architecture:** Keep vanilla SaveGame XML authoritative. Capture read-only per-location fingerprints before serialization and from the deserialized round-trip world; persist the source manifest in generation metadata and abort on mismatches. Do not implement a second world serializer or manual entity restoration.

**Tech Stack:** C# / .NET 9, Stardew Valley Android 1.6.15.3 reference assemblies, SMAPI Android 4.3.2.5, existing offline test harness and GitHub Actions.

**Spec:** docs/superpowers/specs/2026-12-22-dungeon-state-capture-design.md

## Global Constraints
- Base commit: 3fc5259e8ada16497b5417be87976ea6ec492dbe (1.4.5 test branch).
- Target Stardew Valley Android 1.6.15.3 build 26177 / SMAPI 4.3.2.5 / .NET 9.
- No Harmony, paid services, live-world mutation, or vanilla-save modification.
- Preserve active/previous transaction semantics and FTM extraction/restore lifecycle.
- Do not touch main, 1.1 baseline, or 1.4.4 branch.

## Review Focus
- Empty/null or lazily enumerable location collections: must not crash or produce false counts.
- Generated floors present only in active static registries: must still be included by DynamicLocationSnapshot.
- NetField wrappers and modded subclasses: fingerprint must not recurse infinitely or invoke unsafe ToString implementations.
- Deserialization callbacks and volatile runtime fields: compare only stable, explicitly selected values.
- Snapshot mismatch/exception: must leave active and previous generations unchanged and restore FTM objects/events.

---

### Task 1: Pure manifest primitives and tests

**Files:** create src/Core/LocationStateSnapshot.cs; modify tests/QuickSave.Tests/Program.cs.

**Interfaces:** LocationStateEntry stores location name, runtime type, map identity, entity counts, and stable digest. LocationStateSnapshot.Capture(IEnumerable<GameLocation>) captures entries. LocationStateSnapshot.Compare(expected, actual) returns deterministic mismatch details. Keep pure canonicalization/digest helper testable without loading Stardew.

- [ ] Write failing tests for order-independent canonical digest, stable empty manifest, and differing location/entity digest.
- [ ] Run offline tests and confirm expected failures.
- [ ] Implement minimal canonicalization and mismatch comparison.
- [ ] Run focused tests and full offline suite.

### Task 2: Capture live location state and round-trip state

**Files:** modify src/Core/LocationStateSnapshot.cs; modify src/Core/SnapshotBuilder.cs.

**Interfaces:** Capture from the exact serializedLocations list produced by DynamicLocationSnapshot.BuildSerializedLocations(). Capture the deserialized world from world.locations inside VerifyRoundTrip. Fingerprint map identity and stable data from objects, terrain features, resource clumps, large terrain features, characters, debris, and furniture where available. Use bounded reflection over explicit member allowlists; never recursively walk arbitrary object graphs. Fail closed on missing required collection access or a mismatch; include location and category in the error.

- [ ] Add focused tests for category aggregation and mismatch reporting.
- [ ] Verify RED.
- [ ] Implement capture and round-trip comparison without mutating Game1 or the serialized graph.
- [ ] Build against exact checked-in game/SMAPI assemblies.

### Task 3: Persist manifest and improve diagnostics

**Files:** modify src/Core/Generation.cs; modify src/Core/SaveService.cs; modify src/ModConfig.cs only if a bounded opt-in detail switch is required.

**Interfaces:** Persist manifest version, location count, total entity count, digest, and per-location digest/counts in existing QuickSave metadata. Include full exception text/stack in SAVE FAILED logs, including inner exceptions. No extra runtime dependency and no new save file format for the game.

- [ ] Add failing metadata compatibility tests (legacy generations still load; new metadata is validated).
- [ ] Verify RED.
- [ ] Implement metadata and full-stack logging.
- [ ] Run all offline tests and generation compatibility tests.

### Task 4: CI/package and device-test instructions

**Files:** modify .github/workflows/build.yml; modify manifest.json; modify i18n/default.json and i18n/ru.json; create docs/ANDROID_TEST_1.4.6_RU.md.

- [ ] Add this branch to the CI push filter.
- [ ] Build the mod and run the complete offline test suite.
- [ ] Package a single QuickSave mod folder and calculate SHA-256.
- [ ] Verify archive contents and manifest version.
- [ ] Publish artifact only if CI passes; clearly label Android runtime as untested until the user tests it.