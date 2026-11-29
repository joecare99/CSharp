# Workbench MVVM smoke test

Run from the repository root in an interactive desktop session. The wrapper
sets output and intermediate roots before MSBuild evaluates the solution and
referenced projects, so every project in the graph uses host-specific paths:

```powershell
$root = Join-Path (Get-Location).Path ("..\..\Temp\workbench-mvvm-windows-" + [guid]::NewGuid().ToString("N"))
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchMvvmSmoke\WorkbenchMvvmSmoke.csproj "-p:HostArtifactRoot=$root"
```

On WSL/Linux, run the matching wrapper:

```bash
root="$(pwd)/../../Temp/workbench-mvvm-linux-$(date +%s%N)"
bash tools/build/dotnet-isolated.sh run --project tools/WorkbenchMvvmSmoke/WorkbenchMvvmSmoke.csproj "-p:HostArtifactRoot=$root"
```

By default, outputs and intermediates are written beneath `CSharp/bin/windows`
and `CSharp/obj.net/windows` on Windows, or `CSharp/bin/linux` and
`CSharp/obj.net/linux` on Linux. The scripts
also support a caller-selected `HostArtifactRoot` through
`-p:HostArtifactRoot=<absolute-path>` on the wrapper. Existing
`UpDir`-based invocations remain supported. If the Linux SDK is installed in a
nonstandard location, add it to `PATH` and set `DOTNET_ROOT` so MSBuild can
discover it. Run from a physical workspace path rather than a path traversing a
junction or symbolic link: configuration layer security rejects reparse points.
The Workbench's version-control discovery also requires an `svn` client on
`PATH` when the fixture is inside an SVN working copy.

The test opens a temporary synthetic C# project in the real Workbench, generates
AXAML bindings and a CommunityToolkit ViewModel through the normal review dialog,
including AutoCompleteBox text, ColorPicker color, TabControl selected-index and
MenuItem command bindings. A named ToggleButton with a literal checked state
and command parameter is checked for its TwoWay state binding, generated
parameterized command and initial ViewModel value. The smoke checks editor/file
synchronization and workspace undo/redo. It also checks a named RepeatButton's
generated command and literal parameter, and builds the generated project against
Avalonia and the ColorPicker package. The restored C# 14/Toolkit 8.4.2 fixture
also verifies public partial observable properties and their initial values.
The Workbench and standalone designer probe the target project's actual Roslyn
compilation and source generator before using this syntax; if support cannot be
established (including multi-target projects), they retain the field-based form.
The fixture's restore and build also use the isolation wrapper with an artifact
root unique to that fixture. The smoke uses isolated configuration and deletes
its fixture after the Workbench exits. It invokes the review buttons
programmatically; it is not a physical keyboard, screen reader or accessibility
acceptance test.
The smoke process and its synthetic fixture builds opt out of Avalonia build
telemetry; this does not change the environment of the invoking shell.
On Windows, an earlier run completed the checks but `Directory.Delete` failed
with `IOException` because the fixture directory was in use. Avalonia
BuildServices 11.3.2 starts a detached collector in the build task's current
directory, which can retain that directory; the fixture build's task directory
was independently verified. The locking process in that earlier run was not
identified, so the collector is a plausible cause, not a confirmed attribution.
With the smoke-local opt-out, a fresh Windows run completed and cleaned up.

The incremental pass also covers simple `CompiledBinding` and `ReflectionBinding`
paths on catalog-supported properties and commands. Existing AXAML stays
unchanged, and the ViewModel edit is reviewed, cancellable and undoable. Explicit
sources and nested DataContext/template scopes remain rejected rather than
being guessed. Nested `x:DataType` scopes are also treated conservatively:
bindings there are not planned against the root ViewModel, and fresh generation
refuses named supported controls in such a scope. Complex paths and unsupported
controls are not generated.

The smoke also edits a generated root-DataContext view using the shared visual
binding editor. It reviews and applies a compiled property binding and a
reflection command binding with their new ViewModel members, checks both source
files and editor synchronization through workspace undo/redo, and rebuilds the
fixture. The review buttons are invoked programmatically; this is not physical
UX acceptance.

The Workbench smoke also refreshes the selected text binding's ViewModel
context and checks that the bound member is recognized without losing a pending
mode edit. It also opens the standalone host window, checks its shared designer,
and exercises the refresh and designer undo/redo programmatically. These checks
do not verify physical mouse or keyboard interaction, screen-reader behavior, or
native desktop integration.

