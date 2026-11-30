# Workbench architecture smoke test

Run in an interactive desktop session:

```powershell
dotnet run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj
```

The focused `--line-comments-only` smoke opens an actual workbench window and
executes the command bound to Edit → Toggle C# line comments. It checks a
blank-line no-op, preview promotion, reverse and forward selections, caret-only editing,
unsaved text, one-step undo/redo and disabling the command for a text file.
This is programmatic UI coverage, not a physical keyboard or accessibility
acceptance test. Run on an interactive desktop; use a fresh, separate root
for each platform and use the physical workspace path rather than a junction
or symlink (the configuration store rejects reparse points):

```powershell
$root = Join-Path (Get-Location) ('..\..\Temp\comment-win-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force "$root\temp", "$root\scratch" | Out-Null
$env:HostArtifactRoot = $root
$env:CustomAfterDirectoryBuildProps = Join-Path (Get-Location) 'tools\build\IsolatedArtifacts.props'
$env:TEMP = "$root\temp"; $env:TMP = $env:TEMP; $env:NUGET_SCRATCH = "$root\scratch"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:MSBUILDDISABLENODEREUSE = '1'; $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
dotnet build tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework net10.0 -m:2 -nodeReuse:false -p:UseSharedCompilation=false
if ($LASTEXITCODE -eq 0) { dotnet "$root\bin\WorkbenchArchitectureSmoke\Debug\net10.0\WorkbenchArchitectureSmoke.dll" --line-comments-only }
```

```bash
export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
export HostArtifactRoot="$PWD/../../Temp/comment-linux-$(date +%s%N)"
mkdir -p "$HostArtifactRoot/temp" "$HostArtifactRoot/scratch"
export CustomAfterDirectoryBuildProps="$PWD/tools/build/IsolatedArtifacts.props"
export TMPDIR="$HostArtifactRoot/temp" NUGET_SCRATCH="$HostArtifactRoot/scratch"
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1
dotnet build tools/WorkbenchArchitectureSmoke/WorkbenchArchitectureSmoke.csproj --framework net10.0 -m:2 -nodeReuse:false -p:UseSharedCompilation=false &&
dotnet "$HostArtifactRoot/bin/WorkbenchArchitectureSmoke/Debug/net10.0/WorkbenchArchitectureSmoke.dll" --line-comments-only
```

After processes have exited, remove only the fresh root created for that run.

For the isolated real `--test-method-only` smoke, run from the physical
workspace path in an interactive Windows desktop:

```powershell
$root = Join-Path (Get-Location) ("..\..\Temp\test-method-win-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force (Join-Path $root 'temp') | Out-Null
$env:HostArtifactRoot = $root
$env:CustomAfterDirectoryBuildProps = Join-Path (Get-Location) 'tools\build\IsolatedArtifacts.props'
$env:TEMP = Join-Path $root 'temp'; $env:TMP = $env:TEMP
$env:MSBUILDDISABLENODEREUSE = '1'; $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
Remove-Item Env:\AVLN_NETCOREDBG_PATH -ErrorAction SilentlyContinue
dotnet build tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --configuration Debug --verbosity quiet '-m:2'
if ($LASTEXITCODE -eq 0) { dotnet (Join-Path $root 'bin\WorkbenchArchitectureSmoke\Debug\net10.0\WorkbenchArchitectureSmoke.dll') --test-method-only }
```

In WSLg, from the physical workspace path:

```bash
export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
export HostArtifactRoot="$PWD/../../Temp/test-method-linux-$(date +%s%N)"
mkdir -p "$HostArtifactRoot/temp"
export CustomAfterDirectoryBuildProps="$PWD/tools/build/IsolatedArtifacts.props"
export TMPDIR="$HostArtifactRoot/temp" MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1
unset AVLN_NETCOREDBG_PATH
dotnet build tools/WorkbenchArchitectureSmoke/WorkbenchArchitectureSmoke.csproj --configuration Debug --verbosity quiet -m:2 &&
dotnet "$HostArtifactRoot/bin/WorkbenchArchitectureSmoke/Debug/net10.0/WorkbenchArchitectureSmoke.dll" --test-method-only
```

Use a fresh root per fixture group and platform, but retain that root for the
entire group. The exported properties, not just command-line MSBuild
properties, are inherited by the fixture restore, inspection, runtime build
and exact test. The fixture's own `Directory.Packages.props` prevents the
repository's central package management from changing its explicit test
package versions. The smoke checks the assets file, inspected target, built
assembly and absence of fixture-local default `bin`/`obj`. The temporary
directory is also scoped to this group; the application and its normal
build contract are unchanged.

