# QuickSave Android — agent instructions

Read and obey `AGENTS.md` and `CHATGPT_WORKFLOW_RU.md` before any work.

Mandatory source of truth:
1. `.state/PROJECT_STATUS.md` on the exact current HEAD.
2. `docs/KNOWN_LIMITATIONS.md`.
3. `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`.
4. `docs/DOCUMENTATION_INDEX_RU.md` and the relevant design spec.

Current development is on `feat/dungeon-entity-stable-identity` unless PROJECT_STATUS explicitly changes. Never commit to `main` or `quicksave-1.5.1-dungeon-state-dto`. Do not merge, rebase, force-push, reset, rewrite history, delete branches, close/retarget PRs, or publish releases without explicit user approval.

Preserve vanilla save files/backups. Ordinary world state remains on the vanilla save path. Special generated-floor handling is limited to the one current MineShaft/Skull Cavern/VolcanoDungeon floor. FTM sidecar gaps and unsupported entity state must fail closed. Never claim Android runtime success from Linux CI or skipped tests.

Use disposable saves for risky tests. Use free tools only. Report exact commit SHA, changed paths, commands, test results, skipped checks, Android PASS/FAIL/BLOCKED status, artifact hashes, and remaining risks. TEST_ONLY packages are not releases.