The Workbench fixture also edits the open ViewModel buffer without saving,
changes the open AXAML buffer to bind to the new member, and holds the real
semantic compilation with its test hook while the user changes binding mode and
trigger. It checks the resulting member selection, designer undo/redo, and that
neither file on disk changed. A second delayed analysis is superseded by a
newer ViewModel buffer and must not overwrite it. This exercises the Workbench
buffer overlay; the standalone host has no separate C# editor buffer.

The referenced-project fixture uses a consumer view with a runtime DataContext
from a separate `ProjectReference` library. Its real Workbench C# tab contains
an unsaved replacement member. A controlled compilation gate holds the context
while mode and trigger are edited, then the smoke checks selection, AXAML
apply/undo/redo, and byte-identical backing files. It also checks A→B→A buffer
changes, cancellation, explicit discard/close and reopening the dirty library
tab. In the still-open workspace it edits the consumer project in its normal
text editor, confirms an unsaved project buffer does not alter the saved
reference context, then saves removal, re-addition and a false reference
condition. No test-side cache invalidation or workspace reopening is used.
The save occurs while the designer is active and a synthetic gate holds an
older compilation; cancellation, pending mode/trigger, the unsaved library
buffer and byte-identical ViewModel/AXAML files are checked.

Successful AA98 text-editor saves of `.csproj` files raise a save event. The
Workbench cancels the active binding analysis, invalidates affected semantic
snapshots (including consumers), then queues the active designer again.
Unsaved project buffers are not evaluated; Roslyn loads the saved project
file. External edits, imports and changes performed outside that editor save
event are not watched and have no automatic refresh guarantee. Use **Edit →
Refresh binding context from saved projects** after externally editing a saved
workspace project's `ProjectReference`. It invalidates workspace project
snapshots and queues the active Workbench designer without saving or reloading
editor buffers. Unsaved `.csproj` XML is not evaluated; unsaved C# buffers
remain overlaid. This is not a general watcher, workspace project-list reload,
import-change guarantee, or standalone-host refresh. The service's
explicit `RefreshProjectContextAsync` is a separate host API: it invalidates
snapshots but does not itself notify the designer. No standalone-host project
file watcher is implied. The focused
`ProjectSave_QueuesReferenceSnapshotRefreshBehindRunningAnalysis` test holds
the service gate independently and checks that saving waits to invalidate the
cached snapshot, while an unsaved project edit does not invalidate it.
The service gate serializes compilations: a canceled older compilation is
released before the newer one starts, not completed out of order. It does not
itself simulate an already-computed stale result arriving after the newer result.

The external-reference scenario writes the consumer project on disk while the
workspace remains open. An ordinary C#-buffer refresh still sees the cached
reference until the Workbench refresh command is invoked. It then verifies
external removal, re-addition and a false condition, with a dirty project
editor and dirty library C# editor left untouched. A computed old result is
held until after the new result is published; mode/trigger, designer
apply/undo/redo, and switching workspaces while invalidation waits are checked.
The menu command is invoked programmatically, not by physical input.

On 2026-11-28 this external-reference scenario passed on Windows net10.0 with
`.artifacts-external-ref-win-final-41308b85cceb40b3b325552a868fe0d7` and on
Ubuntu 26.04 WSLg net10.0 with
`.artifacts-external-ref-linux-final-1795866033020689144`. Builds retained the
existing NU1701, CS8600, CS8603, CA1416, AVA2003 and dependency-injection
target-framework support warnings. The two focused binding-context tests passed
on net10.0 on both hosts. An earlier multi-framework invocation
returned failure despite its net10.0 tests passing: the Windows net8 test host
hit a System.Text.Json `MissingMethodException`, and WSL lacked the net8/9
runtimes. A separately quoted WSL `--reference-only` invocation above passed;
an earlier incorrectly quoted invocation entered the full smoke and failed
building its unrelated Avalonia fixture with a resource-file lock.

The reference smoke additionally gates the Workbench refresh **after** the real
semantic service returns and releases its compilation gate, but before the
Workbench checks and publishes the result. The hook passes the result unchanged,
ignores cancellation while holding it, and does not decide whether it is stale.
The smoke waits for a newer refresh to finish publishing before releasing the
old one, then awaits the old refresh and checks that no binding-row publication
occurred. It covers a replacement unsaved C# buffer, an A→B→A buffer transition
where B and the second A both publish, tab and AXAML-path changes, a workspace
switch and return, an unsaved C# buffer at a different path, cancellation, and a
late synthetic exception. Mode and trigger edits survive; the fixture also
checks the backing files and designer undo/redo. The per-request cancellation
token is the existing identity guard in these refresh cases; these checks do not
prove a monotonic revision scheme.

