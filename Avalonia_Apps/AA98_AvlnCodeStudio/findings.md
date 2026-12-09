# Development review findings

Review scope: Windows/.NET 10 build and test run, documented Workbench desktop smoke flows, launch/screenshot check, static review of application and shared project setup, with emphasis on Windows and Linux/WSL portability. Findings are ordered by impact. No source changes were made during this review.

## High priority

### Planning document writes can escape the selected repository

**Location:** `AA98_AvlnCodeStudio.Planning.Local/Services/LocalPlanningProvider.cs:88-105`, `:142-156`

`item.SourcePath` is accepted as-is and combined with the repository root. Rooted paths or traversal components such as `..` can resolve outside the selected repository. The resulting directory can be created and `File.WriteAllTextAsync` can overwrite a file at that external location. The generated fallback path also relies on input values rather than verifying the final canonical path remains within the intended planning root. A symlink inside the root may also redirect the write outside it.

**Recommendation:** Canonicalize the repository root and every target; reject rooted paths and paths outside the allowed root using a separator-aware containment check. Resolve/check symlinks (or use a write strategy that prevents following them) before creating directories or writing. Add tests for rooted paths, traversal, and symlink escape attempts, asserting no external file is created or changed.

**Status after follow-up:** Addressed in `LocalPlanningProvider.WriteAsync`. Rooted and parent-traversal paths are rejected, planning and generated fallback paths are constrained to the selected planning root, and existing symlink targets are resolved and checked before directory creation and writing. Regressions cover rooted paths, POSIX and Windows-style traversal, generated fallback paths, planning-root symlinks, and document-directory symlinks. `LocalPlanningProviderTests` passes 9/9 on Windows/net10 and isolated WSL Ubuntu 26.04/net10.

## Medium priority

### Adapter discovery lifecycle follow-up

Controlled fake-service tests reproduced delayed success and failure after explicit cancellation, project or workspace changes, and unchanged-context controls. No stale publication defect was observed. While a project action is busy, discovery is disabled; a forced programmatic `ExecuteAsync` despite `CanExecute == false` cancels the existing command token, but the guarded second action does not start another discovery. Its eventual result is discarded. Added regressions also cover a builder completing after cancellation, project change, and changing back to the original project: discovery does not start afterward. No product or debug-workflow change was made.

The focused `DiscoverAdapterTests_` selection passed 15/15 on Windows/net10 (SDK 11.0.100) and WSL Ubuntu/net10 (SDK 10.0.404), using separate owned artifact roots and isolation props; Linux used an empty `RestoreFallbackFolders`. Test-file `dotnet format whitespace --verify-no-changes` passed. No compiler warnings were emitted for the changed test file; existing NU1701, TFM-support and unrelated compiler/analyzer warnings remain. These fake-service tests do not prove actual adapter/process cancellation, arbitrary thread races, a complete UI interaction, or full-suite behavior.

### Workbench syntax colors are unreadable on dark backgrounds

The AvaloniaEdit C# definition used dark fixed syntax colors on the Workbench's
dark background. The light variant also inherited fixed dark Workbench surfaces,
making its Fluent foreground text unreadable.

**Status after follow-up:** The editor loads independent light/dark versions of
the existing C# and XML-documentation highlighting definitions with contrasting
foreground colors. Workbench, menu and status surfaces now follow the theme.
Programmatic Windows and WSLg/net10 theme smokes check contrast for representative
highlighted text, menu, editor and status, theme switching and editor undo/redo;
WSLg screenshots were visually inspected. The View menu now exposes a localized
light-theme toggle; dark remains the startup default and the selection is
session-only. The menu updates the theme through both automation invoke and
toggle and reflects application theme changes. These programmatic checks do not
constitute a full accessibility, high-DPI or physical-display assessment.

### Windows and Linux can collide in shared build artifacts

**Location:** `AA98_AvlnCodeStudio.props:1-12`, `Solution.props:3-5`, `tools/ReleaseAcceptance/README.md:46-51`, `tools/WorkbenchMvvmSmoke/README.md:9-13`

Build output and intermediate paths are shared outside the checkout. The project explicitly warns that Windows and Linux must not share `bin`/`obj` artifacts, and recommends an early-import isolation props file for WSL. Without consistently applying that setup, restore/build results can be overwritten or reused across operating systems, leading to confusing failures or invalid platform-specific outputs.

**Recommendation:** Make artifact roots configurable and host-specific by default (for example, separate Windows and Linux roots), and provide a checked-in, supported invocation/script that applies the isolation settings before project evaluation. Document the expected Windows and WSL commands together. Do not rely on users remembering a manual props-file procedure.

**Status after follow-up:** Addressed with host-specific defaults under the shared workspace's `artifacts/windows` and `artifacts/linux` roots, plus checked-in PowerShell and Bash wrappers that pass `HostArtifactRoot` before MSBuild evaluation. The application, shared library references, smoke projects, and external Workbench.Builder project resolve into host-separated paths. Windows and WSL wrapper runs of `LocalPlanningProviderTests` both pass 9/9; property evaluation confirms distinct roots. No existing build artifacts were removed.

**External-project follow-up:** A later Linux build exposed that `HostArtifactRoot` alone did not isolate `Avln_CommonDialogs.Avalonia`, which could reuse Windows restore assets. Both wrappers now inject early isolation props without replacing normal directory imports. Full solution graph checks and a restore/build of that external project passed on Windows and WSL with separate custom roots; the original shared assets were unchanged. Direct `dotnet` invocations that only set `HostArtifactRoot`, explicit intermediate-path overrides and projects bypassing `Microsoft.Common.props` remain outside this wrapper guarantee.

### Local planning scaffold generates a Visual Studio-only shared project

**Location:** `AA98_AvlnCodeStudio.Planning.Local/Services/LocalPlanningProjectScaffolder.cs`

The scaffold writes `.shproj` and `.projitems` files with Visual Studio CodeSharing imports under `MSBuildExtensionsPath32`. These targets are not part of a normal Linux .NET SDK installation, so the generated planning project is not a portable Linux/WSL project even though the main app targets those platforms.

**Recommendation:** Generate an SDK-style project format supported by the .NET SDK on both operating systems, or clearly label this feature as Windows/Visual Studio-specific and keep it out of the Linux-supported workflow. Include an automated Linux SDK evaluation/build test for the generated output.

**Verification status:** The local scaffold emits an SDK-style `net8.0` `.csproj` and a portable `.projitems` import that preserves recursive Markdown inclusion while excluding `bin`, `obj`, and `.vs`; the planning view recognizes generated `.csproj` files paired with `.projitems` without reclassifying ordinary C# projects. Focused evaluation/build tests pass on Windows with .NET SDK 11.0.100 and WSL Ubuntu 26.04 with user-local .NET SDK 10.0.404; the Linux fixture was evaluated and built as `net10.0`. The planning host also builds on Windows. Test execution used a temporary compile exclusion for an unrelated existing expression-tree compiler error in `ProjectWorkflowViewModelTests.cs` and suppressed an existing NU1605 restore downgrade; neither issue was changed. The broader findings tracking remains unchanged.

### Embedded terminal is pipe-backed, not a terminal emulator session

**Location:** `AA98.Terminal.Host/Services/HostedTerminalProcessFactory.cs:18-25`, `AA98.Terminal.Host/Services/HostedTerminalProcess.cs:59-63`

The shell is started with redirected stdin/stdout/stderr and input is sent one line at a time. It has no pseudo-terminal (PTY). Interactive shell prompts, job control, terminal modes, curses/full-screen programs, and many REPLs will not behave like a normal terminal on Windows or Linux/WSL.

**Recommendation:** Use ConPTY on Windows and a Unix PTY on Linux/WSL behind a platform-neutral terminal-session abstraction. If the feature is intentionally a command runner rather than a terminal, describe it as line-oriented and disable/avoid presenting unsupported interactive behaviors.

**Status after follow-up:** Kept intentionally as a line-oriented command runner rather than adding PTY support. The shared `ITerminalSession` contract documents complete-line input; the standalone window title, input labels, persistent mode notice, session status, and `AA98.Terminal.Host/README.md` identify the missing PTY and unsupported interactive scenarios. Process behavior is unchanged. `AA98.Terminal.Host.Tests` passes 10/10 on Windows/net10 and isolated WSL Ubuntu 26.04/net10; the warning notice is not a claim of terminal-emulator support.

### Git process can deadlock and may survive cancellation

**Location:** `AA98_AvlnCodeStudio.Versioning.Git/Services/GitCommandRunner.cs:34-37`

The implementation reads all stdout before reading stderr. If Git fills the stderr pipe while stdout remains open, Git can block on stderr and the caller can wait indefinitely on stdout. Cancellation during stream reads or `WaitForExitAsync` also does not explicitly terminate and reap the child process.

**Recommendation:** Drain stdout and stderr concurrently, await both drains and process exit, and on cancellation kill the process tree and wait for termination in a `finally` path. Test large output on both streams and cancellation while Git is running.

**Status after follow-up:** Addressed in `GitCommandRunner`. Standard output and standard error are read concurrently; process exit and both drains are awaited. Exceptional or cancellation exits terminate the live process tree and reap the root process in `finally`, while normal exit codes and captured output remain unchanged. `GitCommandRunnerTests` passes 2/2 on both Windows/net10 and isolated WSL Ubuntu 26.04/net10, including output exceeding pipe capacity on both streams and cancellation with a child-process check. These tests cover the test-owned process tree, not every possible OS/process race.

### Build toolchain dependencies are noisy and show compatibility risk

**Location:** `AA98_AvlnCodeStudio/Directory.Packages.props:10`, `Libraries/BaseLib/Models/FileProxy.cs:14-15`; affected project references appear in the .NET 10 build output.

The .NET 10 restore/build emitted `NU1701` for `Microsoft.Build 18.12.2` and `Microsoft.IO.Redist 6.1.0` because they restored against .NET Framework assets. These warnings span the Workbench, builder, designer, and test projects and mean a passing local build is not evidence that these combinations are supported. Separately, CA1416 flagged a Windows ACL call that is reachable on all platforms; `FileProxy.GetAccessControl` now explicitly rejects non-Windows platforms before calling the Windows-only API, and its contract documents `PlatformNotSupportedException`. A forced Windows/net10 BaseLib rebuild and Windows/net8/net6 builds completed with zero warnings; `FileProxyTests` passed 21/21 on Windows/net10. The Linux-only rejection branch was not exercised. Focused Linux acceptance initially failed with `NU1605`: `Microsoft.Build.Framework 18.12.2` requires `Microsoft.NET.StringTools (=18.12.2)`, while central resolution selected 18.11.0. The central pin is now 18.12.2; the combined Windows/net10 C# language and project workflow suites pass 44/44 without suppressing NU1605. Linux VSTest acceptance passes 6/6 and RAD Axaml acceptance passes 341 with 3 skips; both used isolated roots and no NU1605 suppression. The RAD run required an empty `RestoreFallbackFolders` override to avoid stale Windows restore assets referencing the Visual Studio fallback folder. Focused net8/net9 builds compiled but their test hosts did not complete: SDK 11 crashed with a `System.Text.Json` `MissingMethodException`, and an SDK 10 retry timed out during VSTest protocol negotiation; those runtimes are not validated by these runs.

**Recommendation:** Align Microsoft.Build, StringTools, Roslyn, and SDK versions with officially supported .NET 10 assets; verify runtime asset selection on Windows and Linux. Guard the ACL call with `OperatingSystem.IsWindows()` or move it behind a platform-specific implementation with a non-Windows behavior. Treat warning reduction as a tracked quality gate.

**Compiler-contract follow-up (Windows, 2026-11-27):** `Planning.Local/Services/LocalPlanningProvider.HasDocumentConflict` now declares `[NotNullWhen(true)]` on its diagnostic: every true path already constructs it, while false returns null. `UI/Components/IAvaloniaEditorComponentFactory.Create` explicitly declares `new` for its existing, more specific return type; the concrete factory's base-interface implementation already forwards to the same creation method. Neither change alters runtime behavior or suppresses warnings. Fresh, separately isolated net10 solution builds with SDK 11.0.100 succeeded before and after: build-summary warnings fell from 27 to 25, with CS8604 and CS0108 each 1 to 0. Remaining counts were NU1701 15, CS8600 2, CS8603 2, MSTEST0044 2, CA1416 1 and AVLN5001 1; restore warnings are separate. All nine `LocalPlanningProviderTests` and `EditorDocumentWorkspaceTests.OpenOrActivateAsync_CreatesIndependentTabsAndReusesAlreadyOpenFile` passed (10/10); the latter uses a test factory. Whitespace verification passed for both changed files, although the UI formatter reported existing workspace package/TFM diagnostics. This is Windows/net10 focused evidence, not Linux, other target frameworks, a full test suite or real UI interaction; the earlier 91-warning build is not directly comparable.

**Testhost follow-up:** A focused investigation reproduced the SDK 11/VSTest 18.12 protocol crash on net8 and net9 with `System.Text.Json` 11.0.0, and the SDK 10/VSTest 18.7 negotiation timeout on net9. Experiments replacing output assemblies permitted individual tests to run but did not represent the restored dependency graph and are not an accepted fix. A compatible package graph and clean runs for both frameworks remain open; the unsupported-runtime caveat remains unchanged.

**Isolated aligned-graph follow-up (Windows, 2026-11-17):** After the drive interruption, the copied experiment was inspected and rebuilt in a new `out-final-verified` root under `artifacts\fleet-supported-graph-copy-84671c27`; none of the real workspace manifests were edited. The copy pins Hosting, DependencyInjection, DependencyInjection.Abstractions and Logging.Abstractions to 10.0.14 in its solution `Directory.Packages.props`, and changes parent `Packages.props`'s DI.Abstractions pin to 10.0.14. Eight copied library projects' direct DI.Abstractions 11.0.0 references and the copied Config.Service.Tests DI 11.0.0 reference were changed to 10.0.14; the copy also contains a `Libraries\Directory.Packages.props` disabling central package management for those explicitly versioned library projects. These are experimental copy-wide changes, not a proposed minimal patch.

Using SDK 11.0.100, a fresh full-graph forced restore exited 0 without `NoWarn` (13 NU1701 warning lines, including Microsoft.Build and Microsoft.IO.Redist). The new test-project assets resolve on **both** net8 and net9: Hosting, DI, DI.Abstractions, Logging.Abstractions and System.Text.Json 10.0.14; Microsoft.NET.Test.Sdk, TestHost, ObjectModel and TranslationLayer 18.12.0; MSTest 4.5.3. No package at version 11.0.0 appears in either test-project graph. STJ and DI.Abstractions select their respective net8/net9 runtime assets; TranslationLayer selects net8 assets. The output STJ file version is 10.0.1426.52326 on both frameworks. This is the actual restored/built graph, with no DLL replacement. Builds with `--no-restore` succeeded: net8 25 warnings, net9 23 warnings, 0 errors each. Build warnings include net10 project-reference warnings that Microsoft.Build.Utilities.Core and Microsoft.NET.StringTools 18.12.2 do not support net10, in addition to NU1701; absence of the old DI.Abstractions 11 warning does not establish support for the complete graph.

On installed Microsoft.NETCore.App 8.0.33 and 9.0.22, VSTest focused runs passed **5/5 on each**: three `AppContextContractTests` plus `FindTestMethodCandidatesAsync_NUnitCandidateRunsParameterizedCases` and `FindTestMethodCandidatesAsync_XunitCandidateRunsParameterizedCases`. The latter create, restore and run parameterized fixture projects and exercise TranslationLayer discovery; optional debugger paths were not established by these results. Further runs passed **11/11 on each** for `DotNetTestExecutionServiceTests` and `VSTestRunResultTests`, and **16 passed, 4 skipped on each** for the complete `CSharpSyntaxDiagnosticServiceTests` class (including the two integration tests again; skips concern case-sensitive paths on Windows). These sets overlap and are not a full-suite result. TRX and command output are retained as `results-final-verified\*.trx`, `restore-final-verified.log`, `build-final-verified-net*.log`, `targeted-final-verified-net*.log`, `broader-final-verified-net*.log` and `syntax-final-verified-net*.log` inside the copy. The earlier 5/5 runs per target used DI.Abstractions 11 and are not evidence for the final graph.

Reproduction from the copied `Avalonia_Apps\AA98_AvlnCodeStudio` directory, with `$base` set to the copied experiment root and `TEMP`/`TMP` set to its `fixture-final-verified` directory (containing `<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>` so generated fixture projects can use explicit package versions):

```powershell
$project = 'AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj'
$root = Join-Path $base 'out-final-verified'
$inject = Join-Path (Get-Location) 'tools\build\IsolatedArtifacts.props'
dotnet restore $project "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$inject" --force --verbosity minimal
foreach ($tfm in 'net8.0','net9.0') {
  dotnet build $project --no-restore -f $tfm "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$inject" --verbosity quiet
  dotnet test $project --no-build --no-restore -f $tfm "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$inject" --filter 'FullyQualifiedName~AppContextContractTests|FullyQualifiedName~FindTestMethodCandidatesAsync_NUnitCandidateRunsParameterizedCases|FullyQualifiedName~FindTestMethodCandidatesAsync_XunitCandidateRunsParameterizedCases'
  dotnet test $project --no-build --no-restore -f $tfm "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$inject" --filter 'FullyQualifiedName~DotNetTestExecutionServiceTests|FullyQualifiedName~VSTestRunResultTests' --blame-hang-timeout 4m
  dotnet test $project --no-build --no-restore -f $tfm "-p:HostArtifactRoot=$root" "-p:CustomAfterDirectoryBuildProps=$inject" --filter 'FullyQualifiedName~CSharpSyntaxDiagnosticServiceTests' --blame-hang-timeout 4m
}
```

**Limitations/next step:** At the end of the Windows investigation, full suites, Linux, net10 behavior and SDK 10's runner had not been tested for this final variant; see the Linux follow-up below for subsequent results. No product fix, minimal compatible graph, or support for end-of-support net8/net9 runtimes is claimed. Review all affected direct and transitive constraints and warning-bearing dependencies; if adopting an aligned graph, validate it without suppression in the actual coordinated solution and run full suites on both platforms and supported deployment targets.

**Isolated aligned-graph Linux follow-up (2026-11-18):** WSL2 Ubuntu 26.04 x64, kernel 6.18.40.1, has SDKs 10.0.402, 10.0.403 and 10.0.404; SDK 10.0.404 was used. The only installed Microsoft.NETCore.App and Microsoft.AspNetCore.App runtimes are 10.0.13, 10.0.14 and 10.0.15. There is **no net8 or net9 runtime**, so Linux execution/acceptance of those targets is blocked; they were not run using a major-version roll-forward. No SDK, runtime or network package was installed.

The same experimental copy above was restored using only the existing Linux NuGet cache as a package source, with separate Linux package, CLI, HTTP-cache, fixture, intermediate and output directories under `artifacts\fleet-supported-graph-copy-84671c27\linux-check-20261118`. This did not use or overwrite the Windows `out-final-verified` assets, modify product manifests, or suppress warnings. Full-graph forced restore succeeded (13 NU1701 warning lines). The Linux test assets resolve Hosting, DI, DI.Abstractions, Logging.Abstractions and STJ 10.0.14 on both net8 and net9, Test SDK/TestHost/ObjectModel/TranslationLayer 18.12.0 and MSTest 4.5.3. On net10 the named Extensions and test packages have the same versions; STJ is not a package in that target's assets. `--no-restore` builds succeeded for net8 (25 warnings), net9 (23), and net10 (35), each with zero errors. Warnings include NU1701 and the Microsoft.Build.Utilities.Core and Microsoft.NET.StringTools 18.12.2 net10 support warnings. Building older targets does not establish that they run on Linux.

As a separate **net10-only experiment**, VSTest passed 5/5 focused tests (three AppContext contracts and both NUnit/xUnit parameterized fixture discovery/execution tests), 11/11 DotNetTestExecutionService/VSTestRunResult tests, and 16 passed/4 skipped in CSharpSyntaxDiagnosticServiceTests. The syntax set overlaps the focused set. On the case-insensitive mounted checkout, three case-sensitive path tests skipped; the Windows-specific case-alias test also skipped. These are not full-suite, debugger-path, net8/net9 or product-support results. Logs and TRX files are retained in the Linux directory (`restore.log`, `build-net*.log`, `test-*-net10.log`, `results\*.trx`).

Commands from the original workspace root under WSL (fixture-generated restores also use the existing cache via fixture-only `NuGet.Config`; `TMPDIR` remains in the isolated Linux directory):

