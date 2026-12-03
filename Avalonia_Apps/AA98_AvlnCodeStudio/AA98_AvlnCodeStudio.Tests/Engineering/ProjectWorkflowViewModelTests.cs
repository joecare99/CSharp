using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using AppKomponentBaseLib.Diagnostics;
using AA98_AvlnCodeStudio.Base.Building.Models;
using AA98_AvlnCodeStudio.Base.Building.Services;
using AA98_AvlnCodeStudio.Base.Debugging.Models;
using AA98_AvlnCodeStudio.Base.Debugging.Services;
using AA98_AvlnCodeStudio.Base.Testing.Models;
using AA98_AvlnCodeStudio.Base.Testing.Services;
using AA98_AvlnCodeStudio.Diagnostics.UI.ViewModels;
using AA98_AvlnCodeStudio.Editor.Services;
using AA98_AvlnCodeStudio.Model.Documents;
using AA98_AvlnCodeStudio.Model.Workspaces;
using AA98_AvlnCodeStudio.Planning.Core.Services;
using AA98_AvlnCodeStudio.UI.Components;
using AA98_AvlnCodeStudio.UI.DependencyInjection;
using AA98_AvlnCodeStudio.UI.Controls;
using AA98_AvlnCodeStudio.UI.Services;
using AA98_AvlnCodeStudio.UI.ViewModels;
using Avalonia;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using Microsoft.Extensions.DependencyInjection;
#if NET10_0
using AA98_AvlnCodeStudio.Building.Workbench.DependencyInjection;
#endif

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class ProjectWorkflowViewModelTests
{
    // Other tests may already own the process-wide dispatcher; run each set of UI rows in a fresh host.
    private const string IsolatedDebugProcessVariable = "AA98_WORKFLOW_DEBUG_ISOLATED";
    private static readonly Lazy<Task> IsolatedLateError = new(() =>
        RunDebugTestsIsolatedAsync(nameof(DebugDiscoveredTestCase_LateErrorRespectsWorkbenchContext)));
    private static readonly Lazy<Task> IsolatedLateResult = new(() =>
        RunDebugTestsIsolatedAsync(nameof(DebugDiscoveredTestCase_LateResultRespectsSessionAndContext)));

    private static readonly Lazy<Task> DebugUiReady = new(() =>
    {
        TaskCompletionSource<bool> ready = NewCompletion<bool>();
        Thread thread = new(() =>
        {
            try
            {
                AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting();
                ready.TrySetResult(true);
                Dispatcher.UIThread.MainLoop(CancellationToken.None);
            }
            catch (Exception exception)
            {
                ready.TrySetException(exception);
            }
        })
        { IsBackground = true };
        if (OperatingSystem.IsWindows())
        {
            thread.SetApartmentState(ApartmentState.STA);
        }
        thread.Start();
        return ready.Task;
    });

    private static async Task RunDebugTestsIsolatedAsync(string methodName, int expectedCount = 5)
    {
        string resultsDirectory = Path.Combine(AppContext.BaseDirectory, $"workflow-debug-results-{Guid.NewGuid():N}");
        Directory.CreateDirectory(resultsDirectory);
        try
        {
            ProcessStartInfo start = new("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment[IsolatedDebugProcessVariable] = "1";
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(ProjectWorkflowViewModelTests).Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(ProjectWorkflowViewModelTests).FullName}.{methodName}");
            start.ArgumentList.Add("--logger:console;verbosity=normal");
            start.ArgumentList.Add("--logger:trx;LogFileName=result.trx");
            start.ArgumentList.Add($"--ResultsDirectory:{resultsDirectory}");
            using Process process = Process.Start(start)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                }
                await process.WaitForExitAsync();
                Assert.Fail($"Timed out running {methodName} in the isolated test host.");
            }
            string result = await output + Environment.NewLine + await error;
            Assert.AreEqual(0, process.ExitCode, result);
            string trxPath = Path.Combine(resultsDirectory, "result.trx");
            Assert.IsTrue(File.Exists(trxPath), result);
            var results = XDocument.Load(trxPath).Descendants()
                .Where(element => element.Name.LocalName == "UnitTestResult").ToArray();
            Assert.AreEqual(expectedCount, results.Length, result);
            Assert.IsTrue(results.All(element => (string?)element.Attribute("outcome") == "Passed"), result);
        }
        finally
        {
            Directory.Delete(resultsDirectory, recursive: true);
        }
    }

    private static async Task WaitForLanguageAnalysisAsync(MainWindowViewModel vm)
    {
        // Drain the real editor analysis before capturing diagnostics for the late-result assertions.
        Diagnostic marker = new() { Message = "Pending language analysis" };
        vm.DiagnosticCollection.Items.Add(marker);
        vm.Editor.Text += " ";
        Stopwatch timeout = Stopwatch.StartNew();
        while (vm.DiagnosticCollection.Items.Contains(marker) && timeout.Elapsed < TimeSpan.FromSeconds(60))
        {
            await Task.Delay(50);
        }
        Assert.IsFalse(vm.DiagnosticCollection.Items.Contains(marker), "Language analysis did not complete.");
    }

    [TestMethod]
    public async Task Selection_IsExplicitAndBuildUsesOnlyTheInspectedProject()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        Assert.IsNull(vm.SelectedWorkflowProject);
        Assert.IsFalse(vm.InspectSelectedProjectCommand.CanExecute(null));
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        vm.WorkflowConfiguration = "Release";
        await fixture.Resolver.DidNotReceive().InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>());
        Assert.IsFalse(vm.BuildSelectedProjectCommand.CanExecute(null));

        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        Assert.AreEqual("net8.0", vm.SelectedWorkflowFramework);
        Assert.IsTrue(vm.BuildSelectedProjectCommand.CanExecute(null));
        await vm.BuildSelectedProjectCommand.ExecuteAsync(null);

        await fixture.Builder.Received(1).BuildProjectAsync(
            Arg.Is<BuilderBuildRequest>(request =>
                request.ProjectPath == fixture.SecondProject
                && request.Configuration == "Release"
                && request.TargetFramework == "net8.0"),
            Arg.Any<CancellationToken>());
        StringAssert.Contains(vm.ProjectWorkflowStatus, "Build succeeded");

        vm.WorkflowConfiguration = "Debug";
        Assert.IsNull(vm.ProjectInspection);
        Assert.IsFalse(vm.BuildSelectedProjectCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task MultipleFrameworks_RequireASelectionAndAnotherInspection()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        fixture.Resolver.InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                ProjectWorkflowContext context = call.Arg<ProjectWorkflowContext>();
                return Task.FromResult(new ProjectTargetInspection
                {
                    Context = context,
                    Configurations = ["Debug"],
                    TargetFrameworks = ["net8.0", "net9.0"],
                    TargetFramework = context.TargetFramework,
                    TargetPath = context.TargetFramework is null
                        ? null
                        : Path.Combine(fixture.Root, "App.dll"),
                    OutputType = "Exe",
                    FrameworkIdentifier = ".NETCoreApp",
                    DebugUnavailableReason = context.TargetFramework is null ? "Choose a framework." : null,
                });
            });
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        Assert.AreEqual(2, vm.WorkflowFrameworks.Count);
        Assert.IsNull(vm.SelectedWorkflowFramework);
        Assert.IsFalse(vm.BuildSelectedProjectCommand.CanExecute(null));

        vm.SelectedWorkflowFramework = "net9.0";
        Assert.IsNull(vm.ProjectInspection);
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        Assert.AreEqual("net9.0", vm.ProjectInspection?.TargetFramework);
        Assert.IsTrue(vm.BuildSelectedProjectCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task DebugSelectedProject_BuildsAndLaunchesOnlyTheVerifiedArtifact()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        string targetPath = fixture.CreateRuntimeFiles(fixture.FirstProject);

        await vm.DebugSelectedProjectCommand.ExecuteAsync(null);

        await fixture.Debugger.Received(1).StartSessionAsync(
            Arg.Is<DebugLaunchRequest>(request =>
                request.Target == targetPath
                && request.WorkingDirectory == Path.GetDirectoryName(fixture.FirstProject)
                && request.Arguments.Count == 0
                && request.StopAtEntry),
            Arg.Any<CancellationToken>());
        await fixture.RuntimeBuilder.Received(1).BuildAsync(
            Arg.Is<BuilderBuildRequest>(request => request.ProjectPath == fixture.FirstProject
                && request.Configuration == "Debug"
                && request.TargetFramework == "net8.0"),
            Arg.Any<CancellationToken>());
        Assert.IsTrue(vm.HasDebugSession);
        Assert.IsFalse(vm.DebugSelectedProjectCommand.CanExecute(null));
        Assert.IsTrue(vm.StopDebugSessionCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task AttachToDebugProcess_UsesTheEnteredPositiveProcessId()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.AttachProcessId = " 4242 ";

        Assert.IsTrue(vm.AttachToDebugProcessCommand.CanExecute(null));
        await vm.AttachToDebugProcessCommand.ExecuteAsync(null);

        await fixture.Debugger.Received(1).StartSessionAsync(
            Arg.Is<DebugLaunchRequest>(request =>
                request.AttachToExistingProcess
                && request.ProcessId == 4242
                && request.Target == null
                && !request.StopAtEntry
                && request.Arguments.Count == 0),
            Arg.Any<CancellationToken>());
        Assert.IsTrue(vm.HasDebugSession);
        Assert.IsFalse(vm.AttachToDebugProcessCommand.CanExecute(null));
        StringAssert.Contains(vm.Editor.StatusText, "Process 4242");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("0")]
    [DataRow("-1")]
    [DataRow("12x")]
    [DataRow("999999999999999999999")]
    public async Task AttachToDebugProcess_RejectsInvalidProcessIds(string processId)
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.AttachProcessId = processId;

        Assert.IsTrue(vm.AttachToDebugProcessCommand.CanExecute(null));
        await vm.AttachToDebugProcessCommand.ExecuteAsync(null);

        await fixture.Debugger.DidNotReceive().StartSessionAsync(
            Arg.Any<DebugLaunchRequest>(),
            Arg.Any<CancellationToken>());
        Assert.IsFalse(vm.HasDebugSession);
        StringAssert.Contains(vm.Editor.StatusText, "positive process ID");
        StringAssert.Contains(vm.Editor.NotificationText, "positive whole number");
    }

    [TestMethod]
    public async Task AttachToDebugProcess_ReportsStartFailureAndReleasesBusyState()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.AttachProcessId = "4242";
        fixture.Debugger.StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<DebugSessionInfo>>(_ => throw new InvalidOperationException("adapter unavailable"));

        await vm.AttachToDebugProcessCommand.ExecuteAsync(null);

        Assert.AreEqual("Attach failed for process 4242.", vm.Editor.StatusText);
        Assert.AreEqual("adapter unavailable", vm.Editor.NotificationText);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.HasDebugSession);
        Assert.IsTrue(vm.AttachToDebugProcessCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task AttachToDebugProcess_SelectionChangeCancelsAndDetachesLateSession()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        vm.AttachProcessId = "4242";
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<DebugSessionInfo> completed = NewCompletion<DebugSessionInfo>();
        fixture.Debugger.StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });

        Task operation = vm.AttachToDebugProcessCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[1];
        completed.SetResult(new DebugSessionInfo { SessionId = "late-attach", State = DebugSessionState.Running });
        await operation;

        await fixture.Debugger.Received(1).StopSessionAsync("late-attach", Arg.Any<CancellationToken>());
        Assert.IsFalse(vm.HasDebugSession);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
    }

    [TestMethod]
    public async Task AttachToDebugProcess_TracksLateSessionWhenStaleContextCleanupFails()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        vm.AttachProcessId = "4242";
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<DebugSessionInfo> completed = NewCompletion<DebugSessionInfo>();
        fixture.Debugger.StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        fixture.Debugger.StopSessionAsync("late-attach", CancellationToken.None)
            .Returns<Task>(_ => throw new InvalidOperationException("detach failed"));

        Task operation = vm.AttachToDebugProcessCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[1];
        completed.SetResult(new DebugSessionInfo
        {
            SessionId = "late-attach",
            State = DebugSessionState.Running,
            DisplayName = "Process 4242",
        });
        await operation;

        await fixture.Debugger.Received(1).StopSessionAsync("late-attach", CancellationToken.None);
        Assert.IsTrue(vm.HasDebugSession);
        Assert.IsTrue(vm.StopDebugSessionCommand.CanExecute(null));
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.AreEqual("Could not stop a debug session after its context changed.", vm.Editor.StatusText);
        Assert.AreEqual("detach failed", vm.Editor.NotificationText);
    }

    [TestMethod]
    [DataRow("build-failed")]
    [DataRow("wrong-artifact")]
    [DataRow("missing-runtime")]
    [DataRow("metadata-changed")]
    [DataRow("runtime-build-failed")]
    public async Task DebugSelectedProject_RejectsUnsafeOrStaleResults(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        string target = fixture.CreateRuntimeFiles(fixture.FirstProject);

        switch (scenario)
        {
            case "build-failed":
                fixture.Builder.BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult(new BuilderBuildResult { ProjectPath = fixture.FirstProject, Succeeded = false }));
                break;
            case "wrong-artifact":
                fixture.Builder.BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult(new BuilderBuildResult
                    {
                        ProjectPath = fixture.FirstProject,
                        Succeeded = true,
                        Artifacts =
                        {
                            new BuilderCompilationArtifact
                            {
                                Kind = "PrimaryOutput",
                                Path = Path.Combine(Path.GetDirectoryName(target)!, "Wrong.dll"),
                                TargetFramework = "net8.0",
                            },
                        },
                    }));
                break;
            case "missing-runtime":
                File.Delete(Path.ChangeExtension(target, ".runtimeconfig.json"));
                break;
            case "metadata-changed":
                fixture.OutputName = "Changed";
                break;
            case "runtime-build-failed":
                fixture.RuntimeBuilder.BuildAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
                    .Returns(Task.FromException(new InvalidOperationException("Runtime build failed.")));
                break;
        }

        await vm.DebugSelectedProjectCommand.ExecuteAsync(null);
        await fixture.Debugger.DidNotReceive().StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>());
        StringAssert.Contains(vm.ProjectWorkflowStatus, scenario == "build-failed" ? "failed" : "failed:");
        if (scenario == "metadata-changed")
        {
            Assert.IsNull(vm.ProjectInspection);
            await fixture.Builder.DidNotReceive().BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>());
        }
    }

    [TestMethod]
    public async Task DebugSelectedProject_SelectionChangeCancelsLateBuildAndBlocksConcurrentActions()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        vm.DebugTargetPath = fixture.CreateRuntimeFiles(fixture.FirstProject);
        Assert.IsTrue(vm.StartDebugSessionCommand.CanExecute(null));
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<BuilderBuildResult> completed = NewCompletion<BuilderBuildResult>();
        fixture.Builder.BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });

        Task operation = vm.DebugSelectedProjectCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsFalse(vm.BuildWorkspaceCommand.CanExecute(null));
        Assert.IsFalse(vm.RunWorkspaceTestsCommand.CanExecute(null));
        Assert.IsFalse(vm.StartDebugSessionCommand.CanExecute(null));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[1];
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
        completed.SetResult(fixture.SuccessfulBuild(fixture.FirstProject, "Debug"));
        await operation;

        await fixture.Debugger.DidNotReceive().StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>());
        Assert.IsNull(vm.ProjectInspection);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        StringAssert.Contains(vm.ProjectWorkflowStatus, "Selection changed");
    }

    [TestMethod]
    public async Task DebugSelectedProject_CancelStopsLaunchAfterBuilderReturns()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        fixture.CreateRuntimeFiles(fixture.FirstProject);
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<BuilderBuildResult> completed = NewCompletion<BuilderBuildResult>();
        fixture.Builder.BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });

        Task operation = vm.DebugSelectedProjectCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.CancelProjectWorkflowCommand.Execute(null);
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
        completed.SetResult(fixture.SuccessfulBuild(fixture.FirstProject, "Debug"));
        await operation;

        await fixture.Debugger.DidNotReceive().StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>());
        StringAssert.Contains(vm.ProjectWorkflowStatus, "canceled");
    }

    [TestMethod]
    public async Task DebugSelectedProject_StopsLateSessionWhenWorkspaceChanges()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        fixture.CreateRuntimeFiles(fixture.FirstProject);
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<DebugSessionInfo> completed = NewCompletion<DebugSessionInfo>();
        fixture.Debugger.StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });

        Task operation = vm.DebugSelectedProjectCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await vm.OpenWorkspaceFileAsync(fixture.SecondProject);
        completed.SetResult(new DebugSessionInfo { SessionId = "late-session", State = DebugSessionState.Running });
        await operation;

        await fixture.Debugger.Received(1).StopSessionAsync("late-session", CancellationToken.None);
        Assert.IsFalse(vm.HasDebugSession);
        Assert.IsNull(vm.SelectedWorkflowProject);
        Assert.IsNull(vm.ProjectInspection);
    }

    [TestMethod]
    public async Task DebugSelectedProject_SelectionChangeDiscardsLateRuntimeBuild()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        fixture.CreateRuntimeFiles(fixture.FirstProject);
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<bool> completed = NewCompletion<bool>();
        fixture.RuntimeBuilder.BuildAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });

        Task operation = vm.DebugSelectedProjectCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[1];
        completed.SetResult(true);
        await operation;

        await fixture.Debugger.DidNotReceive().StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>());
        Assert.IsNull(vm.ProjectInspection);
    }

    [TestMethod]
    public async Task TestSelectedProject_UsesSelectionAndPreservesSafeDiagnosticPaths()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        string source = Path.Combine(fixture.Root, "Tests.cs");
        string outside = Path.Combine(Path.GetDirectoryName(fixture.Root)!, "OutsideTests.cs");
        fixture.Tests.RunTestsAsync(Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestRunSummary
            {
                Outcome = TestRunOutcome.Failed,
                TotalCount = 2,
                FailedCount = 2,
                Failures =
                {
                    new TestRunFailure { TestName = "Inside", Message = "failed", SourcePath = source, LineNumber = 7 },
                    new TestRunFailure { TestName = "Outside", Message = "failed", SourcePath = outside, LineNumber = 9 },
                },
                Cases =
                {
                    new TestCaseResult("Case(1)", "Passed", null, "Example.Tests", "Example.Tests.Case(1)", "1", "a"),
                    new TestCaseResult("Case(2)", "Failed", null, "Example.Tests", "Example.Tests.Case(2)", "2", "b"),
                },
            }));
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        vm.WorkflowConfiguration = "Release";
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        await vm.TestSelectedProjectCommand.ExecuteAsync(null);

        await fixture.Tests.Received(1).RunTestsAsync(
            Arg.Is<TestRunRequest>(request => request.ProjectPath == fixture.SecondProject
                && request.WorkspaceRootPath == fixture.Root
                && request.Configuration == "Release"
                && request.TargetFramework == "net8.0"),
            Arg.Any<CancellationToken>());
        Assert.AreEqual(source, vm.DiagnosticCollection.Items[0].SourcePath);
        Assert.AreEqual(7, vm.DiagnosticCollection.Items[0].LineNumber);
        Assert.IsNull(vm.DiagnosticCollection.Items[1].SourcePath);
        Assert.IsNull(vm.DiagnosticCollection.Items[1].LineNumber);
        StringAssert.Contains(vm.ProjectWorkflowStatus, "Project tests");
        Assert.AreEqual("Example.Tests", vm.ProjectTestResults.Single().Label);
        CollectionAssert.AreEqual(new[] { "Passed: Case(1)", "Failed: Case(2)" },
            vm.ProjectTestResults.Single().Children.Select(item => item.Label).ToArray());
        vm.SelectedWorkflowProject = vm.Workspace.Projects[0];
        Assert.AreEqual(0, vm.ProjectTestResults.Count);
    }

    [TestMethod]
    public async Task FindTestCandidates_DiscardsRequestWhenProjectChanges()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<ProjectTargetInspection> completed = NewCompletion<ProjectTargetInspection>();
        fixture.Resolver.InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        ProjectTargetInspection previous = vm.ProjectInspection!;
        Task operation = vm.FindTestCandidatesCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[1];
        completed.SetResult(previous);
        await operation;
        Assert.AreEqual(0, vm.TestMethodCandidates.Count);
        Assert.IsNull(vm.ProjectInspection);
    }

    [TestMethod]
    public void TestExplorer_RegistersMtpAlongsideDefaultVSTest()
    {
        using ServiceProvider provider = new ServiceCollection().AddCodeStudioFoundation().BuildServiceProvider();
        Assert.IsInstanceOfType<DotNetTestDiscoveryService>(provider.GetRequiredService<ITestDiscoveryService>());
        Assert.IsInstanceOfType<DotNetTestDiscoveryService>(provider.GetRequiredService<ITestCaseExecutionService>());
        Assert.IsNotNull(provider.GetRequiredService<MtpServerModeTestService>());
        Assert.IsNotNull(provider.GetRequiredService<IMtpProjectTestExecutionService>());
    }

    [TestMethod]
    public async Task TestExplorer_ExplicitMtpDiscoveryAndProviderBasedExecution()
    {
        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Assert.Inconclusive("The Avalonia editor requires a graphical display.");
        }
        if (Environment.GetEnvironmentVariable(IsolatedDebugProcessVariable) != "1")
        {
            await RunDebugTestsIsolatedAsync(nameof(TestExplorer_ExplicitMtpDiscoveryAndProviderBasedExecution), expectedCount: 1);
            return;
        }
        await DebugUiReady.Value.WaitAsync(TimeSpan.FromSeconds(20));
        await Dispatcher.UIThread.InvokeAsync(TestExplorerMtpCoreAsync);
    }