This gate exercises the Workbench refresh-to-designer handoff, not the separate
missing-member apply/review path or the standalone host refresh. The AXAML path
case switches tabs; the C# path case explicitly discards the synthetic dirty tab
and opens another file, not a rename. It does not exercise every tool window.
The workspace case reopens the original workspace after another project. All
desktop interaction is synthetic, not physical acceptance.

An exploratory Windows net10.0 Workbench run on 2026-11-28 reproduced a
missing-member review despite an existing member in a different unsaved partial
ViewModel buffer. The designer binding context was explicitly cleared as a
deterministic setup; the review was cancelled, so an applied duplicate was not
demonstrated. The apply analysis, source planner and compiler comparison now
receive the same open C# snapshots as the Workbench refresh. A dirty target
source is not overwritten: the existing workspace snapshot checks still apply.

The missing-member smoke holds the actual semantic result *after* the service
returns and releases its gate, before the Workbench plans or publishes it. The
hook returns that result unchanged. It checks a C# buffer A→B→A transition,
mode/trigger A→B→A and a real tab switch away and back. For the C# and tab
cases the newer context is published before the old result is released. A separate gate is the
real review dialog: an A→B→A buffer change before pressing Apply leaves it open
without applying. A changed target source file is also rejected by the existing
file-conflict check. The fixture checks the unsaved partial-member reuse, a dirty
target buffer and preservation of the editor and disk files. The context reset is synthetic; the
tab and buffer changes use Workbench APIs, not physical input.

The guarded review contract checks context inside the dialog before the existing
snapshot-checked apply; cancellation, file conflict, undo and redo remain with
the workspace change service. The refresh cancellation identity and binding
row/selection change events reject ABA transitions, even if the current values
return to their original values.

A Windows fixture reproduced a real duplicate: after review appeared, an
external edit added the requested member to a non-open partial C# file; Apply
created the same member in the proposed source. The fixture undid the
reproduction. The Workbench missing-member path now captures saved C# inputs
from the reachable Roslyn project graph, including linked source files, and
compares non-overlaid document text with disk. It evaluates saved Compile and
ProjectReference items and rejects an inconsistent graph, reloads the project
context between matching captures, and verifies the semantic context and disk
inputs after analysis and planning. Immediately before review Apply it checks
the saved inputs and evaluated item sets again. Open C# overlays remain separate
from their disk snapshots; ambiguous open buffers, inaccessible inputs,
multi-target references and other unprovable graph mismatches are rejected.
The evaluation and disk checks on Apply are synchronous and can be noticeable
for large projects.

The review dialog invokes the context guard and then applies the proposal on
the UI thread in the same event handler. While the guard is evaluating or
hashing, the dispatcher cannot process Cancel, Escape, or window close. The
file-change service also performs synchronous proposal-file and editor checks
and writes; those are separate from the semantic disk guard. The preliminary
binding snapshot capture now runs its project-context lookup, file hashing and
MSBuild evaluation on a worker while retaining the workspace gate. The
workbench's additional `IsCurrent` checks between captures and before review,
as well as parts of analysis, planning and refresh, can still run synchronously
on the UI thread. This is not a guarantee of uninterrupted UI responsiveness.
The designer deduplicates pending missing-member requests per row, not globally.
Cancellation while waiting for the gate is observed; an already-running
synchronous hash or evaluation cannot be interrupted and cancellation is
observed after it returns. The missing-member workbench path currently passes
`CancellationToken.None` and relies on its existing context checks.

Moving only the final semantic check to a worker would insert a dispatcher
handoff between that check and Apply. An external edit to an import or other
semantic input not in the proposal could then go unnoticed during an
arbitrarily delayed handoff; rechecking the UI context does not detect it.
The existing synchronous check/apply already has a race with external writers,
but this handoff would add another unbounded interval. No asynchronous final
check has been substituted without a way to preserve the stated race limit.
This is not a measured UI latency or a physical UX test.