On 2026-11-28 this smoke passed on Windows and WSLg/net10 with separate fresh
roots. A preceding recursive MSBuild `ProjectReference` property evaluation,
including individual target frameworks and external references, verified the
base output, base intermediate, project extensions, output and target paths under isolated
roots (181 Windows and 171 Linux project/framework evaluations; an outer
multitarget evaluation may have no `TargetPath`). Each fresh build reported
31 existing warnings, including NU1701, CS8600/CS8603, CA1416 and AVA2003;
none were introduced by the fixture changes. Initial attempts exposed NU1008
from inherited central package management and were rerun with the
fixture-local props. The smoke invokes bound UI commands programmatically,
not physical input; debug was disabled and no cancellation/process-exit or
B-before-A race was tested.

The UI discovery error-handling file passed a targeted
`dotnet format whitespace ... --verify-no-changes --no-restore` check against
`AA98_AvlnCodeStudio.UI.csproj` with a separate isolated Windows root.
The same check on the whole smoke `Program.cs` reported pre-existing
whitespace issues outside the changed fixture and test-method sections.

For the focused standalone binding smoke, run from a physical workspace path:

```powershell
$root = Join-Path (Get-Location).Path ("..\..\Temp\standalone-binding-win-" + [guid]::NewGuid().ToString("N"))
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework net10.0 "-p:HostArtifactRoot=$root" -- --standalone-binding-only
```

In WSL/Linux, ensure `dotnet` and `DOTNET_ROOT` refer to the Linux SDK, then:

```bash
root="$PWD/../../Temp/standalone-binding-linux-$(date +%s%N)"
bash tools/build/dotnet-isolated.sh run --project tools/WorkbenchArchitectureSmoke/WorkbenchArchitectureSmoke.csproj --framework net10.0 "-p:HostArtifactRoot=$root" -- --standalone-binding-only
```

The wrapper supplies the absolute isolation props path to external project
references. Each host must use its own fresh artifact root. The smoke creates,
restores and builds only its disposable synthetic project; its root DataContext
and ViewModel come from the MVVM generator. It opens the real standalone window,
programmatically cancels, then reviews and applies compiled property and reflection
command bindings, checks source preservation and workspace undo/redo, and rejects nested
DataContext, nested type, explicit source and foreign root contexts. It rebuilds
the edited fixture and cleans it up. It does not execute fixture AXAML or claim
physical input or accessibility acceptance. The standalone-only mode uses the
null version-control service and does not open AA05.

For the focused image-editor smoke, use a physical workspace path and an
interactive Windows desktop:

```powershell
$root = Join-Path (Get-Location).Path ("..\..\Temp\image-smoke-win-" + [guid]::NewGuid().ToString("N"))
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework net10.0 "-p:HostArtifactRoot=$root" -- --image-only
```

This mode opens synthetic PNG, JPEG and BMP images through the Workbench explorer
and shared image control. It checks command bindings, clockwise rotation and PNG export
for all three, and counterclockwise and 180-degree rotation, both flip buttons,
valid and invalid crop inputs, the non-interactive crop outline, resetting crop coordinates via
the shared button after invalid and valid input, crop undo/redo, preview pinning and
dirty-close for PNG. It exercises updating an unchanged output, an
external-change conflict, Save As, corrupt input, source preservation, an edit
during a delayed write and a document switch during a delayed write. Only
disposable fixture files are changed. The save
picker is replaced with a controlled path; neither the native picker nor physical
input, accessibility or all decoder behavior is covered. The standalone image
host has its own Avalonia Headless window tests in `Avln_ImageEditor.Controls.Tests`.
The outline follows zoom and does not change PNG export, dirty state or redo.
The reset checks the full image coordinates and hidden outline, unchanged PNG bytes,
document and dirty state, undo/redo availability and `ContentChanging` notifications.
It is a programmatic button invocation, not physical input.
The clear-to-transparent check locates the visible shared button by its command
binding and invokes its automation provider in the Workbench window, even with
`AllowClear=false` (which disables closing the document, not clearing pixels).
It checks every decoded BGRA pixel and dimensions, preview pinning and dirty
state, undo/redo, repeat-clear no-op and redo preservation. A separate reopened
fixture checks rejection of Save As to the source, transparent PNG export to a
new path, source preservation and undo/redo across the saved state. The picker
is controlled and the invocation is programmatic: neither native picker nor
physical GUI or accessibility acceptance is covered.
On 2026-11-29, Windows SDK 11.0.100/net10 built this smoke and passed
`--image-only` from an isolated physical-path scratch directory. The incremental
build had 16 warnings (NU1701, dependency target-framework support and
AVA2003); the initial build had 17 warnings and failed with three CS0103 errors
while a separate C# editor change was incomplete. A retry after that file
appeared passed. `dotnet format whitespace . --folder --include
tools\WorkbenchArchitectureSmoke\ImageEditorSmoke.cs --verify-no-changes
--verbosity minimal` passed. No warning suppression was added.
WSLg Ubuntu 26.04, Linux SDK 10.0.404/net10 also built and passed
`--image-only` with a separate graph and scratch directory. Its build reported
20 warnings (including NU1701, CS8600/CS8603, CA1416 and AVA2003). Restore
initially logged a 60-second timeout downloading ICSharpCode.Decompiler
11.2.0.10050, but ultimately succeeded. An initial WSL launcher failed due to
shell quoting and reported a systemd user-session startup warning; the
successful launch used a script in its isolated root. Neither run required
an SVN installation or system changes.

