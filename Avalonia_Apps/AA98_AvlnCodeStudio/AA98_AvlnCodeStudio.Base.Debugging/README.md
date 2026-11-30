# NetCoreDbg sessions

`NetCoreDbgDebugSessionService` supports attaching to an existing process by
positive PID. Stopping an attached session sends DAP `disconnect` with
`terminateDebuggee: false`; it never intentionally terminates the target.

`StopSessionAsync` honors cancellation before it takes ownership of stopping a
session. Once stopping begins, detach and adapter cleanup are non-cancelable so
a canceled UI request cannot discard the session while leaving its target
attached. The adapter is given two seconds to exit after disconnect; if it
does not, only the adapter process is terminated. Launch sessions continue to
use `terminateDebuggee: true`.