For example, after a worker finishes `IsCurrent`, an external process can add
a default Compile item or change a resolved import before the dispatcher runs
the continuation. `IsTargetCurrent` protects the UI context and open buffers,
not those disk inputs; `WorkspaceFileChangeService.Apply` rechecks only the
proposal targets and their editors. A second worker check has the same
handoff gap, while a synchronous recheck retains the UI pause. Locking only
the already known files also cannot prevent new wildcard matches; a watcher
notification is not a reliable atomic validation barrier. A safe change
would need an enforceable cross-process stability mechanism covering evaluated
files and membership through Apply, or a redesigned transaction with equivalent
freshness guarantees. Neither exists in this path. The final guard therefore
remains synchronous; no new dispatcher-wait cancellation behavior is claimed.

The smoke edits the non-open partial after the actual semantic result and again
while the real review is open; it also adds and removes a default Compile file,
and edits a linked file outside the project directory during review. It checks
that review does not apply or overwrite files. A focused test covers a
referenced project's source, a linked source, added/removed Compile items and a
different unsaved overlay. These are programmatic tests, not physical input.

This is not a filesystem watcher or an atomic transaction against external
writers: files can change between the last check and the existing file apply.
The checks cover the saved C# documents and item sets known to the loaded graph
and evaluated imports as described below; custom target-generated membership,
source-generator inputs and binary metadata references are not proven fresh.
Generated/intermediate documents already in the Roslyn graph are
checked as files, but other dynamically generated inputs may be absent from
that graph. External saved-project edits still require the explicit refresh
command where applicable. Standalone missing-member behavior is not covered by
this Workbench-specific guard.

The missing-member snapshot also hashes the resolved imports in both ordinary
and design-time outer/inner evaluations for every reachable C# project,
including SDK, `Directory.Build` and NuGet-generated imports when resolved.
Two separate evaluations compare import paths, hashes and project item sets;
known files are hashed around evaluation and again around analysis and at
review Apply. Missing, unreadable, invalid or unstable inputs reject the
operation. Re-evaluation detects newly resolved or removed imports (including
wildcard and conditional imports) even if Compile/ProjectReference sets do not
change. These checks add evaluation and hashing cost; the final review guard
remains synchronous.
They do not watch files, guarantee an atomic check/apply, detect disk ABA
between checks, or prove custom build targets, generator inputs, binaries,
environment changes, or arbitrary alternate global-property configurations.
The evaluation is independent of the Roslyn build host; explicit project
reference global-property overrides are rejected, but arbitrary custom build
logic can still produce a different import graph.

`--imports-only` exercises the real Workbench and review dialog with an
imported `DefineConstants` controlling a conditional member. It changes the
import after semantic analysis and while review is open, verifies rejection,
and checks an unchanged import still permits apply/undo/redo. The hook holds the
actual result, not a fabricated semantic result. Both interactions are
programmatic, not physical input.

The same smoke also uses a per-service gate immediately before snapshot
hashing. It warms a separate service, posts a dispatcher callback while hashing
is gated, and checks that the callback runs before release. It checks queued
and in-flight cancellation, exception propagation and gate reuse, added Compile
items and multi-target rejection. A second gate uses the real Workbench binding
request and changes its row while capture is pending; review must not open and
the fixture files must remain unchanged. The five-second dispatcher deadline is
a test bound, not a performance threshold. Before the worker change the warmed
service blocked the dispatcher in the Windows reproduction. After the change
the programmatic `--imports-only` smoke passed on Windows and Ubuntu 26.04
WSLg with net10.0, including the import races and the gate checks described
above. This does not test physical interaction or all possible context changes.
Targeted whitespace verification passed on both hosts. Builds retained
existing NU1701, dependency-injection framework-support, CA1416, CS8600,
CS8603 and AVA2003 warnings; no new compiler warnings were observed.

For externally managed cleanup set `AA98_WORKBENCH_SMOKE_FIXTURE_ROOT` to a
nonexistent, dedicated path. The smoke leaves that fixture for the caller to
inspect and remove after process exit; it refuses an existing path. Without
this setting the smoke retains its original automatic cleanup behavior.

To run this fixture from the physical repository root, with a unique root
chosen *before* graph evaluation (restore and build use the same root):

