using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Testing.DependencyInjection;
using AA98_AvlnCodeStudio.Base.Testing.Models;
using AA98_AvlnCodeStudio.Base.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Testing.Platform.ServerMode.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class MtpServerModeTestServiceTests
{
    [TestMethod]
    public async Task DiscoverAsync_PreservesOpaqueIdentityAndStructuredLocation()
    {
        const string opaqueUid = "urn:fixture/%2F..: test node #7";
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode(opaqueUid, "Selected case", "discovered", "C:\\fixture\\Tests.cs", 23));
        MtpServerModeTestService service = CreateService(client);

        TestDiscoveryResult result = await service.DiscoverAsync(AssemblyPath, ProjectDirectory);

        DiscoveredTestCase testCase = result.Cases.Single();
        Assert.AreEqual(opaqueUid, testCase.Id);
        Assert.AreEqual(TestCaseProvider.MicrosoftTestingPlatformServerMode, testCase.Provider);
        Assert.AreEqual("Selected case", testCase.DisplayName);
        Assert.AreEqual("C:\\fixture\\Tests.cs", testCase.CodeFilePath);
        Assert.AreEqual(23, testCase.LineNumber);
        Assert.IsTrue(client.Initialized);
        Assert.IsTrue(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_ExecutesOnlyTheExactSelectedOpaqueIdentity()
    {
        const string opaqueUid = "uid:Case/007 (no parsing)";
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode(opaqueUid, "Selected", "discovered"));
        client.DiscoveryUpdates.Add(ActionNode("other:case/8", "Other", "discovered"));
        client.RunUpdates.Add(ActionNode(opaqueUid, "Selected", "passed"));
        MtpServerModeTestService service = CreateService(client);
        DiscoveredTestCase selected = MtpCase(opaqueUid);

        TestRunSummary summary = await service.RunCaseAsync(AssemblyPath, ProjectDirectory, selected);

        CollectionAssert.AreEqual(new[] { opaqueUid }, client.ExecutedUids!.ToArray());
        Assert.AreEqual(TestRunOutcome.Passed, summary.Outcome);
        Assert.AreEqual(1, summary.TotalCount);
        Assert.AreEqual(opaqueUid, summary.Cases.Single().TestId);
        Assert.AreEqual("Passed", summary.Cases.Single().Outcome);
        Assert.IsTrue(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_MapsStructuredFailureDetails()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("case-1", "Failure", "discovered"));
        client.RunUpdates.Add(ActionNode(
            "case-1",
            "Failure",
            "failed",
            "C:\\fixture\\Failure.cs",
            41,
            "assertion failed",
            "stack trace"));

        TestRunSummary summary = await CreateService(client).RunCaseAsync(
            AssemblyPath, ProjectDirectory, MtpCase("case-1"));

        Assert.AreEqual(TestRunOutcome.Failed, summary.Outcome);
        Assert.AreEqual(1, summary.FailedCount);
        Assert.AreEqual("assertion failed", summary.Failures.Single().Message);
        Assert.AreEqual("stack trace", summary.Failures.Single().StackTrace);
        Assert.AreEqual("C:\\fixture\\Failure.cs", summary.Failures.Single().SourcePath);
        Assert.AreEqual(41, summary.Failures.Single().LineNumber);
    }

    [TestMethod]
    public async Task RunProjectAsync_AggregatesEveryDiscoveredFinalResult()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("passed-uid", "Passed case", "discovered"));
        client.DiscoveryUpdates.Add(ActionNode("failed-uid", "Failed case", "discovered"));
        client.DiscoveryUpdates.Add(ActionNode("skipped-uid", "Skipped case", "discovered"));
        client.RunUpdates.Add(ActionNode("passed-uid", "Passed case", "passed"));
        client.RunUpdates.Add(ActionNode(
            "failed-uid", "Failed case", "failed", "C:\\fixture\\Failure.cs", 19, "assertion failed", "failure stack"));
        client.RunUpdates.Add(ActionNode("skipped-uid", "Skipped case", "skipped"));

        TestRunSummary summary = await CreateService(client).RunProjectAsync(AssemblyPath, ProjectDirectory);

        Assert.IsTrue(client.RunAllRequested);
        Assert.IsNull(client.ExecutedUids);
        Assert.AreEqual(TestRunOutcome.Failed, summary.Outcome);
        Assert.AreEqual(3, summary.TotalCount);
        Assert.AreEqual(1, summary.PassedCount);
        Assert.AreEqual(1, summary.FailedCount);
        Assert.AreEqual(1, summary.SkippedCount);
        CollectionAssert.AreEquivalent(
            new[] { "passed-uid", "failed-uid", "skipped-uid" },
            summary.Cases.Select(result => result.TestId).ToArray());
        Assert.AreEqual("assertion failed", summary.Failures.Single().Message);
        Assert.AreEqual("C:\\fixture\\Failure.cs", summary.Failures.Single().SourcePath);
        Assert.IsTrue(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    [DataRow("error", "Error")]
    [DataRow("timed-out", "Timeout")]
    public async Task RunProjectAsync_MapsTerminalErrorStatesAsFailures(
        string executionState,
        string expectedOutcome)
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("terminal-uid", "Terminal case", "discovered"));
        client.RunUpdates.Add(ActionNode("terminal-uid", "Terminal case", executionState));

        TestRunSummary summary = await CreateService(client).RunProjectAsync(AssemblyPath, ProjectDirectory);

        Assert.AreEqual(TestRunOutcome.Failed, summary.Outcome);
        Assert.AreEqual(1, summary.TotalCount);
        Assert.AreEqual(1, summary.FailedCount);
        Assert.AreEqual(expectedOutcome, summary.Cases.Single().Outcome);
        Assert.AreEqual(
            $"The MTP test case completed with state '{executionState}'.",
            summary.Failures.Single().Message);
    }

    [TestMethod]
    public async Task RunProjectAsync_RejectsIncompleteRunInsteadOfReportingSuccess()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("first", "First", "discovered"));
        client.DiscoveryUpdates.Add(ActionNode("second", "Second", "discovered"));
        client.RunUpdates.Add(ActionNode("first", "First", "passed"));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).RunProjectAsync(AssemblyPath, ProjectDirectory));

        StringAssert.Contains(error.Message, "without final results for 1");
        Assert.IsFalse(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunProjectAsync_RejectsEmptyDiscoveryInsteadOfReportingSuccess()
    {
        FakeMtpServerClient client = new();

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).RunProjectAsync(AssemblyPath, ProjectDirectory));

        StringAssert.Contains(error.Message, "no executable test actions");
        Assert.IsFalse(client.RunAllRequested);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunProjectAsync_ReportsCanceledResultAndCleansUpClient()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("canceled", "Canceled case", "discovered"));
        client.RunUpdates.Add(ActionNode("canceled", "Canceled case", "canceled"));

        TestRunSummary summary = await CreateService(client).RunProjectAsync(AssemblyPath, ProjectDirectory);

        Assert.AreEqual(TestRunOutcome.Canceled, summary.Outcome);
        Assert.AreEqual(1, summary.FailedCount);
        Assert.AreEqual("Canceled", summary.Cases.Single().Outcome);
        Assert.IsTrue(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunProjectAsync_ObservesCancellationAndShutsDownClientWithoutSuccess()
    {
        FakeMtpServerClient client = new() { BlockRun = true };
        client.DiscoveryUpdates.Add(ActionNode("case-1", "Selected", "discovered"));
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            () => CreateService(client).RunProjectAsync(AssemblyPath, ProjectDirectory, cancellation.Token));

        Assert.IsTrue(client.RunAllRequested);
        Assert.IsTrue(client.ReceivedCancelableRun);
        Assert.IsFalse(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_RejectsMissingFinalResult()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("case-1", "Selected", "discovered"));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).RunCaseAsync(AssemblyPath, ProjectDirectory, MtpCase("case-1")));

        StringAssert.Contains(error.Message, "without a final result");
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_PropagatesStructuredServerError()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("case-1", "Selected", "discovered"));
        client.RunException = new MtpServerErrorException(-32001, "fixture JSON-RPC error");

        MtpServerModeException error = await Assert.ThrowsExactlyAsync<MtpServerModeException>(
            () => CreateService(client).RunCaseAsync(AssemblyPath, ProjectDirectory, MtpCase("case-1")));

        Assert.AreEqual(-32001, error.ErrorCode);
        Assert.AreEqual("fixture JSON-RPC error", error.InnerException!.Message);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task DiscoverAsync_RejectsActionWithoutIdentity()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode(null, "Missing identity", "discovered"));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).DiscoverAsync(AssemblyPath, ProjectDirectory));

        StringAssert.Contains(error.Message, "without an opaque");
    }

    [TestMethod]
    public async Task DiscoverAsync_RejectsConflictingDuplicateIdentities()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("duplicate-uid", "First", "discovered"));
        client.DiscoveryUpdates.Add(ActionNode("duplicate-uid", "Different case", "discovered"));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).DiscoverAsync(AssemblyPath, ProjectDirectory));

        StringAssert.Contains(error.Message, "ambiguous");
    }

    [TestMethod]
    public async Task DiscoverAsync_RequiresNegotiatedDiscoveryCapability()
    {
        FakeMtpServerClient client = new() { SupportsDiscovery = false };

        await Assert.ThrowsExactlyAsync<NotSupportedException>(
            () => CreateService(client).DiscoverAsync(AssemblyPath, ProjectDirectory));

        Assert.IsTrue(client.Initialized);
        Assert.IsFalse(client.DiscoveryRequested);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task DiscoverAsync_RejectsServerErrorLog()
    {
        FakeMtpServerClient client = new();
        client.ServerLogs.Add(new MtpLogEventArgs("error", "discovery failed"));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).DiscoverAsync(AssemblyPath, ProjectDirectory));

        StringAssert.Contains(error.Message, "discovery failed");
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task DiscoverAsync_RejectsServerErrorLogWithoutMessage()
    {
        FakeMtpServerClient client = new();
        client.ServerLogs.Add(new MtpLogEventArgs("error", string.Empty));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).DiscoverAsync(AssemblyPath, ProjectDirectory));

        StringAssert.Contains(error.Message, "without a message");
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_RejectsServerErrorLogWithoutMessage()
    {
        FakeMtpServerClient client = new();
        client.DiscoveryUpdates.Add(ActionNode("case-1", "Selected", "discovered"));
        client.RunUpdates.Add(ActionNode("case-1", "Selected", "passed"));
        client.ServerLogs.Add(new MtpLogEventArgs("error", string.Empty));

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateService(client).RunCaseAsync(
                AssemblyPath, ProjectDirectory, MtpCase("case-1")));

        StringAssert.Contains(error.Message, "without a message");
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task DiscoverAsync_ExposesStructuredLaunchFailure()
    {
        FakeMtpServerClient client = new();
        MtpServerConnectionClosedException launchFailure = new("server closed before connecting");
        MtpServerModeTestService service = new(new FakeMtpServerClientFactory(client, launchFailure));

        MtpServerModeException error = await Assert.ThrowsExactlyAsync<MtpServerModeException>(
            () => service.DiscoverAsync(AssemblyPath, ProjectDirectory));

        Assert.IsNull(error.ErrorCode);
        Assert.AreSame(launchFailure, error.InnerException);
        Assert.IsFalse(client.Initialized);
    }

    [TestMethod]
    public async Task DiscoverAsync_ObservesCancellationAndShutsDownClient()
    {
        FakeMtpServerClient client = new() { BlockDiscovery = true };
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            () => CreateService(client).DiscoverAsync(AssemblyPath, ProjectDirectory, cancellation.Token));

        Assert.IsTrue(client.ReceivedCancelableDiscovery);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_ObservesCancellationAndShutsDownClient()
    {
        FakeMtpServerClient client = new()
        {
            BlockRun = true,
        };
        client.DiscoveryUpdates.Add(ActionNode("case-1", "Selected", "discovered"));
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            () => CreateService(client).RunCaseAsync(
                AssemblyPath, ProjectDirectory, MtpCase("case-1"), cancellation.Token));

        CollectionAssert.AreEqual(new[] { "case-1" }, client.ExecutedUids!.ToArray());
        Assert.IsTrue(client.ReceivedCancelableRun);
        Assert.IsFalse(client.Exited);
        Assert.IsTrue(client.Shutdown);
    }

    [TestMethod]
    public async Task RunCaseAsync_RejectsWrongProviderAndApplicationBeforeLaunching()
    {
        FakeMtpServerClient client = new();
        MtpServerModeTestService service = CreateService(client);

        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            service.RunCaseAsync(AssemblyPath, ProjectDirectory, new DiscoveredTestCase(
                "case-1", "executor://vstest", AssemblyPath, "Example.Test", "Test", null, null)));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            service.RunCaseAsync(
                AssemblyPath,
                ProjectDirectory,
                MtpCase("case-1") with { Source = Path.Combine(ProjectDirectory, "Other.dll") }));

        Assert.IsFalse(client.Initialized);
    }

    [TestMethod]
    public void AddCodeStudioMtpServerModeTesting_IsExplicitAndDoesNotReplaceWholeProjectExecution()
    {
        ServiceCollection services = new();
        services.AddCodeStudioTesting<DotNetTestExecutionService>();

        services.AddCodeStudioMtpServerModeTesting();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsInstanceOfType(provider.GetRequiredService<ITestDiscoveryService>(), typeof(MtpServerModeTestService));
        Assert.IsInstanceOfType(provider.GetRequiredService<ITestCaseExecutionService>(), typeof(MtpServerModeTestService));
        Assert.IsInstanceOfType(provider.GetRequiredService<IMtpProjectTestExecutionService>(), typeof(MtpServerModeTestService));
        Assert.IsInstanceOfType(provider.GetRequiredService<ITestExecutionService>(), typeof(DotNetTestExecutionService));
        Assert.IsNull(provider.GetService<ITestCaseDebugExecutionService>());
    }

    [TestMethod]
    public async Task RealMtpFixture_DiscoversRunsSelectedCaseAndWholeProject()
    {
        string fixtureRoot = Path.Combine(AppContext.BaseDirectory, "MtpServerModeFixture-" + Guid.NewGuid().ToString("N"));
        string sourceRoot = Path.Combine(fixtureRoot, "src");
        string outputRoot = Path.Combine(fixtureRoot, "bin");
        string intermediateRoot = Path.Combine(fixtureRoot, "obj");
        Directory.CreateDirectory(sourceRoot);
        string projectPath = Path.Combine(sourceRoot, "MtpFixture.csproj");
        string programPath = Path.Combine(sourceRoot, "Program.cs");
        string tracePath = Path.Combine(outputRoot, "Debug", "net10.0", "mtp-fixture.trace");
        try
        {
            await File.WriteAllTextAsync(projectPath, """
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
            await File.WriteAllTextAsync(programPath, """
                using System.Reflection;
                using Microsoft.Testing.Extensions;
                using Microsoft.Testing.Platform.Builder;
                using Microsoft.VisualStudio.TestTools.UnitTesting;

                ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
                builder.AddMSTest(() => new[] { Assembly.GetExecutingAssembly() });
                using ITestApplication app = await builder.BuildAsync();
                return await app.RunAsync();

                [TestClass]
                public sealed class FixtureTests
                {
                    [TestMethod]
                    public void Selected()
                        => File.AppendAllText("mtp-fixture.trace", "selected" + Environment.NewLine);

                    [TestMethod]
                    public void Unselected()
                        => File.AppendAllText("mtp-fixture.trace", "unselected" + Environment.NewLine);
                }
                """);

            await RunDotnetAsync(
                [
                    "build", projectPath,
                    "--configuration", "Debug",
                    "-p:BaseOutputPath=" + AddTrailingSeparator(outputRoot),
                    "-p:BaseIntermediateOutputPath=" + AddTrailingSeparator(intermediateRoot),
                ],
                sourceRoot);

            string fixtureAssembly = Path.Combine(outputRoot, "Debug", "net10.0", "MtpFixture.dll");
            MtpServerModeTestService service = new();
            TestDiscoveryResult discovery = await service.DiscoverAsync(fixtureAssembly, sourceRoot);
            Assert.AreEqual(2, discovery.Cases.Count, string.Join("; ", discovery.Warnings));
            DiscoveredTestCase selected = discovery.Cases.Single(test =>
                test.DisplayName.Contains("Selected", StringComparison.Ordinal));

            TestRunSummary summary = await service.RunCaseAsync(fixtureAssembly, sourceRoot, selected);

            Assert.AreEqual(TestRunOutcome.Passed, summary.Outcome);
            Assert.AreEqual(selected.Id, summary.Cases.Single().TestId);
            Assert.AreEqual("selected" + Environment.NewLine, await File.ReadAllTextAsync(tracePath));

            File.Delete(tracePath);
            TestRunSummary projectSummary = await service.RunProjectAsync(fixtureAssembly, sourceRoot);

            Assert.AreEqual(TestRunOutcome.Passed, projectSummary.Outcome);
            Assert.AreEqual(2, projectSummary.TotalCount);
            Assert.AreEqual(2, projectSummary.PassedCount);
            CollectionAssert.AreEquivalent(
                new[] { "selected", "unselected" },
                (await File.ReadAllLinesAsync(tracePath)));
        }
        finally
        {
            if (Directory.Exists(fixtureRoot))
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }
    }

    private static readonly string AssemblyPath = typeof(MtpServerModeTestServiceTests).Assembly.Location;
    private static readonly string ProjectDirectory = AppContext.BaseDirectory;

    private static MtpServerModeTestService CreateService(FakeMtpServerClient client)
        => new(new FakeMtpServerClientFactory(client));

    private static DiscoveredTestCase MtpCase(string uid)
        => new(
            uid,
            string.Empty,
            AssemblyPath,
            string.Empty,
            "Selected",
            null,
            null)
        {
            Provider = TestCaseProvider.MicrosoftTestingPlatformServerMode,
        };

    private static MtpTestNodeUpdate ActionNode(
        string? uid,
        string displayName,
        string state,
        string? filePath = null,
        int? line = null,
        string? errorMessage = null,
        string? stackTrace = null)
    {
        Dictionary<string, object?> node = new()
        {
            ["node-type"] = "action",
            ["display-name"] = displayName,
            ["execution-state"] = state,
        };
        if (uid is not null)
        {
            node["uid"] = uid;
        }

        if (filePath is not null)
        {
            node["location.file"] = filePath;
        }

        if (line is not null)
        {
            node["location.line-start"] = line.Value;
        }

        if (errorMessage is not null)
        {
            node["error.message"] = errorMessage;
        }

        if (stackTrace is not null)
        {
            node["error.stacktrace"] = stackTrace;
        }

        return new MtpTestNodeUpdate(node, null);
    }

    private static string AddTrailingSeparator(string path)
        => Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;

    private static async Task RunDotnetAsync(IReadOnlyList<string> arguments, string workingDirectory)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("The generated MTP fixture build could not start.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string output = await stdout;
        string error = await stderr;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The generated MTP fixture build failed with exit code {process.ExitCode}.{Environment.NewLine}{output}{Environment.NewLine}{error}");
        }
    }

    private sealed class FakeMtpServerClientFactory(FakeMtpServerClient client, Exception? launchException = null)
        : IMtpServerClientFactory
    {
        public Task<IMtpServerClient> LaunchAsync(string source, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (launchException is not null)
            {
                throw launchException;
            }

            return Task.FromResult<IMtpServerClient>(client);
        }
    }

    private sealed class FakeMtpServerClient : IMtpServerClient
    {
        public event EventHandler<MtpTestNodeUpdateEventArgs>? TestNodesUpdated;

        public event EventHandler<MtpLogEventArgs>? LogReceived;

        public event EventHandler<MtpTelemetryEventArgs>? TelemetryReceived
        {
            add { }
            remove { }
        }

        public event EventHandler<MtpAttachmentsEventArgs>? AttachmentsReceived
        {
            add { }
            remove { }
        }

        public int ProcessId => 1;

        public MtpServerCapabilities? Capabilities { get; private set; }

        public int? ServerExitCode => 0;

        public Func<string, IDictionary<string, object?>?, CancellationToken, Task<IDictionary<string, object?>?>>?
            ServerRequestHandler
        { get; set; }

        public List<MtpTestNodeUpdate> DiscoveryUpdates { get; } = [];

        public List<MtpTestNodeUpdate> RunUpdates { get; } = [];

        public List<MtpLogEventArgs> ServerLogs { get; } = [];

        public IReadOnlyCollection<string>? ExecutedUids { get; private set; }

        public bool RunAllRequested { get; private set; }

        public Exception? RunException { get; set; }

        public bool BlockDiscovery { get; set; }

        public bool BlockRun { get; set; }

        public bool Initialized { get; private set; }

        public bool Exited { get; private set; }

        public bool Shutdown { get; private set; }

        public bool ReceivedCancelableDiscovery { get; private set; }

        public bool ReceivedCancelableRun { get; private set; }

        public bool DiscoveryRequested { get; private set; }

        public bool SupportsDiscovery { get; set; } = true;

        public Task<MtpServerCapabilities> InitializeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Initialized = true;
            Capabilities = new MtpServerCapabilities(
                1, "fixture", "1.0", SupportsDiscovery, false, false, false, false, "1.0");
            return Task.FromResult(Capabilities);
        }

        public Task DiscoverTestsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DiscoveryRequested = true;
            if (BlockDiscovery)
            {
                ReceivedCancelableDiscovery = true;
                return Task.Delay(Timeout.Infinite, cancellationToken);
            }

            RaiseUpdates(DiscoveryUpdates);
            RaiseLogs();
            return Task.CompletedTask;
        }

        public Task DiscoverTestsAsync(IReadOnlyCollection<string> testNodeUids, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task DiscoverTestsWithFilterAsync(string graphFilter, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<MtpRunResult> RunTestsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RunAllRequested = true;
            if (BlockRun)
            {
                ReceivedCancelableRun = cancellationToken.CanBeCanceled;
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            if (RunException is not null)
            {
                throw RunException;
            }

            RaiseUpdates(RunUpdates);
            RaiseLogs();
            return new MtpRunResult(Array.Empty<MtpAttachment>());
        }

        public async Task<MtpRunResult> RunTestsAsync(
            IReadOnlyCollection<string> testNodeUids,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExecutedUids = testNodeUids.ToArray();
            if (BlockRun)
            {
                ReceivedCancelableRun = cancellationToken.CanBeCanceled;
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            if (RunException is not null)
            {
                throw RunException;
            }

            RaiseUpdates(RunUpdates);
            RaiseLogs();
            return new MtpRunResult(Array.Empty<MtpAttachment>());
        }

        public Task<MtpRunResult> RunTestsWithFilterAsync(string graphFilter, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ExitAsync(CancellationToken cancellationToken = default)
        {
            Exited = true;
            return Task.CompletedTask;
        }

        public Task ShutdownAsync()
        {
            Shutdown = true;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            Shutdown = true;
        }

        private void RaiseUpdates(IReadOnlyList<MtpTestNodeUpdate> updates)
        {
            if (updates.Count > 0)
            {
                TestNodesUpdated?.Invoke(this, new MtpTestNodeUpdateEventArgs(Guid.NewGuid(), updates));
            }
        }

        private void RaiseLogs()
        {
            foreach (MtpLogEventArgs log in ServerLogs)
            {
                LogReceived?.Invoke(this, log);
            }
        }
    }
}