```bash
base="$PWD/artifacts/fleet-supported-graph-copy-84671c27"
run="$base/linux-check-20261118"
mkdir -p "$run/fixture" "$run/packages" "$run/cli" "$run/http-cache" "$run/results"
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_CLI_HOME="$run/cli" NUGET_PACKAGES="$run/packages" NUGET_HTTP_CACHE_PATH="$run/http-cache" TMPDIR="$run/fixture"
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
printf '%s\n' '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>' > "$TMPDIR/Directory.Packages.props"
printf '<configuration><packageSources><clear/><add key="cached" value="%s/.nuget/packages" /></packageSources></configuration>\n' "$HOME" > "$TMPDIR/NuGet.Config"
cd "$base/Avalonia_Apps/AA98_AvlnCodeStudio"
project=AA98_AvlnCodeStudio.Tests/AA98_AvlnCodeStudio.Tests.csproj
common=("-p:HostArtifactRoot=$run/out" "-p:CustomAfterDirectoryBuildProps=$PWD/tools/build/IsolatedArtifacts.props" "-p:RestoreFallbackFolders=")
dotnet restore "$project" "${common[@]}" --source "$HOME/.nuget/packages" --force --verbosity minimal
for tfm in net8.0 net9.0 net10.0; do dotnet build "$project" "${common[@]}" --no-restore -f "$tfm" --verbosity quiet; done
focused='FullyQualifiedName~AppContextContractTests|FullyQualifiedName~FindTestMethodCandidatesAsync_NUnitCandidateRunsParameterizedCases|FullyQualifiedName~FindTestMethodCandidatesAsync_XunitCandidateRunsParameterizedCases'
broader='FullyQualifiedName~DotNetTestExecutionServiceTests|FullyQualifiedName~VSTestRunResultTests'
syntax='FullyQualifiedName~CSharpSyntaxDiagnosticServiceTests'
for group in focused broader syntax; do
  filter="${!group}"
  dotnet test "$project" "${common[@]}" --no-build --no-restore -f net10.0 --filter "$filter" --blame-hang-timeout 4m --logger "trx;LogFileName=$group-net10.trx" --results-directory "$run/results" --verbosity minimal
done
```

**Next step:** In an appropriately provisioned Linux environment with actual net8 and net9 runtimes, repeat clean isolated restore/build and focused tests on each runtime, including adapter discovery, then run complete suites and case-sensitive filesystem checks. Investigate existing warnings and dependency compatibility before any adoption. No installation was attempted in this WSL environment, and neither the net10 experiment nor the Windows results constitute Linux net8/net9 acceptance.

**Linux missing-runtime and installer follow-up (2026-11-18):** Actual VSTest invocations against the isolated previously built outputs, using the existing SDK 10.0.404 host and without major roll-forward, each exited 1 before running any test. The net8 testhost requested `Microsoft.NETCore.App` 8.0.0; the net9 testhost requested 9.0.0. Both reported `/home/mir/.dotnet/` as their .NET location and only 10.0.13, 10.0.14 and 10.0.15 as available. Exact commands and environment are retained in `linux-check-20261118/missing-runtime-check.sh`; full output is in `missing-runtime-net8.0.log` and `missing-runtime-net9.0.log`.

The official installer was downloaded from `https://dot.net/v1/dotnet-install.sh` into that same isolated Linux artifact directory (SHA-256 `082f7685e156738a1b2e2ed8381a621870d4ce8e8c59278034556f05c186eb2e`). Official `--dry-run` calls succeeded and resolved Microsoft `builds.dotnet.microsoft.com` Linux x64 runtime payloads 8.0.34 and 9.0.23; see `install-dry-run-8.0.log` and `install-dry-run-9.0.log`. A real install was **not run**: the downloaded installer invokes `mktemp` for archive extraction and copy checks, which is not permitted in this environment, even with an isolated `TMPDIR`. The dry runs prove resolution only, not download, extraction, host discovery, or test success. No runtime was installed and the real home installation and Windows assets were not changed.

```bash
bash artifacts/fleet-supported-graph-copy-84671c27/linux-check-20261118/missing-runtime-check.sh
run="$PWD/artifacts/fleet-supported-graph-copy-84671c27/linux-check-20261118"
curl --fail --location --silent --show-error https://dot.net/v1/dotnet-install.sh --output "$run/dotnet-install.sh"
export TMPDIR="$run/fixture"
for c in 8.0 9.0; do
  bash "$run/dotnet-install.sh" --runtime dotnet --channel "$c" --architecture x64 --install-dir "$run/dotnet-isolated" --no-path --dry-run
done
```

**Remaining blocker:** Run the official installer only in an environment permitting its temporary-directory operations, confined to a dedicated artifact directory. An isolated host must also have access to the existing SDK and its net10 runtime without writing into the existing installation; verify `dotnet --info`, `--list-sdks`, `--list-runtimes`, and actual testhost location/runtime selection before running the focused net8/net9 sets including TranslationLayer, then the full suites. The existing net10 results do not substitute for those runs. Net8/net9 are end-of-support compatibility targets, not a support claim.

**Roslyn downgrade follow-up:** A subsequent isolated Linux restore reported `NU1605`: the external `Workbench.Builder.Core` project now requires `Microsoft.CodeAnalysis.CSharp` 5.12.0, while the Workbench directly references central version 5.9.0. The AXAML resource tests passed only after retrying with `NoWarn=NU1605`; this is not a clean restore or proof of compatibility. The external project change was not reverted, and the package graph needs deliberate alignment and validation.

**Roslyn alignment:** The four central C# and Workspaces package pins are now 5.12.0, matching the net10-only builder's direct CSharp reference. Isolated Windows and Ubuntu 26.04 full-graph restores succeeded without suppressing NU1605. The UI assets resolve Common, CSharp, CSharp.Features, Features, CSharp.Workspaces, Workspaces.Common, Workspaces.MSBuild and Scripting.Common consistently to 5.12.0 for net10 and to 4.14.0 for net8/net9, whose project-specific overrides are unchanged. Windows SDK 11.0.100 and WSL SDK 10.0.404 compiled all three frameworks; net10 language diagnostics, workspace loader, workflow context and workflow view-model tests passed 74, skipped 4 on each platform. Linux test fixtures were initially placed inside the checkout and inherited its central package policy, causing NU1008 in fixture projects with explicit package versions. Retrying with a temporary fixture-only `Directory.Packages.props` setting `ManagePackageVersionsCentrally` to false passed; the fixture directory was then removed. The Linux case-sensitive fixtures were skipped on the case-insensitive mounted checkout; separate ext4-focused diagnostics passed 2/2. Existing NU1701 and unsupported Microsoft.Build/StringTools net10 warnings remain. These checks do not resolve the previously documented net8/net9 testhost failures or establish support for those runtimes.

Verification commands (fresh platform-specific `HostArtifactRoot`, no warning suppression):

```powershell
$root = Join-Path (Get-Location) 'artifacts\roslyn-align-20261116-win-net10'
$project = '.\AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj'
& .\tools\build\dotnet-isolated.ps1 restore $project "-p:HostArtifactRoot=$root" --force --verbosity quiet '-clp:ErrorsOnly'
foreach ($framework in @('net10.0','net8.0','net9.0')) { & .\tools\build\dotnet-isolated.ps1 build $project "-p:HostArtifactRoot=$root" -f $framework --no-restore --verbosity quiet '-clp:ErrorsOnly' }
& .\tools\build\dotnet-isolated.ps1 test $project "-p:HostArtifactRoot=$root" -f net10.0 --no-build --no-restore --filter 'FullyQualifiedName~CSharpSyntaxDiagnosticServiceTests|FullyQualifiedName~CSharpWorkspaceLoaderTests|FullyQualifiedName~ProjectWorkflowContextTests|FullyQualifiedName~ProjectWorkflowViewModelTests' --verbosity quiet
```

```bash
export PATH="$HOME/.dotnet:$PATH"
root="$PWD/artifacts/roslyn-align-20261116-linux-full"
project=AA98_AvlnCodeStudio.Tests/AA98_AvlnCodeStudio.Tests.csproj
bash tools/build/dotnet-isolated.sh restore "$project" "-p:HostArtifactRoot=$root" -p:RestoreFallbackFolders= --force --verbosity quiet -clp:ErrorsOnly
for framework in net10.0 net8.0 net9.0; do bash tools/build/dotnet-isolated.sh build "$project" "-p:HostArtifactRoot=$root" -f "$framework" --no-restore --verbosity quiet -clp:ErrorsOnly; done
fixture="$PWD/artifacts/roslyn-align-20261116-linux-test-tmp"
mkdir -p "$fixture"
printf '%s\n' '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>' > "$fixture/Directory.Packages.props"
for name in CSharpSyntaxDiagnosticServiceTests CSharpWorkspaceLoaderTests ProjectWorkflowContextTests ProjectWorkflowViewModelTests; do TMPDIR="$fixture" bash tools/build/dotnet-isolated.sh test "$project" "-p:HostArtifactRoot=$root" -f net10.0 --no-build --no-restore --filter "FullyQualifiedName~$name" --logger console --verbosity minimal; done
rm -rf -- "$fixture"
```

The initial framework-filtered restore was insufficient for `Avln_CommonDialogs.Avalonia`'s net8 target; the verified restore above evaluates the full multi-target graph.

### Credential library still advertises end-of-support target frameworks

**Location:** `AA98_AvlnCodeStudio.Config.Secrets/AA98_AvlnCodeStudio.Config.Secrets.csproj:4-18`

The credential project conditionally targets .NET 8, 9 and 10. Microsoft ended support for .NET 8 and .NET 9 on November 10, 2026; retaining those target frameworks can be useful for compatibility testing, but it does not make deployment on those runtimes supported or serviced. The Linux backend's direct dependency, `Ace4896.DBus.Services.Secrets` 1.6.0, is MIT-licensed; the inspected restore resolves `Tmds.DBus.Protocol` 0.92.0, which includes the fix for GHSA-xrw6-gwf8-vvr9. No published advisory for the direct package was listed in the checked GitHub NuGet advisory query; this was not a complete transitive dependency audit.

### Encrypted credential vault revalidates its opened snapshot

`EncryptedFileCredentialProvider.GetStatusAsync` now checks that an unlocked
vault still matches its loaded file snapshot. Deletion clears the in-memory
derived key and reports unavailable; an external modification clears the key
and reports locked. This avoids continuing to advertise the session as usable
after out-of-process changes. The full Config.Secrets Windows net10 test
project passed **17 tests**, with **4 opt-in platform/keyring tests skipped**.
The TRX and test-environment caveats are documented in
`tools\ReleaseAcceptance\secrets-vault-lifecycle-20261202`. The initial
reparse-path failure came from using the `C:\Projekte` junction, which the
provider is designed to reject; the successful no-build rerun used a physical
`D:\Projekte` temp path. A separate physical-root rebuild encountered
duplicate generated assembly attributes while unrelated literal `$root`
directories were present; no such directories were modified. No warnings
were suppressed; the initial successful build emitted no warnings.

### Windows Credential Manager real round-trip smoke (2026-12-02)

The existing opt-in `WindowsCredentialProvider` smoke passed **1/1** on
Windows/net10 with no warnings. Inspection confirmed that the test generates a
unique temporary credential ID and only writes, reads, and deletes that one
entry; the successful `finally` deletion was verified. No other user
credentials were enumerated or accessed, and captured logs contain no secret
value. The isolated physical artifact root was removed after the run. TRX:
`tools\ReleaseAcceptance\credential-manager-smoke-20261202c\CredentialManagerSmoke.trx`,
SHA-256
`097460C970E48BA3EA38A2473640E153D04CD311C572995CC02B19FF6F1693F1`.
Full invocation and preflight evidence are in the adjacent README and logs.
This validates only the Windows provider round-trip; broader Secrets
accessibility and transitive advisory gates remain open.

**Recommendation:** Decide whether to remove net8/net9 from the supported target matrix or retain them strictly for compatibility builds while requiring a supported runtime (currently .NET 10) for deployment. Keep dependency/advisory checks scoped and repeat them when updating the package.

## Low priority

### Main window minimum size is inflexible

**Location:** `AA98_AvlnCodeStudio.UI/Views/MainWindow.axaml:15-18`

The main window sets a fixed minimum of 900 x 600 logical pixels. Compact screens, high scaling factors, or a constrained WSLg display can make it impossible to fit the full window.

**Recommendation:** Reduce the minimum size, make workspace panes collapse/scroll at smaller sizes, and verify at small logical resolutions and high DPI on both platforms.

**Status after follow-up:** The minimum is now 720 x 500 logical pixels and the toolbar scrolls horizontally when needed. The existing View menu can collapse the workspace sidebar to make editor space; this is a manual choice. Programmatic desktop smokes on Windows and WSLg/net10 exercised the compact layout, pane visibility, editor, diagnostics and restoration at full size. Physical high-DPI, keyboard and screen-reader acceptance remains open.

### Avalonia MVVM template pins an older package version

**Location:** `AA98_AvlnCodeStudio.Model/ProjectTemplates/avalonia-mvvm.json:5-6`, `Packages.props:10-18`

The generated Avalonia project template pins core packages to Avalonia 12.1.4, while central solution package versions are 12.1.5. Newly generated apps can therefore start behind the version used by the tool itself.

**Recommendation:** Keep template package versions synchronized with the supported central version or generate a central package management file so the versions have one source of truth. Add a template validation smoke that restores/builds its output.

**Status after follow-up:** The MVVM template now uses Avalonia 12.1.6, matching the central package version. A regression checks alignment, and the generated projects for net8/net9/net10 were built with separated MVVM sources and external build artifacts. The initial focused test run reported an unspecified failure with quiet output; the repeated focused run passed.

## Verification record

- Environment: Windows 10, .NET SDK 10.0.403 / runtime 10.0.14.
- `dotnet test .\AA98_AvlnCodeStudio.slnx --framework net10.0`: the first run had one failing secrets-vault contract test. Rerunning the secrets test project passed 15 tests with 4 skipped; the other test assemblies passed (Workbench 711 passed, 1 skipped; editor 17 passed; AI 12 passed; terminal 10 passed). The filtered vault test passed separately. The original failure was therefore transient/not reproduced, but should be monitored in CI.
- `tools/WorkbenchArchitectureSmoke`, `tools/WorkbenchMvvmSmoke`, and `tools/ProjectSettingsReviewSmoke` all completed successfully on Windows. They perform programmatic UI actions and do not replace physical keyboard or screen-reader acceptance.
- The Workbench launched successfully. Screenshot: `C:\Users\Mir\AppData\Local\Temp\mammouth\workbench-smoke.png`.
- WSL was present, but Ubuntu 22.04 had no .NET SDK and no GUI display variables in this session, so Linux-native build/smoke execution was blocked. `tools/ReleaseAcceptance/README.md:93-103` records prior Linux .NET 10 and WSLg smoke passes; those are historical records, not a fresh run in this review.
- No lint or typecheck command was found in the inspected project guidance. Build warnings included legacy package compatibility, platform API, nullable, obsolete API, and analyzer warnings. No lint-specific gate could be run.

### Legacy net8/net9 testhost graph recheck after Roslyn 5.12 alignment (Windows)

**Conditions and result:** On Windows 10 x64, SDKs 11.0.100 and 10.0.403 were separately selected from the installed SDKs; Microsoft.NETCore.App 8.0.33 and 9.0.22 were installed. Each SDK used its own new `HostArtifactRoot`, a full forced restore with no `NU1605` suppression, and successful net8/net9 builds (288/286 warnings respectively). Using the restored outputs unchanged, SDK 11's VSTest aborted *both* full runs before executing tests: protocol negotiation raised `MissingMethodException` for `JsonObjectInfoValues<T>.set_ObjectCreator`. SDK 10's VSTest aborted *both* full runs after a 30-second protocol-negotiation timeout; this timeout is not proof of its underlying cause. Thus the previously reported 711 passed/5 skipped on net8/net9 was not reproduced in these current-asset VSTest runs; it is not evidence that 711 tests were executed or passed here.

Both `AA98_AvlnCodeStudio.Tests` `project.assets.json` files resolve the same net8/net9 host graph: `Microsoft.NET.Test.Sdk`, `Microsoft.TestPlatform.TestHost`, `ObjectModel`, and `TranslationLayer` 18.12.0, `MSTest`/adapter 4.5.3, `Microsoft.Testing.Platform` 2.5.3, Roslyn CSharp 4.14.0, and `System.Text.Json` 11.0.0 (netstandard2.0 runtime asset). Test output `testhost.dll` and CommunicationUtilities are file version 18.1200.26.56015; STJ file version is 11.0.26.53018. `Microsoft.Extensions.Hosting` 11.0.0 is referenced by the MCP and Axaml designer hosts; its Configuration.Json/Logging.Console/Logging.EventSource dependencies require STJ 11.0.0. Directly pinning an older STJ alone would therefore not be a clean graph. Runtimeconfig requests Microsoft.NETCore.App 8.0.0/9.0.0; the installed servicing runtimes above supply the respective major versions. TestPlatform package build-transitive warnings explicitly say the 11.0 dependencies do not support net8/net9. The runner SDK and the restored testhost package are distinct: SDK 10 selecting its own VSTest does not downgrade the testhost dependency graph.

A separate clean SDK 11 graph/build with `EnableMSTestRunner=true`, without DLL substitution, allowed an MSTest/Microsoft Testing Platform process to run a small test selection: `AppContextContractTests` passed 3/3 on each of net8 and net9. This bypasses the outer VSTest protocol, but is **not** a complete fix: an unfiltered net8 MTP run was intentionally stopped after prolonged execution; before stopping it, the NUnit and xUnit adapter-discovery integration tests failed with the same `MissingMethodException` in the in-process VSTest TranslationLayer. The run also reported a catalog assertion and two file-in-use cleanup failures; these are observations, not diagnosed regressions. A broader filtered net8 run timed out at 90 seconds and was stopped, and a full net9 MTP run was not completed. No complete 711/5 result or supported runtime combination has been demonstrated. net8/net9 remain compatibility build targets, not validated/supported deployments by this investigation; no target policy was changed.

**Next step:** Coordinate a compatible set of Hosting/Extensions, STJ and TestPlatform/TranslationLayer dependencies for both older target frameworks, with explicit transitive constraints and a clean restore (do not suppress NU1605), then run the *complete* test suite including adapter discovery on both frameworks and platforms. MTP may be explored as an outer-runner workaround but does not cure the application's own TranslationLayer incompatibility. No minimal package-only solution is established by these observations, and no shared manifest was changed.

**Focused MTP recheck (2026-12-05):** Using the current graph and
`EnableMSTestRunner=true`, the Button/automation-name selection passed 45/45
on net8 and 45/45 on net9. The corresponding SDK 11 VSTest attempts still
failed before test execution with the same `System.Text.Json`
`MissingMethodException`; an SDK 10.0.403 net8 attempt still timed out during
protocol negotiation. This bounded MTP result confirms only the filtered
selection and does not resolve full MTP adapter discovery or the legacy
TestPlatform graph. Evidence:
`tools\ReleaseAcceptance\button-automation-name-20261204\README.md`.
Cleanup of the dedicated MTP test root was partial: 72
`VBCSCompiler\AnalyzerPathResolver` cache files remain after removal was
denied; no process command line referenced the root and no process was
terminated.

The shared package baseline still resolves `Microsoft.NET.Test.Sdk` 18.12.0,
MSTest 4.5.3, and Microsoft.Extensions.Hosting 11.0.0; the Avalonia_Apps
package baseline is imported from outside this repository. No newer Test SDK
patch was available in the checked package listing. This confirms that an
arbitrary single-package downgrade is not an evidence-backed fix; no package
or target-framework policy change was made.

**RAD HeadingLevel increment (2026-12-06):** The real `AutomationPage.axaml`
sample identifies `AutomationProperties.HeadingLevel` as a relevant
accessibility metadata case. `TextBlock` now supports `None` and `Level1`
through `Level9` as an enum editor; bindings, resources, qualified attributes,
and property elements remain read-only. The inert preview omits the property.
A focused test was added for literal editing, validation, undo/redo, bindings,
qualified sources, and property elements. The Windows/net10 run passed 1/1;
the test project's existing NU1701 and net8/net9 target-support warnings
remain visible. The isolated test root was removed and its absence verified.
An isolated WSL Ubuntu 26.04/net10 rerun with SDK 10.0.404 then passed the
same focused test 1/1 and removed its native `/tmp` root. Existing NU1701 and
net8/net9 target-support warnings remained visible. This is no physical
accessibility, full-suite, or older-TFM acceptance.
No Linux, physical screen-reader, or accessibility-layout acceptance was performed.

**Linux/net10 suite follow-up (2026-12-06):** The complete Linux/net10 run
ended with 1238 passed, 1 failed, and 19 skipped in the main test assembly,
with 98 additional passed tests across the six smaller assemblies. The sole
failure was `MainWindowViewModel_RejectsChangedBindingRequestDuringWorkspacePlanning`
`Assert.IsFalse(apply.IsCompleted)`. An isolated Linux/net10 rerun of exactly
that test passed 1/1. No product code was changed; the suite-only timing
finding remains open pending a repeated full-suite pass.

