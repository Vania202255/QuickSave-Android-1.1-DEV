---
name: Engineering task
about: A focused QuickSave development task
title: "[TASK] "
labels: []
assignees: []
---

## Goal
<!-- One observable outcome. -->

## Current evidence
- Exact branch / commit:
- Relevant files / logs:
- Reproduction:

## Scope
- In scope:
- Explicitly out of scope:

## Invariants
- Vanilla save path and backups must remain untouched.
- Ordinary world save/load remains vanilla.
- Generated dungeon special handling applies only to the current generated floor.
- FTM completeness requires every active owner sidecar.
- Unsupported state must fail closed.

## Acceptance criteria
- [ ] 
- [ ] 

## Tests and evidence required
- [ ] Focused regression tests
- [ ] Build/offline tests
- [ ] CI on exact commit
- [ ] Android device gates, if relevant

## Safety
- Disposable save required? yes/no
- User data touched? must be no unless explicitly approved
- Free tools only
