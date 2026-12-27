# Android Runtime Acceptance Checklist — QuickSave Android 1.5.1

Status: **NOT EXECUTED**. This checklist is a release gate, not evidence of a pass.
Target runtime: Stardew Valley Android 1.6.15.3 (Build 26177), SMAPI Android 4.3.2.5, Android 16.
Target mod set for compatibility pass: Content Patcher, Farm Type Manager 1.26.1, Grandpa's Farm 1.15.8, SVE 1.15.11. Record any additional mods.

## Safety rules

- Use a disposable copy of a save. Preserve a separate untouched vanilla-save backup before testing.
- Never test corruption, interruption, or rollback injection against the only copy of a save.
- Do not rename, delete, or replace the vanilla save or its backup as part of QuickSave testing.
- Do not install this development branch over a working mod build unless the test setup is explicitly disposable.
- Ordinary/non-dungeon/non-cave world state must continue to use the normal vanilla save path. The one-floor rule applies only to generated mine, Skull Cavern, and volcano floors.
- A generated floor containing an unsupported or unknown entity must fail closed. Debris/Chunk now has source-level capture/restore code, but it is not Android-proven; do not treat it as supported until R8 passes on the device.
- A test is PASS only when both the observed game state and the corresponding SMAPI/QuickSave log evidence agree. Record FAIL or BLOCKED otherwise.

## R1 — Runtime and storage preflight

- Confirm the exact game, SMAPI, Android, QuickSave and mod versions above.
- Confirm SMAPI loads QuickSave without exceptions.
- Confirm the resolved save root, `Game1.savesPath`, and `Program.GetSavesFolder()` agree where expected.
- Confirm QuickSave's private storage directory can create, durably overwrite, read back, and same-volume move a test file/directory.
- Confirm temporary probe data is removed and existing files/sentinels are unchanged.
- Record whether Android scoped storage allows the app to access its own SMAPI files. Termux visibility alone is not evidence.

## R2 — Ordinary world save/load

- On the farm or another ordinary non-generated location, record time, player position/facing, inventory, chest/object state, terrain and a visible world marker.
- Create a QuickSave snapshot, change those values, then QuickLoad.
- Confirm the saved state is restored.
- Save the game normally after QuickLoad, exit, and reload the vanilla slot.
- PASS only if the normal vanilla save path remains the original slot and the vanilla save remains usable.

## R3 — Generated mine floor round trip

- On a disposable save, enter a generated mine floor and record its exact name, time, player tile/position, map changes, objects, terrain, ladders/warps and supported entities.
- QuickSave, change supported state, then QuickLoad.
- Confirm the same single floor is restored and the player returns to the expected position.
- Confirm logs identify the saved floor and successful post-load validation.

## R4 — Skull Cavern round trip

- Repeat R3 in a generated Skull Cavern floor.
- Verify floor identity, supported mutable state, player location/position and post-load validation.

## R5 — Volcano floor round trip

- Repeat R3 in a generated VolcanoDungeon floor.
- Verify floor identity, supported mutable state, player location/position and post-load validation.

## R6 — One-current-floor isolation

- Create a snapshot while on generated floor A.
- Move to a different generated floor B and create a separate snapshot.
- Inspect each generation's manifest/DTO: it must contain exactly its own current floor, never both floors or cached floors.
- Load A and B in turn; each load must target only the selected saved floor.
- Confirm unrelated active/cached floor instances are not mutated or discarded.

## R7 — Supported entity and map state

- On disposable generated floors, test each supported entity category present in the scenario: Warp, InteriorDoor, object, HoeDirt, ResourceClump, Grass, Tree, BreakableContainer, Bush, DwarfGate, supported vanilla Monster, Debris/Chunk, and exact unchanged Furniture pass-through.
- Verify map tile/property changes and relevant ladders/doors/warps.
- Confirm unsupported payload or membership changes are rejected before any mutation.
- Do not interpret unchanged Furniture pass-through as support for furniture edits or membership changes.

## R8 — Debris/Chunk full-state round trip and fail-closed behavior

- Test candidate: `QuickSave Android 1.5.1-dev.3 TEST_ONLY`. The package is explicitly not a release; keep a copy of the previous mod and use only a disposable save slot.
- Use a disposable save and a generated floor containing both resource Debris and item Debris. Prefer at least one Debris with multiple Chunk entries; include a `toHover` Farmer/NPC reference if the game state naturally provides one.
- QuickSave while on that floor. Confirm the generation records the Debris count, stable GUID/order identity, full NetFields payload, CLR DTO and hover-reference validation. In SMAPI log, look for `Generated-floor Debris capture validated` and `Generated-floor Debris preflight passed`; after additions, also expect `Generated-floor Debris collection applied` with GUID/order verification.
- Change the game state after saving, then QuickLoad.
- Verify the same Debris membership and order are restored, including the original GUID identity, item type/quality/stack, chunk count/order, position/velocity/acceleration, sink timer, color/scale and other NetFields values.
- Verify CLR-only state: bounce/animation timers, fishable/sinking/movement flags, relative popup position, return-to-player timer, per-Chunk bounce/bob/rotation state, and `toHover` resolving to the exact retained Farmer/NPC object rather than a detached duplicate.
- After restore, cause a new Debris/Chunk to be added through ordinary gameplay (for example, drop an item). Confirm the new chunk appends after restored chunks and does not overwrite an existing slot.
- Verify the restore does not perturb either global RNG stream and that a second save/load cycle remains stable.
- If the factory already produced Debris, confirm exact unchanged matches are accepted; factory removals, replacements, mixed matched-plus-added collections, ambiguous/dangling hover references, unsupported callbacks or unknown runtime types must fail before mutation.
- If any required codec or reference check rejects the state, confirm the generation is not promoted, no partial Debris collection is applied, rollback restores the prior collection, FTM temporary extraction is cleaned/restored, and vanilla save/backup remain unchanged.
- Record this test as BLOCKED until it passes on Android. A Linux compile or offline test pass is not evidence of Debris runtime support.
- Also record any unsupported NPC/FarmAnimal, FruitTree, GiantCrop, mod-assembly Monster or other entity rejection.