**Linux/net10 suite rerun (2026-12-06):** A repeated SDK 10.0.404 run passed
**1,337 tests, failed 0, skipped 24** across seven assemblies. The main
assembly passed 1239 with 19 skips; the six smaller assemblies passed 98 with
5 skips. The previously observed binding-planning test passed in the rerun.
The `/tmp` root was removed after the run. Existing NU1701 and net8/net9
target-support warnings remain; this is not a physical accessibility,
older-TFM, or release gate.

**Windows post-AutomationView full-suite (2026-12-06):** A fresh isolated
SDK 11.0.100 net10 solution run after the AccessibilityView/ControlTypeOverride
increment passed **1,346 tests, failed 0, skipped 16** across seven assemblies.
Console SHA-256:
`ab96c4da09a49f00931918ccdfa34d0e4e86545414641f8301f399cd86b64848`;
TRX SHA-256:
`b51a7c4c5d03cc8e1e78af846c380af56bec5830eb9bd60fd9f24a2cef20b4ef`.
Four NU1701 lines and two net8/net9 target-support warnings remained visible;
no warning suppression was used. Cleanup left 47 VBCSCompiler cache entries
under the dedicated root due denied removal; no process was terminated.

**Automation AccessibilityView/ControlTypeOverride (2026-12-06):** Based on
the real integration-test AXAML, `Border.AutomationProperties.AccessibilityView`
and `AutomationProperties.ControlTypeOverride` for Border/TextBlock are now
bounded enum literals. Supported values are the Avalonia accessibility view
allowlist and control-type allowlist; bindings, resources, qualified attributes,
and property elements remain read-only, and the properties are omitted from
inert preview values. The Windows/net10 and WSL Ubuntu 26.04/net10 focused
tests passed 1/1; Windows whitespace formatting passed. No physical
screen-reader or accessibility-layout acceptance was performed.

**AutomationId increment (2026-12-06):** The real integration-test AXAML
case `TextBlockWithNameAndAutomationId` is now editable as a bounded literal
`AutomationProperties.AutomationId` on TextBlock. IDs are limited to 256
characters without control characters; bindings, resources, markup expressions,
qualified attributes, and property elements remain read-only and the inert
preview omits the value. Windows/net10 and WSL Ubuntu 26.04/net10 focused
tests passed 1/1; Windows whitespace formatting passed. Existing dependency
and target-support warnings remained visible. No physical accessibility
acceptance was performed.

**LabeledBy increment (2026-12-06):** The real integration-test
`TextBox.AutomationProperties.LabeledBy="{Binding #TextBlockAsLabel}"` case
is now explicitly read-only. The designer does not resolve element names or
execute the reference binding, and the property is omitted from the inert
preview. Windows/net10 and WSL Ubuntu 26.04/net10 focused tests passed 1/1;
Windows whitespace formatting passed. Existing dependency and target-support
warnings remained visible. No physical accessibility acceptance was performed.

**Accessibility sample survey (2026-12-06):** The integration-test Automation,
Gesture and Pointer pages plus the credential dialog/provider views were
checked for static `AutomationProperties.*` uses. AutomationId, LabeledBy,
HeadingLevel, LiveSetting, Name, HelpText, AccessibilityView and
ControlTypeOverride are covered or intentionally read-only/inert. Remaining
Name uses in the MainWindow are ViewModel-bound and remain protected.
No additional concrete static Accessibility capability was identified.

**Test Explorer focused verification (2026-12-06):** Windows/net10
`DotNetTestExecutionServiceTests` plus `VSTestRunResultTests` passed 61 tests
with 1 platform/case-variant skip and 0 failures. Existing NU1701 and
net8/net9 target-support warnings remained visible. Cleanup left 14
denied/locked entries under the dedicated root; no process was terminated.

**Linux Test Explorer focused verification (2026-12-06):** WSL Ubuntu
26.04/net10 passed `DotNetTestExecutionServiceTests` 13/13 and
`VSTestRunResultTests` 48/49 with 1 platform/case-variant skip and 0 failures.
Both native `/tmp` roots were removed. Existing NU1701 and net8/net9
target-support warnings remained visible.

**Windows/net10 full-suite follow-up (2026-12-06):** An isolated
SDK 11.0.100 solution run after the HeadingLevel increment passed
**1,345 tests, failed 0, skipped 16** across seven test assemblies.
Console SHA-256:
`b5dff0d78ef1c4e10c6bc50c298587f695ba85abac4f85717948cae2aab19467`;
TRX SHA-256:
`11df57e417d58b548dda88f807218b3bc4f98bc0ed2559afc6bd8fae8a5aff73`.
The run retained 4 NU1701 lines and 2 net8/net9 target-support warnings;
warnings were not suppressed. This is a complete net10 solution-test
snapshot, not a Linux, net8/net9, physical accessibility, or release gate.
Cleanup removed the suite's own result/log/artifact files but left 47
`VBCSCompiler` cache entries under the dedicated root because removal was
denied. No process command line referencing the root was allowed to establish
ownership of the cache as its own process tree; no process was terminated.