#if NET10_0
    [TestMethod]
    public async Task TestExplorer_RealMtpCancellationRecoversWorkbench()
    {
        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Assert.Inconclusive("The Avalonia editor requires a graphical display.");
        }
        if (Environment.GetEnvironmentVariable(IsolatedDebugProcessVariable) != "1")
        {
            await RunDebugTestsIsolatedAsync(nameof(TestExplorer_RealMtpCancellationRecoversWorkbench), expectedCount: 1);
            return;
        }
        await DebugUiReady.Value.WaitAsync(TimeSpan.FromSeconds(20));
        await Dispatcher.UIThread.InvokeAsync(TestExplorerRealMtpCancellationCoreAsync);
    }

    private static async Task TestExplorerRealMtpCancellationCoreAsync()
    {
        DirectoryInfo? repository = new(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Directory.Packages.props")))
            repository = repository.Parent;
        using Fixture fixture = await Fixture.CreateAsync(
            debugCase: true, realMtpService: new MtpServerModeTestService(),
            rootParent: repository?.FullName ?? AppContext.BaseDirectory);
        MainWindowViewModel vm = fixture.ViewModel;
        string sourceRoot = Path.GetDirectoryName(fixture.SecondProject)!;
        string outputRoot = Path.Combine(fixture.Root, "mtp-output");
        string assemblyPath = Path.Combine(outputRoot, "Debug", "net10.0", "Tests.dll");
        string runnerRoot = Path.GetDirectoryName(assemblyPath)!;
        string entered = Path.Combine(runnerRoot, "entered");
        string release = Path.Combine(runnerRoot, "release");
        string completed = Path.Combine(runnerRoot, "completed");
        string sentinelStop = Path.Combine(runnerRoot, "sentinel-stop");
        await File.WriteAllTextAsync(fixture.SecondProject, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <EnableMSTestRunner>true</EnableMSTestRunner>
                <ImplicitUsings>enable</ImplicitUsings>
                <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="MSTest.TestFramework" Version="4.5.3" />
                <PackageReference Include="MSTest.TestAdapter" Version="4.5.3" />
              </ItemGroup>
            </Project>
            """);
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "Program.cs"), """
            using System.Reflection;
            using Microsoft.Testing.Extensions;
            using Microsoft.Testing.Platform.Builder;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            if (args.Length == 1 && args[0] == "sentinel")
            {
                for (int i = 0; i < 600 && !File.Exists(Path.Combine(AppContext.BaseDirectory, "sentinel-stop")); i++)
                    await Task.Delay(100);
                return 0;
            }
            ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
            builder.AddMSTest(() => new[] { Assembly.GetExecutingAssembly() });
            using ITestApplication app = await builder.BuildAsync();
            return await app.RunAsync();

            [TestClass]
            public sealed class CancellationFixtureTests
            {
                [TestMethod]
                public async Task BlockingCase()
                {
                    string root = AppContext.BaseDirectory;
                    string marker = Path.Combine(root, "entered");
                    await File.WriteAllTextAsync(marker + ".new", Environment.ProcessId.ToString());
                    File.Move(marker + ".new", marker, overwrite: true);
                    for (int i = 0; i < 600 && !File.Exists(Path.Combine(root, "release")); i++)
                        await Task.Delay(100);
                    await File.WriteAllTextAsync(Path.Combine(root, "completed"), "completed");
                }
            }
            """);
        (int buildExit, string buildOutput) = await RunDotNetAsync(
            sourceRoot, "build", fixture.SecondProject, "--configuration", "Debug",
            "-p:BaseOutputPath=" + outputRoot + Path.DirectorySeparatorChar,
            "-p:BaseIntermediateOutputPath=" + Path.Combine(fixture.Root, "mtp-obj") + Path.DirectorySeparatorChar);
        Assert.AreEqual(0, buildExit, buildOutput);
        Assert.IsTrue(File.Exists(assemblyPath), buildOutput);

        fixture.Resolver.InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new ProjectTargetInspection
            {
                Context = call.Arg<ProjectWorkflowContext>(),
                Configurations = ["Debug", "Release"],
                TargetFrameworks = ["net10.0"],
                TargetFramework = "net10.0",
                TargetPath = assemblyPath,
                OutputType = "Exe",
                FrameworkIdentifier = ".NETCoreApp",
                IsTestProject = "true",
            }));
        ProcessStartInfo sentinelStart = new("dotnet") { UseShellExecute = false };
        sentinelStart.ArgumentList.Add(assemblyPath);
        sentinelStart.ArgumentList.Add("sentinel");
        using Process sentinel = Process.Start(sentinelStart)!;
        Task? operation = null;
        try
        {
            vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
            await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
            Assert.IsFalse(vm.UseMtpTestRunner);
            vm.UseMtpTestRunner = true;
            await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
            vm.SelectedDiscoveredTestCase = vm.DiscoveredTestCases.Single();

            foreach (bool projectRun in new[] { false, true })
            {
                if (File.Exists(entered))
                {
                    File.Delete(entered);
                }
                operation = projectRun
                    ? vm.TestSelectedProjectCommand.ExecuteAsync(null)
                    : vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
                using CancellationTokenSource markerTimeout = new(TimeSpan.FromSeconds(30));
                while (!File.Exists(entered))
                {
                    Assert.IsFalse(operation.IsCompleted, vm.ProjectWorkflowStatus);
                    await Task.Delay(50, markerTimeout.Token);
                }
                int runnerId = int.Parse(await File.ReadAllTextAsync(entered));
                using Process runner = Process.GetProcessById(runnerId);
                Assert.IsFalse(runner.HasExited);
                Assert.IsFalse(sentinel.HasExited);
                Assert.IsTrue(vm.ProjectWorkflowBusy);
                Assert.IsTrue(vm.CancelProjectWorkflowCommand.CanExecute(null));
                Assert.IsFalse(vm.RunDiscoveredTestCaseCommand.CanExecute(null));
                Assert.IsFalse(vm.TestSelectedProjectCommand.CanExecute(null));
                vm.CancelProjectWorkflowCommand.Execute(null);
                await operation.WaitAsync(TimeSpan.FromSeconds(30));
                await runner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.IsFalse(sentinel.HasExited, "Cancellation must not terminate an unrelated process.");
                Assert.IsFalse(File.Exists(completed), "The canceled runner must not finish the blocked test.");
                Assert.AreEqual(0, vm.ProjectTestResults.Count);
                Assert.AreEqual("Project action canceled.", vm.ProjectWorkflowStatus);
                Assert.AreEqual(vm.ProjectWorkflowStatus, vm.Editor.StatusText);
                Assert.IsFalse(vm.ProjectWorkflowBusy);
                Assert.IsFalse(vm.CancelProjectWorkflowCommand.CanExecute(null));
                Assert.IsTrue(vm.RunDiscoveredTestCaseCommand.CanExecute(null));
                Assert.IsTrue(vm.TestSelectedProjectCommand.CanExecute(null));
            }

            await File.WriteAllTextAsync(release, "release");
            await vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
            Assert.IsTrue(File.Exists(completed));
            StringAssert.Contains(vm.ProjectWorkflowStatus, "Passed.");
            Assert.AreEqual(1, vm.ProjectTestResults.SelectMany(group => group.Children).Count());
            await fixture.Tests.DidNotReceive().RunTestsAsync(Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>());
        }
        finally
        {
            await File.WriteAllTextAsync(release, "release");
            await File.WriteAllTextAsync(sentinelStop, "stop");
            try
            {
                await sentinel.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
                sentinel.Kill(entireProcessTree: true);
                await sentinel.WaitForExitAsync();
            }
            if (operation is not null && !operation.IsCompleted)
            {
                vm.CancelProjectWorkflowCommand.Execute(null);
                await operation.WaitAsync(TimeSpan.FromSeconds(30));
            }
        }
    }

    [TestMethod]
    public async Task TestExplorer_RealMtpFixtureUsesTheWorkbenchWorkflow()
    {
        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Assert.Inconclusive("The Avalonia editor requires a graphical display.");
        }
        if (Environment.GetEnvironmentVariable(IsolatedDebugProcessVariable) != "1")
        {
            await RunDebugTestsIsolatedAsync(nameof(TestExplorer_RealMtpFixtureUsesTheWorkbenchWorkflow), expectedCount: 1);
            return;
        }
        await DebugUiReady.Value.WaitAsync(TimeSpan.FromSeconds(20));
        await Dispatcher.UIThread.InvokeAsync(TestExplorerRealMtpCoreAsync);
    }

    private static async Task TestExplorerRealMtpCoreAsync()
    {
        using Fixture fixture = await Fixture.CreateAsync(
            debugCase: true,
            realMtpService: new MtpServerModeTestService());
        MainWindowViewModel vm = fixture.ViewModel;
        string sourceRoot = Path.GetDirectoryName(fixture.SecondProject)!;
        string outputRoot = Path.Combine(fixture.Root, "mtp-output");
        string intermediateRoot = Path.Combine(fixture.Root, "mtp-obj");
        string outputRootWithSeparator = outputRoot + Path.DirectorySeparatorChar;
        string intermediateRootWithSeparator = intermediateRoot + Path.DirectorySeparatorChar;
        string assemblyPath = Path.Combine(outputRoot, "Debug", "net10.0", "Tests.dll");
        string tracePath = Path.Combine(outputRoot, "Debug", "net10.0", "mtp-workbench.trace");
        await File.WriteAllTextAsync(fixture.SecondProject, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <EnableMSTestRunner>true</EnableMSTestRunner>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="MSTest.TestFramework" Version="4.5.3" />
                <PackageReference Include="MSTest.TestAdapter" Version="4.5.3" />
              </ItemGroup>
            </Project>
            """);
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "Program.cs"), """
            using System.Reflection;
            using Microsoft.Testing.Extensions;
            using Microsoft.Testing.Platform.Builder;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
            builder.AddMSTest(() => new[] { Assembly.GetExecutingAssembly() });
            using ITestApplication app = await builder.BuildAsync();
            return await app.RunAsync();

            [TestClass]
            public sealed class WorkbenchFixtureTests
            {
                [TestMethod]
                public void SelectedCase()
                    => File.AppendAllText("mtp-workbench.trace", "selected" + Environment.NewLine);

                [TestMethod]
                public void UnselectedCase()
                {
                    File.AppendAllText("mtp-workbench.trace", "unselected" + Environment.NewLine);
                    Assert.Fail("intentional MTP integration fixture failure");
                }
            }
            """);
        (int buildExit, string buildOutput) = await RunDotNetAsync(
            sourceRoot,
            "build",
            fixture.SecondProject,
            "--configuration", "Debug",
            "-p:BaseOutputPath=" + outputRootWithSeparator,
            "-p:BaseIntermediateOutputPath=" + intermediateRootWithSeparator);
        Assert.AreEqual(0, buildExit, buildOutput);
        Assert.IsTrue(File.Exists(assemblyPath), buildOutput);

        fixture.Resolver.InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new ProjectTargetInspection
            {
                Context = call.Arg<ProjectWorkflowContext>(),
                Configurations = ["Debug", "Release"],
                TargetFrameworks = ["net10.0"],
                TargetFramework = "net10.0",
                TargetPath = assemblyPath,
                OutputType = "Exe",
                FrameworkIdentifier = ".NETCoreApp",
                IsTestProject = "true",
            }));
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestDiscoveryResult([], [])));

        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        Assert.IsFalse(vm.UseMtpTestRunner, "MTP must require an explicit opt-in.");
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        StringAssert.Contains(vm.ProjectWorkflowStatus, "VSTest discovered 0 cases.");
        await fixture.Discovery.Received(1).DiscoverAsync(
            assemblyPath, sourceRoot, Arg.Any<CancellationToken>());

        vm.UseMtpTestRunner = true;
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        Assert.AreEqual(2, vm.DiscoveredTestCases.Count);
        StringAssert.Contains(vm.ProjectWorkflowStatus, "MTP server mode discovered 2 cases.");
        DiscoveredTestCase selected = vm.DiscoveredTestCases.Single(test =>
            test.DisplayName.Contains("SelectedCase", StringComparison.Ordinal));
        Assert.AreEqual(TestCaseProvider.MicrosoftTestingPlatformServerMode, selected.Provider);
        Assert.IsFalse(string.IsNullOrEmpty(selected.Id));
        Assert.AreNotEqual(selected.DisplayName, selected.Id);
        Assert.AreEqual(string.Empty, selected.ExecutorUri);
        Assert.AreEqual(string.Empty, selected.FullyQualifiedName);

        vm.SelectedDiscoveredTestCase = selected;
        Assert.IsFalse(vm.DebugDiscoveredTestCaseCommand.CanExecute(null));
        await vm.DebugDiscoveredTestCaseCommand.ExecuteAsync(null);
        Assert.IsFalse(File.Exists(tracePath), "A rejected debug request must not execute the MTP case.");
        await vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        CollectionAssert.AreEqual(new[] { "selected" }, await File.ReadAllLinesAsync(tracePath));
        StringAssert.Contains(vm.ProjectWorkflowStatus, "Test case (");
        StringAssert.Contains(vm.ProjectWorkflowStatus, "Passed.");
        Assert.AreEqual("Passed: " + selected.DisplayName,
            vm.ProjectTestResults.Single().Children.Single().Label);

        File.Delete(tracePath);
        await vm.TestSelectedProjectCommand.ExecuteAsync(null);
        StringAssert.Contains(vm.ProjectWorkflowStatus, "MTP project tests (Tests): Failed (2 total).");
        Assert.AreEqual("Project tests: 1 passed, 1 failed, 0 skipped.", vm.Editor.NotificationText);
        CollectionAssert.AreEquivalent(
            new[] { "Passed: " + selected.DisplayName, "Failed: "
                + vm.DiscoveredTestCases.Single(test => test.DisplayName.Contains("UnselectedCase", StringComparison.Ordinal)).DisplayName },
            vm.ProjectTestResults.SelectMany(group => group.Children).Select(result => result.Label).ToArray());
        CollectionAssert.AreEquivalent(new[] { "selected", "unselected" }, await File.ReadAllLinesAsync(tracePath));
        await fixture.Tests.DidNotReceive().RunTestsAsync(
            Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>());
    }