## R9 — FTM 1.26.1 sidecars

- With FTM, Grandpa's Farm and SVE enabled, verify all discovered FTM owners and sidecars are logged.
- Confirm each active owner has a matching sidecar in the generation; fewer sidecars than owners must be reported incomplete/partial.
- Save snapshots A and B, then load A and verify FTM state corresponds to A.
- Exercise absent, empty, partial and stale-owner sidecar cases on disposable copies.
- Confirm stale sidecars are quarantined safely and no FTM data is silently treated as complete.

## R10 — Active/previous generation and recovery

- Create at least two valid snapshots; verify active and previous generations exist and validate.
- On a disposable copy only, corrupt or interrupt staging/commit and restart.
- PASS if recovery selects a valid generation or fails closed without promoting partial data.
- Confirm only QuickSave-owned temporary/quarantine paths are changed; vanilla save data is untouched.

## R11 — Load failure and transaction safety

- Exercise a deliberately invalid/incompatible sidecar on a disposable copy.
- Confirm preflight rejects it before mutation, or a failed apply restores all touched state.
- Confirm rollback runs in reverse order, reports rollback failures, and never reports success when state is partial.
- Confirm the original save name/location is restored after failed load; no lingering `QuickSaveAndroidLoadTemp` save becomes the normal save target.

## R12 — Export, logs and final regression

- Exit the game and confirm the diagnostic/analyzer report (if enabled) is written to the intended Downloads location without requiring access to another app's private data.
- Reopen the game and verify ordinary saving still targets the original vanilla slot.
- Collect the full SMAPI log, QuickSave generation listing, manifests/DTO metadata, screenshots and exact versions.
- Repeat R2 after all dungeon/FTM tests.
- Final reviewer records each R1–R12 as PASS / FAIL / BLOCKED with evidence. Any required BLOCKED or FAIL prevents a release ZIP from being labelled ready.

## Evidence record template

For each run, record:
- Date/time and device model / Android build:
- Stardew Valley / SMAPI / QuickSave versions:
- Mods and versions:
- Test ID (R1–R12) and disposable save slot:
- Expected result:
- Actual result:
- QuickSave/SMAPI log excerpt or log link:
- Generation/sidecar evidence:
- Result: PASS / FAIL / BLOCKED

## Current known blockers (source/CI status, not device results)

- Android runtime acceptance has not been executed for this branch.
- Linux CI skips the Android private-storage probe, live Debris/Chunk NetFields graph probe, and Chest NetFields restore callback.
- Debris/Chunk capture and transactional collection restore are implemented in source, but Android NetFields/CLR/Item NetRef/toHover/RNG/NetCollection runtime round-trip remains unexecuted and is a release blocker.
- Chest/Monster live restore, FTM/SVE/Grandpa's Farm integration, current-floor isolation, and vanilla-save preservation still require the Android acceptance run.
- A successful Linux build and 116 offline tests do not satisfy these device gates.


## Android emergency backup bridge (dev.6)

1. В отдельной копии слота включить Stardew auto-save и войти в обычный мир.
2. Увести приложение в фон через Home/Recents; дождаться строки `ANDROID_PAUSE_BACKUP_READY` в QuickSave log.
3. Вернуться в игру и проверить, что игровой цикл возобновился, игрок и текущая локация не повреждены.
4. Повторный pause без изменения мира в течение 10 секунд не должен создавать дубликат поколения.
5. Для проверки title recovery использовать отдельную копию: создать emergency marker, завершить процесс без штатного Saved event, запустить игру и подтвердить native Continue prompt. Ожидать staged load и восстановление исходного save name.
6. Проверить отрицательный сценарий: если vanilla save новее marker более чем на 2 секунды, prompt отсутствует; если nonce/поколение повреждены, marker отклоняется.
7. Выполнить обычный end-of-day save. Marker должен быть удалён, а vanilla save оставаться единственным штатным сохранением.
8. Отклонить prompt: удаляется только marker, active/previous generation остаются.
9. Если title load не завершается, marker уже consumed (crash-loop protection); проверить, что ручной QuickLoad всё ещё видит active/previous generations.