**Upstream testhost correlation check (2026-12-02):** The official open
`dotnet/sdk` issue
[#56850](https://github.com/dotnet/sdk/issues/56850) reports the same
VSTest testhost connection-negotiation failure on SDK 11.0.100 RTM and several
servicing SDK builds, including a 10.0.404 servicing build; its report says
the reproducer did not fail on the listed later servicing builds
`8.0.134-servicing.26529.4`, `8.0.428-servicing.26528.2`,
`9.0.124-servicing.26529.6`, and `9.0.321-servicing.26528.10`. This is useful
upstream evidence for the SDK 10 negotiation timeout, but it does not establish
that it caused this repository's separate SDK 11
`System.Text.Json` `MissingMethodException`, nor that the listed servicing
builds fix this project's resolved TestPlatform/TranslationLayer graph. The
current Windows installation has SDKs 10.0.403 and 11.0.100 and runtimes
8.0.33/9.0.22; no environment or package changes were made. Retest the
project's isolated net8/net9 host runs on an available later servicing SDK
before attempting product dependency changes.

Reproduction from the repository root (the wrapper injects its isolation props; last `HostArtifactRoot` wins):

```powershell
$base = (Get-Location).Path
$project = Join-Path $base 'AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj'
$script = Join-Path $base 'tools\build\dotnet-isolated.ps1'
$env:VSTEST_CONNECTION_TIMEOUT = '30'
foreach ($sdk in @('11','10')) {
  $root = Join-Path $base "artifacts\fleet-testhost-graph-sdk$sdk-84671c27"
  New-Item -ItemType Directory -Force $root | Out-Null
  if ($sdk -eq '10') { Set-Content (Join-Path $root 'global.json') '{"sdk":{"version":"10.0.403","rollForward":"disable"}}' }
  Push-Location $(if ($sdk -eq '10') { $root } else { $base })
  dotnet --version
  & $script restore $project "-p:HostArtifactRoot=$root" --force --verbosity quiet '-clp:ErrorsOnly'
  foreach ($f in @('net8.0','net9.0')) { & $script build $project "-p:HostArtifactRoot=$root" -f $f --no-restore --verbosity quiet '-clp:ErrorsOnly' }
  foreach ($f in @('net8.0','net9.0')) { & $script test $project "-p:HostArtifactRoot=$root" -f $f --no-build --no-restore --verbosity minimal }
  Pop-Location
}
```

```powershell
$root = Join-Path $base 'artifacts\fleet-testhost-graph-mtp-sdk11-84671c27'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
& $script restore $project "-p:HostArtifactRoot=$root" '-p:EnableMSTestRunner=true' --force --verbosity quiet '-clp:ErrorsOnly'
foreach ($f in @('net8.0','net9.0')) {
  & $script build $project "-p:HostArtifactRoot=$root" '-p:EnableMSTestRunner=true' -f $f --no-restore --verbosity quiet '-clp:ErrorsOnly'
  & dotnet (Join-Path $root "bin\AA98_AvlnCodeStudio.Tests\Debug\$f\AA98_AvlnCodeStudio.Tests.dll") --filter 'FullyQualifiedName~AppContextContractTests' --progress off --timeout 45s --results-directory (Join-Path $root "results-$f")
}
# The partial unfiltered net8 run used: dotnet <net8 test DLL> --no-progress
```

### Standalone builder runtime metadata (2026-11-21)

`AA98.Builder.Host build` delegates to the Workbench-backed compiler, not a full SDK build by default. The shared `ICodeStudioBuilderService` contract explicitly does not guarantee launch-ready metadata. The Workbench debug workflow separately runs an SDK build before launch.

An owned Windows/net10 fixture reproduced the problem with SDK 11.0.100: build a console app, add a project reference to a library whose method is actually called, build that library and restore the app, then invoke the standalone host. It returned `succeeded=True`, exit 0 and zero diagnostics; the library DLL was present but the existing app `.deps.json` still lacked it. Running the app failed with `FileNotFoundException`. An SDK `dotnet build --no-restore` then put `Library.dll` in the dependency manifest and the app printed `dependency-loaded`, exit 0. Fixture projects and all their outputs were isolated under the unique `artifacts\fleet-builder-runtime-1121-cb9db67a7ccf499e918d2c823202c343` root.

The external `Workbench.Builder.Core` implementation only invokes its SDK build when the `.deps.json` or `.runtimeconfig.json` is missing, so existing metadata can be stale; it also emits through Roslyn. Replacing that compilation path with an unconditional SDK build here would change the existing compilation contract, diagnostics, targets and side effects. No external source was changed. Automatically refreshing metadata in the shared builder would require a separate contract and implementation decision covering configuration, framework, RID, failure and cancellation behavior.

The runtime-builder regression now runs the real standalone host after adding a non-constant project dependency on net10, then verifies that the SDK runtime build refreshes the manifest and the executable runs; the host help has a focused test. On Windows the isolated wrapper ran the host, runtime-builder and adapter tests: the initial test project run passed 8/8 before the final help test was added. A subsequent full test-project build failed in an unrelated modified `AxamlDesignerViewModelTests.cs` at `IPropertyItem.IsReadOnly` (CS1061); no foreign change was reverted. A separate owned test project linking the three actual test files and referencing the actual host project, with isolated transitive outputs, passed all 9/9 final tests. Its temporary project file was removed. Formatting was verified with `dotnet format whitespace --verify-no-changes` on changed C# files, launched through the isolated MSBuild wrapper with the same root and injected props. Existing NU1701 dependency warnings remain; Linux and other dependency-change forms were not verified.

The standalone host now offers an explicit `build <project.csproj> --refresh-runtime` option. After a successful compiler build it runs the existing runtime builder (`dotnet build --no-restore`) with the requested configuration and framework. A failed refresh returns an error instead of reporting build success; cancellation propagates. `runtimeRefresh=Succeeded` indicates that the SDK build succeeded, not that launch was verified. The reported artifact list is from the initial builder, not a fresh SDK artifact inventory. Restore dependencies beforehand; the SDK build executes project targets and can rewrite output. Without the option, a valid build command does not refresh; CLI validation was subsequently tightened as described below. This does not change the separate builder service's contract or implement RID selection.

The real host option was tested on Windows/net10 against a stale manifest after adding an actual project dependency; the resulting executable loaded the dependency. Together with host failure, cancellation, option and existing adapter tests, 16/16 tests passed in the full isolated test project. Changed C# files passed the targeted whitespace check. Linux and other dependency-change forms remain unverified.

### Standalone builder CLI and SDK failure follow-up (2026-11-21)

The old independent option scans disagreed: `build sample.csproj --configuration --framework --refresh-runtime` interpreted `--framework` as the configuration value, but also found `--refresh-runtime` as a flag and could execute an unintended SDK build. Conversely, `--configuration --refresh-runtime` swallowed the explicit flag as a value. The host now parses once and rejects missing or option-looking values, unknown or duplicate options, extra arguments, and an option in the project position with exit 2 before invoking either builder. Valid documented options remain case-insensitive, work in either order, and default builds still do not refresh. `--configuration=...`, duplicate options, and dash-prefixed values were previously silently mishandled/ignored and are now deliberately rejected; prefix a dash-leading project path with `.\` on Windows. The host help describes the separate-value syntax.

The regression tests use only generated, owned SDK projects under a unique isolated artifact root. With a successful stub initial compilation, an unrestored project produces the real SDK `NETSDK1004` error; after restore, a fixture target deliberately fails with `OWNED_RUNTIME_REFRESH_FAILURE`. Both return host exit 1, empty stdout, and a structured error containing the SDK detail. An actual standalone host run on that same restored target confirms default build exit 0 without refresh, versus refresh exit 1 with the target message and no structured success. An actual SDK process was canceled after an owned Windows target signaled startup; cancellation propagated (as a `TaskCanceledException`, an `OperationCanceledException` subtype), with no host success output. The first test run failed because the new test incorrectly required the exact base exception type; after correcting the assertion, all 16 focused tests passed. The existing real metadata/dependency-launch fixture also passed both cases.

Reproduction from the repository root, with SDK 11.0.100 on Windows and net10.0 runtime:

```powershell
$root = Join-Path (Get-Location) 'artifacts\fleet-builder-cli-1121-84671c27'
& .\tools\build\dotnet-isolated.ps1 test .\AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj "-p:HostArtifactRoot=$root" -f net10.0 --filter 'FullyQualifiedName~BuilderHostProgramTests|FullyQualifiedName~DotNetProjectRuntimeBuilderTests' --logger 'console;verbosity=normal'
$verify = Join-Path (Get-Location) 'tools\build\VerifyIsolation.targets'
& .\tools\build\dotnet-isolated.ps1 msbuild .\AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj "-p:HostArtifactRoot=$root" "-p:CustomAfterMicrosoftCommonTargets=$verify" "-p:CustomAfterMicrosoftCommonCrossTargetingTargets=$verify" -t:VerifyIsolation -graphBuild
$env:HostArtifactRoot = $root
$env:CustomAfterDirectoryBuildProps = Join-Path (Get-Location) 'tools\build\IsolatedArtifacts.props'
dotnet format whitespace .\AA98.Builder.Host\AA98.Builder.Host.csproj --no-restore --include Program.cs --verify-no-changes
dotnet format whitespace .\AA98_AvlnCodeStudio.Tests\AA98_AvlnCodeStudio.Tests.csproj --no-restore -f net10.0 --include Engineering\BuilderHostProgramTests.cs Engineering\DotNetProjectRuntimeBuilderTests.cs --verify-no-changes
```

The isolated wrapper's final `HostArtifactRoot` overrides its default. Both host and test transitive graphs passed `VerifyIsolation`; fixture restore/build outputs stayed inside their own generated directories under that root. Formatter checks passed. NU1701 and unsupported-TFM package warnings remain. Linux was not tested: the available WSL distribution has no `dotnet` on its path. Cancellation is tested at a controlled in-flight point, not at every completion race. The runtime builder truncates SDK error detail at 8192 characters and runs user-defined SDK targets; arbitrary target output is not a trusted status signal. Success means only that both requested operations completed, not that launch was verified; artifacts listed are still from the first builder. No external builder sources or shared settings were changed.

The manual `standalone-owned` fixture's files were removed, but Windows initially held its now-empty directory open; no unidentifiable shared process was terminated. A later retry removed the empty directory.

### Standalone builder Linux verification (2026-11-22)

The earlier Linux availability note above is superseded: WSL Ubuntu 26.04, SDK 10.0.404 and runtime 10.0.15 were available with `$HOME/.dotnet` on `PATH`. The physical workspace was `/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio`. A unique `HostArtifactRoot` under `artifacts/fleet-builder-linux-1122-84671c27` was used. Before building, `dotnet-isolated.sh msbuild ... -t:VerifyIsolation -graphBuild` checked the host and test graphs, using a temporary target importing `VerifyIsolation.targets` and mapping `ProjectReferenceTargets` so the target ran on every transitive node. Owned fixture graphs were checked similarly, including the added project reference. The wrapper injects `IsolatedArtifacts.props`; `-p:RestoreFallbackFolders=` was used. An initial incorrectly quoted WSL invocation ran a solution graph verification without the intended properties and failed without building; the correctly passed script then performed the checks above. The wrapper also creates its default Linux artifact directory before the final root argument overrides it; no shared directory was removed.

The focused command was:

```bash
export PATH="$HOME/.dotnet:$PATH"
cd /mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio
root="$PWD/artifacts/fleet-builder-linux-1122-84671c27"
bash tools/build/dotnet-isolated.sh test AA98_AvlnCodeStudio.Tests/AA98_AvlnCodeStudio.Tests.csproj \
  "-p:HostArtifactRoot=$root" -p:RestoreFallbackFolders= -f net10.0 \
  --filter 'FullyQualifiedName~BuilderHostProgramTests|FullyQualifiedName~DotNetProjectRuntimeBuilderTests|FullyQualifiedName~WorkbenchCodeStudioBuilderServiceTests' \
  --logger 'console;verbosity=normal'
```

Result: 18 passed, one skipped. The skipped real SDK cancellation test explicitly requires Windows `ping`; the passing mocked cancellation test does not establish Linux process cancellation. Existing package/TFM and compiler warnings were not suppressed. The real SDK tests covered missing assets, a deliberate SDK target failure and runtime metadata refresh.

Independently, owned net10 app and library fixtures were built and restored with the wrapper and their own isolated output root. After adding and calling the library, `dotnet AA98.Builder.Host.dll inspect <app> --framework net10.0` returned 0; `build <app> --configuration Debug --framework net10.0` returned 0 while the old `.deps.json` remained stale and the real app launch failed with `FileNotFoundException` (exit 134). Adding `--refresh-runtime` returned 0 and `runtimeRefresh=Succeeded`, updated the manifest, and the real app printed `dependency-loaded` (exit 0). An owned project with a deliberately failing `BeforeTargets="CoreCompile"` target returned 0 without refresh, but refresh returned 1 with `AA98_BUILDER_HOST_ERROR` and the target error, with no success output. Actual CLI invocations for missing value, duplicate refresh, unknown option, refresh on inspect and an option in project position each returned 2 without success output. Host child processes inherited fixture-local `HostArtifactRoot` and `CustomAfterDirectoryBuildProps`; fixture sources, outputs and the temporary graph target were removed afterward.

No Linux-specific product defect was reproduced and no product code or tests were changed. These checks do not prove Linux cancellation behavior, other dependency-change forms, or launch success for arbitrary projects.

### Referenced open-buffer snapshots and project refresh

The existing language-service suite now copies the real `LanguageReferenceOverlay` consumer and library fixtures to an owned directory. Both source files have unsaved editor buffers. The referenced draft declares an `int` or `string` member according to a library project constant: changing the project file leaves the cached `int` result until explicit library refresh, after which QuickInfo, definition location and consumer diagnostics reflect the `string` branch. A subsequent `bool` buffer edit is visible; omitting the overlays falls back to disk and reports the missing member. Both source files on disk remain unchanged. No product defect was reproduced in this scenario, so no product code was changed. This does not establish behavior for all project graphs or UI refresh triggers.

On Windows (SDK 11.0.100) and WSL Ubuntu 26.04 (SDK 10.0.404), three selected existing net10 tests, including the new regression and the prior refresh and referenced-buffer tests, passed 3/3 on each platform. The changed test file passed `dotnet format whitespace --verify-no-changes`. Runs used separate owned `HostArtifactRoot` directories and the existing isolation props; Windows graph isolation verification succeeded. The normal restore was blocked by the shared package configuration requesting unavailable `Avalonia.AvaloniaEdit` and `Markdown.Avalonia` 12.2.0. For these runs only, an owned project-scoped props override used cached 12.0.0 and 12.0.2 respectively, without changing shared manifests. An unrelated concurrently modified test file also blocked the Windows full test-project compilation, so the final runs compiled the existing language test file while excluding other test sources via an owned temporary target. These results are focused evidence, not a clean default-graph or full-suite result; existing package compatibility warnings remain.

### Referenced open-buffer definition and diagnostics

The existing `LanguageReferenceOverlay` fixture contains a net10 consumer project with a `ProjectReference` to a separate net10 library. A new test copies both projects and sources to an owned directory, restores the consumer, and passes unsaved consumer and library texts to the language service without saving either source. With the disk library, the draft member has no definition and produces CS1061. An `int` member in the library buffer resolves to library line 4 without CS1061 or CS0029; changing only that buffer to a `string` member moves the definition to line 6 and produces CS0029 in the consumer. Removing the library overlay restores the disk-based CS1061 and no definition. Both source files are checked unchanged. No product change was needed.

The focused test passed 1/1 against the complete test project on Windows/net10 (SDK 11.0.100) and isolated WSL Ubuntu/net10 (SDK 10.0.404). Both used the normal project graph without test-source exclusions or invocation-specific package overrides; the shared central package configuration in effect already specifies Avalonia.AvaloniaEdit 12.0.0 and Markdown.Avalonia 12.0.2. Existing NU1701 and compiler warnings remain. Windows graph isolation verification and the targeted test-file whitespace check passed. This is a focused service-level test, not a full-suite or UI-trigger test; it does not cover every project graph.

### Full net10 solution test attempt (2026-11-27)

The unfiltered `AA98_AvlnCodeStudio.slnx` test invocation used the checked-in host wrappers, fresh separate `HostArtifactRoot` directories, normal implicit restore, `--framework net10.0`, and `--disable-build-servers`; Linux additionally used `-p:RestoreFallbackFolders=`. No roll-forward, test filter, restore suppression, package override or source edit was applied. The solution declares 55 projects including seven named test projects; this is not a claim about test projects outside the solution. Both runs timed out after 20 minutes, so neither is a complete suite result. Windows used SDK 11.0.100 on Windows 10.0.19045, 05:46:04–06:06:06 +01:00, timeout exit 124 (runner-generated). Ubuntu 26.04.1 LTS/WSL 2 used `/home/mir/.dotnet/dotnet` 10.0.404, 05:46:28–06:06:29 +01:00, GNU timeout exit 124. `/mnt/c/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio` resolves to the same workspace under `/mnt/d`. A preceding Linux launcher failed with exit 2 due to shell quoting before any test began; the corrected run is the one reported here. Timeout terminated only the respective run's process tree/group; no matching run processes were found afterward.

Windows completed six project summaries: Profiling 9/0/0, Config.Secrets 16/0/4, Base.AI 12/0/0, Editor 17/0/0, Terminal 15/0/0, Decompilation 4/17/0 (passed/failed/skipped), totaling 73/17/4 for completed projects. The seventh, `AA98_AvlnCodeStudio.Tests`, started but did not complete and reported at least two additional failures; its passed and skipped totals are unknown. All 17 Decompilation failures reported `System.IO.IOException: The artifact root cannot contain symbolic links or reparse points.` at `AssemblyDecompilationService.EnsureNoReparsePoints`, line 386. The two main-project failures were `CreateServiceProvider_RegistersIsolatedConfigUi`: `System.IO.IOException: The process cannot access the file 'user.json' because it is being used by another process`, during cleanup; and `CreateAvaloniaMvvmProject_UsesCentrallySupportedAvaloniaVersions`: Avalonia expected `12.2.0`, actual `12.1.6`. Exact failed cases and stacks are in the log. Because other agents edited shared sources during these runs, no consistent snapshot is established and these observations alone do not prove product defects.

Linux completed three project summaries: Profiling 9/0/0, Config.Secrets 15/0/5, Base.AI 12/0/0; total 36 passed, 0 failed, 5 skipped for completed projects only. The remaining four solution test projects had no test-run start in the captured output before timeout; unreported tests are not successes. Skip names and individual timings are in the logs.

Captured warning *lines* (including repeated restore/build messages, not unique warnings or a completed build summary): Windows NU1701 32, CS8600 2, CS8603 2, MSTEST0044 2, CA1416 1, plus 2 uncoded TFM-support warnings; Linux NU1701 23, MSTEST0044 1, CA1416 1, plus 2 uncoded TFM-support warnings. NU1701 concerns Microsoft.Build 17.14.28/net8, Microsoft.Build 18.12.2/net10 and Microsoft.IO.Redist 6.1.0/net10 restored using .NET Framework assets; CA1416 concerns `FileSystemAclExtensions.GetAccessControl`; MSTEST0044 concerns obsolete `DataTestMethod`; CS8600/CS8603 concern nullable conversions/returns. The uncoded warnings say Microsoft.Extensions.DependencyInjection.Abstractions 11.0.0 does not support net8/net9, encountered while building the referenced `Avln_CommonDialogs.Avalonia` project. Warnings were not suppressed. Exact warning text, project paths, test names and errors are retained in `artifacts\fleet-net10-suite-84671c27\windows.stdout.log` and `linux.stdout.log`; metadata and stderr logs are alongside them. The owned roots were retained, not deleted.

### Focused Windows follow-up to the timed-out suite (2026-11-27)

Windows 10.0.19045 / SDK 11.0.100, after the reported concurrent product work: only focused tests were run through the isolation wrapper. `C:\Projekte` is a Windows junction to `D:\Projekte`; both solution paths therefore name the same working copy. From 06:17:24–06:21:11 +01:00, the decompilation class with a fresh C-junction output root reproduced exactly 4 passed / 17 failed / 0 skipped, exit 1, all 17 with the same reparse-point IOException. With a distinct fresh physical D output root, 06:17:24–06:21:16, the same class passed 21 / 0 / 0, exit 0, including the symlink-escape rejection test. Its test fixture puts its artifacts below the test assembly output; the service checks all ancestors and rejects the C junction by design. This comparison does not establish a decompilation defect or waive the security guard; use a verified physical output root. The application's default cache is separate from the test output path.

The two main tests reproduced from 06:17:24–06:24:48 with a physical D root and test-owned workspace-local TEMP: 0 passed / 2 failed / 0 skipped, exit 1. The configuration test failed during recursive cleanup because `user.json` was in use. Its `ConfigUiViewModel` constructor starts a fire-and-forget section load, while the original test immediately disposed and deleted its directory. The test now waits, with a bounded timeout, until this load is no longer busy, and verifies the selected section is ready before cleanup; deletion errors remain errors. The exact owner of the earlier open handle was not captured: a foreign lock cannot be ruled out. A separate controlled same-process read-handle experiment in the owned artifact directory produced the identical Windows text `because it is being used by another process`; that message alone does not identify a foreign process. The failed run's owned `user.json` could be opened exclusively after the test host exited. No process was manually terminated or foreign file deleted to resolve the failure; the build tool reported process terminations as noted below.

The template-version assertion independently reproduced expected `12.2.0`, actual `12.1.6`: the test reads the parent central `Packages.props`, and the four built-in Avalonia MVVM template references were stale. The template now pins those four references to 12.2.0, matching the existing expectation; neither the shared packages file nor external libraries were changed. From 06:25:54–06:27:44, the two formerly failing tests plus the generated MVVM project's actual build passed 3 / 0 / 0, exit 0. The configuration test then passed ten separate repeat runs, 10 / 0 / 0 overall, from 06:27:57–06:28:41, each exit 0, reusing the previously restored and built graph. This supports a test-lifetime race but does not identify the original handle owner or exclude unrelated external locks.

Warning lines, not unique warnings: each decompilation run emitted NU1701 12 and CA1416 1. The original two-test run emitted NU1701 26, CA1416 1, CS8600 2, CS8603 2, MSTEST0044 1, two uncoded net8/net9 DI.Abstractions 11.0.0 support warnings, and three uncoded MSBuild process-termination warnings (PIDs 44436, 17368 and 14060); those were emitted by the build tooling, and ownership of those processes was not established. The post-fix run emitted NU1701 26, CS8600 1, MSTEST0044 1 and two uncoded DI TFM-support warnings. No warnings were suppressed. Full messages and individual commands/results are retained under `artifacts\net10-followup-0616` as `junction`, `physical`, `main`, `fixed` and `repeat` logs and metadata.

Before a new complete suite can be considered green, it still must finish on both Windows and WSL without the earlier timeouts; the initial Linux run did not reach four test projects and the Windows main project did not complete. Use a fresh verified physical Windows artifact root, leave the security checks enabled, and allow sufficient controlled runtime. Existing restore/TFM/compiler warnings remain; Linux behavior after these changes and full-suite consistency remain unverified. The earlier SQL suite task remains blocked until both unfiltered runs complete successfully.

### Unfiltered net10 solution reruns after focused fixes (2026-11-27)

The preceding focused follow-up changed `AA98_AvlnCodeStudio.Model/ProjectTemplates/avalonia-mvvm.json` (four Avalonia references 12.1.6 to 12.2.0), `AA98_AvlnCodeStudio.Tests/Startup/AppStartupCompositionTests.cs` (await initial config UI load before cleanup), `AA98_AvlnCodeStudio.Decompilation/README.md` (document physical output path and unchanged reparse guard), and this findings file. No product sources or package manifests were edited for these reruns. The generated-template build succeeded on both platforms in the unfiltered reruns. On Windows the exact `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, and `Avalonia.Fonts.Inter` 12.2.0 nupkgs and nuspecs were present in the NuGet cache; the generated project explicitly references those four and disables central management. The historical unavailable 12.2.0 packages were different IDs, `Avalonia.AvaloniaEdit` and `Markdown.Avalonia`, not references of this template. Their project-scoped overrides remain 12.0.0 and 12.0.2; this result does not establish those packages' 12.2.0 availability.

The earlier three `MSBUILD : warning : Der Prozess mit PID ... wird beendet` lines came from the SDK 11.0.100 MSBuild invoked by the filtered `dotnet test` run, after restore and before test execution, not from an explicit agent kill or the later generated-project test. The installed `Microsoft.Build.dll` identifies `dotnet/dotnet` revision `297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f`; its `NodeProviderOutOfProcBase.NodeContext.WaitForExitAsync` emits resource `KillingProcessWithPid` and calls `KillTree` on the connected node process when its shutdown wait does not complete. Source: https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/msbuild/src/Build/BackEnd/Components/Communications/NodeProviderOutOfProcBase.cs . The historic log does not retain parentage or node-reuse provenance for PIDs 44436, 17368 and 14060, so their ownership and actual termination outcome cannot be proven from it. The reruns did not invoke a global build-server shutdown: they used single-node MSBuild, `-nodeReuse:false`, disabled shared compilation and disabled the CLI MSBuild server. No process was manually killed; neither completed suite hit its 45-minute hard timeout. Tests themselves can launch and manage their own fixture processes.

Both unfiltered solution tests used verified physical D workspace paths, fresh separate roots, normal implicit restore, no framework roll-forward or test filter, and normal-console per-test logs. The solution declares 55 projects including seven named test projects; results do not cover test projects outside it. Windows 10.0.19045 / SDK 11.0.100 completed 07:04:35–07:39:27 +01:00, exit 1, **1050 passed / 13 failed / 14 skipped**, 1077 total. WSL Ubuntu 26.04.1 / `/home/mir/.dotnet/dotnet` SDK 10.0.404 completed 06:51:47–07:15:45 +01:00, exit 1, **1041 passed / 14 failed / 22 skipped**, 1077 total. Each reached all seven test projects. The main project alone reported Windows 960/13/10 and Linux 952/14/17; the other six reported Windows 90/0/4 and Linux 89/0/5. Both previously corrected tests and the generated MVVM build passed on both hosts.

Shared failures: ten `ProjectWorkflowViewModelTests` data cases fail initializing Avalonia's dispatcher with `The calling thread cannot access this object because a different thread owns it`; `FindTestMethodCandidatesAsync_XunitCandidateRunsParameterizedCases` reports `VSTest case execution did not complete successfully` and `Sample.XunitTests.Other [FAIL]`; `GetStatusAsync_SelectsFallbackWhenNoRepositoryMarkerExists` throws `NullReferenceException` inside the SVN service. The test-owned workspace-local TEMP/TMPDIR is below `D:\Projekte\CSharp\.svn`, so the last test's assumption of no ancestor repository marker is false and this result is environment-contaminated. On Windows, `OwnedWorker_CancelsActiveCaseAndCleansUpAfterMissingStartSignal` reports fixture build exit 1, expected 0, after 15m11s; no further build error was captured. On Linux, `OpenOrActivateAsync_UsesPlatformPathCaseRules` expected `upper`, got `lower`; the NTFS test directory has case sensitivity disabled. `WorkspaceOpen_UsesSelectedSolutionAndPreservesExternalFileSelectionOnRefresh` could not start `svn` (`No such file or directory`); `svn` was absent from the WSL PATH, and the checkout ancestor has an SVN marker. These observations distinguish test-environment constraints from still-unresolved test or product behavior; they are not claims of independently confirmed product defects.

A first Windows command at 06:31:26 exited 1 immediately with MSB1031 because PowerShell split unquoted MSBuild switches; it ran no tests. The corrected first full run, 06:31:46–07:02:54, exited 1 with 1043/20/14. Its workspace-local test TEMP had no nearest `Directory.Packages.props`, so generated fixtures inherited the workspace's central package management and eight failures reported NU1008 for explicit test-fixture package versions. The final Windows and Linux test-owned TEMP directories contain an empty `Directory.Packages.props`, matching the usual standalone fixture package context without changing shared manifests; NU1008 no longer appeared in the final Windows log. The xUnit case still failed there for the distinct VSTest execution error above. Both completed logs remain available; the initial failing run is not reclassified as passed. A check for 15 minutes without output did not terminate the first runner because output had resumed; the 15-minute integration case shows console silence was not by itself a reliable hang signal.

Each completed final host log contains 32 NU1701 warning lines, 2 CS8600, 2 CS8603, 2 MSTEST0044, 1 CA1416 and 2 uncoded DI.Abstractions 11.0.0 net8/net9 TFM-support warnings; these are captured line counts, including repeats, not a deduplicated full-build summary. NU1701 concerns Microsoft.Build 17.14.28/net8, Microsoft.Build 18.12.2/net10, and Microsoft.IO.Redist 6.1.0/net10 .NET Framework fallback assets; compiler/analyzer warnings and the TFM warnings remain unsuppressed. Exact case names, skip reasons, warnings, failures and stacks are retained in `artifacts\net10-rerun-0632\windows3.log`, `linux.log`, and the earlier `windows2.log`, with metadata and stderr alongside. No matching owned run processes remained after completion; logs and roots were retained. SQL `fleet-net10-suite` remains blocked because neither platform passed completely.

### net10 fixture follow-up: path case and version-control isolation (2026-11-27)

Changes are confined to three existing MSTest files; no product code, `ProjectWorkflowViewModelTests`, xUnit/VSTest tests, dispatcher, security checks, package manifests or target frameworks were changed:

* `AA98_AvlnCodeStudio.Tests/Engineering/EditorDocumentWorkspaceTests.cs`: `OpenOrActivateAsync_UsesPlatformPathCaseRules` writes `View.axaml`, then checks whether `view.axaml` already exists before attempting a second write. On a case-insensitive filesystem this prevents overwriting the first file; on a case-sensitive filesystem it writes a genuinely separate file with different content. The contract still follows the application's **OS-based path identity**, not a new filesystem-based product policy: Windows must activate the same tab and find it by the alternate spelling; non-Windows must create distinct tabs and resolve each spelling to its tab. On non-Windows, the second tab reads `lower` when the files are distinct, otherwise `upper` from the same underlying file. The Windows branch does not assert both file contents. The Windows and WSL runs below both used case-insensitive NTFS; the distinct-file branch on a case-sensitive filesystem was **not verified** here.
* `AA98_AvlnCodeStudio.Tests/Engineering/WorkspaceVersionControlServiceTests.cs`: `GetStatusAsync_SelectsFallbackWhenNoRepositoryMarkerExists` now uses the filesystem root as an existing context with no ancestors, first checking it for `.svn`, `.git` directory or `.git` file. It is explicitly inconclusive only if that root itself has a marker. It asserts the undiscovered fallback status and that neither command runner was called. New `GetStatusAsync_SelectsSvnFromAncestorMarker` physically creates `.svn` in a private fixture directory and requests status for its child, then checks the real `WorkspaceVersionControlService` selected SVN by verifying one call to the substitute SVN runner with the child path and no Git call. The substitute returns exit 1 deliberately: this is a provider-selection regression, **not** a real SVN working copy, CLI, XML or successful status integration test. The marker search remains enabled; a parent SVN marker is not hidden or bypassed.
* `AA98_AvlnCodeStudio.Tests/Engineering/ProjectExplorerPreviewTests.cs`: the solution-selection and external-file-refresh test registers `NullVersionControlService` for `IVersionControlService` in its own service collection. Its existing solution, editor, selection and refresh assertions remain active, without relying on an unrelated SVN client or ancestor repository. This fixture substitution is not a product fix: in the real application the SVN command runner still starts `svn`, and `OpenWorkspaceFileAsync` still propagates a process-start failure when the selected SVN provider cannot find the client. Whether and how the product should present or recover from that missing dependency remains unresolved; no SVN client was installed or faked in PATH.

Focused net10 results used separate new Windows and Linux artifact roots under `artifacts/fleet-suite-fixtures-20261127-a`, with fixture-local TEMP/TMPDIR and unsuppressed warnings. On Windows SDK 11.0.100, `windows-focused-physical.log` records **6/6 passed**: the four `WorkspaceVersionControlServiceTests`, the case test and the explorer test. On Ubuntu/WSL SDK 10.0.404, `linux-focused.log` records the same **6/6 passed**; `linux-focused.sh` retains the command. Neither run verifies a case-sensitive filesystem or a real Linux SVN client. Build output includes existing NU1701, CS8600/CS8603, MSTEST0044, CA1416 and net8/net9 DI.Abstractions 11 support warnings as applicable; see the full logs.

The initial Windows focused invocation used the `C:\Projekte` reparse path and passed 5/6; the explorer test failed the existing configuration reparse guard (`windows-focused.log`). A no-build rerun from the physical `D:\Projekte` path passed all six, with the guard unchanged. The separate physical-path `windows-ownedworker.log` and `windows-results/ownedworker.trx` record **1/1 passed in 2m01s**, using the freshly built isolated test assembly; the fixture still builds and executes its own worker. This successful rerun does not explain the earlier full-suite 15m11s fixture build exit 1, whose build output was not captured. The earlier Linux full-suite owned-worker case passed, but was not repeated in this focused follow-up. No new unfiltered solution run was performed, no SVN add/commit or process-ownership guess was made, and no unrelated files or OS policies were changed. SQL `fleet-suite-fixtures` remains **blocked** because the original Windows failure's cause is unverified; the separate full-suite task remains blocked as previously reported.

### Historical net10 final-run log review (2026-11-27)

Reviewed at approximately 12:13–12:16 CET, without rerunning tests or changing the retained artifacts. The following are **historical results**, not proof of the current workspace state:

* `artifacts\fleet-ownedworker-verified-20261127\windows-meta.txt` records the unfiltered solution command and exit 0, 09:33:44–09:56:50 CET, using the physical `D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio` tree and its separate `windows-root`. `windows-suite.log` has seven successful project summaries: **1,084 total, 1,070 passed, 0 failed, 14 skipped**. `windows-suite.err` is empty.
* The same directory's `linux-meta.txt` records SDK 10.0.404, exit 0, 09:58:10–10:19:49 CET. `linux-suite.log` has seven successful net10 project summaries in the separate `/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio/artifacts/fleet-ownedworker-verified-20261127/linux-root`: **1,084 total, 1,062 passed, 0 failed, 22 skipped**. `linux-suite.err` is empty. The Linux metadata does **not** record the full command or filter arguments; seven matching test-project summaries and exit 0 are observed, but an unfiltered invocation cannot be independently established from that metadata. The earlier CRLF attempt at 09:57:13–09:57:14 exited 127 before testing; its separate `.meta`, `.log`, and `.err` retain the error.
* Both completed logs contain 32 NU1701, 2 CS8600, 2 CS8603, 2 MSTEST0044 and 1 CA1416 warning lines, plus 2 uncoded DI.Abstractions 11 net8/net9 support warning lines each. These are captured lines, including repetitions, not unique-warning counts. The logs list the individual skipped cases, including platform/opt-in credential, debugger and case-sensitive filesystem scenarios; a skipped case is not a pass. Neither run constitutes complete acceptance of all scenarios.
* The four `windows-sources-before.sha256`, `windows-sources-after.sha256`, `linux-sources-before.sha256` and `linux-sources-after.sha256` files are byte-identical, 924 lines each; SHA-256 of **each manifest file** is `E49D76D18DE2C396F357C47556D21D3EB44EE4A04BAACD5A2BF03A26A28F3C09`. All three retained source-diff files say no differences in enumerated source inputs. This supports unchanged **enumerated inputs** between the four snapshots, not a complete source-tree or current-state guarantee. In particular, the separate broader `net10-final-linux-0935\snapshot-before.json` includes eight `.cs` files and six `.props` files absent from those 924 entries, including external `Avln_ImageEditor` inputs. Of the 924 manifest entries, 801 overlap that broader snapshot and all 801 hashes agree; 123 are absent from it. The broader snapshot has no corresponding after snapshot. Thus identical complete source state across the two completed runs is not established.
* The separate `artifacts\net10-final-linux-0935\linux-meta.txt` records 09:38:26–09:59:38 CET and exit 124, not success; `linux.stdout.log` ends without the seventh project summary. Six completed project summaries report **94 total, 89 passed, 0 failed, 5 skipped**; individual later test lines are partial and must not be added as a completed project. Metadata specifies a 2700-second timeout although the recorded elapsed time is about 21 minutes, so the precise termination mechanism is not established. Its before snapshot records 58 projects, 4,195 files, no unresolved references, missing projects or read errors; no after snapshot exists.

At approximately 12:13 CET, read-only Windows process enumeration found no `dotnet`, `testhost`, `vstest` or active WSL distribution; only `wslservice.exe` appeared. This is a point-in-time observation, not a guarantee about later starts. The review stopped only its own overbroad file-inventory command; no test or user process was terminated. No new suite was launched: a Linux-only rerun would not establish the missing comprehensive same-source comparison with the historical Windows run. SQL `fleet-prior-suite-final` is done for evidence evaluation; `fleet-net10-suite` remains blocked because complete same-source evidence and the Linux command are missing, despite both recorded exit-0 results. The earlier failing runs remain historical and are not rewritten as passes.

### Current unfiltered net10 solution tests and source inventories (2026-11-27)

The following are new runs, not a reinterpretation of the historical 1,084-test results. Both successful runs used normal implicit restore, the existing isolation wrappers, no test filter, no framework or warning suppression, single-node MSBuild, disabled node reuse and shared compilation, and separate fresh physical artifact roots. Each had an owned 7,200-second timeout; neither successful run timed out. No global build-server shutdown or foreign process termination was performed. The wrappers also ensure their usual default host artifact directories exist; the explicit later `HostArtifactRoot` argument selects the fresh roots recorded below.

* **Windows:** Windows 10.0.19045.7548, SDK 11.0.100, physical working directory `D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio`, 13:14:28.9069854–13:28:59.7041360 CET, exit **0**, seven completed test-project summaries: **1,084 passed / 0 failed / 14 skipped, 1,098 total**. Root: `D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\artifacts\w10-84671c27`; both `TEMP` and `TMP`: `D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\artifacts\t10-84671c27`. `DOTNET_CLI_USE_MSBUILD_SERVER=0`, `MSBUILDDISABLENODEREUSE=1`. The supervisor launched `pwsh -NoProfile -File artifacts\fleet-net10-evidence-20261127-84671c27\windows-retry-run.ps1`, whose actual wrapper invocation was:

  ```powershell
  & .\tools\build\dotnet-isolated.ps1 test AA98_AvlnCodeStudio.slnx --framework net10.0 --logger 'console;verbosity=normal' '-maxcpucount:1' '-nodeReuse:false' '-p:UseSharedCompilation=false' '-p:HostArtifactRoot=D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\artifacts\w10-84671c27'
  ```

* **Linux:** Ubuntu 26.04.1 LTS / WSL 2, kernel `6.18.40.1-microsoft-standard-WSL2`, `/home/mir/.dotnet/dotnet` SDK 10.0.404, physical working directory `/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio`, 13:32:16–13:50:02 CET, exit **0**, seven completed test-project summaries: **1,076 passed / 0 failed / 22 skipped, 1,098 total**. With `base=/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio/artifacts/fleet-net10-evidence-20261127-84671c27`, root was `$base/linux-root`; `TEMP`, `TMP` and `TMPDIR` were `$base/linux-temp`; `PATH=/home/mir/.dotnet:$PATH`, `DOTNET_ROOT=/home/mir/.dotnet`, `DOTNET_CLI_USE_MSBUILD_SERVER=0`, `MSBUILDDISABLENODEREUSE=1`. The retained `linux-run.sh` executed:

  ```bash
  timeout --signal=TERM --kill-after=30s 7200s bash tools/build/dotnet-isolated.sh test AA98_AvlnCodeStudio.slnx --framework net10.0 --logger 'console;verbosity=normal' -maxcpucount:1 -nodeReuse:false -p:UseSharedCompilation=false "-p:HostArtifactRoot=$base/linux-root" -p:RestoreFallbackFolders=
  ```

The two fixture TEMP directories each received a private `Directory.Packages.props` with `<ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>`; no shared manifest was changed. Full actual commands, inherited PATH, environment settings, timestamps, exit codes, runner PID where applicable, scripts and unfiltered stdout/stderr are retained at `artifacts\fleet-net10-evidence-20261127-84671c27` (`windows-retry-meta.txt`, `windows-retry.stdout.log`, `windows-retry.stderr.log`, `linux-meta.txt`, `linux.stdout.log`, `linux.stderr.log`). Both successful stderr files are empty. The selected Windows root and TEMP are the separately retained sibling directories named above; Linux root and TEMP are under the evidence directory.

**Earlier Windows attempt and controlled retry:** An initial incomplete Windows run was stopped at 12:54:24 by terminating only its owned runner tree because its pre-run inventory omitted solution-level automatic import candidates; its logs and metadata are retained as `interrupted-*` and it is not a suite result. After fixing the inventory and taking a new before snapshot, the first *completed* Windows run, 12:56:29–13:10:28 CET, exit 1, reported **1,080 passed / 4 failed / 14 skipped, 1,098 total**. Three named fixture restores explicitly reported the Windows 260-character path limit with the longer private artifact root. The fourth, `DebugCase_AttachFailureDoesNotRunTest (True)`, reported `dotnet --version failed` while output contained `11.0.100`; its cause was not established. The single complete, unfiltered retry above used a fresh substantially shorter physical root and TEMP; all four previously failing cases passed. This supports the path-length diagnosis for the three explicit errors, but does not establish a cause for the fourth. The failed run and its `windows-*.log` and metadata remain part of the evidence.

**Input snapshots:** The same retained `inventory.py` (SHA-256 `D9630FFDAE7AA444D7807F4C77C88F0DE7B1CB48D90281AF863B06DBD1F6CA6D`) ran before and after the first completed Windows run, before and after its retry, and before and after Linux. Each inventory follows solution project entries and transitive literal project references, recursively captures local imports and relevant ancestor build/package/solution configuration candidates, and scans project directories including external project trees, linked files, templates and Avalonia resources. It records file paths, SHA-256, sizes, absent candidates and access/parse errors; it excludes generated output/cache directories and does not follow symlinks silently. The Windows and Linux user/machine NuGet configuration candidates are included. The parser over-approximates conditional inputs; one additionally captured ancestor props file required CP1252 fallback. Every snapshot has **58 projects, 4,249 regular files, 764 absent optional candidates, zero errors and zero unresolved references/imports/items**. All six JSON manifests have SHA-256 `702B81A251858E89E1D378D0F3AF069094B7E0E2D4F280DF49D3590964861B20`; `inventory-comparison.txt` shows zero differences for every adjacent pair. `inventory-*.meta`, `.log`, `.json` retain exact snapshot commands and times. No concurrent source edits were initiated by this work; point-in-time inventories cannot rule out a change reverted between snapshots. SDK installations, NuGet package-cache contents, generated build outputs and test-owned fixture files are outside this source snapshot, so this is not an immutable snapshot of those inputs or of the entire machine.

Both successful logs contain 32 NU1701, 2 CS8600, 2 CS8603, 2 MSTEST0044 and 1 CA1416 warning lines, plus 2 uncoded DI.Abstractions 11 net8/net9 support warning lines each; counts are log lines, including repetitions, not unique warnings. No warnings were suppressed. Skips are **not acceptance**: real SVN integration, physical GUI scenarios, case-sensitive filesystem behavior and opt-in credential/debugger scenarios may remain untested; exact skipped cases are in the logs. The runs cover the seven solution test projects, not unrelated test projects outside the solution. SQL `fleet-net10-suite` is done for these completed, unfiltered net10 suite validations, not a waiver of the skips or warnings.

### Saved-profile fixture lifecycle follow-up (2026-11-27)

After the preceding suite, the local declaration `string version` in `AIProviderDraft_InspectSavedInvalidProfileIsDisplayOnly` was changed to `string? version` for CS8600, without changing its runtime behavior. The original fixture then failed individually on Windows with an empty `ProfileIssues`, although the pre-fix class run passed 37/37. `ConfigUiViewModel` starts loading its selected section in its constructor; `LoadCommand` returns without joining that load when `IsBusy`. A diagnostic run observed loading/not ready with zero editor items; a controlled `TaskCompletionSource` gate independently demonstrated that the command can complete while the initial load remains pending. Earlier tests may affect timing, but the precise reason a particular suite order passes is not established.

The fixture now uses the existing bounded, event-based initial-load waiter and asserts the section is ready and contains the persisted invalid endpoint before inspecting it. No production behavior, sleeps, skips or warnings were changed. Windows net10 / SDK 11.0.100: the fixed single test passed **1/1 three separate times**, and `AppStartupCompositionTests` passed **37/37**, all exit 0. Its changed file passed `dotnet format whitespace --folder --verify-no-changes`, checking one file. Details, commands and controlled-probe evidence: `artifacts\cproof27`.

Ubuntu 26.04.1 / WSL 2, SDK 10.0.404, physical working directory `/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio`: separate invocations of the existing isolation wrapper passed the fixed single test **1/1** (14:14:16–14:19:03 CET, exit 0) and the whole class **37/37** (14:19:07–14:20:54, exit 0), with no skips. Both used the fresh `/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio/artifacts/lcfix27` root, private `artifacts/lctmp27` TEMP/TMP/TMPDIR and its neutral `Directory.Packages.props`, normal restore, single-node/no-reuse MSBuild, disabled shared compilation and CLI MSBuild server, and `RestoreFallbackFolders=`. No warnings were suppressed. Full commands, environment, timings, exit codes and raw logs are in `artifacts\lcproof27`; both stderr files are empty. The changed file's SHA-256 was `DDC4F0D342EE978734C14805176B1E4639E275CFC65B9BE133C16BE25ADB8AE2` before both invocations and afterward.

The fresh Windows and Linux test-project builds each logged 26 NU1701, 2 uncoded net8/net9 TFM-support, 1 CA1416, 1 CS8600 in `Config.Service\JsonConfigLayerStore.cs`, 2 CS8603 and 1 MSTEST0044 warning lines; the changed test file emitted no CS8600. Counts are log lines, not unique warnings, and incremental builds emitted fewer compiler warnings. These focused tests do not establish full-suite, real GUI, real SVN or case-sensitive filesystem behavior after the changes. The preceding full-suite result and SQL `fleet-net10-suite` refer to the **earlier pre-change source snapshot**, not the current suite.

### RAD image-asset and transitive Roslyn follow-up

The inert `Image` preview now accepts only absolute `avares://<assembly>/Assets/...` sources or `/Assets/...` paths resolved against already loaded assemblies. Other URI schemes (including `file:`), relative paths outside that asset root, URI credentials/query/fragment/port, and decoded traversal segments are rejected. Expected asset lookup/decode failures produce the existing unavailable placeholder; unexpected failures are not swallowed. A regression decodes the real `AA98_AvlnCodeStudio.UI` workspace icon through both explicit and project-relative asset forms and checks missing, dynamic, file, custom-scheme, HTTP and traversal fallbacks.

`RefreshProjectContextAsync_RefreshesReferencingFrameworkSnapshots` now uses a real Consumer → Middle → Library project-reference chain. After refreshing the library, unsaved library-buffer overlays and diagnostics are checked from the consumer for net9 and net10 without changing fixture files. The debugger detach-cancellation regression now sets `WorkingDirectory` to its private fixture root, so its fake adapter marker is created and cleaned there instead of under the shared test output.

Windows SDK 11.0.100 / net10, with isolated artifact root `C:\Projekte\CSharp\Temp\aa98-fleet-verification-9d8c3e0b57a347f28b5cc3ac1b794cc7`, passed all three targeted regressions: image asset resolution, transitive reference refresh, and cancellation before detach (**3/3**). The run used `AA98_FONTSTRETCH_UI_ISOLATED=1` for the Avalonia render interface and restored the test project normally. Existing NU1701, net8/net9 dependency-support, CS8600 and CS8603 warnings appeared in referenced projects; no compiler warning was emitted from the changed files. No Linux, full-suite, or physical GUI/accessibility run was performed for this follow-up.

An additional run of the complete `AxamlPreviewResourcesTests` class with the same Avalonia render setup passed **38/39**. The unrelated `SeparatorPreview_AppliesOnlySafeAppearanceLiterals` test failed because it accessed an Avalonia `MenuItem.Items` collection from a thread other than its owning dispatcher; the stack ends in `AxamlPreviewControl.BuildMenuItem`. The new image-asset regression passed in that class. This does not invalidate the focused 3/3 run, but the full resource-class run is not green and the dispatcher-bound test fixture remains a separate follow-up.

### RAD BoxShadow and preview dispatcher follow-up

A real application survey found `Border BoxShadow="0 8 18 0 #55000000"` in `Avln_Bubbles\Avln_Bubbles.View\Views\BoardView.axaml`. The shared designer now exposes `Border.BoxShadow` through a conservative literal grammar: two to four invariant finite numbers followed by one `#AARRGGBB` color; numeric tokens are at most 32 characters and within -10,000..10,000, total input is at most 128 characters, and blur (the third number when present) is non-negative. Only one shadow is allowed. Bindings/resources/markup extensions, inset and unit suffixes, comma-separated shadows, qualified attributes, and `Border.BoxShadow` property elements are not editable or previewed. The preview validates the restricted value before `BoxShadow.Parse`; editing changes only the source attribute and participates in undo/redo. The Designer README records the exact contract.

The regression suite covers the sample literal and parsed Avalonia values, valid boundaries, malformed/oversized values, protected source forms, inert preview and source-preserving undo/redo. Windows SDK 11.0.100/net10: the full focused designer set passed **107/107** with no skips; `AxamlBoxShadowTests` passed **5/5**. A net8 attempt was blocked by the testhost `MissingMethodException`; it is not a net8 acceptance result. `AxamlPreviewResourcesTests` passed **39/39**, its dispatcher-fixture tests passed **2/2**, and targeted formatting passed.

The initial combined-class failure was caused by BoxShadow UI tests creating Avalonia controls on the MSTest thread before the resource class initialized its dispatcher. Those UI checks now run in isolated child hosts. A subsequent intermittent `ArgumentException` in `TextBoxFontStretch_PreviewsOnlySafeNamedLiterals` exposed the same dispatcher-ownership issue in that resource test; it now uses the existing dispatcher helper. After both corrections, the resource class passed **39/39** and the combined 44-test invocation passed **44/44 in three consecutive runs**. The final unsuppressed restore/build reported 26 NU1701, one CS8600, two CS8603 and two framework-support warning lines from the dependency graph. The isolated test root was removed after its processes exited; no process was killed.

### TextBox PasswordChar and older-target testhost reproduction

The shared AXAML inspector and inert preview support `TextBox.PasswordChar`, based on its real use in `AA98_AvlnCodeStudio.UI\Views\AICredentialsDialog.axaml`. The value is restricted to one printable BMP letter, number, punctuation, or symbol; empty input removes the attribute to restore Avalonia's default. Bindings, resources, ambiguous/qualified sources, and unsupported AXAML forms remain protected. The preview uses the same central validator as the inspector, and source edits participate in undo/redo. Regression coverage includes whitespace, combining marks, format characters, surrogates, empty/reset behavior, preview, source editing, and undo/redo. Windows SDK 11.0.100/net10: the focused tests passed **3/3**, and targeted formatting passed. No Linux or physical UI/accessibility acceptance was performed.

The current Windows net8/net9 testhost issue was reproduced without changing package or target policy. With SDK 11.0.100, normal restore/build/test fails before test execution for both TFMs with a `System.Text.Json` `MissingMethodException` for `JsonObjectInfoValues<T>.set_ObjectCreator`. With SDK 10.0.403, both builds succeed but VSTest protocol negotiation times out after 90 seconds; tests do not execute. Installed runtimes were 8.0.33 and 9.0.22. Both package graphs resolved Test SDK/TestHost/ObjectModel/TranslationLayer 18.12.0, MSTest 4.5.3, Microsoft.Testing.Platform 2.5.3, Hosting 11.0.0, and System.Text.Json 11.0.0. The runs reported 25 warning lines: 20 NU1701, two framework-support warnings for Extensions 11.0.0, one CS8600, and two CS8603. No supported package-level fix has been validated; Linux net8/net9 and full older-target acceptance remain open.

### Grid.Background from a real AXAML sample

`Avln_Marble/Avln_Marble.Display/Views/BoardView.axaml` uses `Background="Transparent"` on its board `Grid`. The shared catalog and inspector now allow `Grid.Background` through the existing simple-color grammar (known non-system color names and `#RGB`, `#ARGB`, `#RRGGBB`, or `#AARRGGBB`). Empty input removes the attribute. Qualified/attached Background attributes and Background property elements make the source ambiguous, so editing is rejected and the apparent literal is omitted from preview; bindings and resources remain non-executable. Existing safe local literal-color resources/styles can still be resolved by the inert preview.

Regressions cover literal validation, binding/resource expressions, namespace-qualified and attached attributes, property elements, preview suppression, local safe resources, source preservation, empty reset, and undo/redo. Windows SDK 11.0.100/net10: the four `GridBackground_` tests passed **4/4** in an independent isolated run. The test-file format check passed; the Model format check still reports 254 pre-existing whitespace diagnostics in `AxamlPreviewService.cs:1755–2083`, outside this change. Build warnings remain in dependencies/projects (NU1701, net8/net9 support warnings, CS8600 and CS8603); no warning was reported in the changed Grid code. Linux and physical accessibility were not tested. The owned verification artifact root under `CSharp\Temp` was removed after the run.

### RAD IsHitTestVisible from a real AXAML sample

`Avln_Marble/Avln_Marble.Display/Views/BoardView.axaml` uses `Ellipse.IsHitTestVisible="False"` on decorative highlight/shadow details. The shared catalog and inspector now expose this Boolean only for `Ellipse`; the inert preview applies only a validated literal. Bindings, resources, qualified/attached attributes and property elements remain protected and are not evaluated. `Canvas.IsHitTestVisible` is deliberately not exposed because disabling a container would also prevent selecting its child previews.

Regression coverage includes literal defaults and validation, ambiguous source forms, preview behavior, and source undo/redo. Windows SDK 11.0.100/net10: **130** catalog/preview regressions and **4/4** focused tests passed. Targeted formatting passed; a broader Model check reported 254 pre-existing whitespace diagnostics in `AxamlPreviewService.cs:1756–2085`, outside the new code. Existing NU1701 and net8/net9 dependency-support warnings remain; no new compiler warnings were reported. Linux and physical accessibility were not tested. The owned artifact root was removed after confirming it was no longer in use.

### Historical MTP-only Test Explorer protocol assessment (before client integration)

At the time of this assessment, the testing component targeted net8.0 and conditionally net9.0/net10.0, and referenced VSTest TranslationLayer 18.12.0. The test project used Test SDK 18.12.0 and MSTest 4.5.3. The previously observed MTP 2.5.3 package graph was also represented by a public `Microsoft.Testing.Platform.ServerMode.Client.Sources` 2.5.3 package, but the client package had not yet been referenced.

Official MTP server mode exposes a structured JSON-RPC client path for capability negotiation, discovery, opaque case UIDs, selected execution, cancellation, progress/results, optional source locations and structured errors. A bounded MTP-only discovery/run feature is therefore feasible as a separate protocol client, subject to runtime capability negotiation and per-framework validation. UID stability/filter honoring and source metadata depend on the test framework; missing identities or final results must be treated as incomplete, not successful. The public integration entrypoint is the source-client package, although its injected types are internal and require C# 12+. `dotnet test`'s `dotnettestcli` transport is SDK-internal and is not this supported third-party protocol; the existing VSTest bridge/TranslationLayer does not turn the current VSTest client into an MTP server-mode client.

Integrated debugging was not established by protocol 1.0: debugger callbacks are reserved, and `--debug` waits before the client connection, while the 2.5.3 client launch helper returns only after connection. A separate PID/launch and attach lifecycle would need its own validation. No product code, package reference or target policy changed during that assessment; MTP execution was not yet implemented or tested.

Versioned references: [MTP 2.5.3 client API](https://github.com/microsoft/testfx/blob/v4.5.3/src/Platform/Microsoft.Testing.Platform.ServerMode.Client.Sources/Client/IMtpServerClient.cs#L11-L147), [server-mode protocol](https://github.com/microsoft/testfx/blob/v4.5.3/docs/mstest-runner-protocol/001-protocol-intro.md#L403-L540), [client error API](https://github.com/microsoft/testfx/blob/v4.5.3/src/Platform/Microsoft.Testing.Platform.ServerMode.Client.Sources/Client/MtpServerClientExceptions.cs#L47-L60), [framework request-filter contract](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-architecture-test-framework#honor-request-filters), [server-mode integration guidance](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-server-mode), and [VSTest bridge scope](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-extensions-vstest-bridge).

### Linux MTP client test acceptance — December 1, 2026

On WSL Ubuntu 26.04 with .NET SDK 10.0.404, after the Linux-wrapper `restore`
and an isolated net10.0 focused test run, `MtpServerModeTestServiceTests`
passed **16/16**. Warnings included existing NU1701 and net8/net9
framework-support notices. An earlier isolated
test-project compilation reported 84 missing-reference/type errors and ran 0
tests; its exact cause is unproven, and a later wrapper-based run passed. This
does not establish full-project or release acceptance. VSTest remains the
default; MTP is explicit opt-in and supports only discovery and selected-case
execution. MTP debugging and full-project execution are not established.

### Nullable warning cleanup

The prior build reported CS8600 in `Libraries\Config.Service\JsonConfigLayerStore.cs` and CS8603 in both common Avalonia file-dialog implementations. The storage-version local is now declared nullable, matching `GetCurrentVersionAsync`'s missing-file result. `AvaloniaOpenFileDialog` and `AvaloniaSaveFileDialog` now expose their concrete `_filters` list through both the mutable and read-only interface properties, rather than a nullable runtime cast. These changes do not alter public contracts or fallback behavior.

An isolated targeted .NET 8 test/build passed with **46 tests**; the dialogs built and targeted whitespace validation passed without `NoWarn`. Those three diagnostics are gone from the changed files. Other nullable warnings remain in `ConfigSectionProvider.cs` and test sources, along with a net8 compatibility warning from `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.0. The owned artifact root was removed after checking that no build/test process used it. No commit.

### C# language-service regression check after parallel RAD changes

The bounded review of completion, Quick Info, definition, signature-help entry points and open-buffer tests found no new reproducible language-service defect and made no product changes. Its first isolated test build ran while the RAD implementation was incomplete and reported `CS1061` at `AxamlPreviewControl.cs(556)` because `AxamlPreviewNode.HasUnsafeIsHitTestVisibleSource` had not yet landed. After the RAD task completed, the same focused net10 test invocation was repeated with a fresh artifact root and `--disable-build-servers`; the missing-member error was gone and **4 tests passed, 0 failed or skipped**. Existing NU1701 and net8/net9 TFM-support warnings remain. The exact owned artifact root was removed and verified absent. No commit.

### Unfiltered net10 solution runs (2026-12-01)

The full solution test runs were executed separately with the checked-in
isolation wrappers and no warning suppression. Neither platform passed:

* WSL Ubuntu 26.04.1 / .NET SDK 10.0.404: **1,279 passed, 10 failed,
  21 skipped**, across seven test assemblies; exit 1. Captured failing cases:
  `EarlierLoadCompletingAfterReselectionMustNotEraseDraft` (operation wait
  timed out); `DesignerViewModel_ReportsCapabilitiesForSupportedAndUnknownControls`
  (expected capability text did not include `PasswordChar`); three preview
  tests (`PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSources`,
  `ShapePreview_AppliesOnlyValidatedStaticStrokeDashArrays`, and
  `ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwise`)
  failed to locate `Avalonia.Platform.IPlatformRenderInterface`;
  `ImagePreview_LiteralSourceLoadsOrFallsBackWithoutDynamicExecution` threw
  `Sequence contains no elements`; two Git tests
  (`GetStatusAsync_DiscoversRealRepositoryFromUnusualDirectories` and
  `GetStatusAsync_PreservesRealGitPathsAndRenameDirection`) reported that
  their fixture was not inside the workspace; the planning scaffolder test
  could not locate the AA98 workspace root; and
  `GetStatusAsync_ReadsCurrentSvnWorkingCopyWhenAvailable` could not start
  `svn` because the executable was unavailable and the captured working
  directory did not exist. The exception excerpts did not include useful stack
  lines for every failure. The completed-run tool transcript remains at
  `C:\Users\Mir\AppData\Local\Temp\1796156509613-copilot-tool-output-5876-5a6c4120-d5a5-429b-a52a-5dc47d68bb0d.txt`;
  the isolated artifact root, including test results, was removed after the
  run. The 32 NU1701 count is the number of captured `warning NU1701:` lines,
  including repeated build/restore messages.
* Windows 10.0.19045 / .NET SDK 11.0.100: **1,262 passed, 28 failed,
  16 skipped**, across seven assemblies; exit 1. Seventeen failures were in
  `AA98_AvlnCodeStudio.Decompilation.Tests` and eleven in
  `AA98_AvlnCodeStudio.Tests`. The 630-file source-input inventory changed
  from hash `2ea95364…` to `de0d70ec…` during the run; attribution was not
  established, and the runner did not edit product files. This is not a
  stable-source-snapshot acceptance result. The run root was removed after
  its processes exited. Exact failing test names and follow-up are documented
  below; this original run remains an unstable historical result.

Both completed runs counted 32 NU1701 warning lines; no warnings were
suppressed. A malformed earlier Linux invocation passed `/TestResults` as its
results directory and captured `UnauthorizedAccessException` during results
initialization. The directory was not inspected afterward, so its contents
are unknown. Its transcript remains at
`C:\Users\Mir\AppData\Local\Temp\1796156191179-copilot-tool-output-5876-5006d1a1-bde2-477d-8ee8-d84e9197f0ca.txt`.
The successful-configuration Linux run's source inventory was unchanged
before and after that run. Neither full-suite run is a release pass; focused
test successes and historical suite counts do not override these failures.

### net10 suite follow-up after fixture corrections (2026-12-02)

The previously failing test fixtures were corrected without changing the
product's reparse-point protection or external SVN behavior:

* Git and planning fixtures use private temporary workspaces rather than
  assuming the checkout is their root. Explorer preview tests use private
  configuration roots and a matching explicit group ID, avoiding inherited
  host configuration. The SVN integration fixture probes the client from a
  valid temporary working directory and locates an actual `.svn` ancestor;
  it remains inconclusive when no client or working copy is available.
* Avalonia preview tests execute dispatcher-bound controls in isolated test
  hosts. Decompilation tests use private output roots; the product's deliberate
  rejection of reparse-point roots was not relaxed. The configuration race
  fixture waits for the selected section to be ready before asserting draft
  preservation.
* A helper-scope syntax error in the first SVN fixture edit was corrected.
  The next focused run exposed that the explorer fixture passed an empty group
  ID alongside a configured group root; it now uses an isolated nonempty ID.

After those corrections, the combined Windows/net10 focused regression filter
passed **66/66**. The separate decompilation component suite passed **21/21**.
The targeted whitespace check passed for the two changed test files.

An unfiltered Windows solution test run then completed across all seven
assemblies: **1,294 passed, 0 failed, 16 skipped**, exit 0, using SDK
11.0.100 and a private `HostArtifactRoot`. No source changes were made by this
run, but no before/after source inventory was captured, so this is not evidence
of an immutable source snapshot. It emitted 32 `NU1701` warning lines and
net8/net9 framework-support notices from the dependency graph; no warnings were
suppressed. Transcript:
`C:\Users\Mir\AppData\Local\Temp\1796158738548-copilot-tool-output-5876-74314b59-ef9a-4924-a35a-d253f9e7d9ff.txt`.
The Windows run root was checked for active processes after completion.

The corresponding isolated WSL Ubuntu 26.04/net10 solution run restored and
started all seven assemblies, but its captured output ended after launching
`AA98_AvlnCodeStudio.Tests` without a final result summary. Subsequent WSL
commands failed with `Wsl/CallMsi/Install/ERROR_INSTALL_ALREADY_RUNNING`
(1618), so the test process outcome and Linux artifact-root cleanup could not
be verified. Do not count this as a Linux pass or failure. Transcript:
`C:\Users\Mir\AppData\Local\Temp\1796159977325-copilot-tool-output-5876-fb1efe8f-0072-46b6-af35-3eb9363fe9c3.txt`.

The December 1 Windows/Linux full-suite failures remain valid for their
respective source snapshots; the passing Windows rerun does not establish a
cross-platform or release pass. Linux net10 must be rerun when WSL is
available, and the Release Acceptance, physical accessibility, and Windows
DAP gates remain open.

### Linux net10 full-solution retry (2026-12-02)

WSL's read-only distribution listing succeeded and Ubuntu 26.04 started
normally. The process inspection showed no prior test process, and the named
prior root `/tmp/aa98-fullsuite-linux-84671c27` was absent. No WSL restart or
package installation was performed. The Linux SDK was 10.0.404; `svn` was
not on PATH.

Two unfiltered runs used fresh roots under this workspace, with `TMPDIR` and
test results inside each root. Both used the Linux isolation wrapper with
`test AA98_AvlnCodeStudio.slnx --framework net10.0 --disable-build-servers
-m:1 -p:RestoreFallbackFolders= -p:HostArtifactRoot=<root>
--results-directory <root>/results`, with `MSBUILDDISABLENODEREUSE=1`. The
complete console transcripts, including exit status and warnings, are
`tools/ReleaseAcceptance/linux-net10-fullsuite-retry-20261202.log` and
`tools/ReleaseAcceptance/linux-net10-fullsuite-isolated-20261202.log`.

The first run exited 1: **1,268 passed, 18 failed, 24 skipped**, across seven
assemblies. Placing fixtures beneath the workspace caused them to inherit
workspace MSBuild and central package settings; several failed with NU1008 or
unexpected build artifact locations. This run is not representative of normal
fixture isolation.

The second fresh root included empty `Directory.Build.props`,
`Directory.Build.targets`, and `Directory.Packages.props` at its top level to
stop those inherited settings for generated fixtures. It exited 1:
**1,285 passed, 1 failed, 24 skipped** across seven assemblies. The sole
failure was `GetStatusAsync_ReadsCurrentSvnWorkingCopyWhenAvailable`: `svn`
was unavailable, and the probe threw `VersionControlClientNotFoundException`
instead of being marked inconclusive. The run logged 32 NU1701 lines and two
framework-support warning lines; no warnings were suppressed. The root
sentinels and workspace location are test-environment differences and do not
prove that every fixture is equivalent to one outside the workspace.

Both owned roots were removed after Linux process/command-line/open-path and
Windows command-line checks found no references; process inspection is
subject to permissions and races. No product source was edited for those two
attempts. Neither captured a before/after source hash inventory; the preceding
Windows pass likewise lacked one.

The optional SVN probe's fixture was then corrected: `SvnCommandRunner` wraps
a missing executable in `VersionControlClientNotFoundException`, so the test
now marks that environment-dependent integration test inconclusive for that
specific exception. Product behavior was not changed and `svn` was not
installed. The focused Windows/net10 `SvnVersionControlServiceTests` run
passed **5/5**; `dotnet format whitespace` with `--verify-no-changes` passed
for the changed test file. Its build emitted 26 NU1701 lines and two existing
net8/net9 framework-support notices, but no CS compiler warnings; nothing was
suppressed.

A fresh full WSL Ubuntu 26.04/.NET SDK 10.0.404 net10 run used
`/tmp/aa98-fullsuite-linux-svnfix-20261202-84671c27` for both artifacts and
test temporary files, outside the workspace tree. It completed across seven
assemblies with **1,288 passed, 0 failed, 22 skipped**, exit 0. The optional
`GetStatusAsync_ReadsCurrentSvnWorkingCopyWhenAvailable` integration test was
skipped because `svn` is absent. The run logged 32 NU1701 lines and two
net8/net9 framework-support notices; warnings were not suppressed. A before/
after selected source/config inventory (C#, AXAML, project/solution and
build/configuration manifests; excluding `.vs`, `bin`, and `obj`) had the
same aggregate SHA-256,
`8ba4c5761ce2ab278c26c33b8cea45a67d5126c7a9453810e84183dad1f3a1ad`.
Documentation, resource files and other non-listed inputs were not part of
that inventory, so it is not a hash of the entire repository.
Reproducible test invocation from the repository root:

```bash
root=/tmp/aa98-fullsuite-linux-svnfix-20261202-84671c27
mkdir -p "$root/tmp" "$root/results"
export PATH=/home/mir/.dotnet:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
export TMPDIR="$root/tmp"
export TMP="$TMPDIR" TEMP="$TMPDIR" MSBUILDDISABLENODEREUSE=1
bash tools/build/dotnet-isolated.sh test AA98_AvlnCodeStudio.slnx \
  --framework net10.0 --disable-build-servers -m:1 -p:RestoreFallbackFolders= \
  "-p:HostArtifactRoot=$root" --results-directory "$root/results" --nologo
```

Transcript: `tools/ReleaseAcceptance/linux-net10-fullsuite-svnfix-20261202.log`.
The owned root was removed after Linux process and open-file checks found no
users, and absence was verified. The Linux net10 solution test gate now passes
for the captured code/config inventory; this does not establish a whole-repo
immutable snapshot or a full release pass. Linux net8/net9 and physical
accessibility remain open. The narrower Windows Workbench project-debug smoke
has since passed with a checksum-verified adapter; the previous Windows
full-suite result still has no source inventory.

### Linux path acceptance follow-up (2026-12-02)

The AXAML Path-preview filter was rerun on WSL Ubuntu 26.04 with .NET SDK
10.0.404 using a fresh native `/tmp` root for both `HostArtifactRoot` and
`TMPDIR`; unlike the prior workspace-root attempt, this run used no empty
MSBuild/NuGet sentinel files and no CLI `--artifacts-path` option. All three
selected tests passed:
`PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSources`,
`ShapePreview_AppliesOnlyValidatedStaticStrokeDashArrays`, and
`ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwise`.
Exit code was 0. The filtered C#/AXAML/project/build/JSON source inventory had
the same before/after SHA-256,
`8ba4c5761ce2ab278c26c33b8cea45a67d5126c7a9453810e84183dad1f3a1ad`;
documentation, resources and other excluded file classes are not covered.
The build emitted 26 NU1701 lines and two net8/net9 framework-support notices,
with no CS compiler warnings and no warning suppression. The root was removed
after process and open-file checks reported no references, and its absence was
verified. Reproduction from the repository root:

```bash
root=/tmp/aa98-path-preview-net10-outside-20261202-84671c27
mkdir -p "$root/tmp" "$root/results"
export PATH=/home/mir/.dotnet:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
export TMPDIR="$root/tmp" TMP="$root/tmp" TEMP="$root/tmp" MSBUILDDISABLENODEREUSE=1
bash tools/build/dotnet-isolated.sh test AA98_AvlnCodeStudio.Tests/AA98_AvlnCodeStudio.Tests.csproj \
  --framework net10.0 --disable-build-servers -m:1 -p:RestoreFallbackFolders= \
  "-p:HostArtifactRoot=$root" --results-directory "$root/results" --nologo \
  --filter 'FullyQualifiedName~PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSources|FullyQualifiedName~ShapePreview_AppliesOnlyValidatedStaticStrokeDashArrays|FullyQualifiedName~ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwise' \
  '--logger:console;verbosity=normal'
```

Transcript: `tools/ReleaseAcceptance/linux-net10-path-preview-20261202.log`.

The separate Linux path-identity filter completed with 4 passed, 1 skipped,
0 failed. Its case-alias test was skipped because case-insensitive alias
identity cannot be meaningfully established on the native case-sensitive
`/tmp` filesystem. The run logged 26 NU1701 lines and two framework-support
notices, with no CS warnings. Its selected inventory comparison was affected
by generated `obj.net` files from the concurrent workspace-root Path-preview
run, so it does not establish an unchanged source inventory. The targeted
Linux cases do exercise native case-sensitive temporary paths, but do not
prove NTFS case-sensitive-directory behavior or case-insensitive non-Windows
filesystem behavior. Transcript:
`tools/ReleaseAcceptance/linux-path-identity-20261202.log`.
The later parent-owned Path-preview rerun above used `/tmp`; the earlier
agent-owned workspace root was confirmed absent. Neither focused path result
is a full-suite or release acceptance.

### Windows Fleet batch: RAD HelpText and C# framework snapshots (2026-12-02)

**RAD designer capability:** Added literal editing for
`TextBox.AutomationProperties.HelpText` with a 256-character bound and
control-character rejection. Binding/resource expressions, qualified or
property-element sources remain read-only; the value stays out of inert
preview rendering. The capability/catalog, validation and undo/redo tests
passed **4/4** on net10.0 using SDK 10.0.403. Targeted whitespace formatting
passed for the other changed C# files; the full check reports 254 pre-existing
whitespace diagnostics in untouched lines 1768-2098 of
`AxamlPreviewService.cs`. No warning suppression was added. Component contract
is documented in `AA98_AvlnCodeStudio.AxamlDesigner.UI/README.md`.

**C# multi-TFM reference negotiation:** A selected TFM now applies only to
the chosen root project; MSBuild continues to negotiate referenced projects'
compatible TFMs. Unsaved reference source is overlaid on each negotiated
snapshot without saving files. The two focused regressions
`LanguageOperations_ApplyUnsavedReferenceSourcesInEachSelectedFramework` and
`LanguageOperations_UseExplicitTargetFrameworkAcrossSharedSnapshot` passed
individually on net10.0 with SDK 11.0.100. The related
`RefreshProjectContextAsync_RefreshesReferencingFrameworkSnapshots` follow-up
also passed individually (1/1). These exercise net9/net10 selection and a
netstandard2.0/net10 reference. The service contract is documented in
`AA98_AvlnCodeStudio.UI/Services/README.md`.

An independent SDK 10.0.403 rerun of the two C# tests did not complete: after
the VSTest host started, the run remained active for more than ten minutes
without further reported progress. At manual stop, the runner reported one
passed test and aborted overall. This is an incomplete testhost run, not a
product test failure, and it is not assigned the same cause as the older-target
protocol failures without diagnostics.
SDK 11.0.100 isolated reruns of each test completed successfully. Restores
still report existing NU1701 compatibility warnings for Microsoft.Build and
Microsoft.IO.Redist and target-support warnings for Microsoft.Extensions
11.0.0 on net8/net9; no CS compiler warnings were observed in the focused
net10 runs. No warnings were suppressed.

**MTP lifecycle audit:** No stale-identity or cancellation defect was
reproduced. Fifteen controlled tests passed, including exact opaque-UID
selection, structured result handling, and cancellation during discovery with
client shutdown. Source review confirms selected execution re-discovers cases
and requires exactly one UID match. No product or component README change was
warranted; the audit is recorded here and in the corresponding todo. Existing
package/target warnings and a dotnet-format workspace-load warning remain
recorded there.

**RAD accessibility editor increment:** Added sample-backed
`TextBox.AutomationProperties.Name` literal editing beside the existing
`HelpText` editor. Values are limited to 256 characters without control
characters; bindings, resources, qualified attributes and property elements
remain read-only. The value is deliberately omitted from inert preview
properties; source edits participate in undo/redo. Focused Windows net10 tests
passed **5/5**, covering literal validation, escaping, source guards,
capability reporting, and undo/redo. `dotnet format whitespace --verify-no-changes`
passed for the six changed C# files, with workspace-load warnings. Existing
NU1701 Microsoft.Build/Microsoft.IO.Redist and net8/net9
DependencyInjection.Abstractions 11.0.0 target-support warnings remained
visible; no warning suppression was added. The TRX and evidence details are in
`tools\ReleaseAcceptance\rad-automation-name-20261202c`. This focused result
does not close Linux, physical accessibility, or full-solution acceptance.

These focused results do not close the broader release gates: net8/net9 test
execution, physical accessibility, and integrated RAD acceptance remain
separate. The narrower Windows Workbench project-debug smoke has since passed;
it does not close the full platform/runtime matrix.

### Debugger event subscriber isolation (2026-12-02)

`NetCoreDbgDebugSessionService` now invokes each `SessionEventReceived`
subscriber independently; a throwing callback is traced and cannot interrupt
the DAP event reader or prevent later subscribers from running. The net10
debugger-session class passed **9 tests with 2 optional integrations skipped**,
including the regression with a throwing subscriber followed by a handler that
signals receipt. The TRX is under
`tools\ReleaseAcceptance\debugger-event-isolation-20261202c`. Existing
dependency-compatibility warnings remain; no warnings were suppressed. Other
debugger targets and live Workbench acceptance remain open.

### Workbench PID attach lifecycle regressions (2026-12-02)

Added focused view-model coverage for attach-start failure reporting and busy
state release, plus stale-context cleanup failure retaining the late session as
active and stoppable. Existing positive/invalid PID, success-status, and
selection-change cleanup cases remain covered. The isolated Windows net10 run
passed **9/9**; TRX:
`tools\ReleaseAcceptance\workbench-pid-attach-20261202c\WorkbenchPidAttach-net10.trx`
(SHA-256
`98A2466CEB1F19D7E959AC77532F61B34F6A0DB500A32FF6EB0FCAB9D1C17608`).
The failed first build attempt exposed unrelated in-progress MTP source syntax
errors; a no-restore retry built and passed. Thirteen existing NU1701 warning
instances remain visible and unsuppressed. No product debugger code or targets
changed; this is not live DAP acceptance.

### Live Windows PID attach acceptance (2026-12-02)

The established `AttachSession_StopsAtBreakpointAndDetachesWithoutKillingTarget`
integration test passed on Windows/net10 (**1 passed, 0 failed, 0 skipped**).
The official Samsung/netcoredbg 3.2.0-1092 Windows x64 archive was staged in
`CSharp\Temp` and SHA-256 verified against the published
`3c410a45fa502415203a94fcb88654af65bf8e3dac158a5527a722e7a6b9274a`. Its
reported adapter version was `3.2.0-1 (9744e1f, Release)`. The path was
provided through `AVLN_NETCOREDBG_PATH` only to the isolated test process; no
global PATH/environment or debugger/security policy changed.

The test built and owned its temporary debuggee, attached by PID, reached a
breakpoint, read a stack frame, detached, asserted the target remained alive,
then released it and verified exit code 0. No unrelated process was used or
terminated. SDK 11.0.100; 26 visible `NU1701` lines and two existing
net8/net9-support warning lines; no compiler-warning lines and no suppression.
TRX SHA-256
`35B46A3F695023766602D40F4BE53C76A3D06D5CC461FD1DF8AD28117F7F244B`;
console log SHA-256
`FE124EA95C75D23D7AFB2A9ADA8D18270A04DBD150189B3A9DBADA5D947973EE`.
The isolated test/build root and adapter staging root were removed after
inspection. The earlier missing-adapter attempt was skipped before child
creation and is superseded. This component test does not complete the separate
full Workbench project-launch smoke or physical accessibility gate. Details:
`tools\ReleaseAcceptance\workbench-pid-live-smoke-20261202c\README.md`.

### Live Linux PID attach acceptance (2026-12-03)

The same real `AttachSession_StopsAtBreakpointAndDetachesWithoutKillingTarget`
integration passed on WSL Ubuntu 26.04.1 with .NET SDK 10.0.404 and the
existing NetCoreDbg 3.2.0-1 (**1 passed, 0 failed, 0 skipped**). It attached
to the test-owned debuggee, hit a source breakpoint, read a stack trace,
detached, asserted the target was still alive, then released it and verified
exit code 0. No unrelated process was used or terminated.

The run used `tools/build/dotnet-isolated.sh` with a fresh native `/tmp`
artifact root. Restore/build emitted 28 warning instances (26 NU1701 and two
net8/net9 framework-support warnings), with no test-run warnings or build
errors. SHA-256: console log
`A7F92864029C52721A12C853142DD355FFE4FAA19E99A8B9F979ADC6FE3626F0`,
TRX
`0E999AAE600561F8B92E6ABE48C3B4C540F0127604265ED29C488C722C37532D`,
invocation
`3697203D657855C3256ED4A35B8076561F800D269B4DD47806DF9415E2707F97`.
The isolated root was checked absent after confirming no acceptance/debugger/
target processes remained; `/tmp` returned to 0% usage. The successful Linux
restore/build, together with the separate MTP full-project fixture run,
exercises the external `Workbench.Builder.Core` path in the current
`IsolatedArtifacts.props` configuration. These are focused component/test
graph checks, not full-solution or physical accessibility acceptance. The
separate Windows Workbench project-debug smoke is documented independently.
Evidence: `tools\ReleaseAcceptance\debug-pid-linux-20261203`.

### Multi-file partial-commit rollback regression (2026-12-02)

Added a deterministic interleaving test where the second target changes
externally after the first file commits. The operation reports the conflict,
rolls the first file back, preserves the external edit, and adds no undo/redo
history. The focused net10 test passed **1/1**; its TRX is under
`tools\ReleaseAcceptance\rad-safe-changes-20261202c`. This does not close the
broader RAD integration and acceptance gates.

`Prepare_RejectsFileTargetsThatContainOtherTargets` additionally verifies that
preparation rejects a file/directory-ancestor conflict in either proposal
order. A fresh isolated net10 run passed **2/2**, with no failures or skips and
no `CS0579`. Transcript:
`D:\Projekte\CSharp\Temp\rad-safe-changes-verify-20261202c.log`, SHA-256
`B2C39158796A0AAE0DD9747A726759EA3996DBC7C14AC8BEB8154BCA538DA6F8`.
Dependency-compatibility and net8/net9 support warnings remained visible and
were not suppressed. This focused regression does not close broader RAD
integration or acceptance.

### MTP selected-case cancellation regression (2026-12-02)

Added a test for exact selected-UID forwarding, cancellation propagation,
skipping graceful client exit, and guaranteed client shutdown. A retained
no-build TRX reports **17/17 passed**, but the loaded assembly cannot be
verified against the changed source snapshot. Fresh builds were blocked by
duplicate generated assembly attributes from unowned literal `$root`
directories; those were left untouched. Treat the TRX under
`tools\ReleaseAcceptance\mtp-run-cancellation-20261202c` as reported but
unverified source-build evidence. MTP full-project execution/debugging,
external adapters and simultaneous-process debugging remain open.

### Opt-in MTP full-project test execution (2026-12-02)

The Test Explorer now offers session-only opt-in for unfiltered MTP
`RunTestsAsync()` execution; VSTest remains the default. Fresh MTP discovery
establishes the action UID set, and every discovered action must receive a
recognized final state before a summary is returned. Results preserve opaque
IDs, per-case outcomes, available failure details, cancellation, and client
shutdown. Empty discovery and incomplete results fail explicitly. A real
two-test MSTest/MTP fixture verifies the unfiltered operation, alongside
focused aggregation, cancellation, cleanup, Workbench routing, and DI tests.

The isolated Windows net10 run passed **24/24**, including the real fixture.
TRX: `tools\ReleaseAcceptance\mtp-full-project-run-20261202c\mtp-full-project-run.trx`,
SHA-256
`7ADFCC4621D0889E375B22DA50DA774EC7392816D39DA97AB90EF49B7AB3DAC5`.
The final log has 26 NU1701 and two .NET 8/.NET 9 framework-support warning
instances, no compiler warnings, and no suppressed warnings. A CS8600 warning
from an earlier focused build was corrected before the final run. See the
Testing component and acceptance README for the command and retained logs.
MTP debugging, adapters outside the project, and simultaneous multi-process
debugging remain unsupported; broader Test Explorer acceptance remains open.

After targeted whitespace formatting checks across Testing, Workbench, and
test projects, an independent parent verification rebuilt the isolated test
assembly and reran the complete 24-test selection with `--no-build --no-restore`:
**24/24 passed**. TRX:
`D:\Projekte\CSharp\Temp\dotrush-mtp-full-project-run-parent-verify-20261202c\results-24\mtp-full-project-run-parent-verify.trx`,
SHA-256
`3A7034634E3D6721211C4A8C9BC265B9ADC04CF1CD92EDD35A4986F3DA785B5F`.

The follow-up added `error` and `timed-out` aggregate outcome regressions,
including failure-count, case-label, and fallback-diagnostic assertions. A
fresh isolated run passed **26/26**, with the new cases included. TRX:
`D:\Projekte\CSharp\Temp\dotrush-mtp-outcome-mapping-verify-20261202c\results\mtp-outcome-mapping.trx`,
SHA-256
`67E1F42421FAC02B83E66C844F04268B1BE22CBBE292E928B143A2D824C819E8`.
The run retained 26 NU1701 and two net8/net9 support warnings, no compiler
warnings, and no suppressions. Targeted whitespace verification passed.

### Linux MTP full-project acceptance (2026-12-03)

The real `MtpServerModeTestServiceTests.RealMtpFixture_DiscoversRunsSelectedCaseAndWholeProject`
integration passed **1/1** on WSL Ubuntu 26.04.1 with .NET SDK 10.0.404.
The fixture covered MTP discovery, exact selected-case execution, and
unfiltered whole-project execution. It ran through
`tools/build/dotnet-isolated.sh` with a unique native `/tmp` artifact root;
the Linux build also restored and built the external
`Workbench.Builder.Core` project using the current isolated-path configuration.
The transcript reports 13 NU1701 warnings, two net8/net9 framework-support
warnings, and no build errors. No product code changed.

Evidence and hashes are in
`tools\ReleaseAcceptance\mtp-linux-full-project-20261203`:
`exact-test.log` SHA-256
`03e9d31919a6d9bbfa3082cddc730107a1e85cf95889002cd73c84105ad37b07`,
TRX SHA-256
`0475aaacc9c0b22dfe51c7ba403643ac7d3eca0f199b158a6344a2eda9068e4c`.
The isolated root was removed and verified absent. This is one real MSTest/MTP
net10 fixture, not MTP-debugging support, arbitrary-adapter compatibility, or
a full solution/release acceptance.

### RAD TextBlock AutomationProperties.LiveSetting (2026-12-02)

The designer now offers `Off`, `Polite`, and `Assertive` for the
sample-backed `TextBlock.AutomationProperties.LiveSetting` source property.
Literal validation, ambiguous qualified/property-element source guards,
inert-preview omission, and undo/redo tests were added. The archived TRX
reports **2/2 passed**, but its first run used the malformed literal `$root`
artifact path and is not clean-isolation evidence. A corrected isolated
invocation and an independent parent retry both stopped before tests executed:
the external `Avln_ImageEditor.Controls` project reports duplicate generated
assembly attributes (`CS0579`) in shared build inputs. Existing NU1701 and
net8/net9 target-support warnings remained visible; no warnings were
suppressed. No Linux or physical accessibility acceptance was performed.

The implementation agent reports removing 46 malformed literal `$root`
artifact directories. That cleanup was not independently audited against the
earlier workspace handoff identifying existing `$root` trees as unowned. No
additional shared-root cleanup was performed. Full evidence and logs are under
`tools\ReleaseAcceptance\rad-live-setting-20261202c`; this focused RAD change
remains unverified by a successful fresh build and does not close the palette
or release gates.

### Windows net10 full-suite follow-up blocked (2026-12-02)

The unfiltered solution run after the HelpText and C# multi-TFM changes did
not complete. Windows 10.0.19045 x64 used SDK 11.0.100, pinned with a
`global.json` in the working directory. `DOTNET_ROLL_FORWARD=LatestPatch`
selected Microsoft.NETCore.App 10.0.15: the main testhost's loaded
`coreclr.dll` and `hostpolicy.dll` were observed under that version. This
roll-forward setting does not hard-pin a patch on a future machine. Some
fixture subprocesses explicitly used SDK 10.0.403.

The final attempt used a short, fresh physical workspace root, with TEMP and
TMP under its `f` directory and empty `Directory.Build.props`,
`Directory.Build.targets`, and `Directory.Packages.props` there to prevent
fixture inheritance. Node reuse was disabled. From that root:

```powershell
& 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\tools\build\dotnet-isolated.ps1' test 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\AA98_AvlnCodeStudio.slnx' --framework net10.0 --disable-build-servers '-m:1' '-p:HostArtifactRoot=D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\ac3c28e65' --results-directory 'D:\Projekte\CSharp\Avalonia_Apps\AA98_AvlnCodeStudio\ac3c28e65\r' --nologo '--logger:trx' --blame-hang --blame-hang-timeout 5m --blame-hang-dump-type none
```

Exit was **1** after the five-minute hang collector aborted the main testhost.
The seven TRX files record **671 passed, 0 failed, 6 skipped**, but those are
partial results, not full-suite totals: the main assembly stopped at 577
passed and 2 skipped. The collector identifies
`LanguageOperations_ApplyUnsavedReferenceSourcesInEachSelectedFramework` as
running at termination; the preserved sequence marks it `Completed="False"`.
This does not establish the underlying cause. It had passed individually in
the earlier SDK 11 focused run. No assertion failure was reported in this
attempt. There were 32 NU1701 warning lines and two net8/net9
Microsoft.Extensions 11.0.0 framework-support notices, without warning
suppression.

The 597-file selected workspace C#/AXAML/project/build/JSON/config inventory
had the same before/after manifest SHA-256
`83CA78F3ED057C2752E5FFEE43D2949C0D3DEB34474EF2EAC050144128CD0065`.
It excludes generated/output directories, documentation, resources and
referenced sibling projects, and does not prove no transient changes.
The seven TRX files, sequence, SDK pin and before/after inventories are
preserved under
`tools\ReleaseAcceptance\windows-net10-fullsuite-20261202c-evidence`; their
SHA-256 hashes were checked after copying. During cleanup, a fixture directory
was locked. Process inspection found ten orphaned SDK 10.0.403 MSBuild nodes
created during this run (all shared the exited parent PID 11832); their
command lines did not include the artifact root. After verifying their
executable, parent, and creation time, those exact PIDs were stopped and the
generated 4.3 GB root was removed. Transcript:
`tools\ReleaseAcceptance\windows-net10-fullsuite-20261202c-short.log`.

Two preliminary attempts are also preserved. An initial command failed before
testing with MSB1031 because PowerShell split unquoted `-m:1`. A junction-path
run encountered reparse-point fixture failures; a physical-path retry avoided
those but four reported tests hit Windows path-length limits. Both were
manually stopped with the main assembly incomplete. Their logs are
`windows-net10-fullsuite-20261202c-5a3a6364.decoded.log`,
`windows-net10-fullsuite-20261202c-retry.decoded.log`, and
`windows-net10-fullsuite-20261202c-physical.log` under
`tools\ReleaseAcceptance`. Their generated artifact roots were removed after
checking that no associated test/build processes remained; the transcripts
retain the command and failure details. These results do not establish
Windows net10 full-suite or whole-repository release acceptance.

### C# multi-TFM suite-hang follow-up (2026-12-02)

A filtered `CSharpSyntaxDiagnosticServiceTests` run reproduced the five-minute
timeout at
`LanguageOperations_ApplyUnsavedReferenceSourcesInEachSelectedFramework`.
Its partial TRX had 8 passed, 1 failed and 2 not-executed; the separate failure
was `AnalyzeAxamlMvvmAsync_ResolvesViewModelFromBuiltCommunityToolkitProject`
receiving NU1008 because this reproduction root lacked empty
`Directory.Packages.props` shielding. The sequence marked the multi-TFM test
incomplete. Ten SDK 10.0.403 MSBuild workers were left after the aborted
testhost; they were verified against the run's parent PID and creation time,
stopped by exact PID, and the owned root was removed.

The test fixture runner now disables build servers, disables MSBuild node
reuse, and uses `-m:1` for `restore`/`build` fixture commands. The immediately
preceding explicit-framework test and the previously incomplete test passed
2/2 in a fresh isolated net10 run with empty workspace props and package props.
Warnings remained visible. The passing TRX and transcript are retained under
`tools\ReleaseAcceptance\csharp-multitfm-fixed-20261202c`; the initial
reproduction evidence is under
`tools\ReleaseAcceptance\csharp-multitfm-hang-repro-20261202c`. The full
solution was not rerun, so Windows full-suite acceptance remains open.

A subsequent run of the complete `CSharpSyntaxDiagnosticServiceTests` class
passed **22/22 executed tests**, with **4 skipped** and **0 failed** (26 total),
using Windows net10 and SDK 11.0.100. All four skips are the existing
case-sensitive-path tests on Windows. The TRX is retained as
`tools\ReleaseAcceptance\csharp-multitfm-fixed-20261202c\CSharpSyntaxDiagnosticServiceTests-net10.trx`
(SHA-256 `875473031861B3DB4942F1E13A18C6E49FA0DE0920A1667614F7500FDC5BE772`).
The main test assembly ran with `--no-build --no-restore`; fixture commands
still perform their own restore/build. Consequently this run does not establish
that those fixture builds emitted no warnings: the helper only includes their
captured output in an assertion on failure. No warnings were suppressed. A
single SDK 11.0.100 `VBCSCompiler.exe` remained after the run with its parent
already exited; after verifying its identity and the absence of reparse points,
the exact process was stopped and the isolated artifact/temp root was removed.
This class-level result narrows the regression but does not replace a complete
Windows net10 solution run; full-suite acceptance remains open.

### Windows net10 solution retry blocked by external duplicate attributes (2026-12-02)

A fresh unfiltered Windows/net10 solution run used SDK 11.0.100 and an isolated
`HostArtifactRoot` under `CSharp\Temp`. It exited with code 1 before completing
the solution test graph: the external `Avln_ImageEditor.Controls` project
reported nine `CS0579` duplicate generated assembly attributes. Six assemblies
had already completed with **95 passed, 4 skipped and 0 test failures**; these
partial results are not a solution-suite pass. The run logged 32 existing
`NU1701` warnings and two other warning lines without suppression. The exact
owned artifact root was removed after confirming no process referenced it;
unowned literal `$root` directories were not touched. Transcript:
`tools\ReleaseAcceptance\windows-net10-fullsuite-20261202c.log` (SHA-256
`DB58BFE6A7BEC7D91F9A4387AE754C0397A9EA0E1B4CC0ABA661717EA568E974`).

This independently reproduces the build blocker seen while verifying
`TextBlock.AutomationProperties.LiveSetting`, but does not establish which
shared input causes the duplicate attributes. Do not clean unowned roots to
force a pass. Identify the external project's compile inputs and the ownership
of any conflicting artifacts before a fresh focused or full-suite retry.
Windows full-suite, Linux LiveSetting, physical accessibility and release
acceptance remain open.

The proposed filtered test-project rerun is not an isolated workaround:
`AxamlPreviewServiceTests` and `AxamlDesignerViewModelTests` contain the two
LiveSetting cases, but both belong to the omnibus
`AA98_AvlnCodeStudio.Tests` project. That project references
`AA98_AvlnCodeStudio.UI`, which directly references the external
`Avln_ImageEditor.Controls` project. A test filter does not remove that build
dependency; `BuildProjectReferences=false` would rely on prebuilt outputs and
would not verify a fresh graph. No such bypass was run or accepted as evidence.
Re-run the focused tests only after the external compile-input blocker is
resolved.

A separate isolated build of `AA98_AvlnCodeStudio.Model.csproj` for net10
passed with **0 warnings and 0 errors**. Its log is
`tools\ReleaseAcceptance\rad-live-setting-20261202c\model-build-net10.log`
(SHA-256 `5435ACC4A50E4407559C504976A14D8490E4E8756136875C8E2151528EDBE4DF`).
This verifies the Model project compiles, but does not verify the test sources,
the complete reference graph, or LiveSetting behavior in a test run.

### Resolution of generated image-editor inputs and net10 verification (2026-12-02)

The duplicate inputs came from two stale generated C# files under the external
`Avln_ImageEditor.Controls\$root\obj.net` tree. Its project excluded `obj\**`
but not the nested `obj.net` tree. The project now excludes `**\obj.net\**`
from `Compile`, `EmbeddedResource`, and `None`; existing edits in the external
project were preserved. MSBuild item evaluation changed from two matching
`Compile` items to zero. Evaluation also found zero such items in the external
Host and Controls.Tests projects. No unowned `$root` directory was deleted or
modified.

Fresh isolated net10 verification then passed:

- `Avln_ImageEditor.Controls.Tests`: **120 passed, 0 failed, 0 skipped**.
  Transcript: `tools\ReleaseAcceptance\rad-live-setting-20261202c\image-editor-controls-net10-test-after-objnet.log`
  (SHA-256 `6F773183FD734CEF43D21B7C857BDE95A34209C027A71ED5629AE4B474C2A498`).
- The normal isolated-wrapper build of the full
  `AA98_AvlnCodeStudio.Tests` reference graph passed both focused
  `TextBlockAutomationLiveSetting` tests: **2 passed, 0 failed, 0 skipped**;
  no `CS0579` remained. The 24 visible warnings were all existing `NU1701`
  warnings. Transcript:
  `tools\ReleaseAcceptance\rad-live-setting-20261202c\live-setting-focused-net10-after-objnet.log`
  (SHA-256 `9AB96D414C5814F01CA091096B8436B1743159E9B2A2E3A3E8F7A3CE82E19179`).
- A fresh isolated Windows/net10 solution run completed all seven test
  assemblies with **1,305 passed, 0 failed, 16 skipped** (1,321 total), also
  with no `CS0579`. The 34 unsuppressed warning lines comprised 32 `NU1701`
  warnings plus two existing .NET 8/.NET 9 framework-support notices for
  `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.0. Transcript:
  `tools\ReleaseAcceptance\windows-net10-fullsuite-after-objnet-20261202c.log`
  (SHA-256 `664A0A50E4754B3FB2017950936055E389238413A0075813C8CD126E3DF17636`).

Both owned temporary artifact roots were removed after confirming that no
build/test process referenced them; the archived logs were preserved. These
results close the Windows/net10 build and LiveSetting test blocker, but do not
cover Linux, physical accessibility behavior, or the remaining release gates.

### Windows Workbench project-debug smoke cleanup retry (2026-12-03)

The first real Windows/net10 `WorkbenchDebugSmoke` run completed inspection,
project build, entry stop, source breakpoint, stack/local inspection,
step-over, continue and stop, then failed with an `IOException` while
recursively deleting its temporary fixture (exit `-532462766`). Its build
also emitted two AVA2003 warnings for unchecked Avalonia lifetime casts.
`tools\WorkbenchDebugSmoke\Program.cs` now checks both desktop lifetimes with
type patterns and retries transient fixture-cleanup `IOException`s at most
20 times with 250 ms delays; persistent cleanup failures still propagate.

The clean retry used SDK 11.0.100, a fresh external `HostArtifactRoot` and
`TEMP`/`TMP`, and the official checksum-verified Samsung NetCoreDbg
3.2.0-1092 Windows x64 adapter. The same full Workbench debug sequence passed,
the fixture was removed, and the process exited 0. The retry transcript
contains no AVA2003 or compiler-warning diagnostics; existing NU1701 and
net8/net9 framework-support warnings remain unsuppressed. No unrelated process
was stopped. The successful retry artifact root and adapter staging root were
removed and verified absent. The first failed attempt's owned root remains
partially present because its synthetic `Debuggee` directory is locked. No
matching debuggee process or process command line referencing the root was
found; Windows Restart Manager could not enumerate the lock owner (access
denied). The root was retained rather than force-deleted. A later cleanup
attempt verified the archived console-log SHA-256 and found no relevant process
reference; the root was removed and verified absent without stopping any
process.

Transcripts and hashes are preserved in
`tools\ReleaseAcceptance\workbench-project-debug-win-20261202c\README.md`:
the failed attempt SHA-256 is
`66C6D907500CF03250B0700D9A8061F93DCC551AD2BF2D776BB746E2F98EAA78`, and
the passing retry SHA-256 is
`B1527C65B5CD90E1D38D098A9DFACC4DC5876E4D910390F0029E0905AFCDC5E5`.
The Windows Workbench project-launch smoke passes, and both owned smoke roots
are now absent. Physical accessibility, the platform matrix, and overall
release gates remain separate.

### Current Windows net10 full-suite rerun (2026-12-03)

The current-candidate full solution run used the physical `D:\Projekte` path
and the isolated wrapper, but stalled in `AA98_AvlnCodeStudio.Tests` without
further log/TRX progress. The owned run was stopped safely; no normal suite
exit code or complete suite totals are available. Six completed TRXs contain
**97 passed, 0 failed, 4 skipped**; five additional skip messages had appeared
in the unfinished assembly but are not included in those counts. The partial
build emitted 32 unsuppressed NU1701 lines and no other warning codes in the
captured log. A selected 611-file source/config manifest matched before and
after at SHA-256
`EFFFF41B858341C44DB143F19F8A81723602C0D622B0FA7532717398510A3838`.

The isolated root is intentionally retained to preserve partial evidence;
process checks found no remaining process references. No unrelated process
was terminated. Exact command, TRX hashes, warning inventory, and cleanup
status are recorded in
`tools/ReleaseAcceptance/fleet-release-win-net10-rerun-20261203/README.md`.
This is an incomplete attempt, not a current-candidate pass. A read-only
follow-up found that the last visible test event was the skipped
`OpenDocument_DistinctCaseSensitivePathsOpenSeparateTabs` at `run.log` line
190. The log contains no per-test start event and the stalled main test
assembly produced no TRX, so the active test at the stall is not identifiable.
See `tools/ReleaseAcceptance/fleet-win-suite-hang-review-20261203/README.md`.

### Current WSL Linux net10 full-suite rerun (2026-12-03)

The current full solution run passed **1,315 tests, failed 0, skipped 22**
(1,337 total) across seven assemblies on WSL Ubuntu 26.04.1/.NET 10.0.404;
exit code 0. `GetStatusAsync_ReadsCurrentSvnWorkingCopyWhenAvailable` was
skipped because `svn` is absent, as expected by the corrected optional probe.
The output contains 32 unsuppressed NU1701 lines and no other warning codes.
No product or test source was changed.

The parent used the existing user-local SDK
`/home/mir/.dotnet/dotnet` and the physical checkout
`/mnt/d/Projekte/CSharp/Avalonia_Apps/AA98_AvlnCodeStudio`; a fresh native
`/tmp` root isolated artifacts and fixture temporaries. The root and results
directory were absent after the wrapper run, and no TRX remained. The retained
console log is
`tools/ReleaseAcceptance/fleet-release-linux-net10-rerun-20261203/parent-linux-net10.log`,
SHA-256
`6C59F344EFA7220443E93C6B91AAEDE5198205DEF7A131FB27812D831B30BDD6`.
No before/after source inventory was captured.

### Windows main-assembly blame-hang diagnostic (2026-12-03)

A focused `AA98_AvlnCodeStudio.Tests` net10 run with detailed console logging
and VSTest `--blame-hang-timeout 5m --blame-hang-dump-type none` completed
without reproducing the stall: **1,180 passed, 44 failed, 12 skipped** out of
1,236; exit 1. No blame sequence or memory dump was produced. This does not
identify the earlier active test, and the diagnostic is not a pass.

The invocation used `C:\Projekte`, a junction to `D:\Projekte`, and put
`TEMP`/`TMP` under the repository. Reparse-point guards rejected some
configuration/vault/artifact paths; generated temporary projects inherited
central package management and failed with NU1008; other failures involved
artifact paths and missing directories. Not all failures were individually
attributed, so these results are not comparable to the prior physical-path
full-solution run and do not demonstrate a product regression. The log retained
26 unsuppressed NU1701 lines. Exact command and hashes are in
`tools/ReleaseAcceptance/fleet-win-main-hang-blame-20261203/README.md`.

Cleanup removed most of the task root, but 13 files (3,502,224 bytes) remain in
its VBCSCompiler analyzer cache. Restart Manager identified PID 20208 as a
holder; exclusive ownership was not established, so it was not terminated.
A single corrected focused rerun uses the physical `D:\Projekte` checkout and
external temporary directories; the prior locked files remain untouched.

### Corrected Windows physical-path main-assembly rerun (2026-12-03)

The one corrected `AA98_AvlnCodeStudio.Tests` net10 run used the physical
`D:\Projekte` checkout and an external `D:\Projekte\CSharp\Temp` root for
artifacts and test temporaries. It completed **1,224 passed, 0 failed,
12 skipped** (1,236 total), exit 0. The configured five-minute VSTest
per-test blame timeout did not trigger; there was no blame sequence or dump.
The run logged 26 unsuppressed NU1701 warning lines. The main-assembly stall
did not reproduce, but this focused run neither tests the full solution nor
identifies which test was active during the earlier full-solution stall.

The log/TRX hashes and command are recorded in
`tools/ReleaseAcceptance/fleet-win-main-physical-hang-rerun-20261203/README.md`.
Cleanup removed unlocked artifacts and temporary files. Twenty-nine files
(8,443,904 bytes) remain in the task's VBCSCompiler cache, held by PIDs 20256
and 20648; neither compiler server was stopped because it may be shared.
The prior diagnostic's 13 locked files and PID 20208 were left untouched.

### Current Windows net10 full solution rerun (2026-12-03)

The unfiltered solution run from the physical `D:\Projekte` checkout completed
successfully: **1,321 passed, 0 failed, 16 skipped** (1,337 total) across seven
test projects, exit 0. No stall occurred. The previously stalled
`LanguageOperations_ApplyUnsavedReferenceSourcesInEachSelectedFramework`
passed in 20 seconds. The configured ten-minute per-test blame timeout did not
trigger; no sequence or dump was produced.

The 966-file selected input manifest matched before and after at SHA-256
`352EB754B6B6298AC0478319746B148FDC5CA768758947E93D73DD3B7871F35D`.
This is evidence for the two inventory snapshots, not proof against transient
changes or all external inputs. The unsuppressed log contained 32 NU1701 lines
and two uncoded framework-support notices for `Microsoft.Extensions.DependencyInjection.Abstractions`
11.0.0 on net8/net9. The full command, per-project counts, seven TRX hashes,
console-log hash, inventory script and limits are in
`tools/ReleaseAcceptance/fleet-release-win-physical-fullsuite-rerun-20261203/README.md`.

The isolated artifact root was removed. Three analyzer files (834,000 bytes)
remain in the external temporary root, held by potentially shared compiler
PID 5468; it was not stopped. No old diagnostic root was touched. Together
with the current WSL net10 pass above, this completes the current-candidate
Windows and Linux net10 solution-suite reruns, but not the broader release
gate (older targets, Windows DAP availability, CI/release automation,
launch-profile ownership and physical accessibility remain open).

### WSLg Workbench architecture smoke; physical input remains blocked (2026-12-03)

The full Workbench architecture smoke passed on WSLg/Linux with .NET SDK
10.0.404 and Windows 10 Pro 19045/.NET SDK 11.0.100, including the standalone
designer host, safe image-preview checks, and screenshot capture. A first
Linux run exposed only a stale test expectation:
the smoke expected `not loaded`, while the existing safe preview fallback says
`unavailable`. The harness assertion was aligned with the actual fallback;
product behavior was not changed. Three unchecked Avalonia lifetime casts in
the smoke harness were also replaced with type checks. The initial Windows
invocation through `C:\Projekte` stopped before opening the app because that
path is a junction and the configuration safety guard rejects reparse-point
ancestors. The same smoke passed when run from the physical `D:\Projekte`
checkout.

Both passing retries exited 0 with 22 existing NU1701 warnings and two
net8/net9 framework-support notices each. They emitted no AVA2003 warnings. A
whitespace verification also reported existing unrelated formatting at
`Program.cs:2070` and `Program.cs:2794-2807`; those regions were not changed.
The passing log, failed assertion transcript, source hash, command, and
environment are recorded in
`tools/ReleaseAcceptance/linux-workbench-smokes-20261203/workbench-architecture-smoke-20261203.md`.

The separate real Windows binding workflow was not physically exercised:
genuine mouse/keyboard input was unavailable. Programmatic WSLg actions do not
close the physical-input or accessibility gate; evidence and limitation are
recorded in
`tools/ReleaseAcceptance/linux-workbench-smokes-20261203/linux-workbench-smokes-20261203-0200-84671c27.md`.

### Real MTP fixture through Workbench workflow (2026-12-03)

A focused Windows/net10 integration drove a real MTP fixture through the
actual `MainWindowViewModel` and `MtpServerModeTestService`; **1/1 passed**.
It confirms VSTest remains default, MTP is explicit opt-in, discovery,
selected-case and unfiltered project runs route through Workbench and propagate
results/status, and MTP cases are rejected for debugging. No product change was
needed. The isolated test build retained 28 unsuppressed warnings, and the
targeted whitespace check passed. Exact command, warning details, hashes and
scope limits are recorded in
`tools/ReleaseAcceptance/mtp-workbench-integration-20261203/README.md`.

### Real MTP Workbench cancellation (2026-12-03)

The real-fixture cancellation path through the Workbench passed **1/1** on
Windows/net10 and **1/1** on WSL Linux/net10. No product-code changes were
needed. Each isolated build retained 26 unsuppressed NU1701 and two
net8/net9 framework-support warnings; targeted formatting passed with a
workspace-load warning. Owned artifact roots were removed after process
checks. Exact commands, logs, hashes and cleanup evidence are recorded in
`tools/ReleaseAcceptance/mtp-workbench-cancellation-20261203/README.md`.
This focused result does not establish general adapter, debugger or release
acceptance.

### Real test-debug abort and Workbench cancellation (2026-12-03)

The real selected-test VSTest/NetCoreDbg abort returned
`OperationCanceledException`; Workbench mapped it to canceled status. The
combined integration run passed **3/3**, the controlled VSTest Error baseline
passed **1/1**, and Workbench cancellation-context tests passed **5/5**. The
combined build retained 28 unsuppressed warnings (26 NU1701 and two
net8/net9 framework-support notices); the targeted format check passed with
one workspace-load warning. A focused regression test was added, but no
product code changed.

Post-abort VSTest Error callbacks remain unobservable at the consumer: known
hosts are terminated before asynchronous `AbortTestRun`, and the cancellation
path exits before the run result reaches Workbench. This does not demonstrate
Error delivery after an abort. A task-owned VBCSCompiler analyzer-cache
directory at
`D:\Projekte\CSharp\Temp\debug-real-abort-20261203\temp\VBCSCompiler`
remains with 34 files after a targeted cleanup retry: no non-self process
command line referenced the path, but deletion was denied for an analyzer DLL.
No process was terminated and no handle owner was identified. Exact commands,
test identities, warnings, and retained evidence are recorded in
`tools/ReleaseAcceptance/debug-real-abort-20261203/README.md`.

### MSBuild package-target alignment (2026-12-03)

The Windows net10 warning graph traced `Microsoft.Build 18.12.2`,
`Microsoft.Build.Framework 18.12.2`, and `Microsoft.Build.Utilities.Core
18.12.2` to direct package references in the external
`CSharpBible\Data\Workbench.Builder\Workbench.Builder.Core` project. Under
SDK 11 that project targets net10 and net11. The 18.12.2 MSBuild packages
`Microsoft.Build` package has net11 and .NET Framework groups but no net10
group, so net10 selected .NET Framework assets; that group pulled
`Microsoft.IO.Redist 6.1.0`, which only provides net472 assets.
Roslyn `Microsoft.CodeAnalysis.Workspaces.MSBuild 5.12.0` declares
`Microsoft.Build.Framework 18.7.1` as the net10 dependency floor, and the
18.7.1 MSBuild package family supplies net10 assets.

The external builder now references MSBuild, Framework, and Utilities Core
18.7.1 only for net10 while preserving 18.12.2 for net11. The UI explicitly
uses the same 18.7.1 net10 compile assets with runtime exclusion and private
assets, as required by `Microsoft.Build.Locator`; its runtime therefore
continues to use the registered SDK MSBuild assemblies. The central Roslyn
5.12.0 pins, StringTools 18.12.2 pin, and net8/net9 targeting policy were not
changed. This is target-asset alignment to the declared net10 dependency,
not a blanket downgrade.

Verification on Windows SDK 11.0.100:

- Forced full-solution restore across all target frameworks succeeded.
  `Workbench.Builder.Core` assets resolve 18.7.1/net10 and 18.12.2/net11;
  the separate net11 restore/build succeeded with zero warnings.
- Full solution net10 build succeeded with zero errors. Its summary contains
  four warning identities: two `NU1701` identities on the preserved net8 path
  (`Microsoft.Build 17.14.28` and `Microsoft.IO.Redist 6.1.0`) plus the two
  unchanged DI.Abstractions 11.0.0 net8/net9 support notices. The captured
  build log repeats those diagnostics, producing four `NU1701` lines and four
  support-notice lines. The focused workspace/syntax test selection passed
  **50**, failed **0**, skipped **4**; its build/test log contains no warning
  lines.
- The external `Workbench.Builder.Core.Tests` net10 project was then restored,
  built, and tested in a separate artifact root: **108 passed, 0 failed, 0
  skipped**, exit 0. No compiler/build warning diagnostics were present.
  Transcript and TRX are retained under
  `tools/ReleaseAcceptance/fleet-msbuild-warning-alignment-20261203` with
  SHA-256 `75D8CA2F5055795742F49C22566F5D5D1E910C63575A759E9C5110F3844FE0B4`
  and `A841209D5D0DAD2620A3ACA3F284119E855F5FD8D48B5E715B843F3F6B64FF55`.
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
- Before alignment, the latest full Windows net10 solution test run passed
  1,321/0/16 across seven test projects and logged 32 `NU1701` lines plus two
  framework-support notices: 15 lines for `Microsoft.Build 18.12.2`, 15 for
  `Microsoft.IO.Redist 6.1.0`, and 2 for `Microsoft.Build 17.14.28`. The
  post-change full solution build no longer reports the 18.12.2/net10 fallback
  chain. The remaining NU1701 warnings belong to the unchanged net8 package
  branch; the DI.Abstractions notices remain unsuppressed.

Exact logs and TRX are retained under
`tools/ReleaseAcceptance/fleet-msbuild-warning-alignment-20261203`. This was a
focused package/build validation. A subsequent Windows net10 full solution run
passed **1,321, failed 0, skipped 16**, exit 0, across seven projects; its six
unsuppressed warning lines comprised four NU1701 and two target-support
notices. The selected 966-file input manifest was unchanged. Command, scope,
logs and TRX hashes:
`tools\ReleaseAcceptance\fleet-post-alignment-windows-suite-20261203-1610-r1\README.md`.
The post-alignment Linux full suite was not run because the agent's execution
restrictions prohibited creating the required external temporary roots;
preflight is in
`tools\ReleaseAcceptance\fleet-post-alignment-linux-suite-20261203-84671c27-preflight\README.md`.
The earlier Linux pass predates alignment and is not reclassified.

After the Windows full-suite run, credential ID validation was tightened to
reject malformed UTF-16 segments: the Windows and Linux providers otherwise
encode distinct malformed identifiers using the same replacement characters.
Valid Unicode identifiers retain their existing storage names; invalid IDs
are rejected without automatic migration. The regression failed before the
fix; afterward the Windows net10 secrets component suite passed 20/0/4 with
no warning diagnostics, and the changed-file whitespace check passed. See
`tools\ReleaseAcceptance\credential-id-unicode-20261203\README.md`.
Neither the full solution nor Linux was rerun for this later change.

PID attach cancellation now attempts a bounded DAP disconnect with
`terminateDebuggee: false` before disposing the adapter. Controlled fake
adapter regressions cover cancellation after attach acceptance and an
unresponsive disconnect: Windows net10 **3/3**, with existing NU1701 and
net8/net9 DI support warnings unsuppressed. No real debuggee was used and no
live-adapter acceptance was rerun. Details:
`tools\ReleaseAcceptance\debug-attach-cancellation-20261203\README.md`.

The MVVM generator and designer now support generated and newly edited
Avalonia binding markup under a custom AXAML default namespace, using
in-scope prefixes and respecting local shadowing. Namespace-aware detection
keeps generated expressions visible to the safety guard, analyzer and editor.
Windows net10 focused suites passed 277/277, followed by 243/243
preview/designer tests after the final adjustment. Generated and preview-created
fixtures compiled with Avalonia 12.1.5 and compiled bindings with zero warnings
or errors; existing dependency and formatter workspace warnings remained
visible. Earlier net8/net9 test hosts failed before discovery with
`System.Text.Json` `MissingMethodException`. No subsequent Linux, physical UI
or full-solution acceptance is claimed. Details:
`AA98_AvlnCodeStudio.Model\Workspaces\AxamlMvvmNamespaceResolutionRegression-20261203.md`.

The encrypted vault's file read is now bounded to 16 MiB plus one probe byte
even if the file grows after its initial length check. Deterministic stream
tests cover short reads, growth, the exact limit and oversized input;
Windows net10 component tests passed 21/0/4 without warning diagnostics,
and targeted formatting passed. No live filesystem race or Linux test was
performed. Evidence:
`tools\ReleaseAcceptance\vault-bounded-read-20261203-84671c27\README.md`.

The designer regression for prefixed Binding, CompiledBinding and
ReflectionBinding through edit/undo/redo with local prefix shadowing passed
1/1 on Windows SDK 11/net10. The earlier SDK 10 build failed before test
discovery on missing test-platform compile items; this follow-up does not
explain that failure or establish net8/net9 acceptance. Existing warnings
remain unsuppressed. Evidence:
`tools\ReleaseAcceptance\designer-binding-scope-parent-20261203\README.md`.

The same designer regression subsequently passed 1/1 with SDK 10.0.403/net10
using the normal NuGet cache and an external artifact root; the testing
component build had no warnings. The earlier missing package source paths
were 260/262 characters, but a long-path cause remains unproven because the
package root and other conditions differed. Existing NU1701/DI warnings
remain visible, and net8/net9 test hosts were not tested. Evidence:
`tools\ReleaseAcceptance\sdk10-short-path-20261204\README.md`.

**Windows/net10 full-suite follow-up (2026-12-08):** The isolated SDK
11.0.100 solution run completed across seven test assemblies with **1,347
passed, 1 failed, and 16 skipped** (exit 1). The main assembly reported
1,248 passed, 1 failed, and 12 skipped in 20m57s; the six smaller assemblies
reported 99 passed and 4 skipped combined. The sole failure,
`DesignerViewModel_ReportsCapabilitiesForSupportedAndUnknownControls`, had
an outdated expected capability list that omitted the already-supported
`AutomationProperties.LabeledBy`; the actual capability text included it.
The test expectation was updated only. The exact test then passed **1/1**,
and the complete `AxamlDesignerViewModelTests` class passed **155/155** on
Windows/net10. The full solution was not rerun after this test-only correction,
so this run is not a full-suite pass. Four NU1701 lines and two net8/net9
framework-support notices remained unsuppressed; no compiler warnings were
reported. The final TRX was overwritten by the solution runner and is not a
cumulative report. Linux, physical accessibility, older-TFM testhost, and
overall release gates remain separate.

**Post-correction Windows/net10 full solution suite (2026-12-09):** The
unfiltered solution test run completed with SDK 11.0.100 and the isolated
wrapper: **1,348 passed, 0 failed, 16 skipped** across all seven solution test
assemblies (1,364 total), exit 0. Per-project results were Base.Profiling
9/0/0, Config.Secrets 21/0/4, Base.AI 12/0/0, Decompilation 21/0/0,
Terminal.Host 15/0/0, Editor 21/0/0, and the main test assembly 1,249/0/12
(passed/failed/skipped). This rerun includes the corrected
`AutomationProperties.LabeledBy` capability expectation and supersedes the
previous failed Windows suite result for the current working-copy state.
Four NU1701 lines and two net8/net9 framework-support warning lines remained
visible and unsuppressed; no compiler-warning lines were reported. The
isolated test/artifact root was used with normal restore. The 4.2 GB of test
artifacts and console transcript were removed, but cleanup could not remove
one VBCSCompiler analyzer-resource DLL (access denied); about 8.4 MB of
compiler cache remains in that isolated temp root. The compiler servers were
left running to avoid interrupting potentially shared work. No immutable
whole-repository input manifest was captured, so this is evidence for the
run, not a claim that every external input remained unchanged throughout it.
Linux, older-TFM testhost, physical accessibility, and overall release gates
remain separate.
