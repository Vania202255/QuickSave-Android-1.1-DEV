# OpenCode model chain — QuickSave Android 1.1 DEV

The sequential workflow script is `run_quicksave_chain.sh`. It is not run automatically by this package.

Configured model IDs (eight):

1. `opencode/deepseek-v4.1-flash-free`
2. `opencode/big-pickle`
3. `opencode/hy4-flash-free`
4. `opencode/iceman-free`
5. `opencode/mimo-v2.6-flash-free`
6. `opencode/muse-ember-1.1-free`
7. `opencode/nemotron-3.5-lightning-free`
8. `opencode/nemotron-3.5-super-vl-free`

At launch the script checks `opencode models`, then runs one minimal `OK` preflight request per listed model. A missing or failed model is marked SKIP; the rest of the chain continues. This can consume one request per available model. To skip actual preflight and only check the local list, set `QUICKSAVE_SKIP_PREFLIGHT=1`.

The script writes per-model IDs, start/end timestamps, exit codes and results. It uses a lock to prevent two chains from running simultaneously. The user must explicitly launch it; do not run it automatically.
