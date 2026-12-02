# Multi-file partial-commit rollback

Added a deterministic regression in which the second target changes externally
after the first file has been committed. The apply operation reports the
conflict, restores the first file, preserves the external change, and records
no undo/redo history. The Workspaces component README documents this behavior.

The focused net10 test
`Apply_RollsBackEarlierFilesWhenLaterFileChangesAfterPartialCommit` passed
**1/1**. The parent reran the already-built test assembly with
`--no-build --no-restore`; the preceding test-project build used SDK 11.0.100
with `BuildProjectReferences=false`. TRX:
`RollbackPartialCommit-net10.trx` (SHA-256
`611C60199DF842B09D1F52597EE032AF65EC93B1CF34195D321B7708170AB4F0`).

`Prepare_RejectsFileTargetsThatContainOtherTargets` now covers both proposal
orders for a file/directory-ancestor conflict. The fresh isolated net10 run
passed **2/2**, with no failures or skips and no `CS0579`. The transcript is
`D:\Projekte\CSharp\Temp\rad-safe-changes-verify-20261202c.log` (SHA-256
`B2C39158796A0AAE0DD9747A726759EA3996DBC7C14AC8BEB8154BCA538DA6F8`).
Existing dependency-compatibility and net8/net9 support warnings remain
visible; none were suppressed.

Broader workflow integration and acceptance remain open.
