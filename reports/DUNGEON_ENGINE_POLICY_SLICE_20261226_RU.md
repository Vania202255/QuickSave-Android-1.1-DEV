# Dungeon Engine — autonomous policy slice

Date: 2026-12-26  
Repository: `Vania202255/QuickSave-Android-1.1-DEV`  
Branch: `feat/dungeon-entity-stable-identity`  
Verified source/test commit: `31f453915964d69ba61028e41505bf20feb04509`

## Implemented

A new standalone pure-policy project was added under `modules/DungeonEngine`:

- `DungeonFloorDescriptor` validates generated-floor kind, positive level, name and map path.
- `DungeonFloorScope.SelectCurrentFloor` validates that game and farmer location identities match. It selects only the descriptor for the current generated floor and rejects missing descriptors for generated floors or unexpected descriptors for ordinary locations.
- `ValidateSingleCurrentFloor` requires exactly one sidecar floor and exact identity match.
- `ValidateRestoreTarget` checks the saved floor against the persisted runtime location name, without relying on a potentially stale `Game1.currentLocation`.
- The project has no Stardew Valley, SMAPI, xTile, or QuickSaveCore dependency.

A separate executable test project was added at `tests/DungeonEngine.Tests`, and `tools/build_and_test.sh` now runs it.

## Verification

GitHub Actions run [51996868883](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51996868883) on the exact source/test commit completed successfully.

- Main .NET 9 mod build: 0 errors; 6 existing nullable warnings in `src/Core/DungeonMonsterNetFieldsCodec.cs`.
- Stardew adapter build: 0 warnings, 0 errors.
- Existing offline suite: 169 passed, 0 failed.
- FTM isolated suite: 11 passed, 0 failed.
- Dungeon Engine policy suite: 10 passed, 0 failed.
- Game API probe and whitespace check completed successfully.
- Android-only runtime checks were skipped by Linux CI; this is not Android acceptance.

TEST_ONLY package artifact ID: `17929699745`; uploaded artifact digest: `sha256:2af2030090244afcb5d3ccd64c8708a2a5f35aff47b42203ab63317828fe08fb`. This is the existing mod packaging workflow output; the standalone Dungeon Engine project is not linked into the mod DLL and is not included as a runtime feature.

## Not completed / blockers

- The Stage 4 runtime factory and capture/restore adapters are still in `src/Core`; they have not yet been migrated into the autonomous module.
- MineShaft factory side effects still require a full source/API audit before being enabled as a module adapter.
- VolcanoDungeon direct factory remains fail-closed; its saved seed/layout strategy has not been proven against the target runtime.
- Android `System.Random` implementation compatibility and end-to-end device restoration remain BLOCKED.
- No integration with QuickSaveCore, ModEntry, SaveService, another specialized engine, or the game lifecycle was performed.
- Stage 5 Entity Engine was not started.
- No PR, merge, release, or main-branch change was made.

## Next implementation slice

Extend the standalone Dungeon Engine with versioned floor/map snapshot contracts and read-only map compatibility checks. Then implement the MineShaft runtime adapter behind a separate adapter boundary, with transactional cache rollback and dedicated API probes. Keep Volcano restoration disabled until its factory and RNG behavior are independently proven.
