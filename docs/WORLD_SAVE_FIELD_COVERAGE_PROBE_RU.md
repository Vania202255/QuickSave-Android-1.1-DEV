# World Save — SaveGame field and source-context probe

Date: 2026-12-27

## Purpose

Prevent silent omission or accidental extra writes in the Stardew World Save adapter and retain exact-version IL evidence for field-source review. The probe reads the exact Stardew Valley 1.6.15.3 assembly used by CI, not a public decompilation from another patch version.

## Method

1. Locate the compiler-generated state machine for \`StardewValley.SaveGame.getSaveEnumerator\`.
2. Read \`MoveNext\` IL and collect each \`stfld\` targeting a \`SaveGame\` field.
3. Read adapter \`BuildSaveGame\` and \`CopyTutorialState\` IL and collect their \`SaveGame\` assignments.
4. Compare field-name sets; CI fails if a vanilla-assigned field is missing or the adapter writes an unreviewed extra field.
5. Emit instruction windows around every vanilla and adapter assignment as \`WORLD_SAVE_FIELD_IL_VANILLA\`, \`WORLD_SAVE_FIELD_IL_ADAPTER\`, and \`WORLD_SAVE_FIELD_IL_ADAPTER_TUTORIAL\` for source mapping review.
6. Probe exact field types and relevant lambdas, including global-inventory cleanup and NetRef unwrapping.
7. Validate RHS source anchors for all 84 assigned fields, including special handling for weddingsToday and the three TutorialManager assignments.
8. Validate Capture's mutation boundary: only saveTime/gameVersion/gameVersionLabel are temporarily written to Farmer, and the writes are restored through finally.
9. Assert that the runtime graph scanner recursively inspects public non-XmlIgnore fields/properties and roots the full SaveGame source set, including NetWorldState, FarmerTeam, options, splitscreen options, custom data, world-state IDs, mine changes and dish-of-the-day.
10. Assert that Farmer graph auditing covers the exact `NetWorldState.farmhandData.Values` source used for `SaveGame.farmhands`, including disconnected farmhands.
11. Assert that the thin load adapter validates a safe staged-name segment and delegates to the exact vanilla `SaveGame.Load(string, bool, bool)` overload with both flags false, without performing file operations.
12. Execute the staged-name guard with null, empty, whitespace, dot-only, slash, backslash and traversal inputs; verify each is rejected before vanilla loader state is touched.
13. Validate the post-load identity/metadata/location-manifest reader source members against exact 1.6.15.3 IL.

## Exact CI result

- StardewValley assembly version: 1.6.15.3
- Vanilla SaveGame assigned fields: 84
- Adapter assigned fields: 84
- Missing fields: 0
- Extra fields: 0
- World Save core tests: 32 passed, 0 failed
- Exact vanilla SaveGame assignments: 84; adapter assignments: 84; missing: 0; extra: 0
- RHS provenance: 84/84 fields validated against exact Stardew 1.6.15.3 IL
- Capture mutation boundary: three temporary Farmer metadata fields restored in finally; no direct FarmerTeam/GameLocation field writes
- Runtime graph audit: recursive public serialized-member traversal plus explicit SaveGame roots
- CI run: [52136791689](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52136791689)
- Exact source commit: \`2b38236c275eb75ff5861e069fbd18407879e725\`

## Additional semantic probes

- Vanilla global-inventory predicate is \`Inventory.HasAny() == false\`; remaining inventory items are converted to arrays with \`Inventory.ToArray()\`. Adapter uses the same predicate and conversion but filters a temporary dictionary, leaving live \`FarmerTeam.globalInventories\` unchanged. Null inventory refs fail closed.
- Vanilla \`SaveGame.locations\` is constructed from \`Game1.locations\`. Adapter preserves that list except generated MineShaft/Volcano floors reserved for Dungeon Engine; it does not append currentLocation or farm.
- \`Building.indoors\` is \`NetRef<GameLocation>\` and is not \`XmlIgnore\`; nested interiors are traversed separately for graph coverage and the location/map manifest.
- \`SaveGame.broadcastedMail\` is \`HashSet<string>\`; \`locations\` and \`farmhands\` are \`List<GameLocation>\` and \`List<Farmer>\`; \`weddingsToday\` is \`List<long>\`; \`raccoonBundles\` is \`bool[]\`; \`farmerFriendships\` is a SaveablePair array.
- Adapter fails closed for null \`weddingsToday\` and null friendship refs rather than silently substituting or dropping data.
- Map fingerprint Game API probe detects static tile index and animated frame interval changes without loading a GameLocation map.
- Restore manifest comparison allows a map that was unloaded at capture to be loaded by normal startup; maps fingerprinted at capture must remain loaded and match their fingerprint.
- NetFields shape probe confirms `NetFields.fields` is enumerable, NetRef/NetList wrappers enumerate their values, and `NetLongDictionary<Inventory>` enumerates `SerializableDictionary<long,Inventory>` / `KeyValuePair<long,Inventory>`.
- Adapter recursively traverses NetFields fields and values with reference-cycle detection, depth limit 64 and node limit 100,000. Unknown assemblies, inaccessible NetFields storage and getter/enumerator failures reject the snapshot.

## Limits

The 84 assignment/source anchors and generic public-member traversal do not by themselves prove runtime value equivalence for every field. Manual source review and adapter-specific probes reduce risk, but a live game-state fixture remains pending. Texture-only map changes and maps unloaded at capture are not content-fingerprinted. The isolated runtime probe verifies capture and self-preflight only; Android XML capture and host-driven vanilla SaveGame.Load round-trip remain separate acceptance gates. Linux CI is not Android acceptance.
