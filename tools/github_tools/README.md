# QuickSave package tooling

This folder vendors a small, reviewed subset of `Vania202255/github-tools` for reproducible CI packaging. Upstream repository: https://github.com/Vania202255/github-tools (feature branch `feat/safe-quicksave-tooling`). The vendored helpers are deliberately local and dependency-free so the public QuickSave CI does not need credentials to access the private tools repository.

- `check_json.py manifest.json i18n/` validates mod metadata and localization JSON before build.
- `pack_mod.py SOURCE OUTPUT.zip --prefix Mods/QuickSave` creates the installable archive layout, checks the manifest, excludes common secrets/build junk, rejects symlinks, writes atomically, and validates ZIP CRCs.

Do not point these tools at a live save directory. The packer accepts only a mod folder with `manifest.json`.
