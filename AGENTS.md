# Working rules for QuickSave Android

## Mandatory reading order

Before changing code, read:
1. .state/PROJECT_STATUS.md
2. docs/KNOWN_LIMITATIONS.md
3. docs/ANDROID_RUNTIME_TEST_CHECKLIST.md
4. The relevant design/compatibility document under docs/
5. The exact source files and tests being changed

Use docs/DOCUMENTATION_INDEX_RU.md to distinguish current documents from archived history.

## Branch and Git safety

- Do all current development on feat/dungeon-entity-stable-identity.
- Never commit to main or quicksave-1.5.1-dungeon-state-dto.
- Do not merge, rebase, force-push, reset, or rewrite protected/history branches.
- Do not create/delete branches, PRs, tags, or releases unless the user explicitly asks.
- Do not close or retarget existing PRs.
- Before every ref update, fetch the branch head and use an expected-SHA lease.
- Make small, purpose-specific commits. Keep source changes separate from repository/documentation maintenance.

## User data and save safety

- Never modify, rename, move, or delete vanilla Stardew save files or their backups.
- Never run destructive tests against the only copy of a save.
- Test game behavior only with a disposable copy.
- Do not infer that Android app data is missing from Termux visibility.
- Do not add personal save files, private logs containing personal data, APKs, or unrelated mod archives to the source tree.

## Functional invariants

- Ordinary/non-dungeon world state must continue to use the normal vanilla save path.
- The one-floor rule applies only to generated MineShaft, Skull Cavern, and VolcanoDungeon levels: capture/restore exactly the single generated floor the player is currently on.
- It does not mean the whole world save contains only one location.
- Never modify the vanilla save path or vanilla backup behavior.
- FTM completeness requires a matching sidecar for every discovered active FTM owner; fewer sidecars than owners is incomplete.
- Unsupported entity graphs or state deltas must fail closed before mutation/commit. Never silently omit state and report success.
- Preserve transactional preflight, rollback, quarantine, and active/previous generation guarantees.

## Build and test

Required command when .NET 9 and exact references are available:

    bash tools/build_and_test.sh

The script checks all nine reference assemblies, version metadata, SHA-256, builds the mod, runs offline tests, and runs the Game API probe.

Also run git diff --check, focused regression tests for changed behavior, and the relevant workflow on the exact commit.

Never claim a build/test passed unless the exact commit's logs show it. A Linux skip of Android-only probes is NOT an Android pass.

## Android release gates

Use docs/ANDROID_RUNTIME_TEST_CHECKLIST.md as the authoritative R1-R12 checklist. Keep every item PASS / FAIL / BLOCKED with evidence. Source implementation, offline test pass, Linux CI pass, and Android device runtime pass are distinct.

No production/release ZIP, release, or "ready" claim until the required source and Android gates are satisfied. Exception: when the user explicitly requests an Android device test, a clearly named `TEST_ONLY` installable ZIP may be built from the exact source/test-green feature-branch commit solely to collect Android runtime gate evidence. Such a package must state that Android validation is pending, must not be published as a GitHub Release/tag, and must instruct testing only on a disposable save copy. This exception does not permit a production-ready claim; the release gate remains closed. Current branch is explicitly not release-ready.

## Evidence and documentation

- Keep current status only in .state/PROJECT_STATUS.md.
- Keep current architecture/design/limitations in docs/.
- Put historical material in archive/; do not delete evidence just because it is old.
- New current-branch logs go in logs/; concise test summaries go in reports/.
- Each report must identify exact commit SHA, runtime/SDK, command/workflow, result, skipped checks, and artifact hashes where applicable.
- Do not copy old 1.0/1.1 claims into current status without revalidation.
- Update README/status/index when repository structure or release gates change.

## Tool and cost constraints

- Use free tools and free CI capacity only. Do not spend credits or trigger paid services.
- Do not change Dropbox content or other connected storage unless separately requested.
- Do not publish source artifacts or upload files to external locations unless requested.
