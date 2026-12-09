# AvlnCodeStudio release acceptance

This is the manual release gate for the integrated Workbench and its standalone
designer host. Run the test suite from the solution root; run desktop smokes in
an interactive session on each supported host. A passing automated smoke does
not replace keyboard, screen-reader, or other physical accessibility testing.

## Target framework support policy

As of November 11, 2026, Microsoft's support for .NET 8 and .NET 9 ended on
November 10, 2026. .NET 10 LTS is supported through November 14, 2028. The
net8.0/net9.0 historical results below are not evidence of current runtime
acceptance or security support. The project still targets all three; do not
remove older targets until the product's compatibility policy is explicitly
decided.

See the [official .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
and [Microsoft lifecycle table](https://learn.microsoft.com/en-us/lifecycle/products/microsoft-net-and-net-core).

## Automated solution tests

```powershell
.\tools\build\dotnet-isolated.ps1 test .\AA98_AvlnCodeStudio.slnx --framework net10.0
```

The first run restores packages. Do not add `--no-restore` unless the complete
solution has already been restored for the selected target framework. The
solution's Terminal host tests target net10.0 only. For the four multi-target
test projects, run net8.0/net9.0 explicitly:

```powershell
$testProjects = @(
  '.\AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj',
  '.\AA98_AvlnCodeStudio.Base.AI.Tests\AA98_AvlnCodeStudio.Base.AI.Tests.csproj',
  '.\AA98_AvlnCodeStudio.Editor.Tests\AA98_AvlnCodeStudio.Editor.Tests.csproj',
  '.\AA98_AvlnCodeStudio.Config.Secrets.Tests\AA98_AvlnCodeStudio.Config.Secrets.Tests.csproj'
)
foreach ($framework in @('net8.0', 'net9.0')) {
  foreach ($project in $testProjects) {
    .\tools\build\dotnet-isolated.ps1 test $project --framework $framework --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "Test failed: $project ($framework)" }
  }
}
```

### Older-target TestHost status — December 1, 2026

The current isolated reproduction blocks net8.0 and net9.0 test acceptance:

| Pinned SDK | Both older target frameworks |
| --- | --- |
| 11.0.100 | Normal restore/build/test exits before tests execute: VSTest protocol serialization throws `MissingMethodException` for `JsonObjectInfoValues<T>.set_ObjectCreator`. |
| 10.0.403 | Build succeeds, but VSTest protocol negotiation times out after 90 seconds; no tests execute. Using this SDK with SDK 11 builds and `--no-build --no-restore` also timed out. |

For each project and framework, pin the SDK to the exact version being checked
and verify it with `dotnet --version`; the wrapper uses the selected `dotnet`.
Use a fresh, unique absolute artifact root for each normal run:

```powershell
.\tools\build\dotnet-isolated.ps1 test <project> --framework <net8.0|net9.0> --verbosity quiet -p:HostArtifactRoot=<unique-root>
```

Replace the placeholders with a project, one framework, and its root. Installed
target runtimes were 8.0.33 and 9.0.22. Both package graphs resolved Test
SDK/TestHost/ObjectModel/TranslationLayer 18.12.0, MSTest 4.5.3,
Microsoft.Testing.Platform 2.5.3, Hosting 11.0.0, and System.Text.Json 11.0.0.
Normal runs emitted 25 warning lines: 20 NU1701, two Extensions 11.0.0 TFM
support warnings, one CS8600, and two CS8603. No supported package-level fix
has been validated. Build success is not test success; neither full
older-target nor Linux older-target test release acceptance is established.

An official open SDK issue, [dotnet/sdk#56850](https://github.com/dotnet/sdk/issues/56850),
reports a VSTest testhost connection-negotiation regression on SDK 11.0.100
RTM and several servicing SDK builds, including a 10.0.404 servicing build.
Its listed later servicing builds did not reproduce that issue. This is a
possible upstream correlation for the SDK 10 timeout, not a proven cause or
fix for this repository's SDK 11 `System.Text.Json` `MissingMethodException`
or its resolved TestPlatform/TranslationLayer graph. The current Windows
installation still has SDKs 10.0.403/11.0.100 and runtimes 8.0.33/9.0.22.
Retest on the later servicing builds before changing dependencies; no update
or package change has been made. See `findings.md` for exact build identifiers
and limitations.

For WSL/Linux, use the same wrapper and commands, for example:

```bash
bash tools/build/dotnet-isolated.sh test ./AA98_AvlnCodeStudio.slnx --framework net10.0
```

The wrappers set host-specific output and intermediate roots and inject `tools/build/IsolatedArtifacts.props`
through `CustomAfterDirectoryBuildProps`, before MSBuild chooses its project
extensions path. This preserves normal directory and project imports, fills in
missing output paths for references that do not import the shared solution
props, and excludes existing project-local `obj` and `bin` from SDK default
items. Defaults are `CSharp/bin/windows` and `CSharp/obj.net/windows` on
Windows, and `CSharp/bin/linux` and `CSharp/obj.net/linux` on Linux.
Pass `-p:HostArtifactRoot=<absolute-path>` to either wrapper for the existing
single-root layout (`bin` and project-specific `obj` or `obj.net`); use
distinct roots for concurrent builds.
The workspace's `Directory.Build.props` also sets early defaults for SDK-style
projects that do not explicitly import `Solution.props`. Projects may still
select explicit output paths. VSTest results default to
`CSharp/Temp/TestResults/<project>`; `--results-directory` can
select a different location.
Do not put test or build roots under `Avalonia_Apps`; use a separate temporary
directory such as `CSharp\Temp`, and remove the run's own root after its
processes exit. Preserve any evidence that must be retained outside the source
tree.
`CustomAfterDirectoryBuildProps` is reserved by the wrappers. A direct
`dotnet` invocation with only `HostArtifactRoot` does **not** isolate projects
that do not consume that property. Explicit custom intermediate/extensions
paths or projects that bypass `Microsoft.Common.props` require separate review.

For the external `Workbench.Builder.Core` reference, its directory props append
`Configuration` before MSBuild supplies the default. Solution restore and
build can therefore evaluate different extensions paths. The isolation props
give that specific project a configuration-independent base intermediate path;
the SDK still separates configuration-specific intermediates. The isolated
Workbench parent retains its configuration for references outside the solution,
and the external project's default output path includes Debug when configuration
was not yet set. The AA98 project and solution restore hooks also inject these
props for direct `dotnet` invocations using the workspace defaults or explicit
artifact roots. A caller supplying `CustomAfterDirectoryBuildProps` remains
responsible for that custom isolation setup.
The guard checks either the explicit `HostArtifactRoot` or the separate
`HostOutputRoot` and `HostIntermediateRoot`.

To verify a fresh solution restore **and** build through this actual reference
graph on Windows, choose a root that does not exist and run:

```powershell
$root = Join-Path (Get-Location) '..\..\Temp\verify-workbench-core-windows'
.\tools\build\verify-workbench-core-isolation.ps1 -ArtifactRoot $root
```

The check requires both the restore and net10.0 build verification messages
and a successful solution build. It leaves the root for inspection; remove
only that root after use. The injected verification targets assert the same
assets path and its existence rather than relying solely on evaluated paths.

To check the direct solution entry point as well, use a fresh, separate root,
restore `AA98_AvlnCodeStudio.slnx` with `HostOutputRoot`, `HostIntermediateRoot`
and both verification-target properties, and require the restore message.
Then build `AA98_AvlnCodeStudio.Building.Workbench` for net10.0 with the same
properties and `--no-restore`, requiring the build message. Remove the test
root after inspection. The normal NuGet restore graph is covered; custom
restore graph implementations require separate verification.

For configuration regression checks, run solution restore and a net10.0 build
with `-p:Configuration=Debug` and then `Release`, using a fresh, distinct
`HostArtifactRoot` for each run. Inject `VerifyWorkbenchCoreIsolation.targets`
using **both** `CustomAfterMicrosoftCommonTargets` and
`CustomAfterMicrosoftCommonCrossTargetingTargets`; require the restore and
build verification messages as well as successful exit codes. Require a
message for the requested configuration. A solution build can additionally
reach the reference through a differently configured project; check that
those outputs are separated too. For a dedicated project build,
`-p:VerifyWorkbenchCoreConfiguration=Debug` or `Release` asserts the expected
configuration for every invocation. The build
target checks `ProjectAssetsFile` immediately before `ResolvePackageAssets`.
Also inspect the resulting `obj.net/Workbench.Builder.Core/<configuration>/net10.0`
and `bin/Workbench.Builder.Core/<configuration>/net10.0` DLLs. A missing
verification message is a failure, even if the build succeeds.

The Linux wrapper resolves its own directory physically before injecting the
props. This matters when the solution is opened through a symlinked workspace:
MSBuild may resolve project references to physical paths, so an aliased props
path can otherwise miss the exact Workbench project match. Direct injection
must likewise use a physical path to `IsolatedArtifacts.props`. The wrapper
does not canonicalize an explicitly supplied artifact root; use one spelling
consistently. Use distinct roots for simultaneous builds: sharing a restore
assets file between concurrent configurations is not covered.

The normal, non-injected configuration can be inspected with `dotnet msbuild
<project> -getProperty:BaseIntermediateOutputPath,MSBuildProjectExtensionsPath`
without performing a restore or build into someone else's artifacts. A
same-named project in another directory is not the external reference and
should receive only generic isolation. An explicit extensions path opts out of
the Workbench-specific adjustment and requires its own consistency review.
These checks do not prove every custom MSBuild import or third-party project is
isolated, and they do not replace runtime or UI acceptance.

On November 27, 2026, solution restores and net10.0 builds were checked with
separate new roots for Debug and Release on Windows (SDK 11.0.100) and WSL
Ubuntu 26.04 (SDK 10.0.404). Both restore and build verification messages were
present, and the actual assets JSON identified the external project and the
selected root. Compiled DLLs existed in configuration-specific `obj.net` and
`bin` paths; the Release solution graph also produced separate Debug DLLs.
An explicitly empty root and a same-named fixture elsewhere were evaluated
without non-isolated builds; a dedicated Windows project build also exercised
both configurations in one root sequentially. The Linux run used the `/mnt/c`
workspace alias, whose physical location was `/mnt/d`.

The Windows builds finished with 27 Debug and 21 Release warnings; Linux
finished with 27 warnings for each. Warnings included NU1701, MSTEST0044,
nullable/compiler, platform and Avalonia warnings. A strict Release assertion
initially failed because the solution graph also built a Debug reference; the
successful retry checked both outputs rather than asserting all invocations
were Release. Linux Debug also required a retry after MSB4166 (child node
exited prematurely); retries disabled node reuse and used one MSBuild node.
The first Linux alias attempt before the physical-path wrapper fix missed the
Workbench verification and was not a pass. These are build-path checks, not
test execution or proof of the older target frameworks.

To check the evaluated intermediate and early extension paths across the actual
solution graph, including referenced external projects, run:

```powershell
$root = Join-Path (Get-Location) '..\..\Temp\verify-isolation-windows'
$verify = Join-Path (Get-Location) 'tools\build\VerifyIsolation.targets'
.\tools\build\dotnet-isolated.ps1 msbuild .\AA98_AvlnCodeStudio.slnx -graphBuild -t:VerifyIsolation "-p:HostArtifactRoot=$root" "-p:CustomAfterMicrosoftCommonTargets=$verify" "-p:CustomAfterMicrosoftCommonCrossTargetingTargets=$verify"
```

```bash
root="$PWD/../../Temp/verify-isolation-linux"
verify="$PWD/tools/build/VerifyIsolation.targets"
bash tools/build/dotnet-isolated.sh msbuild AA98_AvlnCodeStudio.slnx -graphBuild -t:VerifyIsolation "-p:HostArtifactRoot=$root" "-p:CustomAfterMicrosoftCommonTargets=$verify" "-p:CustomAfterMicrosoftCommonCrossTargetingTargets=$verify"
```

## Interactive desktop smokes

Run each applicable smoke independently and require its success message and a
zero process exit code:

```powershell
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchMvvmSmoke\WorkbenchMvvmSmoke.csproj
.\tools\build\dotnet-isolated.ps1 run --project tools\ProjectSettingsReviewSmoke\ProjectSettingsReviewSmoke.csproj
```

For the focused compact-layout check, use a unique artifact root:

```powershell
$root = Join-Path (Get-Location) '..\..\Temp\compact-workbench-smoke'
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchArchitectureSmoke\WorkbenchArchitectureSmoke.csproj "-p:HostArtifactRoot=$root" -- --compact-only
```

The check exercises a 720 × 500 logical-pixel client area, the workspace
sidebar toggle, editor, properties, diagnostics and toolbar overflow. At this
size, hide the workspace sidebar using the View menu to give the editor more
space. This programmatic desktop check is not physical high-DPI, keyboard,
screen-reader or Linux acceptance.

These cover integrated designer and project-settings workflows using temporary
fixtures. The architecture smoke also opens the standalone designer host. See
the individual tool documentation for detailed coverage and platform setup.

The project-debug smoke additionally requires a trusted NetCoreDbg installation:

```powershell
$env:AVLN_NETCOREDBG_PATH = "C:\path\to\netcoredbg.exe"
.\tools\build\dotnet-isolated.ps1 run --project tools\WorkbenchDebugSmoke\WorkbenchDebugSmoke.csproj
```

On Linux, point `AVLN_NETCOREDBG_PATH` at the Linux adapter and run in a
supported desktop session. The smoke exercises project selection, MSBuild
inspection, build, runtime refresh, DAP launch, breakpoints, stack/locals,
stepping, continue, and stop. A missing adapter is a blocked platform result,
not a pass.

## Release evidence and open gates

- The counts and smoke results below are historical evidence from earlier
  revisions of the working copy. Subsequent changes were tested separately;
  rerun the complete applicable matrix on the release candidate before
  treating any of these results as release acceptance.
- Record OS, SDK, target framework, adapter version (for DAP), command, exit
  status, and test counts for each run. Keep Windows and Linux results separate.
- The Windows .NET 10 solution run completed with 747 passed, 5 skipped, and
  0 failed tests across five test assemblies. A first `--no-restore` attempt
  could not find cached Avalonia 12.1.4 for `AA98.Terminal.Host.Tests`; the
  normal restore-and-test run succeeded.
- Earlier Windows net8.0/net9.0 runs reported 711 passed and 5 skipped per
  framework, but those results were not reproduced with the subsequently
  restored package graph. See the current TestHost status above; older-target
  test acceptance remains blocked.
- .NET 8 and .NET 9 are end-of-support. Confirm the supported-target policy
  before release; a successful compatibility run would not change that status.
- The isolated WSLg/Linux .NET 10 solution run completed with 745 passed,
  7 skipped, and 0 failed tests across the same five test assemblies. Its
  artifacts were written under a separate `/tmp` root.
- On December 1, 2026, the focused `MtpServerModeTestServiceTests` passed
  16/16 on WSL Ubuntu 26.04 with .NET SDK 10.0.404 after isolated restore and
  a net10.0 test run through the Linux wrapper. Warnings included existing
  NU1701 and net8/net9 framework-support notices. An earlier isolated
  test-project compilation reported 84 missing-reference/type errors and ran
  0 tests; the cause is unproven. At that point this focused result did not
  establish full-project or release acceptance, and only discovery and
  selected-case execution had been verified. VSTest remains the default and
  MTP is explicit opt-in. The later full-project and Workbench results below
  supersede that narrow feature-status statement; MTP debugging and general
  release acceptance remain unestablished.
- On December 3, 2026, the real
  `RealMtpFixture_DiscoversRunsSelectedCaseAndWholeProject` integration passed
  1/1 on WSL Ubuntu 26.04.1/.NET SDK 10.0.404. This exercises MTP discovery,
  selected-case execution, and unfiltered full-project execution through the
  isolated Linux wrapper; the external `Workbench.Builder.Core` also restored
  and built under the current isolated artifact configuration. The log shows
  13 NU1701 and two net8/net9 framework-support warnings, with no build errors.
  Logs, TRX, and hashes are in
  `mtp-linux-full-project-20261203`. This is a focused real fixture, not
  general MTP/runtime, debugger, or release acceptance.
- On December 3, 2026, a real MTP fixture was also run through the actual
  Workbench `MainWindowViewModel` workflow on Windows/net10: **1/1 passed**.
  The integration verifies VSTest remains the default, MTP requires explicit
  opt-in, discovery and selected-case/project execution route correctly, test
  results/status reach the Workbench, and MTP cases cannot be debugged. No
  product-code change was needed; the isolated build showed 28 unsuppressed
  warnings. Targeted formatting passed. Commands, warning inventory, hashes,
  and limits are in
  `mtp-workbench-integration-20261203\README.md`. This is focused Workbench
  integration evidence, not MTP debugging or release acceptance.
- The real Workbench MTP cancellation path passed **1/1** on Windows/net10 and
  **1/1** on WSL Linux/net10. No product-code change was needed. Both builds
  retained 26 unsuppressed NU1701 and two net8/net9 framework-support warnings;
  the targeted format check passed with a workspace-load warning. Owned
  artifact roots were removed after process checks. Exact commands, logs,
  hashes, and cleanup evidence are in
  `mtp-workbench-cancellation-20261203\README.md`. This does not establish
  general adapter, debugger, or release acceptance.
- The real selected-test debug-abort path returned
  `OperationCanceledException`; Workbench correctly maps it to canceled status.
  A combined run passed **3/3**, the controlled Error baseline **1/1**, and
  Workbench cancellation-context tests **5/5**. A focused regression test was
  added; no product code changed. The 28 combined-build warnings remain
  unsuppressed (26 NU1701 and two net8/net9 framework-support notices);
  targeted formatting passed with one workspace-load warning. This does not
  establish delivery of post-abort VSTest Error callbacks: hosts terminate
  before asynchronous `AbortTestRun`, and cancellation exits before the result
  reaches Workbench. A task-owned VBCSCompiler analyzer-cache directory remains
  with 34 files after a targeted cleanup retry: no non-self process command
  line referenced the path, but deletion was denied for an analyzer DLL. No
  process was terminated and no handle owner was identified. Commands and full
  evidence are in `debug-real-abort-20261203\README.md`.
- The current-candidate Windows/net10 full-suite rerun on December 3 stalled
  in `AA98_AvlnCodeStudio.Tests`, with no log/TRX progress; the owned run was
  stopped safely without a normal suite exit code. Six completed TRXs contain
  97 passed, 0 failed, 4 skipped; suite-wide totals are incomplete. The partial
  build emitted 32 unsuppressed NU1701 lines. Its isolated root is retained
  for evidence. Exact command, source inventory, hashes, and stop details are
  in `fleet-release-win-net10-rerun-20261203\README.md`; this is not a pass.
  A read-only hang review found the last visible event was the skip of
  `OpenDocument_DistinctCaseSensitivePathsOpenSeparateTabs`; there is no
  per-test start event or main-assembly TRX to identify the active test at the
  stall. Review details are in
  `fleet-win-suite-hang-review-20261203\README.md`.
- The current WSL Ubuntu 26.04.1/.NET 10.0.404 full-suite rerun completed
  **1,315 passed, 0 failed, 22 skipped** across seven assemblies (exit 0).
  It retained 32 unsuppressed NU1701 warning lines and no other warning codes.
  The missing-SVN integration probe was skipped as inconclusive. The console
  log hash and exact command are in
  `fleet-release-linux-net10-rerun-20261203\README.md`; no TRX or root remained
  after the wrapper run. No source inventory was captured.
- A focused Windows/net10 blame-hang run of `AA98_AvlnCodeStudio.Tests`
  completed rather than hanging, but reported **1,180 passed, 44 failed,
  12 skipped** (exit 1). This is not a pass and does not resolve the earlier
  stall: the diagnostic ran through the `C:\Projekte` junction and placed
  `TEMP`/`TMP` under the repository. Reparse-point guards, inherited central
  package management in generated fixtures, and artifact-path expectations
  caused environmental failures; not all 44 were independently attributed.
  Blame produced no sequence and no dump was collected. The 26 NU1701 lines
  were unsuppressed. Thirteen temporary analyzer-cache files remain locked by
  a potentially shared VBCSCompiler; it was not stopped. Full command, hashes,
  limits, and cleanup evidence:
  `fleet-win-main-hang-blame-20261203\README.md`. The corrected physical-path
  run is documented below.
- The corrected focused Windows/net10 run of `AA98_AvlnCodeStudio.Tests`
  used the physical `D:\Projekte` checkout and `TEMP`/`TMP` outside the source
  tree. It completed with **1,224 passed, 0 failed, 12 skipped** (1,236 total,
  exit 0); the five-minute blame timeout did not trigger, and no sequence or
  dump was produced. The log retained 26 unsuppressed NU1701 lines. This is
  not a full-solution run and does not identify or resolve the earlier stall.
  Evidence and hashes:
  `fleet-win-main-physical-hang-rerun-20261203\README.md`. Twenty-nine
  compiler-cache files remain held by potentially shared VBCSCompiler
  processes; they were not stopped.
- The subsequent unfiltered Windows/net10 solution rerun used the physical
  `D:\Projekte` checkout, an external `TEMP`/`TMP`, and a fresh isolated
  artifact root. It passed **1,321 passed, 0 failed, 16 skipped** across seven
  projects (1,337 total; exit 0). The previously stalled
  `LanguageOperations_ApplyUnsavedReferenceSourcesInEachSelectedFramework`
  completed in 20 seconds; no hang or blame sequence occurred. The selected
  966-file input manifest matched before and after. The output contained 32
  unsuppressed NU1701 lines and two existing net8/net9 framework-support
  notices. Three compiler-cache files remain locked by a potentially shared
  VBCSCompiler and were not removed. Full per-project counts, manifest,
  command, hashes and cleanup are documented in
  `fleet-release-win-physical-fullsuite-rerun-20261203\README.md`. This is a
  current Windows/net10 suite pass, not completion of the broader release gate.
- **MSBuild package-graph alignment (2026-12-03):** The full-solution graph
  traced the net10 `Microsoft.Build 18.12.2` and `Microsoft.IO.Redist 6.1.0`
  fallback warnings to direct 18.12.2 references in the external
  `CSharpBible\Data\Workbench.Builder\Workbench.Builder.Core` project. Those
  versions route net10 to `Microsoft.Build`'s net472 assets and its
  .NET Framework-only `Microsoft.IO.Redist` dependency. Roslyn
  `Microsoft.CodeAnalysis.Workspaces.MSBuild 5.12.0` declares
  `Microsoft.Build.Framework 18.7.1` as its net10 dependency floor, and the
  18.7.1 package family has net10 assets. The
  builder now uses 18.7.1 for net10 and retains 18.12.2 for net11. The UI's
  net10 MSBuild references explicitly keep runtime assets private per
  `Microsoft.Build.Locator`; Roslyn pins and net8/net9 target policy were not
  changed.

  A forced full-solution restore across all target frameworks and full net10
  solution build succeeded. The build summary reports four warning identities:
  two remaining `NU1701` identities (`Microsoft.Build 17.14.28` and
  `Microsoft.IO.Redist 6.1.0`, both on the preserved net8 path) and two existing
  DI.Abstractions 11.0.0 target-support notices for net8/net9. The transcript
  contains repeated output (4 `NU1701` lines and 4 support-notice lines).
  Compared with the prior full-suite run's 32 `NU1701` lines and two support
  notices (15 lines for `Microsoft.Build 18.12.2`, 15 for
  `Microsoft.IO.Redist 6.1.0`, and 2 for `Microsoft.Build 17.14.28`), the
  18.12.2/net10 fallback chain no longer warns. The focused
  workspace/syntax tests passed **50, failed 0, skipped 4**; the separate
  `Workbench.Builder.Core.Tests` net10 suite passed **108/0/0** and the net11
  `Workbench.Builder.Core` build passed with zero warnings. The focused
  workspace test log and builder test log emitted no compiler/build warnings.
  At that point neither full solution suite nor Linux had been rerun after
  alignment. A subsequent Windows net10 solution run passed **1,321/0/16**
  across seven projects, exit 0, with six unsuppressed warning lines (four
  NU1701 and two target-support notices). Its source manifest was unchanged
  within its documented scope. Evidence:
  `fleet-post-alignment-windows-suite-20261203-1610-r1\README.md`.
  This Windows suite predates the subsequent credential-ID Unicode fix; that
  fix has focused component evidence in
  `credential-id-unicode-20261203\README.md`, not a new full solution run.
  The Linux post-alignment suite was not run: its external temporary roots
  could not be created under the agent's execution restrictions. Preflight:
  `fleet-post-alignment-linux-suite-20261203-84671c27-preflight\README.md`.
  The builder test used `dotnet-isolated.ps1 test` on
  `Workbench.Builder.Core.Tests.csproj` with `--framework net10.0
  --disable-build-servers --nologo`, writing transcript and TRX to
  `fleet-msbuild-warning-alignment-20261203`. Transcript SHA-256:
  `75D8CA2F5055795742F49C22566F5D5D1E910C63575A759E9C5110F3844FE0B4`;
  TRX SHA-256:
  `A841209D5D0DAD2620A3ACA3F284119E855F5FD8D48B5E715B843F3F6B64FF55`.
  Exact invocation:

  ```powershell
  $root = 'D:\Projekte\CSharp\Temp\workbench-builder-core-tests-post-alignment-20261203'
  $env:TEMP = $root
  $env:TMP = $root
  & 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\tools\build\dotnet-isolated.ps1' test `
    'D:\Projekte\CSharp\CSharpBible\Data\Workbench.Builder\Workbench.Builder.Core.Tests\Workbench.Builder.Core.Tests.csproj' `
    --framework net10.0 --disable-build-servers --nologo `
    --logger 'console;verbosity=normal' `
    --logger 'trx;LogFileName=workbench-builder-core-tests-post-alignment.trx' `
    --results-directory 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\tools\ReleaseAcceptance\fleet-msbuild-warning-alignment-20261203' `
    '-p:HostArtifactRoot=D:\Projekte\CSharp\Temp\workbench-builder-core-tests-post-alignment-20261203\artifacts' `
    2>&1 | Tee-Object -FilePath 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\tools\ReleaseAcceptance\fleet-msbuild-warning-alignment-20261203\workbench-builder-core-tests-post-alignment.log'
  ```
  Exact commands, logs, TRX and asset evidence are in
  `fleet-msbuild-warning-alignment-20261203`.
- **External VSTest adapter proof (2026-12-03):** with a complete 91-file
  MSTest adapter package outside the project, both `VsTestConsoleWrapper`
  `InitializeExtensions` and `dotnet vstest /TestAdapterPath` discovered zero
  cases; an adjacent-adapter control passed 1/1. The test host reported empty
  extension paths and no discoverers. No product change was retained, so
  explicitly configured adapters outside the project remain unsupported.
  Evidence and hashes:
  `fleet-external-vstest-adapter-proof-20261203\README.md`. The Test Explorer
  item remains in progress for this blocker and other independent gaps.
- The unfiltered net10 solution reruns on December 1, 2026 did not pass:
  Windows 10.0.19045 / SDK 11.0.100 reported 1,262 passed, 28 failed and
  16 skipped; WSL Ubuntu 26.04.1 / SDK 10.0.404 reported 1,279 passed,
  10 failed and 21 skipped. Both runs reached seven test assemblies and
  counted 32 unsuppressed NU1701 warning lines. The Windows 630-file
  source-input hash changed during execution, so it is not stable-snapshot
  acceptance. Linux failures included fixture/workspace assumptions, missing
  `svn`, a capability expectation, dispatcher/render-interface failures and a
  preview sequence failure; Windows failures included decompilation and main
  test-project cases. See `findings.md` for captured names, details and
  evidence limits. Neither run is a release pass.
- Follow-up after fixture corrections: the unfiltered Windows/net10 solution
  run on December 2, 2026 completed with **1,294 passed, 0 failed and
  16 skipped** across seven assemblies. The combined fixture regression filter
  passed 66/66 and the decompilation suite passed 21/21. The run used an
  isolated artifact root and did not suppress warnings; 32 NU1701 warning
  lines and existing framework-support notices remain. No before/after source
  inventory was captured, so an immutable source snapshot is not established.
  A later full-solution rerun after the AXAML HelpText and C# multi-TFM
  changes exited 1 when the five-minute hang collector aborted the main
  testhost: **671 passed, 0 failed, 6 skipped** across seven partial TRX
  files. The main assembly stopped at 577 passed and 2 skipped while
  `LanguageOperations_ApplyUnsavedReferenceSourcesInEachSelectedFramework`
  was marked incomplete. This is not a full-suite pass; the cause is
  unconfirmed and the test had passed in isolation. The 597-file selected
  inventory matched before/after, but is not a whole-repository or transient-
  write guarantee. Warnings remain visible (32 NU1701 lines and two existing
  framework-support notices). TRX, sequence, SDK pin and inventories are
  retained under `windows-net10-fullsuite-20261202c-evidence`; the transcript
  is `windows-net10-fullsuite-20261202c-short.log`. The cross-platform
  release gate remains open; see `findings.md`.
  The timeout was subsequently reproduced in a filtered C# diagnostics-class
  run. Its target test was marked incomplete, with ten orphaned SDK
  10.0.403 MSBuild workers found after abort. The fixture runner was hardened
  to disable build servers and use single-node restore/build; the exact
  preceding explicit-framework test plus the previously incomplete test then
  passed 2/2 in a fresh isolated run. The first filtered run also had an
  unrelated NU1008 from unshielded central package management. Evidence is
  under `csharp-multitfm-hang-repro-20261202c` and
  `csharp-multitfm-fixed-20261202c`. This targeted result does not replace a
  full solution rerun; Windows acceptance remains open.
  The complete `CSharpSyntaxDiagnosticServiceTests` class subsequently passed
  22/22 executed tests, with 4 existing Windows case-sensitive-path skips
  (26 total, 0 failed); its TRX is retained in
  `csharp-multitfm-fixed-20261202c`. The test assembly used
  `--no-build --no-restore`, so fixture-build warning output is not available
  from this run. One orphaned SDK 11.0.100 VBCSCompiler was verified and stopped
  after its parent exited; the isolated artifact root was then removed. This
  remains targeted evidence only; the full Windows solution rerun is still open.
  The matching WSL Ubuntu 26.04/net10 run started all seven assemblies but
  ended without a final test summary; later WSL commands were blocked by
  `Wsl/CallMsi/Install/ERROR_INSTALL_ALREADY_RUNNING` (1618). It is not a
  Linux pass or failure, and the Linux artifact-root cleanup could not be
  verified. The cross-platform release gate remains open; details and
  transcripts are in `findings.md`.
- A subsequent December 2 WSL Ubuntu 26.04.1 / SDK 10.0.404 net10 retry
  completed: **1,285 passed, 1 failed, 24 skipped**, exit 1 across seven
  assemblies. The failure was the SVN availability probe throwing
  `VersionControlClientNotFoundException` when `svn` was absent. It logged 32
  NU1701 and two framework-support warning lines; no warnings were
  suppressed. Generated fixtures were shielded from inherited workspace
  settings by empty build/package props and targets in the owned root, a
  test-environment limitation. An earlier unshielded run failed 18 tests.
  Both newly owned roots were removed after process checks. Neither Linux run
  nor the preceding Windows pass had a before/after source inventory. The
  complete transcripts are `linux-net10-fullsuite-retry-20261202.log` and
  `linux-net10-fullsuite-isolated-20261202.log` in this directory; see
  `findings.md` for commands and limitations. Those runs left Linux acceptance
  open; the net10 follow-up below supersedes that status for the inventoried
  net10 snapshot.
- After correcting the optional SVN probe to treat
  `VersionControlClientNotFoundException` as inconclusive, a fresh WSL
  Ubuntu 26.04 / SDK 10.0.404 net10 solution run completed: **1,288 passed,
  0 failed, 22 skipped**, exit 0 across seven assemblies. It used a fresh
  `/tmp` root for build artifacts and test fixtures, outside the workspace.
  The SVN integration test was skipped because the client is not installed.
  The selected C#/AXAML/project/build/JSON inventory hash matched before and
  after: `8ba4c5761ce2ab278c26c33b8cea45a67d5126c7a9453810e84183dad1f3a1ad`.
  This filtered inventory excludes `.vs`, `bin`, `obj`, documentation and
  resource assets; it is not a hash of the whole repository.
  Warnings were not suppressed: 32 NU1701 lines and two net8/net9
  framework-support notices remain. The root was removed after process/open-
  file checks. Transcript: `linux-net10-fullsuite-svnfix-20261202.log`.
  Linux net10 solution tests pass for the captured code/config inventory;
  Linux net8/net9, physical accessibility and overall release acceptance
  remain open. The narrower Windows Workbench project-debug smoke passed with
  a checksum-verified adapter; that does not close the platform/runtime matrix.
- Linux net8.0/net9.0 remain unverified; this WSL installation currently has
  only .NET 10 runtimes.
- A focused Linux/net10 AXAML Path-preview rerun completed on WSL Ubuntu 26.04
  with SDK 10.0.404: **3/3 passed** using a fresh native `/tmp` artifact and
  temporary root, without workspace sentinel props or `--artifacts-path`.
  The selected source/config inventory matched before and after at
  `8ba4c5761ce2ab278c26c33b8cea45a67d5126c7a9453810e84183dad1f3a1ad`;
  documentation and resources are excluded. The build reported 26 NU1701
  lines, two net8/net9 framework-support notices and no CS warnings. The
  owned root was removed and verified absent. Log:
  `linux-net10-path-preview-20261202.log`.
- The separate Linux path-identity filter passed 4 tests and skipped one
  case-alias test, with no failures. The alias test is not meaningful on
  case-sensitive `/tmp`; this run does not cover NTFS case-sensitive
  directories or case-insensitive non-Windows filesystems. Its inventory
  comparison was affected by generated `obj.net` files from a concurrent
  workspace-root test, so no unchanged-inventory claim is made. Log:
  `linux-path-identity-20261202.log`. These focused path tests do not alter
  full-suite or release-gate status.
- The Workbench architecture, MVVM, and project-settings desktop smokes exited
  successfully on Windows. All three flows also have prior successful
  WSLg/Linux acceptance records.
- The real project-debug flow has passed under WSLg/Linux with .NET 10 and
  NetCoreDbg 3.2.0-1. A separate Windows/net10 component integration now also
  passes real PID attach, breakpoint, stack inspection and detach while proving
  the target survives; it used the checksum-verified official NetCoreDbg
  3.2.0-1092 release. The full Workbench project-launch smoke remains a
  separate gate and has now passed under Windows/net10 with the same
  checksum-verified adapter. It verifies project inspection/build, entry stop,
  source breakpoint, stack/local inspection, step-over, continue and stop.
  The first run failed only during temporary-fixture cleanup after the debug
  actions had passed; bounded transient-lock retries and explicit Avalonia
  lifetime checks now allow the clean retry to exit 0. No AVA2003 or compiler
  warnings appeared in the retry; existing NU1701 and net8/net9 support
  warnings remain. Both transcripts and hashes are preserved in
  `workbench-project-debug-win-20261202c\README.md`. The PID attach details
  remain in `workbench-pid-live-smoke-20261202c\README.md`.
- The real PID attach/breakpoint/stack/detach component integration also passed
  under WSL Ubuntu 26.04.1/.NET SDK 10.0.404 with the existing NetCoreDbg
  3.2.0-1 (**1/1**, no failures or skips); the owned target survived detach
  and then exited normally. The isolated wrapper restored/built the external
  `Workbench.Builder.Core` under the current artifact-path configuration.
  Build/restore reported 26 NU1701 and two net8/net9 support-warning
  instances; the test itself reported no warnings. Log and TRX hashes are in
  `debug-pid-linux-20261203\hashes.txt`; the owned `/tmp` root was removed.
  This complements the Windows component attach and Linux project-launch
  smokes, but does not close the full Windows/Linux Release or accessibility
  gates.
- On December 3, 2026, the full WSLg/Linux .NET 10 `WorkbenchArchitectureSmoke`
  passed with exit 0, including the Workbench and standalone designer host.
  The matching Windows 10 Pro 19045/.NET SDK 11.0.100 rerun also passed from
  the physical `D:\Projekte` workspace path.
  The first run exposed a stale smoke assertion (`not loaded` versus the
  existing `unavailable` fallback); the harness assertion was corrected without
  changing product behavior. Three unchecked Avalonia lifetime casts were
  replaced with type checks. The retry retained 22 NU1701 and two net8/net9
  framework-support warnings on each platform, with no AVA2003 warnings. The
  `C:\Projekte` junction-path attempt was rejected by the configuration safety
  guard; rerunning from the physical path passed. Transcript and hashes
  are in `linux-workbench-smokes-20261203\workbench-architecture-smoke-20261203.md`.
  This is programmatic UI evidence, not physical input or accessibility
  acceptance.
- The requested physical Windows Workbench binding acceptance was not
  performed: genuine physical mouse/keyboard input was unavailable. The
  programmatic WSLg smoke is supplemental only; physical binding and
  accessibility acceptance remain open. See
  `linux-workbench-smokes-20261203\linux-workbench-smokes-20261203-0200-84671c27.md`.
- Workbench and standalone host smokes use programmatic UI interaction. Perform
  and record physical keyboard and screen-reader acceptance separately.
- Launch profiles remain read-only and are not loaded or executed by these
  smokes. No claim is made about profile argument/environment handling, secrets,
  or execution of a real user project.
- The solution run reports `NU1701` for legacy .NET Framework packages
  (`Microsoft.Build` and `Microsoft.IO.Redist`) and `MSTEST0044` for a
  deprecated `DataTestMethod`. Linux output also includes inherited compiler
  and analyzer warnings from referenced builder projects. Track these
  separately; do not treat warning-free compilation as a substitute for the
  behavioral gates above.
- A fresh unfiltered Windows/net10 retry with SDK 11.0.100 and an isolated
  `HostArtifactRoot` stopped before completing the solution graph: the external
  `Avln_ImageEditor.Controls` project emitted nine `CS0579` duplicate generated
  assembly-attribute errors. Six assemblies had already completed with 95
  passed, 4 skipped and 0 test failures; this is partial evidence, not a suite
  pass. The run logged 32 NU1701 and two other warning lines without
  suppression. Its exact owned artifact root was removed after a process check;
  unowned literal `$root` directories were left untouched. Transcript:
  `windows-net10-fullsuite-20261202c.log` (SHA-256
  `DB58BFE6A7BEC7D91F9A4387AE754C0397A9EA0E1B4CC0ABA661717EA568E974`).
  At that point, full-suite and release acceptance remained open pending safe
  diagnosis of the external build inputs. Separately,
  the isolated net10 Model build passed with 0 warnings and 0 errors; this does
  not verify the blocked test graph or RAD behavior.
- Follow-up after tracing the generated inputs: `Avln_ImageEditor.Controls`
  now excludes nested `obj.net` trees from default `Compile`,
  `EmbeddedResource` and `None` items. Fresh isolated net10 validation passed
  the component tests (120/120), both focused LiveSetting tests (2/2), and the
  full solution run across seven test assemblies (**1,305 passed, 0 failed,
  16 skipped**). The prior nine `CS0579` errors no longer reproduce. Warnings
  remain visible: 32 `NU1701` lines and two existing net8/net9 framework-
  support notices in the full run; none were suppressed. The focused run had
  24 `NU1701` lines. No unowned literal `$root` trees were modified. Logs:
  `windows-net10-fullsuite-after-objnet-20261202c.log` (SHA-256
  `664A0A50E4754B3FB2017950936055E389238413A0075813C8CD126E3DF17636`) and the
  two component/LiveSetting transcripts linked from
  `rad-live-setting-20261202c\README.md`. This closes the Windows/net10 build
  and focused-test blocker only; Linux, physical accessibility and broader
  release acceptance remain open.

- **HeadingLevel and post-change Windows/net10 suite (2026-12-06):** an
  isolated SDK 11.0.100 run after adding
  `TextBlock.AutomationProperties.HeadingLevel` passed 1,345 tests, failed 0,
  and skipped 16 across seven assemblies. Existing NU1701 and net8/net9
  target-support warnings remained visible. Console and TRX hashes are
  recorded in `findings.md`. This validates the net10 source snapshot; it is
  not a Linux, older-TFM, physical accessibility, or overall release pass.

- **AutomationView post-change Windows/net10 suite (2026-12-06):** after
  adding Border AccessibilityView and Border/TextBlock ControlTypeOverride,
  the isolated SDK 11.0.100 net10 run passed 1,346 tests, failed 0, and skipped
  16 across seven assemblies. Console and TRX hashes are recorded in
  `findings.md`; NU1701 and net8/net9 target-support warnings remained visible.
- **Windows/net10 suite follow-up (2026-12-08):** an isolated SDK 11.0.100
  run completed with 1,347 passed, 1 failed, and 16 skipped across seven
  assemblies. The sole failure was a stale `AxamlDesignerViewModelTests`
  expectation after `AutomationProperties.LabeledBy` had already been added
  to the capability list. Updating that test expectation only made the exact
  test pass 1/1; its full class passed 155/155. The solution suite was not
  rerun after the correction, so the recorded full run remains failed rather
  than a pass. Four NU1701 and two net8/net9 target-support warnings were
  visible without suppression. The TRX file was overwritten per project and
  is not a cumulative suite report. Linux, older-TFM testhosts, physical
  accessibility, and overall release acceptance remain open.
- **Post-correction Windows/net10 suite (2026-12-09):** the unfiltered
  isolated solution run with SDK 11.0.100 passed **1,348, failed 0, skipped
  16** across all seven test assemblies (exit 0). The main assembly passed
  1,249 and skipped 12; the six smaller assemblies together passed 99 and
  skipped 4. This run includes the corrected stale capability expectation.
  Four NU1701 lines and two net8/net9 framework-support warnings remained
  unsuppressed; no compiler-warning lines were reported. The 4.2 GB of test
  artifacts and console transcript were removed, but about 8.4 MB of
  VBCSCompiler cache remains because one analyzer-resource DLL could not be
  removed while compiler servers may still use it; those servers were left
  running. No immutable whole-repository input manifest was captured. This is
  Windows/net10 suite evidence only, not Linux, older-TFM, physical
  accessibility, or overall release approval.