Both runs exported `HostArtifactRoot` and `CustomAfterDirectoryBuildProps`
before evaluation, and isolated `DOTNET_CLI_HOME`, temp and scratch directories.
They set `DOTNET_GENERATE_ASPNET_CERTIFICATE=false`,
`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`, `MSBUILDDISABLENODEREUSE=1` and
`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`. The build command was `dotnet build
tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework
net10.0 --verbosity minimal -m:2`; the Windows retry added `--no-restore`.
Each smoke ran the built `WorkbenchArchitectureSmoke.dll --image-only` from
its own scratch directory. The owned roots were removed after the runs.
The color-sampling follow-up uses the actual AA98 image tab and a synthetic
Avalonia pointer-pressed event routed to the window's hit-tested image target.
At 96 and 192 bitmap DPI it samples half-alpha red, fully transparent and
opaque green, checks the read-only hex field and exclusive crop mode, and
verifies unchanged PNG, document state and `ContentChanging` count. It does
not inject native pointer input, test clipboard access or claim physical or
accessibility acceptance. On 2026-11-27 it passed `--image-only` on Windows
and WSLg net10 with isolated roots. Both fresh builds reported 21 warnings
(including NU1701 and existing C#/AVA warnings), none in the changed smoke or
image-editor files. WSL initially lacked `svn`; the successful run used a
privately downloaded and extracted SVN client and libraries, without changing
the system installation.
The subsequent button-filter follow-up additionally routes right and middle
presses with left held to the hit-tested image and verifies that neither samples.
The updated `--image-only` smoke passed on Windows and WSLg net10; each fresh
build again reported 21 existing warnings and none in the changed smoke or
image-editor files. The WSL run again used a private SVN extraction.
On 2026-11-25 the reset follow-up passed `--image-only` on Windows/net10 and
WSLg/net10 from separate isolated roots. Both builds required a build-only
`Avalonia.AvaloniaEdit` 12.0.0 override: the configured 12.2.0 was unavailable
from the configured feeds (NU1102), so the unmodified dependency configuration
was not validated. The Windows build reported 260 warnings and WSL 715 warnings.
The first Windows run from the `C:\Projekte` junction failed the configuration
store's reparse-point check; running from the physical `D:\Projekte` path passed.

The later package-graph follow-up retained Avalonia 12.2.0 and added persistent
AA98-local extension versions; see `AA98.MarkDown.Host/README.md` for published
dependency constraints. On 2026-11-25, fresh Windows and WSLg/net10 roots both
passed restore, build and the `--image-only` smoke without command-line version
overrides or source exclusions. The Windows build had 243 warnings and WSL had
249, including NU1701 for Microsoft.Build and Microsoft.IO.Redist; these
warnings are not evidence of full package compatibility. The Windows solution
and test-project restores also succeeded. No complete test suite or native
picker/physical-input acceptance is implied.

Reproduction (Windows SDK 11.0.100; run the smoke from the physical workspace):

```powershell
$root = 'C:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\artifacts\fleet-package-graph-win-84671c27'
$p = 'C:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\tools\build\IsolatedArtifacts.props'
$env:NUGET_PACKAGES = Join-Path $root 'packages'
dotnet restore tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
$solutionRoot = 'C:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\artifacts\fleet-package-graph-solution-win-84671c27'
dotnet restore AA98_AvlnCodeStudio.slnx "-p:HostArtifactRoot=$solutionRoot" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
dotnet build tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework net10.0 --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
Set-Location 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio'
dotnet run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework net10.0 --no-build --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" -- --image-only
```

In WSLg with SDK 10.0.404, from the physical checkout:

```bash
export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
root="$PWD/../../Temp/fleet-package-graph-linux-84671c27"
export NUGET_PACKAGES="$root/packages"
p="$PWD/tools/build/IsolatedArtifacts.props"
dotnet restore tools/WorkbenchArchitectureSmoke/WorkbenchArchitectureSmoke.csproj "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
dotnet build tools/WorkbenchArchitectureSmoke/WorkbenchArchitectureSmoke.csproj --framework net10.0 --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
dotnet run --project tools/WorkbenchArchitectureSmoke/WorkbenchArchitectureSmoke.csproj --framework net10.0 --no-build --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" -- --image-only
```

The Windows follow-up also restored `AA98_AvlnCodeStudio.slnx` and
`AA98_AvlnCodeStudio.Tests.csproj` with the same isolation properties and
no test-source exclusions. Three C# snapshot tests and five Debug late-error cases
passed on net10 (8/8); a folder-mode whitespace verification of the two test
files passed. The first test run used a longer package root and failed 3/8:
Roslyn's `BuildHost-netcore` runtimeconfig was missing from the test output,
so the host failed to start. That package asset path was 263 characters. A
fresh short package/build root restored and copied the asset and all 8 passed;
this is an observed path-length sensitivity, not proof of its exact cause.
The existing Markdown host view-model tests also passed 5/5; they do not
exercise the Markdown renderer.

The successful test commands used a fixture-only directory props file to stop
disposable test projects inheriting AA98 central versions; it does not change
the restored application/test project graph:

```powershell
$root = Join-Path (Get-Location) '..\..\Temp\pgw'
$env:NUGET_PACKAGES = Join-Path $root 'p'
$fixture = Join-Path $root 't'
New-Item -ItemType Directory -Force $fixture | Out-Null
Set-Content (Join-Path $fixture 'Directory.Packages.props') '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>'
$env:TEMP = $fixture; $env:TMP = $fixture
$p = Join-Path (Get-Location) 'tools\build\IsolatedArtifacts.props'
$proj = 'AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj'
dotnet restore $proj "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
$filter = 'FullyQualifiedName~LanguageOperations_UseExplicitTargetFrameworkAcrossSharedSnapshot|FullyQualifiedName~RefreshProjectContextAsync_RefreshesReferencingFrameworkSnapshots|FullyQualifiedName~RefreshProjectContextAsync_PreservesReferencedOpenBuffersInFreshSnapshots|FullyQualifiedName~DebugDiscoveredTestCase_LateErrorRespectsWorkbenchContext'
dotnet test $proj --framework net10.0 --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --filter $filter --logger 'console;verbosity=normal' --verbosity minimal
dotnet test $proj --framework net10.0 --no-build --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --filter 'FullyQualifiedName~MarkdownHostMainWindowViewModelTests' --logger 'console;verbosity=normal' --verbosity minimal
dotnet format whitespace . --folder --include AA98_AvlnCodeStudio.Tests\Engineering\CSharpSyntaxDiagnosticServiceTests.cs AA98_AvlnCodeStudio.Tests\Engineering\ProjectWorkflowViewModelTests.cs --verify-no-changes --verbosity minimal
```

The same three snapshot tests passed 3/3 on WSLg/net10 with the separately
restored Linux graph (the Windows Debug cases were not repeated here):

```bash
export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
root="$PWD/../../Temp/pgl"
mkdir -p "$root/t"
export NUGET_PACKAGES="$PWD/../../Temp/fleet-package-graph-linux-84671c27/packages" TMPDIR="$root/t"
printf '%s\n' '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>' > "$root/t/Directory.Packages.props"
p="$PWD/tools/build/IsolatedArtifacts.props"
proj="AA98_AvlnCodeStudio.Tests/AA98_AvlnCodeStudio.Tests.csproj"
dotnet restore "$proj" "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --verbosity minimal
filter='FullyQualifiedName~LanguageOperations_UseExplicitTargetFrameworkAcrossSharedSnapshot|FullyQualifiedName~RefreshProjectContextAsync_RefreshesReferencingFrameworkSnapshots|FullyQualifiedName~RefreshProjectContextAsync_PreservesReferencedOpenBuffersInFreshSnapshots'
dotnet test "$proj" --framework net10.0 --no-restore "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$p" --filter "$filter" --logger 'console;verbosity=normal' --verbosity minimal
```

On Windows/net10 the image-only smoke passed including the outline, crop and both additional rotations;
an earlier full Workbench/standalone architecture smoke passed and skipped the optional AA05 sample. The
image-only smoke also passed on WSLg/net10, including crop, counterclockwise and
180-degree rotation, both flip buttons, undo/redo and export. The standalone
image tests passed 28/28 on Windows/net8, net9 and net10 and Linux/net10.
The updated image-only smoke also passed on WSLg/net10 with the crop outline;
its build reported 238 warnings.
An earlier Linux Workbench image/document
selection passed 36/36 with a case-sensitive temporary filesystem. The
previous Linux smoke build reported 258 warnings, including package compatibility and
compiler warnings. The builds retain warnings,
including NU1701. The new image smoke file passes the whitespace check;
unrelated existing whitespace diagnostics remain in `Program.cs`.

The standalone smoke also gates the real host's missing-member handler before
it starts: while a request is pending, it retries the row, changes the member
name and attempts direct apply, then releases the host for actual semantic
analysis and source planning. It checks rejection before review and unchanged
buffer, fixture files and workspace history. Separately, an internal test seam
awaits the real host's semantic-analysis task, confirms it resolved the runtime
context, and holds its result before the host resumes. At that boundary the
smoke retries the pending row and changes its member, or changes the document.
Both stale requests are rejected without review, disk writes, buffer loss or
workspace undo/redo entries, and preserve the designer undo/redo availability
observed after the simulated edit. An unchanged request reaches review, is applied,
and is undone. This tests a delayed service result after real analysis has
completed. A separate per-service test hook pauses the actual analysis method
after it acquires the workspace gate and resolves the project, immediately
before requesting its Roslyn compilation. While that service call is pending,
the smoke changes the selection or document and rejects a duplicate request;
stale requests must not reach review or alter files, buffer, or history. An
unchanged request reaches review and is cancelled. This does not pause or prove
concurrent execution inside Roslyn itself: the hook holds the service before
`GetCompilationAsync`, and the project or compilation may already be cached.
Neither test pauses source planning or an open review dialog, covers every
scheduling point, or exercises physical interaction. On
Windows/net10.0, the standalone-only smoke passed from a physical workspace
path with an isolated artifact root, including the in-flight cases and fixture
rebuild; the focused semantic-resolution test also passed (1/1). The build
emitted existing NU1701 and target-framework support warnings. Linux was not
tested in that initial Windows run; the subsequent WSLg validation is below.

#### WSLg standalone binding race validation (2026-11-24)

Ubuntu 26.04, Linux SDK 10.0.404 and WSLg/net10: the standalone-only smoke
completed successfully on retry. At the pre-`GetCompilationAsync` gate it
rejected the duplicate and stale selection/document requests; the unchanged
request reached review and was cancelled. The other pending and post-analysis
races, both binding kinds, unsafe contexts, undo/redo and fixture rebuild also
passed. The smoke does not report a numeric test count or skips. This gate
does not demonstrate active concurrent Roslyn execution or physical UI input.

The first smoke run passed the race checks but failed its final fixture rebuild
with MSB4018 because `Avalonia/resources` was reported in use on the mounted
workspace; a no-build retry passed. The focused
`AnalyzeAxamlMvvmAsync_ResolvesViewModelFromBuiltCommunityToolkitProject` test
passed 1/1, skipped 0 on retry. Its first run failed NU1008 because the isolated
temporary fixture inherited repository central package management; an empty
`Directory.Packages.props` in the owned temporary root prevented that.
Initial smoke/test logs contained 257/281 warning lines respectively; successful
retry logs contained 1/2, including package compatibility (NU1701), framework
support and compiler warnings. Counts are log lines, not unique warnings.
Logs `binding-linux-{smoke,semantic}[-retry].log` are in this run's session
`files` directory. Linux build outputs and temporary files used separate owned
roots and were removed after validation.

The Workbench solution explorer additionally nests a C# file under a sibling
`.resx` when the project declares a literal, unconditional `DependentUpon`.
This is a read-only XML projection, not MSBuild evaluation: conditional,
ambiguous, imported and computed metadata is intentionally not resolved.
It does not attempt to model all MSBuild project items or nested-project
ownership. To include the local AA05 fixture in the focused
`ResourceDependencyProjectExplorerTests`, set `AA05_SOLUTION` to its `.slnx`
path. The fixture is only read, never built. Run the tests through the isolated
build wrappers with a fresh host-specific artifact root.

The read-only AA05 inspection also found solution items, including an external
`Solution.props`, and project references. The filesystem source already shows
the declared solution items and a flat `References` list; reference entries
are declarations, not evaluated MSBuild results. In particular AA05's test
project contains a `$(UpDir)` project reference and imports project properties.
No inferred file ownership, evaluated reference tree, or additional project
membership is claimed from those declarations.

The focused `--resource-explorer-only` window smoke requires `AA05_SOLUTION`
and an interactive desktop. It drives rendered tree containers, selects and
opens the designer with Enter, refreshes and switches projects, and compares
the sample's file hashes and directory inventory before and after. It uses
the null version-control service and detaches the workspace context before
opening the C# file, avoiding MSBuild-backed semantic analysis of the sample;
this is not a test of that analysis or physical input. The `.slnx` and project
XML readers reject DTDs and documents over 1,000,000 characters.

For example, from a physical (non-junction) working directory on Windows:

```powershell
$env:AA05_SOLUTION = (Resolve-Path '..\AA05_CommandParCalc\AA05_CommandParCalc.slnx').Path
$root = Join-Path (Get-Location) '..\..\Temp\resource-explorer-smoke-win'
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj --framework net10.0 "-p:HostArtifactRoot=$root" -- --resource-explorer-only
```

In WSLg, use `AA05_SOLUTION="$PWD/../AA05_CommandParCalc/AA05_CommandParCalc.slnx"`
and the equivalent `tools/build/dotnet-isolated.sh` command with a separate
fresh Linux artifact root.

The complementary `--resource-explorer-semantic-only` mode creates and restores
two disposable SDK projects and solutions, with no package sources or project
references and local `Directory.Build` files stopping parent imports. It retains
the active workspace while exercising the same rendered tree, opening, refresh,
and project-switch flow. A deliberate CS0029 in each designer file confirms
that semantic analysis actually ran for the current fixture project. Only those
fixtures and the installed SDK are evaluated; this mode does not open AA05.
Thus the real-AA05 smoke tests the UI without active semantic analysis, while
this synthetic smoke tests the active-workspace path.

For preview pointer selection and resize cancellation only, pass `-- --pointer-only`.
It opens an Avalonia window and uses the rendered input hit target with synthetic
pointer events; it does not test physical input. The safe preview selects visible
rendered bounds rather than stretched selection wrappers, including overlapping
and nested controls. Empty wrapper space falls through to the containing node.
Changing or detaching the preview cancels an active resize; selection never executes
the document or changes its markup. Generated item containers map to source items
only while their original preview items remain unchanged; otherwise selection falls
back to the owning control. The full smoke also checks pointer-to-tree and source-caret
synchronization in both Workbench and standalone hosts.

For supported preview controls, a single unqualified or Avalonia-namespaced `ZIndex`
attribute containing a signed decimal integer from -100000 through 100000 is applied
to the selection wrapper. Higher sibling values render and select in front; equal
values retain source order, and children cannot escape their parent's stacking.
The default is zero. Bindings, resources, property elements, foreign or ambiguous
attributes, whitespace and out-of-range values fall back to zero; they are not
evaluated. This is preview-only, not an inspector/source editing feature. Item
containers and native template internals are not assigned source ZIndex values.
The pointer smoke compares native Canvas/Grid rendering and input hits with preview
rendered pixels and synthetic clicks, including occluded grips and stale resize
cancellation; physical mouse and compositor acceptance remain separate.

For the resource/focus check only, pass `-- --resources-only`. It uses
`AA98_CALCULATOR_SAMPLE_ROOT` as the external, read-only AA05 project directory,
or the original Windows development path when unset. If the sample is absent,
the calculator check is skipped. When present, it checks the visible button
caption, local margin/padding and source focus in both real hosts.

The two host regressions and all `AxamlPreviewResourcesTests` can be run with
the same sample and separate per-run artifact roots. From the repository root:

```powershell
$env:AA98_CALCULATOR_SAMPLE_ROOT = 'C:\path\to\AA05_CommandParCalc'
$root = Join-Path (Get-Location).Path ("..\..\Temp\aa05-windows-" + [guid]::NewGuid().ToString("N"))
$filter = 'FullyQualifiedName~AxamlPreviewResourcesTests|FullyQualifiedName~StandaloneHost_ResolvesReportedCalculatorSample|FullyQualifiedName~Workbench_OpensReportedCalculatorUsingItsProjectContext'
.\tools\build\dotnet-isolated.ps1 test .\AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj --framework net10.0 --filter $filter "-p:HostArtifactRoot=$root"
```

```bash
export AA98_CALCULATOR_SAMPLE_ROOT=/path/to/AA05_CommandParCalc
root="$(pwd)/../../Temp/aa05-linux-$(date +%s%N)"
filter='FullyQualifiedName~AxamlPreviewResourcesTests|FullyQualifiedName~StandaloneHost_ResolvesReportedCalculatorSample|FullyQualifiedName~Workbench_OpensReportedCalculatorUsingItsProjectContext'
bash tools/build/dotnet-isolated.sh test AA98_AvlnCodeStudio.Tests/AA98_AvlnCodeStudio.Tests.csproj --framework net10.0 --filter "$filter" "-p:HostArtifactRoot=$root"
```

The sample-dependent tests are inconclusive if their view is absent. To run
the optional programmatic window smoke on Windows, from a physical workspace
path (not a junction), with the sample variable set:

```powershell
$root = Join-Path (Get-Location).Path ("..\..\Temp\aa05-smoke-windows-" + [guid]::NewGuid().ToString("N"))
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj "-p:HostArtifactRoot=$root" -- --resources-only
```

An available desktop/display is required; this is not physical GUI acceptance.
The smoke opens the sample without saving it.

For the theme check, set `AVLN_THEME_SCREENSHOT_DIR` to an output directory and
pass `-- --theme-only`. It captures the synthetic Workbench as `dark.png` and
`light.png`, verifies representative C# highlighting and menu/editor/status
contrast, switches dark/light/dark through the View menu and checks editor text,
caret and undo/redo. It exercises the menu item's automation invoke and toggle
providers and checks synchronization when the application theme changes.
This uses the Workbench window with Fluent and AvaloniaEdit styles in a smoke
application; it does not test physical display, input or screen-reader behavior.
The product starts in dark mode; the View menu can switch themes for the current
session. The selection is not persisted.

For the C# quick-info check only, pass `-- --quick-info-only`. It restores a
temporary SDK project and verifies the keyboard event, visible information,
pointer-movement hover, unsaved-file protection and dismissal in a real Workbench
window. It also checks filtered completion, provider edits, undo and stale
suggestion rejection, plus cancellation while a hover request waits for the
language service. A second open C# tab supplies unsaved source to quick info.
It also verifies the Ctrl+Shift+Space signature-help command and active parameter.
Pointer and keyboard input are simulated.

For the source test-candidate check only, pass `-- --test-method-only`. It
restores a temporary MSTest project, discovers source candidates and adapter
cases, executes one selected adapter case and one source method through the
Workbench project controls. It also checks that the result tree is bound and
contains the reported passing case.
Pass `-- --xunit-test-method-only` to run the same workflow with xUnit v3,
including its additional test-process attach. Setting `AVLN_NETCOREDBG_PATH`
also exercises debugger breakpoints, continue, stop and selection changes.

The test uses temporary synthetic files and opens the real Workbench and
standalone designer windows. It checks editor previews, pinned tabs, external
palette and properties, draft recovery, safe handling of unsupported files,
catalogued ComboBox placeholder and safe selection from preview items, including `ComboBoxItem`/`ListBoxItem` attribute, inline, and simple content-property text, inert placeholders for markup-extension content, empty items, and safe labels for complex content. ComboBox/ListBox palettes can append, edit, reorder and remove their matching static item controls with document undo/redo; dynamic sources, templates, selection values and mismatched child controls are rejected. `ItemsControl` supports static `TextBlock`/`Label` entries, with dynamic sources, templates and non-text controls rejected; its preview is disabled. AutoCompleteBox text and filter settings with safe fallback, TabControl/TabItem headers and selected-index fallback in the inert preview, nested Menu/MenuItem headers and literal text icons, separators with validated appearance and safe binding fallbacks, validated display-only `InputGesture` hints and inert display fallback from `HotKey` (the preview never registers or invokes hotkeys), checkbox/radio toggle type, group, state, stay-open setting and closed submenus in a disabled preview, DatePicker ISO date selection, day/month/year visibility and formats, ISO date bounds, Calendar single-date selection and navigation bounds, ColorPicker color/model and visibility options with safe fallback, TimePicker nullable `HH:mm`/`HH:mm:ss` selection, clock mode, increments and safe fallback, NumericUpDown increment/value/format string, spin options, spinner location, text alignment, content alignment and brush/border/padding/typography appearance on supported content controls and ListBox, safe ListBox selection, Label text layout, shared flow direction with RTL inheritance and layout rounding, allowlisted parsing-number styles and shared margin/alignment/clipping/visibility, shared minimum/maximum size constraints, StackPanel/WrapPanel spacing and item sizing/alignment, DockPanel spacing/fill behavior, Grid row/column spacing and show-grid-lines, UniformGrid row/column spacing, ScrollViewer scrollbar visibility, Viewbox stretch direction, ProgressBar text/range. The palette can compose a `TabControl` with `TabItem`s and one supported content control per tab, and nested `Menu`/`MenuItem` structures with separators. The View menu can hide the entire workspace sidebar and restore its last width. The standalone AXAML MVVM generator emits commands for Button, MenuItem and toggle controls; literal command parameters produce string-parameter RelayCommands, while commands with bound parameters are left ungenerated. It also emits two-way DatePicker, Calendar, ColorPicker, TimePicker and AutoCompleteBox bindings with nullable properties and a TabControl selected-index binding.
settings and escaped custom text format, Slider direction/range/tick settings and orientation, shared border/typography appearance, CheckBox state/three-state mode,
RadioButton state/group, shared opacity for every catalog control, TextBlock alignment/font family/style/weight/line height/line limit/trimming/wrapping/foreground, TextBox read-only source value alongside its forced read-only preview, min/max line limits, line height, floating-placeholder mode and safe placeholder foreground, shared font-family rendering for text and templated controls, background/border/padding/font/layout/input constraints/font style/weight/foreground and inert Tab behavior,
Button background/border/foreground/thickness/corners/typography/padding and content alignment plus default/cancel source values without host keyboard activation; literal command parameters on Button, MenuItem, CheckBox, RadioButton and ToggleSwitch are displayed inertly, while commands and parameter bindings are never resolved or invoked,
Border border brush/corner radius/thickness/padding, and
TextBox border thickness/corners alongside its text/editing constraints, plus shared border/typography appearance on CheckBox, RadioButton and ToggleSwitch while each remains inert,
preview pointer selection of disabled controls and visible nested ListBox, Tab and
TreeView items, synchronized source caret/tree/inspector including keyboard focus
return with an unchanged caret, source-preserving reorder and designer undo/redo,
Grid cell movement/removal, safe Auto row/column expansion and removal of unused final tracks, explicit track-size editing, rendered spans and cross-target draft protection,
single-content container removal and undo,
tab/window close protection, a registered synthetic binary editor and its Save
button, standalone review/undo, and the MCP screenshot source and commands,
including UI-thread dispatch and cancellation of queued commands. Its UI
actions are programmatic; physical keyboard and screen-reader acceptance
remains separate.
The Project tab also exercises explicit project selection, MSBuild inspection,
non-executable library handling and configuration-change invalidation.
ContextMenu and ToolTip property elements on supported controls are checked in
the real preview as closed, inert inline content; ToolTip also renders a
validated Border/StackPanel composition with multiple literal TextBlocks.
Border properties and child structure are revalidated, and the palette can
compose the content incrementally; document Undo/Redo protects each structural
change. Static TreeView/TreeViewItem hierarchies render literal headers and
expanded branches in a disabled preview; dynamic item sources and unsupported
children are rejected.
Canvas children can be appended with deterministic offset coordinates; direct-child
Canvas.Left/Canvas.Top literals are validated, edited in the property inspector and
rendered in the inert preview. Unset positions retain Avalonia's defaults, while
bindings and unsupported Canvas content are rejected. Safe Grid children expose
bounded, collision-checked row/column/span placement in the property inspector. Direct
DockPanel children expose
a validated `DockPanel.Dock` enum in the inspector, and the preview applies literal
placements without evaluating bindings.
Rectangle, Ellipse, Line, Polygon and Polyline can be inserted from the palette
with Undo/Redo. They render only literal solid-color fills/strokes; line
endpoints and polygon/polyline point lists are finite and bounded. Brush
resources and dynamic shape bindings remain outside the editable preview subset.

The inert resource preview also renders the AA05 `Button.Menu` application-style
gradient with localized RESX captions. It accepts only bounded literal
application gradients and conservative, conflict-free resource lookup; see
`AA98_AvlnCodeStudio.Model/Workspaces/AxamlPreviewResources.md` for limits.
Image controls can be inserted from the palette and edit literal source references
and stretch settings. The preview always uses an inert placeholder; it does not
load local files, network resources or binding expressions.
Specialized catalog controls and their supported static ComboBox, ListBox and
TreeView item types are available from the external palette.
