# Integrity Engine implementation plan

## Task 1 — Contract and validators
- Add standalone DTOs and stable finding codes.
- Add schema, hash, entity coverage, location identity, mod ownership, and version compatibility validators.
- Expected: isolated project builds with warnings as errors; tests 1–12 pass.

## Task 2 — Restore gates
- Add read-only restore target and observed-state DTOs.
- Add preflight and post-restore validators; plans are returned only when preflight is clean.
- Expected: tests 13–19 pass; no runtime side effects or dependencies.

## Task 3 — Verification and evidence
- Run the isolated test workflow on the exact branch commit.
- Inspect changed paths for forbidden dependencies and whitespace errors.
- Record exact commit, workflow run, test count, skipped Android checks, and remaining limits in the report.
- Expected: workflow success on the implementation commit; Android R1–R12 remain blocked.
