# C# language navigation

## Toggle C# line comments

**Edit → Toggle C# line comments** operates on the active `.cs` text editor.
Without a selection it uses the caret line; otherwise it includes every touched
line except a line whose start is exactly the selection end, in either selection
direction. Blank/whitespace-only lines are unchanged. Each nonblank line uses
its own indentation (including mixed tabs and spaces). If all such lines start
with `//` after indentation, one `//` is removed; otherwise `//` is inserted
on all of them. Existing line endings and the final newline state are preserved.

This is a textual line operation, not C# syntax analysis or a safe refactoring:
it can change strings, block comments, directives, or other syntax. Selection
and caret offsets follow the edited text; an offset inside a removed marker
clamps to its start, and an offset at an insertion moves after the marker.
One invocation is one editor undo step; a blank-only operation makes no edit.
No keyboard shortcut is assigned.

Go to Definition uses the current editor text and snapshots of open C# documents
in the active project's reachable project graph. It does not save those buffers.
The active file must belong to the uniquely nearest workspace project and be
included in its Roslyn project; equally near project owners are rejected.
Multi-target projects require an explicit target framework. Metadata-only
symbols and unresolved source definitions return no location.

When a physical source file is linked into multiple reachable projects, its
open-buffer text is applied to every linked Roslyn document in the snapshot.
Each project still parses that text with its own framework and compilation
settings; no project or source files are saved.

For a selected multi-target project, the selected framework applies to that
project only. MSBuild still negotiates each `ProjectReference` against that
referenced project's target frameworks (for example, a `net9.0` consumer can
use a `netstandard2.0` reference even if it also targets `net10.0`). Open source
buffers in that reference graph are overlaid on the negotiated project
snapshots; a referenced project must not inherit the consumer's framework just
because language services selected it.

The workbench discards a result if the workspace, selected framework, editor,
caret, source text, or open-document snapshots change while it is computed.
Requests support cancellation, including while waiting for the workspace gate.
Completion also honors an already-canceled request before returning an empty
result for an unknown or ambiguously owned file. Without cancellation, those
cases still return no suggestions; open buffers are not saved.

Completion matches valid Unicode escapes in identifier prefixes (for example
`this.\u0044r` matches `Draft`). Applying the suggestion replaces the whole
identifier, including the escape, and places the caret after the inserted name.
Incomplete or invalid escapes retain Roslyn's normal completion behavior.

Signature help uses Roslyn's unique method or constructor candidate when
overload resolution fails, for example while a required argument is missing.
It does not pick an arbitrary candidate when several overloads remain, or
when the candidate is inaccessible. For an unresolved call only the unique
candidate is displayed, so inaccessible sibling overloads are not exposed.
A resolved call keeps its selected signature as before.

The focused net10 tests cover ambiguous ownership, cancellation, unsaved
cross-file snapshots, framework selection and stale workbench results. They
passed on Windows and Linux; the isolated restore still reports existing
`NU1701` compatibility warnings for Microsoft.Build and Microsoft.IO.Redist.

Older-target execution remains unverified. On Windows, a fresh net8 test
assembly using TestHost 18.12.0 and System.Text.Json 11.0.0 aborted before
even one `AppContextContractTests` test could execute: SDK 11's VSTest reported
`MissingMethodException` for `JsonObjectInfoValues<T>.set_ObjectCreator` while
processing `ProtocolVersion` on runtime 8.0.33. Running the same unchanged
assembly with SDK 10's VSTest timed out after 30 seconds; its host diagnostic
records the same exception before the timeout. This identifies a test-platform
protocol/assembly incompatibility, not a C# language-service failure. Previous
net9 runs also failed during protocol negotiation; a new net9 build attempt
was separately blocked by duplicate generated attributes from concurrently
created, unowned `$root` directories. No package graph, target policy, or warning
suppression was changed. Full command output, host/runner diagnostics, TRX,
and resolved graph are retained under
`tools\ReleaseAcceptance\csharp-older-testhost-20261202`.

## Saved project references and visual bindings

After an external edit to a saved `.csproj` ProjectReference, choose
**Edit → Refresh binding context from saved projects**. This invalidates
semantic snapshots for projects in the current workspace and queues the active
designer and language analysis again. It does not reload the workspace's
project list, reload editor tabs, save files, or resolve disk/editor conflicts.
An unsaved `.csproj` buffer is not evaluated: the refresh reads the saved
project. Open C# buffers are still overlaid without saving. Successful
Workbench `.csproj` saves also invalidate affected snapshots and refresh the
active designer.

There is no automatic external-project watcher guarantee. In particular, this
command is verified for saved `ProjectReference` removal, addition and
conditions in an existing workspace project; it is not a general external
change monitor or a guarantee for imports, solution membership, arbitrary
MSBuild changes, other designer hosts, or unsaved project XML. The operation
does not introduce a save or conflict policy. Switch or reopen the workspace
as needed for changes to its project list.
