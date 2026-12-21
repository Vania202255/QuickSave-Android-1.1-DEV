# QuickSave Android 1.0 — post-fix build

Date: 2026-12-19T23:20:16

## Change
Fixed ResolveSlot fallback for slot names rejected by ASCII-only validation.
Normal valid slot names remain unchanged. Unsupported names use
QuickSave_<uniqueId>, followed by validation.

## Build evidence
- dotnet test tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release: successful exit.
- dotnet build QuickSave.csproj -c Release: successful.
- Output: bin/Release/QuickSave.dll
- DLL size: 122880 bytes
- DLL SHA256: 78ba411706a84ec886234bb5d4dfb434b27a5f5723e4c516a75ab91e425b718e

## Runtime status
Android in-game save/load verification is still required.
A successful build does not establish runtime correctness.