```powershell
$root = Join-Path (Get-Location).Path ("..\..\Temp\binding-import-win-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force "$root\temp" | Out-Null
$env:TEMP = "$root\temp"; $env:TMP = $env:TEMP
$env:MSBUILDDISABLENODEREUSE = '1'; $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
$p = Join-Path (Get-Location).Path 'tools\build\IsolatedArtifacts.props'
dotnet restore tools\WorkbenchMvvmSmoke\WorkbenchMvvmSmoke.csproj "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p"
dotnet build tools\WorkbenchMvvmSmoke\WorkbenchMvvmSmoke.csproj -f net10.0 --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p"
dotnet "$root\bin\WorkbenchMvvmSmoke\Debug\net10.0\WorkbenchMvvmSmoke.dll" --imports-only
```

```bash
root="$PWD/../../Temp/binding-import-linux-$(date +%s%N)"
mkdir -p "$root/temp"
export TMPDIR="$root/temp" MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1
p="$PWD/tools/build/IsolatedArtifacts.props"
dotnet restore tools/WorkbenchMvvmSmoke/WorkbenchMvvmSmoke.csproj "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p"
dotnet build tools/WorkbenchMvvmSmoke/WorkbenchMvvmSmoke.csproj -f net10.0 --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p"
dotnet "$root/bin/WorkbenchMvvmSmoke/Debug/net10.0/WorkbenchMvvmSmoke.dll" --imports-only
```

Use a different unique root for the focused test project, with the same
restore/build properties, and run `dotnet test` with `--no-restore -f net10.0`
and filter
`FullyQualifiedName~BindingSemanticDiskSnapshot_TracksReferencedAndLinkedSources|FullyQualifiedName~MainWindowViewModel_RejectsChangedBindingRequestDuringWorkspacePlanning|FullyQualifiedName~MainWindowViewModel_ReviewsNewBindingAndViewModelMemberTogetherForDirtyAxaml`.
After processes exit, inspect the chosen roots for handles and reparse points
before removing them; do not remove shared caches.

On 2026-11-28 the Windows net10.0 pre-fix review accepted an import change and
generated the conditional member despite unchanged project, Compile and source
files; the fixture undid the edit. The corrected `--imports-only` smoke passed
on Windows and Ubuntu 26.04 WSLg net10.0. Three focused tests passed on both,
and the expanded import snapshot test passed again on each, including nested,
design-time-only, wildcard, missing, Directory.Build and NuGet-generated
imports. Targeted whitespace verification passed. The full pre-final Linux
Workbench smoke also passed. Existing NU1701, CS8600, CS8603, CA1416 and
dependency-injection target-framework warnings remained; the formatter reported
workspace-load warnings. On this shared machine the three Windows tests took
about 3.6 minutes and Linux about 4.4 minutes including fixture builds; these
are not controlled performance benchmarks. The run's five isolated roots,
including their private NuGetScratch locks, were removed after handle and
reparse-point checks; their absence was verified. No artifact links are needed
to interpret these results.

On 2026-11-28 the full programmatic smoke and three focused net10.0 tests
passed on Windows and Ubuntu 26.04 WSLg. Targeted whitespace verification
passed. Existing NU1701, CS8600, CS8603, CA1416,
AVA2003 and dependency-injection support warnings remained.

On 2026-11-28 the full Workbench smoke passed on Windows and Ubuntu 26.04
WSLg, net10.0. The focused binding tests passed on both hosts; targeted whitespace
verification passed. Existing NU1701, CS8600, CS8603, CA1416, AVA2003 and
dependency-injection target-framework support warnings remained.

On 2026-11-28 the expanded `--reference-only` smoke passed on Windows with
net10.0 from the physical workspace. It also passed on Ubuntu 26.04 under WSLg
with SDK 10.0.404.
Three focused binding/project-save tests and targeted whitespace verification
for the Workbench and smoke files also passed. Existing NU1701, CS8600, CS8603,
CA1416, AVA2003 and dependency-injection support warnings remained.

For just this fixture, append `-- --reference-only` to either command above.

On 2026-11-28, the `--reference-only` run completed with exit code 0 on
Ubuntu 26.04 under WSLg (`DISPLAY=:0`, .NET SDK 10.0.404).
It reported successful referenced-overlay, cancellation, unsaved-project and
saved reference removal/addition/condition checks. No SVN client was on this
run's Linux `PATH`; it did not block this fixture. The build emitted existing
NU1701, CS8600, CS8603, CA1416 and AVA2003 warnings, plus dependency-injection
net8/net9 support warnings. This programmatic run is not physical desktop
acceptance and does not change the external-edit limitations above.
