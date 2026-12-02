# Debugger event-handler isolation

`NetCoreDbgDebugSessionService` now invokes `SessionEventReceived` subscribers
individually. A throwing callback is traced and does not stop later handlers
or interrupt DAP communication.

The `NetCoreDbgDebugSessionServiceTests` net10 class passed **9 tests** with
**2 optional integrations skipped**. This parent verification reran the
already-built test assembly with `--no-build --no-restore`; the agent's
preceding test-project build used SDK 11.0.100 and
`BuildProjectReferences=false`. TRX:
`NetCoreDbgDebugSessionServiceTests-net10.trx` (SHA-256
`D92A728FF70EB47E3208F24C55815064D54F423C0F048B1AD2A5AD51C5B37120`).

Optional real-adapter tests were not run. Existing dependency compatibility
warnings remain; no warning suppression was added.