#endif

    private static async Task TestExplorerMtpCoreAsync()
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true, debugCase: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase vstest = new("v", "executor", "assembly", "Example.V", "VSTest", null, null);
        DiscoveredTestCase mtp = new("opaque", "", "assembly", "", "MTP", null, null)
        {
            Provider = TestCaseProvider.MicrosoftTestingPlatformServerMode,
        };
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestDiscoveryResult([vstest], [])));
        fixture.MtpDiscovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestDiscoveryResult([mtp], ["MTP warning"])));
        fixture.MtpCaseExecution.RunCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestRunSummary()));
        fixture.MtpProjectExecution.RunProjectAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestRunSummary
            {
                Outcome = TestRunOutcome.Passed,
                TotalCount = 1,
                PassedCount = 1,
                Cases = { new TestCaseResult("MTP project case", "Passed", null, null, null, "project-uid", null) },
            }));

        Assert.IsFalse(vm.UseMtpTestRunner);
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        Assert.AreSame(vstest, vm.DiscoveredTestCases.Single());
        vm.SelectedDiscoveredTestCase = vstest;
        Assert.IsTrue(vm.DebugDiscoveredTestCaseCommand.CanExecute(null));
        vm.UseMtpTestRunner = true;
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        Assert.IsNull(vm.SelectedDiscoveredTestCase);
        Assert.IsNotNull(vm.ProjectInspection);
        await vm.TestSelectedProjectCommand.ExecuteAsync(null);
        _ = fixture.MtpProjectExecution.Received(1).RunProjectAsync(
            vm.ProjectInspection!.TargetPath!, Path.GetDirectoryName(fixture.SecondProject)!, Arg.Any<CancellationToken>());
        await fixture.Tests.DidNotReceive().RunTestsAsync(
            Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>());
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        Assert.AreSame(mtp, vm.DiscoveredTestCases.Single());
        StringAssert.Contains(vm.ProjectWorkflowStatus, "MTP warning");
        vm.SelectedDiscoveredTestCase = mtp;
        Assert.IsFalse(vm.DebugDiscoveredTestCaseCommand.CanExecute(null));
        await vm.DebugDiscoveredTestCaseCommand.ExecuteAsync(null);
        await vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        _ = fixture.MtpCaseExecution.Received(1).RunCaseAsync(
            vm.ProjectInspection!.TargetPath!, Path.GetDirectoryName(fixture.SecondProject)!, mtp, Arg.Any<CancellationToken>());
        _ = fixture.CaseExecution.DidNotReceive().RunCaseAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>());
        _ = ((ITestCaseDebugExecutionService)fixture.CaseExecution).DidNotReceive().DebugCaseAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(),
            Arg.Any<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), Arg.Any<CancellationToken>());

        vm.UseMtpTestRunner = false;
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        vm.DiscoveredTestCases.Add(mtp);
        vm.SelectedDiscoveredTestCase = mtp;
        await vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        _ = fixture.MtpCaseExecution.Received(2).RunCaseAsync(
            Arg.Any<string>(), Arg.Any<string>(), mtp, Arg.Any<CancellationToken>());
        Assert.IsFalse(vm.DebugDiscoveredTestCaseCommand.CanExecute(null));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TestExplorer_RunnerChangeDiscardsLateMtpDiscoveryOrRun(bool run)
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        vm.UseMtpTestRunner = true;
        DiscoveredTestCase mtp = new("opaque", "", "assembly", "", "MTP", null, null)
        {
            Provider = TestCaseProvider.MicrosoftTestingPlatformServerMode,
        };
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<TestDiscoveryResult> discovery = NewCompletion<TestDiscoveryResult>();
        TaskCompletionSource<TestRunSummary> execution = NewCompletion<TestRunSummary>();
        fixture.MtpDiscovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => { entered.TrySetResult(true); return discovery.Task; });
        fixture.MtpCaseExecution.RunCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>())
            .Returns(_ => { entered.TrySetResult(true); return execution.Task; });
        if (run)
        {
            vm.DiscoveredTestCases.Add(mtp);
            vm.SelectedDiscoveredTestCase = mtp;
        }
        Task operation = run ? vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null) : vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.UseMtpTestRunner = false;
        string status = vm.ProjectWorkflowStatus;
        if (run)
        {
            execution.SetResult(new TestRunSummary { Outcome = TestRunOutcome.Passed });
        }
        else
        {
            Assert.IsTrue(vm.AdapterDiscoveryCancellationPending);
            discovery.SetResult(new TestDiscoveryResult([mtp], ["stale"]));
        }
        await operation;
        Assert.AreEqual(status, vm.ProjectWorkflowStatus);
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        Assert.AreEqual(0, vm.ProjectTestResults.Count);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
    }

    [TestMethod]
    public async Task DiscoverAdapterTests_UsesBuiltProjectAndDiscardsStaleResults()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<TestDiscoveryResult> completed = NewCompletion<TestDiscoveryResult>();
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        Task operation = vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await fixture.RuntimeBuilder.Received(1).BuildAsync(
            Arg.Is<BuilderBuildRequest>(request => request.ProjectPath == fixture.SecondProject
                && request.Configuration == "Debug" && request.TargetFramework == "net8.0"),
            Arg.Any<CancellationToken>());
        _ = fixture.Discovery.Received(1).DiscoverAsync(
            Arg.Is<string>(path => path == vm.ProjectInspection!.TargetPath),
            Path.GetDirectoryName(fixture.SecondProject)!,
            Arg.Any<CancellationToken>());
        vm.SelectedWorkflowProject = vm.Workspace.Projects[0];
        completed.SetResult(new TestDiscoveryResult(
            [new DiscoveredTestCase("id", "executor", "source", "Example.Test", "Old case", null, null)], []));
        await operation;
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        Assert.IsNull(vm.ProjectInspection);
    }

    [TestMethod]
    public async Task DiscoverAdapterTests_ShowsCasesAndWarnings()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestDiscoveryResult(
                [new DiscoveredTestCase("id", "executor", "source", "Example.Test(1)", "Test(1)", null, null)],
                ["Adapter warning"])));
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        Assert.AreEqual("Test(1)", vm.DiscoveredTestCases.Single().DisplayName);
        StringAssert.Contains(vm.ProjectWorkflowStatus, "Adapter warning");
        vm.SelectedWorkflowProject = vm.Workspace.Projects[0];
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("project")]
    public async Task DiscoverAdapterTests_ForcedOverlapCannotPublishStaleResults(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestDiscoveryResult> completed = NewCompletion<TestDiscoveryResult>();
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsFalse(vm.DiscoverAdapterTestsCommand.CanExecute(null));
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        Assert.IsTrue(vm.ProjectWorkflowBusy);
        Assert.IsTrue(token.IsCancellationRequested);
        await fixture.RuntimeBuilder.Received(1).BuildAsync(
            Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>());
        if (scenario == "cancel")
        {
            vm.CancelProjectWorkflowCommand.Execute(null);
        }
        else
        {
            vm.SelectedWorkflowProject = vm.Workspace.Projects[0];
        }

        Assert.IsTrue(token.IsCancellationRequested);
        DiscoveredTestCase current = new("current", "executor", "source", "Current", "Current", null, null);
        vm.DiscoveredTestCases.Add(current);
        vm.SelectedDiscoveredTestCase = current;
        vm.Editor.StatusText = "Current editor status";
        vm.Editor.NotificationText = "Current notification";
        vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
        string status = vm.ProjectWorkflowStatus;
        completed.SetResult(new TestDiscoveryResult(
            [new DiscoveredTestCase("old", "executor", "source", "Old", "Old", null, null)], ["Old warning"]));
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreSame(current, vm.DiscoveredTestCases.Single());
        Assert.AreSame(current, vm.SelectedDiscoveredTestCase);
        Assert.AreEqual(scenario == "cancel" ? "Project action canceled." : status, vm.ProjectWorkflowStatus);
        Assert.AreEqual(scenario == "cancel" ? "Project action canceled." : "Current editor status", vm.Editor.StatusText);
        Assert.AreEqual("Current notification", vm.Editor.NotificationText);
        Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        _ = fixture.Discovery.Received(1).DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("project")]
    [DataRow("project-return")]
    public async Task DiscoverAdapterTests_InterruptedBuildDoesNotStartDiscovery(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<bool> completed = NewCompletion<bool>();
        fixture.RuntimeBuilder.BuildAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
        if (scenario == "cancel")
        {
            vm.CancelProjectWorkflowCommand.Execute(null);
        }
        else
        {
            var originalProject = vm.SelectedWorkflowProject;
            vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
            if (scenario == "project-return")
            {
                vm.SelectedWorkflowProject = originalProject;
            }
        }
        Assert.IsTrue(token.IsCancellationRequested);
        Assert.IsTrue(vm.AdapterDiscoveryCancellationPending);
        Assert.IsTrue(vm.ProjectWorkflowBusy);
        string status = vm.ProjectWorkflowStatus;
        completed.SetResult(true);
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        _ = fixture.Discovery.DidNotReceive().DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.AreEqual(scenario == "cancel" ? "Project action canceled." : status, vm.ProjectWorkflowStatus);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
    }

    [TestMethod]
    [DataRow("unchanged", false)]
    [DataRow("unchanged", true)]
    [DataRow("cancel", false)]
    [DataRow("cancel", true)]
    [DataRow("project", false)]
    [DataRow("project", true)]
    [DataRow("project-return", false)]
    [DataRow("project-return", true)]
    [DataRow("empty", false)]
    [DataRow("empty", true)]
    [DataRow("workspace", false)]
    [DataRow("workspace", true)]
    public async Task DiscoverAdapterTests_LateCompletionRespectsWorkbenchContext(string scenario, bool error)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        var originalWorkspace = vm.Workspace;
        var originalProject = vm.SelectedWorkflowProject;
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestDiscoveryResult> completed = NewCompletion<TestDiscoveryResult>();
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (scenario == "cancel")
        {
            Assert.IsTrue(vm.CancelProjectWorkflowCommand.CanExecute(null));
            vm.CancelProjectWorkflowCommand.Execute(null);
        }
        else if (scenario == "project")
        {
            vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        }
        else if (scenario == "project-return")
        {
            vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
            vm.SelectedWorkflowProject = originalProject;
        }
        else if (scenario == "empty")
        {
            vm.SelectedWorkflowProject = null;
        }
        else if (scenario == "workspace")
        {
            string otherSolution = Path.Combine(fixture.Root, "Other.slnx");
            await File.WriteAllTextAsync(otherSolution, "<Solution><Project Path=\"first\\App.csproj\" /></Solution>");
            await vm.OpenWorkspaceFileAsync(otherSolution);
            Assert.AreEqual(otherSolution, vm.Workspace?.EntryPath);
        }

        Assert.AreEqual(scenario != "unchanged", token.IsCancellationRequested);
        Assert.AreEqual(scenario != "unchanged", vm.AdapterDiscoveryCancellationPending);
        Assert.IsTrue(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.InspectSelectedProjectCommand.CanExecute(null));
        Assert.IsFalse(vm.DiscoverAdapterTestsCommand.CanExecute(null));
        Assert.IsFalse(vm.BuildWorkspaceCommand.CanExecute(null));
        Assert.IsFalse(vm.RunWorkspaceTestsCommand.CanExecute(null));
        DiscoveredTestCase current = new("current", "executor", "source", "Example.Current", "Current case", null, null);
        if (scenario != "unchanged")
        {
            vm.DiscoveredTestCases.Add(current);
            vm.SelectedDiscoveredTestCase = current;
        }
        vm.Editor.StatusText = "Current editor status";
        vm.Editor.NotificationText = "Current notification";
        vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
        vm.DiagnosticCollection.Items.Add(new Diagnostic { Message = "Current diagnostic" });
        string previousStatus = vm.ProjectWorkflowStatus;
        var previousDiagnostics = vm.DiagnosticCollection.Items.ToArray();

        if (error)
        {
            completed.SetException(scenario == "unchanged"
                ? new InvalidOperationException("late discovery error")
                : new Exception("late discovery error"));
        }
        else
        {
            completed.SetResult(new TestDiscoveryResult(
                [new DiscoveredTestCase("old", "executor", "source", "Example.Old", "Old case", null, null)],
                ["late discovery warning"]));
        }
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
        if (scenario == "empty")
        {
            Assert.IsNull(vm.SelectedWorkflowProject);
            Assert.IsFalse(vm.InspectSelectedProjectCommand.CanExecute(null));
        }
        if (scenario == "cancel")
        {
            Assert.AreSame(originalWorkspace, vm.Workspace);
            Assert.AreSame(originalProject, vm.SelectedWorkflowProject);
        }
        Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
        CollectionAssert.AreEqual(previousDiagnostics, vm.DiagnosticCollection.Items.ToArray());
        if (scenario != "unchanged")
        {
            Assert.AreSame(current, vm.DiscoveredTestCases.Single());
            Assert.AreSame(current, vm.SelectedDiscoveredTestCase);
            Assert.AreEqual(scenario == "cancel" ? "Project action canceled." : previousStatus, vm.ProjectWorkflowStatus);
            Assert.AreEqual(scenario == "cancel" ? "Project action canceled." : "Current editor status", vm.Editor.StatusText);
            Assert.AreEqual("Current notification", vm.Editor.NotificationText);
        }
        else if (error)
        {
            Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
            Assert.AreEqual("Adapter test discovery failed: late discovery error", vm.ProjectWorkflowStatus);
            Assert.AreEqual("Adapter test discovery failed.", vm.Editor.StatusText);
            Assert.AreEqual("late discovery error", vm.Editor.NotificationText);
        }
        else
        {
            Assert.AreEqual("Old case", vm.DiscoveredTestCases.Single().DisplayName);
            StringAssert.Contains(vm.ProjectWorkflowStatus, "VSTest discovered 1 cases.");
            StringAssert.Contains(vm.ProjectWorkflowStatus, "late discovery warning");
            Assert.AreEqual("Current editor status", vm.Editor.StatusText);
            Assert.AreEqual("Current notification", vm.Editor.NotificationText);
        }
    }

    [TestMethod]
    public async Task DiscoverAdapterTests_ProjectChangeRemainsBusyUntilOldDiscoveryCompletes()
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestDiscoveryResult> completed = NewCompletion<TestDiscoveryResult>();
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task oldOperation = vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[0];
        Assert.IsTrue(token.IsCancellationRequested);
        Assert.IsTrue(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.InspectSelectedProjectCommand.CanExecute(null));
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        Assert.IsNull(vm.ProjectInspection);
        Assert.IsFalse(vm.DiscoverAdapterTestsCommand.CanExecute(null));
        Assert.IsFalse(vm.BuildWorkspaceCommand.CanExecute(null));
        Assert.IsFalse(vm.RunWorkspaceTestsCommand.CanExecute(null));
        await vm.BuildWorkspaceAsync();
        await fixture.Builder.DidNotReceive().BuildProjectAsync(
            Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>());
        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);
        _ = fixture.Discovery.Received(1).DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await fixture.RuntimeBuilder.Received(1).BuildAsync(
            Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>());

        completed.SetResult(new TestDiscoveryResult(
            [new DiscoveredTestCase("old", "executor", "source", "Old", "Old", null, null)], []));
        await oldOperation.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsTrue(vm.InspectSelectedProjectCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task DiscoverAdapterTests_EmptyDiscoveryShowsEmptyResult()
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        fixture.Discovery.DiscoverAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new TestDiscoveryResult([], [])));

        await vm.DiscoverAdapterTestsCommand.ExecuteAsync(null);

        Assert.AreEqual(0, vm.DiscoveredTestCases.Count);
        Assert.IsNull(vm.SelectedDiscoveredTestCase);
        Assert.AreEqual("VSTest discovered 0 cases.", vm.ProjectWorkflowStatus);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
    }

    [TestMethod]
    public async Task RunDiscoveredTestCase_UsesSelectionAndDiscardsChangedSelection()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase first = new("id1", "executor", "assembly", "Example.First", "First", null, null);
        DiscoveredTestCase second = new("id2", "executor", "assembly", "Example.Second", "Second", null, null);
        vm.DiscoveredTestCases.Add(first);
        vm.DiscoveredTestCases.Add(second);
        vm.SelectedDiscoveredTestCase = first;
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.CaseExecution.RunCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        Task operation = vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _ = fixture.CaseExecution.Received(1).RunCaseAsync(
            vm.ProjectInspection!.TargetPath!, Path.GetDirectoryName(fixture.SecondProject)!, first, Arg.Any<CancellationToken>());
        vm.SelectedDiscoveredTestCase = second;
        completed.SetResult(new TestRunSummary
        {
            Cases = { new TestCaseResult("First", "Passed", null, null, "Example.First", "id1", null) },
        });
        await operation;
        Assert.AreEqual(0, vm.ProjectTestResults.Count);
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("selection")]
    [DataRow("project-return")]
    public async Task RunDiscoveredTestCase_InterruptedBuildDoesNotStartExecution(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.First", "First", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<bool> completed = NewCompletion<bool>();
        fixture.RuntimeBuilder.BuildAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (scenario == "cancel")
        {
            vm.CancelProjectWorkflowCommand.Execute(null);
        }
        else if (scenario == "selection")
        {
            vm.SelectedDiscoveredTestCase = null;
        }
        else
        {
            var originalProject = vm.SelectedWorkflowProject;
            vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
            vm.SelectedWorkflowProject = originalProject;
        }
        Assert.IsTrue(token.IsCancellationRequested);
        string status = vm.ProjectWorkflowStatus;
        completed.SetResult(true);
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        _ = fixture.CaseExecution.DidNotReceive().RunCaseAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>());
        Assert.AreEqual(scenario == "project-return" ? status : "Project action canceled.", vm.ProjectWorkflowStatus);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RunDiscoveredTestCase_ForcedOverlapCannotPublishStaleCompletion(bool error)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.First", "First", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.CaseExecution.RunCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsFalse(vm.RunDiscoveredTestCaseCommand.CanExecute(null));
        await vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        Assert.IsTrue(token.IsCancellationRequested);
        Assert.IsTrue(vm.ProjectWorkflowBusy);
        vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
        vm.DiagnosticCollection.Items.Add(new Diagnostic { Message = "Current diagnostic" });
        var diagnostics = vm.DiagnosticCollection.Items.ToArray();
        vm.Editor.NotificationText = "Current notification";
        if (error)
        {
            completed.SetException(new InvalidOperationException("late error"));
        }
        else
        {
            completed.SetResult(new TestRunSummary
            {
                Cases = { new TestCaseResult("Old", "Passed", null, null, "Example.First", "id", null) },
                Messages = { "old message" },
            });
        }
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreSame(selected, vm.SelectedDiscoveredTestCase);
        Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
        CollectionAssert.AreEqual(diagnostics, vm.DiagnosticCollection.Items.ToArray());
        Assert.AreEqual("Project action canceled.", vm.ProjectWorkflowStatus);
        Assert.AreEqual("Project action canceled.", vm.Editor.StatusText);
        Assert.AreEqual("Current notification", vm.Editor.NotificationText);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        _ = fixture.CaseExecution.Received(1).RunCaseAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow("unchanged")]
    [DataRow("cancel")]
    [DataRow("selection")]
    [DataRow("project")]
    [DataRow("workspace")]
    public async Task RunDiscoveredTestCase_LateResultRespectsWorkbenchContext(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.Late", "Late", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.CaseExecution.RunCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        switch (scenario)
        {
            case "cancel":
                vm.CancelProjectWorkflowCommand.Execute(null);
                break;
            case "selection":
                vm.SelectedDiscoveredTestCase = null;
                break;
            case "project":
                vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
                break;
            case "workspace":
                string otherSolution = Path.Combine(fixture.Root, "Other.slnx");
                await File.WriteAllTextAsync(otherSolution, "<Solution><Project Path=\"first\\App.csproj\" /></Solution>");
                await vm.OpenWorkspaceFileAsync(otherSolution);
                Assert.AreEqual(otherSolution, vm.Workspace?.EntryPath);
                break;
        }

        Assert.AreEqual(scenario != "unchanged", token.IsCancellationRequested);
        vm.Editor.StatusText = "Current editor status";
        vm.Editor.NotificationText = "Current notification";
        if (scenario != "unchanged")
        {
            vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
            vm.DiagnosticCollection.Items.Add(new Diagnostic { Message = "Current diagnostic" });
        }
        string previousWorkflowStatus = vm.ProjectWorkflowStatus;
        var previousDiagnostics = vm.DiagnosticCollection.Items.ToArray();
        completed.SetResult(new TestRunSummary
        {
            Outcome = TestRunOutcome.Failed,
            TotalCount = 1,
            FailedCount = 1,
            Failures = { new TestRunFailure { TestName = "Late", Message = "late failure", SourcePath = Path.Combine(fixture.Root, "Tests.cs"), LineNumber = 7 } },
            Cases = { new TestCaseResult("Late", "Failed", null, "Example", "Example.Late", "id", null) },
            Messages = { "late adapter message" },
        });
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsFalse(vm.ProjectWorkflowBusy);
        if (scenario == "unchanged")
        {
            Assert.AreEqual("Failed: Late", vm.ProjectTestResults.Single().Children.Single().Label);
            Assert.IsTrue(vm.DiagnosticCollection.Items.Any(item => item.Message.Contains("late failure", StringComparison.Ordinal)));
            StringAssert.Contains(vm.ProjectWorkflowStatus, "late adapter message");
            Assert.AreEqual(vm.ProjectWorkflowStatus, vm.Editor.StatusText);
        }
        else
        {
            Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
            CollectionAssert.AreEqual(previousDiagnostics, vm.DiagnosticCollection.Items.ToArray());
            Assert.AreEqual(scenario is "cancel" or "selection" ? "Project action canceled." : previousWorkflowStatus, vm.ProjectWorkflowStatus);
            Assert.AreEqual(scenario is "cancel" or "selection" ? "Project action canceled." : "Current editor status", vm.Editor.StatusText);
        }
        Assert.AreEqual("Current notification", vm.Editor.NotificationText);
    }

    [TestMethod]
    [DataRow("unchanged")]
    [DataRow("cancel")]
    [DataRow("selection")]
    [DataRow("project")]
    [DataRow("workspace")]
    public async Task RunDiscoveredTestCase_LateErrorRespectsWorkbenchContext(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.Late", "Late", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.CaseExecution.RunCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                entered.TrySetResult(call.Arg<CancellationToken>());
                return completed.Task;
            });

        Task operation = vm.RunDiscoveredTestCaseCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _ = fixture.CaseExecution.Received(1).RunCaseAsync(
            vm.ProjectInspection!.TargetPath!, Path.GetDirectoryName(fixture.SecondProject)!, selected, Arg.Any<CancellationToken>());
        switch (scenario)
        {
            case "cancel":
                vm.CancelProjectWorkflowCommand.Execute(null);
                break;
            case "selection":
                DiscoveredTestCase other = new("other", "executor", "assembly", "Example.Other", "Other", null, null);
                vm.DiscoveredTestCases.Add(other);
                vm.SelectedDiscoveredTestCase = other;
                break;
            case "project":
                vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
                break;
            case "workspace":
                string otherSolution = Path.Combine(fixture.Root, "Other.slnx");
                await File.WriteAllTextAsync(otherSolution, "<Solution><Project Path=\"first\\App.csproj\" /></Solution>");
                await vm.OpenWorkspaceFileAsync(otherSolution);
                Assert.AreEqual(otherSolution, vm.Workspace?.EntryPath);
                break;
        }

        Assert.AreEqual(scenario != "unchanged", token.IsCancellationRequested);
        vm.Editor.StatusText = "Current editor status";
        vm.Editor.NotificationText = "Current notification";
        vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
        vm.DiagnosticCollection.Items.Add(new Diagnostic { Message = "Current diagnostic" });
        string previousWorkflowStatus = vm.ProjectWorkflowStatus;
        var previousDiagnostics = vm.DiagnosticCollection.Items.ToArray();
        completed.SetException(new InvalidOperationException("late adapter error"));
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
        CollectionAssert.AreEqual(previousDiagnostics, vm.DiagnosticCollection.Items.ToArray());
        if (scenario == "unchanged")
        {
            Assert.AreEqual("Adapter case execution failed: late adapter error", vm.ProjectWorkflowStatus);
            Assert.AreEqual("Adapter case execution failed.", vm.Editor.StatusText);
            Assert.AreEqual("late adapter error", vm.Editor.NotificationText);
        }
        else
        {
            bool reportCancellation = scenario is "cancel" or "selection";
            Assert.AreEqual(reportCancellation ? "Project action canceled." : previousWorkflowStatus, vm.ProjectWorkflowStatus);
            Assert.AreEqual(reportCancellation ? "Project action canceled." : "Current editor status", vm.Editor.StatusText);
            Assert.AreEqual("Current notification", vm.Editor.NotificationText);
        }
    }

    [TestMethod]
    public async Task DebugDiscoveredTestCase_ReportsCancellationFromExecutionService()
    {
        if (Environment.GetEnvironmentVariable(IsolatedDebugProcessVariable) != "1")
        {
            await RunDebugTestsIsolatedAsync(
                nameof(DebugDiscoveredTestCase_ReportsCancellationFromExecutionService), expectedCount: 1);
            return;
        }

        await DebugUiReady.Value.WaitAsync(TimeSpan.FromSeconds(20));
        await Dispatcher.UIThread.InvokeAsync(DebugDiscoveredTestCaseCancellationCoreAsync);
    }

    private static async Task DebugDiscoveredTestCaseCancellationCoreAsync()
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true, debugCase: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.Canceled", "Canceled", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        ITestCaseDebugExecutionService debug = (ITestCaseDebugExecutionService)fixture.CaseExecution;
        debug.DebugCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(),
                Arg.Any<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<TestRunSummary>(new OperationCanceledException()));

        await vm.DebugDiscoveredTestCaseCommand.ExecuteAsync(null);

        Assert.AreEqual("Project action canceled.", vm.ProjectWorkflowStatus);
        Assert.AreEqual("Project action canceled.", vm.Editor.StatusText);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.HasDebugSession);
    }

    [TestMethod]
    [DataRow("unchanged")]
    [DataRow("cancel")]
    [DataRow("selection")]
    [DataRow("project")]
    [DataRow("workspace")]
    public async Task DebugDiscoveredTestCase_LateErrorRespectsWorkbenchContext(string scenario)
    {
        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Assert.Inconclusive("The Avalonia editor requires a graphical display.");
        }
        if (Environment.GetEnvironmentVariable(IsolatedDebugProcessVariable) != "1")
        {
            await IsolatedLateError.Value;
            return;
        }
        await DebugUiReady.Value.WaitAsync(TimeSpan.FromSeconds(20));
        await Dispatcher.UIThread.InvokeAsync(() => DebugLateErrorCoreAsync(scenario));
    }

    private static async Task DebugLateErrorCoreAsync(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true, debugCase: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.Late", "Late", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        ITestCaseDebugExecutionService debug = (ITestCaseDebugExecutionService)fixture.CaseExecution;
        debug.DebugCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(),
            Arg.Any<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), Arg.Any<CancellationToken>())
            .Returns(call => FailAfterAttachAsync(
                call.Arg<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), call.Arg<CancellationToken>()));

        async Task<TestRunSummary> FailAfterAttachAsync(
            Func<int, CancellationToken, Task<IAsyncDisposable>> attach, CancellationToken cancellationToken)
        {
            await using IAsyncDisposable lease = await attach(4242, cancellationToken);
            entered.TrySetResult(cancellationToken);
            return await completed.Task;
        }

        Assert.IsTrue(vm.DebugDiscoveredTestCaseCommand.CanExecute(null));
        Task operation = vm.DebugDiscoveredTestCaseCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(vm.HasDebugSession);
        _ = debug.Received(1).DebugCaseAsync(vm.ProjectInspection!.TargetPath!,
            Path.GetDirectoryName(fixture.SecondProject)!, selected,
            Arg.Any<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), Arg.Any<CancellationToken>());
        switch (scenario)
        {
            case "cancel":
                vm.CancelProjectWorkflowCommand.Execute(null);
                break;
            case "selection":
                DiscoveredTestCase other = new("other", "executor", "assembly", "Example.Other", "Other", null, null);
                vm.DiscoveredTestCases.Add(other);
                vm.SelectedDiscoveredTestCase = other;
                break;
            case "project":
                vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
                break;
            case "workspace":
                string otherSolution = Path.Combine(fixture.Root, "Other.slnx");
                await File.WriteAllTextAsync(otherSolution, "<Solution><Project Path=\"first\\App.csproj\" /></Solution>");
                await vm.OpenWorkspaceFileAsync(otherSolution);
                Assert.AreEqual(otherSolution, vm.Workspace?.EntryPath);
                break;
        }

        Assert.AreEqual(scenario != "unchanged", token.IsCancellationRequested);
        await WaitForLanguageAnalysisAsync(vm);
        vm.Editor.StatusText = "Current editor status";
        vm.Editor.NotificationText = "Current notification";
        vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
        vm.DiagnosticCollection.Items.Add(new Diagnostic { Message = "Current diagnostic" });
        string previousWorkflowStatus = vm.ProjectWorkflowStatus;
        var previousDiagnostics = vm.DiagnosticCollection.Items.ToArray();
        completed.SetException(new InvalidOperationException("late debug error"));
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.HasDebugSession);
        await fixture.Debugger.Received(1).StartSessionAsync(
            Arg.Is<DebugLaunchRequest>(request => request.AttachToExistingProcess && request.ProcessId == 4242),
            Arg.Any<CancellationToken>());
        await fixture.Debugger.Received(1).SetBreakpointsAsync(
            "session", Path.Combine(fixture.Root, "Tests.cs"),
            Arg.Is<IReadOnlyList<int>>(lines => lines.Count == 1 && lines[0] == 1), Arg.Any<CancellationToken>());
        await fixture.Debugger.Received(1).StopSessionAsync("session", CancellationToken.None);
        Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
        CollectionAssert.AreEqual(previousDiagnostics, vm.DiagnosticCollection.Items.ToArray());
        if (scenario == "unchanged")
        {
            Assert.AreEqual("Adapter case debugging failed: late debug error", vm.ProjectWorkflowStatus);
            Assert.AreEqual("Adapter case debugging failed.", vm.Editor.StatusText);
            Assert.AreEqual("late debug error", vm.Editor.NotificationText);
        }
        else
        {
            bool reportCancellation = scenario is "cancel" or "selection";
            Assert.AreEqual(reportCancellation ? "Project action canceled." : previousWorkflowStatus, vm.ProjectWorkflowStatus);
            Assert.AreEqual(reportCancellation ? "Project action canceled." : "Current editor status", vm.Editor.StatusText);
            Assert.AreEqual("Current notification", vm.Editor.NotificationText);
        }
    }

    [TestMethod]
    [DataRow("unchanged")]
    [DataRow("stop")]
    [DataRow("selection")]
    [DataRow("project")]
    [DataRow("workspace")]
    public async Task DebugDiscoveredTestCase_LateResultRespectsSessionAndContext(string scenario)
    {
        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Assert.Inconclusive("The Avalonia editor requires a graphical display.");
        }
        if (Environment.GetEnvironmentVariable(IsolatedDebugProcessVariable) != "1")
        {
            await IsolatedLateResult.Value;
            return;
        }
        await DebugUiReady.Value.WaitAsync(TimeSpan.FromSeconds(20));
        await Dispatcher.UIThread.InvokeAsync(() => DebugLateResultCoreAsync(scenario));
    }

    private static async Task DebugLateResultCoreAsync(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(useOutputDirectory: true, debugCase: true);
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        DiscoveredTestCase selected = new("id", "executor", "assembly", "Example.Late", "Late", null, null);
        vm.DiscoveredTestCases.Add(selected);
        vm.SelectedDiscoveredTestCase = selected;
        TaskCompletionSource<CancellationToken> entered = NewCompletion<CancellationToken>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        ITestCaseDebugExecutionService debug = (ITestCaseDebugExecutionService)fixture.CaseExecution;
        debug.DebugCaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DiscoveredTestCase>(),
            Arg.Any<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), Arg.Any<CancellationToken>())
            .Returns(call => CompleteAfterAttachAsync(
                call.Arg<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), call.Arg<CancellationToken>()));

        async Task<TestRunSummary> CompleteAfterAttachAsync(
            Func<int, CancellationToken, Task<IAsyncDisposable>> attach, CancellationToken cancellationToken)
        {
            await using IAsyncDisposable lease = await attach(4242, cancellationToken);
            entered.TrySetResult(cancellationToken);
            return await completed.Task;
        }

        Task operation = vm.DebugDiscoveredTestCaseCommand.ExecuteAsync(null);
        CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(vm.HasDebugSession);
        _ = debug.Received(1).DebugCaseAsync(vm.ProjectInspection!.TargetPath!,
            Path.GetDirectoryName(fixture.SecondProject)!, selected,
            Arg.Any<Func<int, CancellationToken, Task<IAsyncDisposable>>>(), Arg.Any<CancellationToken>());
        switch (scenario)
        {
            case "stop":
                Assert.IsTrue(vm.StopDebugSessionCommand.CanExecute(null));
                await vm.StopDebugSessionCommand.ExecuteAsync(null);
                Assert.IsTrue(vm.HasDebugSession);
                break;
            case "selection":
                vm.SelectedDiscoveredTestCase = null;
                break;
            case "project":
                vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
                break;
            case "workspace":
                string otherSolution = Path.Combine(fixture.Root, "Other.slnx");
                await File.WriteAllTextAsync(otherSolution, "<Solution><Project Path=\"first\\App.csproj\" /></Solution>");
                await vm.OpenWorkspaceFileAsync(otherSolution);
                break;
        }

        Assert.AreEqual(scenario != "unchanged", token.IsCancellationRequested);
        await WaitForLanguageAnalysisAsync(vm);
        if (scenario != "unchanged")
        {
            vm.ProjectTestResults.Add(new TestResultNode("Current result", []));
            vm.DiagnosticCollection.Items.Add(new Diagnostic { Message = "Current diagnostic" });
        }
        var diagnostics = vm.DiagnosticCollection.Items.ToArray();
        string status = vm.ProjectWorkflowStatus;
        vm.Editor.StatusText = "Current editor status";
        vm.Editor.NotificationText = "Current notification";
        completed.SetResult(new TestRunSummary
        {
            Outcome = TestRunOutcome.Failed,
            Failures = { new TestRunFailure { TestName = "Late", Message = "late failure", SourcePath = Path.Combine(fixture.Root, "Tests.cs"), LineNumber = 1 } },
            Cases = { new TestCaseResult("Late", "Failed", null, "Example", "Example.Late", "id", null) },
            Messages = { "late debug message" },
        });
        await operation.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsFalse(vm.ProjectWorkflowBusy);
        Assert.IsFalse(vm.HasDebugSession);
        await fixture.Debugger.Received(1).StopSessionAsync("session", CancellationToken.None);
        if (scenario == "unchanged")
        {
            Assert.AreEqual("Failed: Late", vm.ProjectTestResults.Single().Children.Single().Label);
            Assert.IsTrue(vm.DiagnosticCollection.Items.Any(item => item.Message.Contains("late failure", StringComparison.Ordinal)));
            StringAssert.Contains(vm.ProjectWorkflowStatus, "late debug message");
            Assert.AreEqual(vm.ProjectWorkflowStatus, vm.Editor.StatusText);
        }
        else
        {
            Assert.AreEqual("Current result", vm.ProjectTestResults.Single().Label);
            CollectionAssert.AreEqual(diagnostics, vm.DiagnosticCollection.Items.ToArray());
            Assert.AreEqual(scenario is "stop" or "selection" ? "Project action canceled." : status, vm.ProjectWorkflowStatus);
            Assert.AreEqual(scenario is "stop" or "selection" ? "Project action canceled." : "Current editor status", vm.Editor.StatusText);
        }
        Assert.AreEqual("Current notification", vm.Editor.NotificationText);
    }

    [TestMethod]
    public async Task TestSelectedMethod_UsesExactFilterAndInvalidatesLateResult()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[1];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        Assert.IsFalse(vm.TestSelectedMethodCommand.CanExecute(null));
        vm.WorkflowTestMethod = "  Example.Tests.Passing  ";
        Assert.IsTrue(vm.TestSelectedMethodCommand.CanExecute(null));

        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.Tests.RunTestsAsync(Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        Task operation = vm.TestSelectedMethodCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await fixture.Tests.Received(1).RunTestsAsync(
            Arg.Is<TestRunRequest>(request => request.ProjectPath == fixture.SecondProject
                && request.MatchTargetsExactly
                && request.Targets.Count == 1
                && request.Targets[0] == "Example.Tests.Passing"
                && request.TargetFramework == "net8.0"),
            Arg.Any<CancellationToken>());
        vm.WorkflowTestMethod = "Example.Tests.Other";
        completed.SetResult(new TestRunSummary
        {
            FailedCount = 1,
            Failures = { new TestRunFailure { TestName = "Stale", Message = "stale" } },
            Cases = { new TestCaseResult("Stale", "Failed", null, "Example", "Example.Stale", "1", "a") },
        });
        await operation;
        Assert.IsFalse(vm.DiagnosticCollection.Items.Any(item => item.Message.Contains("Stale", StringComparison.Ordinal)));
        Assert.AreEqual(0, vm.ProjectTestResults.Count);
        vm.SelectedWorkflowProject = vm.Workspace.Projects[0];
        Assert.AreEqual(string.Empty, vm.WorkflowTestMethod);
        Assert.IsFalse(vm.TestSelectedMethodCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task TestSelectedProject_DiscardsLateResultsAfterWorkspaceChange()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.Tests.RunTestsAsync(Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        Task operation = vm.TestSelectedProjectCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await vm.OpenWorkspaceFileAsync(fixture.SecondProject);
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
        completed.SetResult(new TestRunSummary
        {
            FailedCount = 1,
            Failures = { new TestRunFailure { TestName = "Stale", Message = "stale" } },
        });
        await operation;

        Assert.IsFalse(vm.DiagnosticCollection.Items.Any(item => item.Message.Contains("Stale", StringComparison.Ordinal)));
        Assert.IsNull(vm.SelectedWorkflowProject);
    }

    [TestMethod]
    public async Task WorkspaceTests_DiscardLateResultsWhenEntryChangesWithinSameRoot()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<TestRunSummary> completed = NewCompletion<TestRunSummary>();
        fixture.Tests.RunTestsAsync(Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        Task operation = vm.RunWorkspaceTestsCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        string otherSolution = Path.Combine(fixture.Root, "Other.slnx");
        await File.WriteAllTextAsync(otherSolution, "<Solution><Project Path=\"second\\Tests.csproj\" /></Solution>");
        await vm.OpenWorkspaceFileAsync(otherSolution);
        completed.SetResult(new TestRunSummary
        {
            Failures = { new TestRunFailure { TestName = "OldWorkspace", Message = "stale" } },
        });
        await operation;

        Assert.IsFalse(vm.DiagnosticCollection.Items.Any(item => item.Message.Contains("OldWorkspace", StringComparison.Ordinal)));
        Assert.AreEqual(otherSolution, vm.Workspace?.EntryPath);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
    }

    [TestMethod]
    public async Task WorkspaceBuild_DiscardsLateDiagnosticsWhenWorkspaceChanges()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<BuilderBuildResult> completed = NewCompletion<BuilderBuildResult>();
        fixture.Builder.BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                entered.TrySetResult(true);
                return completed.Task;
            });
        Task operation = vm.BuildWorkspaceCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await vm.OpenWorkspaceFileAsync(fixture.SecondProject);
        Assert.IsFalse(vm.AdapterDiscoveryCancellationPending);
        completed.SetResult(new BuilderBuildResult
        {
            ProjectPath = fixture.FirstProject,
            Diagnostics =
            {
                new BuilderDiagnostic { Code = "OLD", Message = "stale diagnostic" },
            },
        });
        await operation;

        Assert.IsFalse(vm.DiagnosticCollection.Items.Any(item => item.Code == "OLD"));
        Assert.AreEqual(fixture.SecondProject, vm.Workspace?.EntryPath);
        Assert.IsFalse(vm.ProjectWorkflowBusy);
    }

    [TestMethod]
    public async Task Inspection_DiscardsLateResultWhenSelectionChanges()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        MainWindowViewModel vm = fixture.ViewModel;
        TaskCompletionSource<bool> entered = NewCompletion<bool>();
        TaskCompletionSource<ProjectTargetInspection> completed = NewCompletion<ProjectTargetInspection>();
        ProjectWorkflowContext? captured = null;
        fixture.Resolver.InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<ProjectWorkflowContext>();
                entered.TrySetResult(true);
                return completed.Task;
            });
        vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
        Task inspection = vm.InspectSelectedProjectCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.SelectedWorkflowProject = vm.Workspace.Projects[1];
        completed.SetResult(new ProjectTargetInspection
        {
            Context = captured!,
            Configurations = ["Debug"],
            TargetFrameworks = ["net8.0"],
            TargetFramework = "net8.0",
        });
        await inspection;

        Assert.IsNull(vm.ProjectInspection);
        Assert.AreEqual(0, vm.WorkflowFrameworks.Count);
        Assert.AreEqual(fixture.SecondProject, vm.SelectedWorkflowProject.ProjectPath);
    }

