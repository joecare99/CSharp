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

Exceptions thrown by `SessionEventReceived` subscribers are traced and isolated
per handler. A UI or extension callback failure therefore does not stop the DAP
reader or interrupt communication with the debug adapter.

The Workbench attach command parses the entered PID as an invariant-culture
integer and accepts only positive values; surrounding whitespace is accepted.
Invalid input is rejected before the debugger service is called. While an
attach is pending the Workbench reports its progress, reports service failures
in the notification area, and releases its busy state. If the selected project
changes before an attach completes, the late session is stopped instead of
being adopted. If that cleanup fails, the session is retained as the active
session and the failure is surfaced so it remains reachable for a later stop.
Focused coverage for these branches is recorded in
`tools/ReleaseAcceptance/workbench-pid-attach-20261202c/README.md`; it does not
constitute live DAP acceptance.
