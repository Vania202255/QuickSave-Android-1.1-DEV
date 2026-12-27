# Diagnostics Engine

Standalone passive diagnostics core for QuickSave Android. Targets .NET 9 and depends only on the BCL.

## Scope

The engine stores bounded, value-only evidence for the full snapshot lifecycle:

- runtime/session metadata;
- capture inputs and capture-stage outcomes;
- entity audit counts, identities and runtime types;
- DTO/payload format, byte length and SHA-256 digest;
- serialization outcomes;
- integrity checks and coverage;
- restore preflight, restore steps and rollback outcomes;
- post-restore validation;
- explicit skip, reject, partial, unknown and failure reasons.

The engine assigns a monotonically increasing sequence inside each diagnostics session. Producers correlate records using a 32-character opaque hexadecimal operation ID (or hash an upstream ID first); they must not use save names, player names, paths or other user data as correlation IDs.

## Privacy and non-interference

- No raw payload bytes, serialized save content, arbitrary message text, file paths, save names, player names, live game objects, delegates or Exception instances are accepted.
- Payload evidence is metadata only: format, length and SHA-256.
- Entity identity is represented only by a SHA-256 digest.
- Exception evidence is limited to type name, HResult and optional stack digest; exception messages and raw stack traces are excluded.
- Tokens reject whitespace, path separators, control characters and non-ASCII data. Type names use a narrow allow-list of CLR identifier characters.
- The bounded ring buffer defaults to 4,096 events and 2 MiB. Evictions and rejected records are counted in the report.
- The engine performs no file/network I/O, logging, game API calls, callbacks or world mutations. It never throws from TryRecord into a save/load caller.

## Export boundary

TryCreateReport returns UTF-8 JSON bytes only. A later platform adapter owns the export destination and timing. The intended integration will export after the game exits to Downloads, but lifecycle hooks and Android file access are deliberately not implemented here.

## Isolation

No references to Stardew Valley, SMAPI, QuickSaveCore, World Save, FTM, Dungeon, Entity, Integrity or Transaction projects are present. No other kernel or game lifecycle is referenced. The final integration stage may connect versioned event contracts only after all autonomous kernels pass their gates.

## Source-derived diagnostics rules

The inspected QuickSave 1.5.1-dev.8 TEST_ONLY package states that unsupported floor/entity states must remain PARTIAL/UNKNOWN/FAILED, FTM coverage must fail closed when an active owner has no matching sidecar, and the isolated System.Random probe must not touch Game1.random. Historical SMAPI traces show that one save operation crosses distinct FTM owner discovery, type audit, serialization, sidecar capture, commit, and terminal result stages. Diagnostics records these as separate events; it does not infer success from an intermediate event.

The existing Stardew Mod Diagnostics 2.0 source is a reference for bounded sampling and forensic evidence, not a dependency and not a reason to add SMAPI hooks to this core.

## Build and tests

    dotnet run --project tests/DiagnosticsEngine.Tests/QuickSave.DiagnosticsEngine.Tests.csproj -c Release

The console test suite covers session lifecycle, event validation, bounded eviction, byte limits, digest-only payload metadata, coverage states, JSON export, and concurrent producers.
