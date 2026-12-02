# Encrypted credential vault lifecycle

`EncryptedFileCredentialProvider.GetStatusAsync` now revalidates the opened
vault snapshot while unlocked. A missing vault clears the in-memory key and is
reported as unavailable; an externally changed vault clears the key and is
reported as locked. The user can explicitly reinitialize or unlock again.
Provider selection and failure behavior remain explicit; no fallback was added.

The full Config.Secrets net10.0 test project passed **17/17 executed tests**,
with **4 opt-in platform/keyring tests skipped** (21 total). The archived TRX
is `ConfigSecrets-net10.trx` (SHA-256
`631D2BF1F289EC7353B4554BEAFDDB1B46F3ECA274727FE10604D175A69FDAC8`).

The provider intentionally rejects reparse-point paths. The checkout path
`C:\Projekte` is a junction to `D:\Projekte`, so the first test attempt using
that path failed the expected path guard. A physical-path build attempt later
hit duplicate generated assembly attributes while unrelated literal `$root`
directories were present in other projects; those directories were not
modified. The successful run used the already-built test assembly with
`TEMP`/`TMP` under the physical `D:\Projekte` path and `--no-build
--no-restore`. No warnings were suppressed. The initial build emitted no
warnings.

This is focused Windows net10 evidence; other keyrings, physical/screen-reader
accessibility and full release acceptance remain open.