#if NET10_0
    [TestMethod]
    public async Task DebugSelectedProject_UsesTheRealBuilderAndProducesARunnableAssembly()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AA98_RealWorkflow_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string project = Path.Combine(root, "RealApp.csproj");
            await File.WriteAllTextAsync(project,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>"
                + "<OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>"
                + "</PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(root, "Program.cs"),
                "System.Console.WriteLine(\"real workflow build\");");
            (int restoreExit, string restoreOutput) = await RunDotNetAsync(root, "restore", project, "--ignore-failed-sources", "-p:NuGetAudit=false");
            Assert.AreEqual(0, restoreExit, restoreOutput);

            using ServiceProvider services = new ServiceCollection().AddWorkbenchCodeStudioBuilding().BuildServiceProvider();
            IDebugSessionService debugger = Substitute.For<IDebugSessionService>();
            debugger.StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new DebugSessionInfo { SessionId = "real-build", State = DebugSessionState.Running }));
            EditorWorkflow workflow = new(new FileEditorDocument(), new DesignEditorFileDialogService(), new DesignTextDocumentStorageService());
            MainWindowViewModel vm = new(
                new AvaloniaEditorComponent(workflow, new EditorViewModel(workflow), null!),
                new PlanningExplorerViewModel(new MarkdownPlanningReader()),
                new DiagnosticCollectionViewModel(),
                null,
                null,
                new CSharpWorkspaceLoader(),
                new DesignWorkspaceFileDialogService(),
                services.GetRequiredService<ICodeStudioBuilderService>(),
                debugSessionService: debugger);
            await vm.OpenWorkspaceFileAsync(project);
            vm.SelectedWorkflowProject = vm.Workspace!.Projects[0];
            await vm.InspectSelectedProjectCommand.ExecuteAsync(null);
            Assert.IsTrue(vm.DebugSelectedProjectCommand.CanExecute(null), vm.ProjectWorkflowStatus);

            await vm.DebugSelectedProjectCommand.ExecuteAsync(null);

            string target = Path.Combine(root, "bin", "Debug", "net10.0", "RealApp.dll");
            Assert.IsTrue(vm.HasDebugSession, vm.ProjectWorkflowStatus + Environment.NewLine
                + string.Join(Environment.NewLine, vm.DiagnosticCollection.Items.Select(item => $"{item.Code}: {item.Message}")));
            await debugger.Received(1).StartSessionAsync(
                Arg.Is<DebugLaunchRequest>(request => request.Target == target),
                Arg.Any<CancellationToken>());
            (int runExit, string runOutput) = await RunDotNetAsync(root, target);
            Assert.AreEqual(0, runExit, vm.ProjectWorkflowStatus + Environment.NewLine + runOutput);
            StringAssert.Contains(runOutput, "real workflow build");

            await vm.StopDebugSessionCommand.ExecuteAsync(null);
            string dependencyDirectory = Path.Combine(root, "Dependency");
            Directory.CreateDirectory(dependencyDirectory);
            string dependencyProject = Path.Combine(dependencyDirectory, "Dependency.csproj");
            await File.WriteAllTextAsync(dependencyProject,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>"
                + "<TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(dependencyDirectory, "Greeting.cs"),
                "namespace ProbeDependency; public static class Greeting { public static string Value => \"dependency refreshed\"; }");
            await File.WriteAllTextAsync(project,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>"
                + "<OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>"
                + "</PropertyGroup><ItemGroup><Compile Remove=\"Dependency\\**\\*.cs\" />"
                + "<ProjectReference Include=\"Dependency\\Dependency.csproj\" /></ItemGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(root, "Program.cs"),
                "System.Console.WriteLine(ProbeDependency.Greeting.Value);");
            (int dependencyExit, string dependencyOutput) = await RunDotNetAsync(
                root, "build", dependencyProject, "-p:NuGetAudit=false", "--verbosity", "quiet");
            Assert.AreEqual(0, dependencyExit, dependencyOutput);
            (restoreExit, restoreOutput) = await RunDotNetAsync(root, "restore", project, "--ignore-failed-sources", "-p:NuGetAudit=false");
            Assert.AreEqual(0, restoreExit, restoreOutput);

            await vm.DebugSelectedProjectCommand.ExecuteAsync(null);
            Assert.IsTrue(vm.HasDebugSession, vm.ProjectWorkflowStatus);
            (runExit, runOutput) = await RunDotNetAsync(root, target);
            Assert.AreEqual(0, runExit, runOutput);
            StringAssert.Contains(runOutput, "dependency refreshed");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunDotNetAsync(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Environment.Remove("MSBuildSDKsPath");
        startInfo.Environment.Remove("MSBuildExtensionsPath");
        startInfo.Environment.Remove("MSBuildExtensionsPath32");
        startInfo.Environment.Remove("MSBuildToolsPath");
        startInfo.Environment.Remove("DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR");
        startInfo.Environment.Remove("DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR");
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output + Environment.NewLine + await error);
    }
