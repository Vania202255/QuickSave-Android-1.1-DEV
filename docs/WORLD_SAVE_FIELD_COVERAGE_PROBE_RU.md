# World Save — SaveGame field coverage probe

Date: 2026-12-26

## Purpose

Prevent silent omission of a vanilla SaveGame field when maintaining the Stardew runtime adapter. The probe reads the exact checked-in Stardew Valley assembly used by CI; it does not rely on a public decompiled source from another patch version.

## Method

1. Locate the compiler-generated state-machine type for StardewValley.SaveGame.getSaveEnumerator.
2. Read the MoveNext IL and collect every stfld whose target field is declared on SaveGame.
3. Read the adapter's BuildSaveGame and CopyTutorialState IL and collect its SaveGame stfld assignments.
4. Compare the two field-name sets; fail CI if any vanilla-assigned field is missing or the adapter writes an unreviewed extra field.
5. Print the loaded StardewValley assembly version for traceability.

## Exact CI result

- StardewValley assembly version: 1.6.15.3
- Vanilla SaveGame.getSaveEnumerator assigned fields: 84
- Adapter assigned fields: 84
- Missing fields: 0
- Extra fields: 0
- Result: PASS
- CI run: [51960618063](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51960618063)
- Commit: f325240e331851e181f0dfdeac921f1e72863534

## Limits

This probe proves that the adapter writes every SaveGame field explicitly assigned by the vanilla iterator and does not add extra assigned fields. It does not prove that each field's value source is semantically identical, that every nested runtime object/collection is fully covered, that the XML round-trip works in-game, or that Android SaveGame.Load succeeds. Those remain separate checks.
