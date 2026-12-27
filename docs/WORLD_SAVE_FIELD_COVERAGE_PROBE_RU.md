# World Save — SaveGame field and source-context probe

Date: 2026-12-26

## Purpose

Prevent silent omission or accidental extra writes in the Stardew World Save adapter and retain exact-version IL evidence for field-source review. The probe reads the exact Stardew Valley 1.6.15.3 assembly used by CI, not a public decompilation from another patch version.

## Method

1. Locate the compiler-generated state machine for \`StardewValley.SaveGame.getSaveEnumerator\`.
2. Read \`MoveNext\` IL and collect each \`stfld\` targeting a \`SaveGame\` field.
3. Read adapter \`BuildSaveGame\` and \`CopyTutorialState\` IL and collect their \`SaveGame\` assignments.
4. Compare field-name sets; CI fails if a vanilla-assigned field is missing or the adapter writes an unreviewed extra field.
5. Emit instruction windows around every vanilla and adapter assignment as \`WORLD_SAVE_FIELD_IL_VANILLA\`, \`WORLD_SAVE_FIELD_IL_ADAPTER\`, and \`WORLD_SAVE_FIELD_IL_ADAPTER_TUTORIAL\` for source mapping review.
6. Probe exact field types and relevant lambdas, including global-inventory cleanup and NetRef unwrapping.

## Exact CI result

- StardewValley assembly version: 1.6.15.3
- Vanilla SaveGame assigned fields: 84
- Adapter assigned fields: 84
- Missing fields: 0
- Extra fields: 0
- Offline tests: 174 passed, 0 failed
- .NET 9 build: 0 errors; 6 existing nullable warnings in \`DungeonMonsterNetFieldsCodec.cs\`
- Stardew adapter build: 0 warnings, 0 errors
- CI run: [51972426394](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51972426394)
- Exact source commit: \`fcdb7880d27b9a2e952e71e5924bfb8e119df3d0\`
- TEST_ONLY artifact ID: \`17919829649\`; digest \`sha256:382029c7d2a37e8c15554f22a02ec060886259fcefa336ec26b36e5bd0e34397\`

## Additional semantic probes

- Vanilla global-inventory predicate is \`Inventory.HasAny() == false\`; remaining inventory items are converted to arrays with \`Inventory.ToArray()\`. Adapter uses the same predicate and conversion but filters a temporary dictionary, leaving live \`FarmerTeam.globalInventories\` unchanged. Null inventory refs fail closed.
- Vanilla \`SaveGame.locations\` is constructed from \`Game1.locations\`. Adapter preserves that list except generated MineShaft/Volcano floors reserved for Dungeon Engine; it does not append currentLocation or farm.
- \`Building.indoors\` is \`NetRef<GameLocation>\` and is not \`XmlIgnore\`; nested interiors are traversed separately for graph coverage and the location/map manifest.
- \`SaveGame.broadcastedMail\` is \`HashSet<string>\`; \`locations\` and \`farmhands\` are \`List<GameLocation>\` and \`List<Farmer>\`; \`weddingsToday\` is \`List<long>\`; \`raccoonBundles\` is \`bool[]\`; \`farmerFriendships\` is a SaveablePair array.
- Adapter fails closed for null \`weddingsToday\` and null friendship refs rather than silently substituting or dropping data.
- Map fingerprint Game API probe detects static tile index and animated frame interval changes without loading a GameLocation map.
- NetFields shape probe confirms `NetFields.fields` is enumerable, NetRef/NetList wrappers enumerate their values, and `NetLongDictionary<Inventory>` enumerates `SerializableDictionary<long,Inventory>` / `KeyValuePair<long,Inventory>`.
- Adapter recursively traverses NetFields fields and values with reference-cycle detection, depth limit 64 and node limit 100,000. Unknown assemblies, inaccessible NetFields storage and getter/enumerator failures reject the snapshot.

## Limits

The assignment count and emitted IL windows do not by themselves prove runtime value equivalence for every field. Manual source-context review and additional adapter-specific probes reduce risk, but an automated per-field semantic comparison and a live game-state fixture remain pending. Remaining public non-NetFields member coverage, automated semantic source/value equivalence, texture-only/unloaded-map compatibility, and Android XML capture/load round-trip are separate acceptance gates. Linux CI is not Android acceptance.