#endif

    private static TaskCompletionSource<T> NewCompletion<T>()
    {
        return new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Fixture : IDisposable
    {
        private Fixture(string root, bool debugCase, MtpServerModeTestService? realMtpService)
        {
            Root = root;
            FirstProject = Path.Combine(root, "first", "App.csproj");
            SecondProject = Path.Combine(root, "second", "Tests.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(FirstProject)!);
            Directory.CreateDirectory(Path.GetDirectoryName(SecondProject)!);
            File.WriteAllText(FirstProject, "<Project />");
            File.WriteAllText(SecondProject, "<Project />");
            Solution = Path.Combine(root, "Projects.slnx");
            File.WriteAllText(Solution, "<Solution><Project Path=\"first\\App.csproj\" /><Project Path=\"second\\Tests.csproj\" /></Solution>");

            Resolver = Substitute.For<IProjectTargetResolver>();
            Resolver.InspectAsync(Arg.Any<ProjectWorkflowContext>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(CreateInspection(call.Arg<ProjectWorkflowContext>())));
            Builder = Substitute.For<ICodeStudioBuilderService>();
            Builder.BuildProjectAsync(Arg.Any<BuilderBuildRequest>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    BuilderBuildRequest request = call.Arg<BuilderBuildRequest>();
                    return Task.FromResult(SuccessfulBuild(request.ProjectPath, request.Configuration!));
                });
            Tests = Substitute.For<ITestExecutionService>();
            Tests.RunTestsAsync(Arg.Any<TestRunRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new TestRunSummary()));
            Debugger = Substitute.For<IDebugSessionService>();
            Debugger.StartSessionAsync(Arg.Any<DebugLaunchRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new DebugSessionInfo { SessionId = "session", State = DebugSessionState.Running }));
            RuntimeBuilder = Substitute.For<IProjectRuntimeBuilder>();
            Discovery = Substitute.For<ITestDiscoveryService>();
            MtpDiscovery = Substitute.For<ITestDiscoveryService>();
            MtpCaseExecution = Substitute.For<ITestCaseExecutionService>();
            MtpProjectExecution = Substitute.For<IMtpProjectTestExecutionService>();
            CaseExecution = debugCase
                ? Substitute.For<ITestCaseExecutionService, ITestCaseDebugExecutionService>()
                : Substitute.For<ITestCaseExecutionService>();

            FileEditorDocument document = new();
            if (debugCase)
            {
                string source = Path.Combine(root, "Tests.cs");
                File.WriteAllText(source, string.Empty);
                document.Load(source, string.Empty);
            }
            ITestDiscoveryService mtpDiscovery = realMtpService ?? MtpDiscovery;
            ITestCaseExecutionService mtpCaseExecution = realMtpService ?? MtpCaseExecution;
            IMtpProjectTestExecutionService mtpProjectExecution = realMtpService ?? MtpProjectExecution;
            EditorWorkflow workflow = new(document, new DesignEditorFileDialogService(), new DesignTextDocumentStorageService());
            ViewModel = new MainWindowViewModel(
                new AvaloniaEditorComponent(workflow, new EditorViewModel(workflow), debugCase ? new EditorTextArea() : null!),
                new PlanningExplorerViewModel(new MarkdownPlanningReader()),
                new DiagnosticCollectionViewModel(),
                null,
                null,
                new CSharpWorkspaceLoader(),
                new DesignWorkspaceFileDialogService(),
                Builder,
                testExecutionService: Tests,
                debugSessionService: Debugger,
                projectTargetResolver: Resolver,
                projectRuntimeBuilder: RuntimeBuilder,
                testDiscoveryService: Discovery,
                testCaseExecutionService: CaseExecution,
                mtpTestService: mtpDiscovery,
                mtpCaseExecutionService: mtpCaseExecution,
                mtpProjectExecutionService: mtpProjectExecution);
        }

        public string Root { get; }
        public string Solution { get; }
        public string FirstProject { get; }
        public string SecondProject { get; }
        public string? OutputName { get; set; }
        public IProjectTargetResolver Resolver { get; }
        public ICodeStudioBuilderService Builder { get; }
        public ITestExecutionService Tests { get; }
        public IDebugSessionService Debugger { get; }
        public IProjectRuntimeBuilder RuntimeBuilder { get; }
        public ITestDiscoveryService Discovery { get; }
        public ITestCaseExecutionService CaseExecution { get; }
        public ITestDiscoveryService MtpDiscovery { get; }
        public ITestCaseExecutionService MtpCaseExecution { get; }
        public IMtpProjectTestExecutionService MtpProjectExecution { get; }
        public MainWindowViewModel ViewModel { get; }

        public static async Task<Fixture> CreateAsync(
            bool useOutputDirectory = false,
            bool debugCase = false,
            MtpServerModeTestService? realMtpService = null,
            string? rootParent = null)
        {
            string root = Path.Combine(rootParent ?? (useOutputDirectory ? AppContext.BaseDirectory : Path.GetTempPath()), $"AA98_WorkflowTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            Fixture fixture = new(root, debugCase, realMtpService);
            await fixture.ViewModel.OpenWorkspaceFileAsync(fixture.Solution);
            return fixture;
        }

        public string CreateRuntimeFiles(string project, string configuration = "Debug")
        {
            string target = GetTargetPath(project, configuration);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, "assembly");
            File.WriteAllText(Path.ChangeExtension(target, ".runtimeconfig.json"), "{}");
            File.WriteAllText(Path.ChangeExtension(target, ".deps.json"), "{}");
            return target;
        }

        public BuilderBuildResult SuccessfulBuild(string project, string configuration)
        {
            return new BuilderBuildResult
            {
                ProjectPath = project,
                Succeeded = true,
                Artifacts =
                {
                    new BuilderCompilationArtifact
                    {
                        Kind = "PrimaryOutput",
                        Path = GetTargetPath(project, configuration),
                        TargetFramework = "net8.0",
                    },
                },
            };
        }

        public void Dispose()
        {
            Directory.Delete(Root, recursive: true);
        }

        private ProjectTargetInspection CreateInspection(ProjectWorkflowContext context)
        {
            return new ProjectTargetInspection
            {
                Context = context,
                Configurations = ["Debug", "Release"],
                TargetFrameworks = ["net8.0"],
                TargetFramework = "net8.0",
                TargetPath = GetTargetPath(context.Project.ProjectPath, context.Configuration, OutputName),
                OutputType = "Exe",
                FrameworkIdentifier = ".NETCoreApp",
                IsTestProject = "false",
            };
        }

        private static string GetTargetPath(string project, string configuration, string? name = null)
        {
            return Path.Combine(
                Path.GetDirectoryName(project)!,
                "bin",
                configuration,
                "net8.0",
                (name ?? Path.GetFileNameWithoutExtension(project)) + ".dll");
        }
    }
}
