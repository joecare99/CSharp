using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Testing.Models;
using AA98_AvlnCodeStudio.Base.Testing.Services;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Client;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestResult = Microsoft.VisualStudio.TestPlatform.ObjectModel.TestResult;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class VSTestRunResultTests
{
    [TestMethod]
    public void ResultForDifferentParameterizedCase_IsRejected()
    {
        TestCase selected = CreateCase(Guid.NewGuid());
        TestCase other = CreateCase(Guid.NewGuid());
        VSTestDiscoveryService.RunHandler handler = new(selected);
        Complete(handler, new TestResult(other) { Outcome = TestOutcome.Passed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "different adapter case");
    }

    [TestMethod]
    [DataRow("executor://other", "sample.dll", "Example.Theory")]
    [DataRow("executor://example", "other.dll", "Example.Theory")]
    [DataRow("executor://example", "sample.dll", "Example.Other")]
    public void ResultWithSameIdButDifferentIdentity_IsRejected(string executor, string source, string name)
    {
        Guid id = Guid.NewGuid();
        TestCase selected = CreateCase(id);
        TestCase other = new(name, new Uri(executor), source) { Id = id };
        VSTestDiscoveryService.RunHandler handler = new(selected);
        Complete(handler, new TestResult(other) { Outcome = TestOutcome.Passed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "different adapter case");
    }

    [TestMethod]
    public void ResultWithCaseVariantSource_UsesPlatformPathIdentity()
    {
        Guid id = Guid.NewGuid();
        string source = typeof(VSTestRunResultTests).Assembly.Location;
        TestCase selected = new("Example.Theory", new Uri("executor://example"), source) { Id = id };
        TestCase returned = new("Example.Theory", new Uri("executor://example"), source.ToUpperInvariant()) { Id = id };
        VSTestDiscoveryService.RunHandler handler = new(selected);
        Complete(handler, new TestResult(returned) { Outcome = TestOutcome.Passed });

        if (OperatingSystem.IsWindows())
        {
            Assert.AreEqual(TestRunOutcome.Passed, handler.GetResult().Outcome);
        }
        else
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        }
    }

    [TestMethod]
    public void ResultWithCaseVariantMissingSource_IsRejected()
    {
        Guid id = Guid.NewGuid();
        string source = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.dll");
        TestCase selected = new("Example.Theory", new Uri("executor://example"), source) { Id = id };
        TestCase returned = new("Example.Theory", new Uri("executor://example"), source.ToUpperInvariant()) { Id = id };
        VSTestDiscoveryService.RunHandler handler = new(selected);
        Complete(handler, new TestResult(returned) { Outcome = TestOutcome.Passed });

        Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
    }

    [TestMethod]
    public void ResultWithDistinctCaseVariantFiles_IsRejected()
    {
        string? root = Environment.GetEnvironmentVariable("AA98_CASE_SENSITIVE_TEST_ROOT");
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(root))
        {
            Assert.Inconclusive("Requires a Windows-accessible case-sensitive test directory.");
        }

        string directory = Path.Combine(root!, $"VSTestIdentity_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string source = Path.Combine(directory, "sample.dll");
            string otherSource = Path.Combine(directory, "SAMPLE.dll");
            File.WriteAllText(source, "first");
            using (new FileStream(otherSource, FileMode.CreateNew, FileAccess.Write))
            {
            }

            Guid id = Guid.NewGuid();
            TestCase selected = new("Example.Theory", new Uri("executor://example"), source) { Id = id };
            TestCase returned = new("Example.Theory", new Uri("executor://example"), otherSource) { Id = id };
            VSTestDiscoveryService.RunHandler handler = new(selected);
            Complete(handler, new TestResult(returned) { Outcome = TestOutcome.Passed });

            Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void ResultForSelectedCase_IsAcceptedEvenWithDifferentDisplayName()
    {
        Guid id = Guid.NewGuid();
        TestCase selected = CreateCase(id);
        TestCase returned = CreateCase(id);
        returned.DisplayName = "Adapter formatted result";
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Warning, "Adapter warning.");
        handler.HandleLogMessage(TestMessageLevel.Warning, null);
        Complete(handler, new TestResult(returned) { Outcome = TestOutcome.Passed });

        TestRunSummary summary = handler.GetResult();
        Assert.AreEqual(TestRunOutcome.Passed, summary.Outcome);
        Assert.AreEqual(id.ToString(), summary.Cases[0].TestId);
    }

    [TestMethod]
    [DataRow(TestOutcome.Passed)]
    [DataRow(TestOutcome.Failed)]
    [DataRow(TestOutcome.Skipped)]
    public void ErrorReportedDuringCaseExecution_IsRejected(TestOutcome outcome)
    {
        TestCase selected = CreateCase(Guid.NewGuid());
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, "Adapter failed after reporting a result.");
        Complete(handler, new TestResult(selected) { Outcome = outcome });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "Adapter failed after reporting a result.");
    }

    [TestMethod]
    public void XunitFailureMessageForSelectedFailedCase_IsReportedAsTestFailure()
    {
        TestCase selected = new("Sample.XunitTests.Other", new Uri("executor://xunit/VsTestRunner3/netcore/"), "sample.dll")
        {
            Id = Guid.NewGuid(),
            DisplayName = "Sample.XunitTests.Other",
        };
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, "[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]");
        Complete(handler, new TestResult(selected)
        {
            DisplayName = selected.DisplayName,
            Outcome = TestOutcome.Failed,
            ErrorMessage = "Assertion failed.",
        });

        TestRunSummary summary = handler.GetResult();
        Assert.AreEqual(TestRunOutcome.Failed, summary.Outcome);
        Assert.AreEqual("Assertion failed.", summary.Failures.Single().Message);
    }

    [TestMethod]
    [DataRow("executor://xunit/VsTestRunner3/netcore/", TestOutcome.Passed, "[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]")]
    [DataRow("executor://other", TestOutcome.Failed, "[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]")]
    [DataRow("executor://xunit/VsTestRunner3/netcore/", TestOutcome.Failed, "[xUnit.net 00:00:01.12]     Sample.XunitTests.Unrelated [FAIL]")]
    [DataRow("executor://xunit/VsTestRunner3/netcore/", TestOutcome.Failed, "Adapter failed after reporting a result.")]
    public void OtherErrorMessagesRemainErrors(string executor, TestOutcome outcome, string message)
    {
        TestCase selected = new("Sample.XunitTests.Other", new Uri(executor), "sample.dll")
        {
            Id = Guid.NewGuid(),
            DisplayName = "Sample.XunitTests.Other",
        };
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, message);
        Complete(handler, new TestResult(selected) { DisplayName = selected.DisplayName, Outcome = outcome });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, message);
    }

    [TestMethod]
    public void XunitFailureMessageDoesNotHideAnotherAdapterError()
    {
        TestCase selected = new("Sample.XunitTests.Other", new Uri("executor://xunit/VsTestRunner3/netcore/"), "sample.dll")
        {
            Id = Guid.NewGuid(),
            DisplayName = "Sample.XunitTests.Other",
        };
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, "[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]");
        handler.HandleLogMessage(TestMessageLevel.Error, "Adapter failed after reporting a result.");
        Complete(handler, new TestResult(selected) { DisplayName = selected.DisplayName, Outcome = TestOutcome.Failed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "Adapter failed after reporting a result.");
    }

    [TestMethod]
    [DataRow("[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]")]
    [DataRow("[xUnit.net 00:00:02.34]     Sample.XunitTests.Other [FAIL]")]
    public void MultipleXunitFailureMessages_AreNotDiscarded(string secondMessage)
    {
        TestCase selected = CreateXunitCase();
        VSTestDiscoveryService.RunHandler handler = new(selected);
        const string firstMessage = "[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]";
        handler.HandleLogMessage(TestMessageLevel.Error, firstMessage);
        handler.HandleLogMessage(TestMessageLevel.Error, secondMessage);
        Complete(handler, new TestResult(selected) { DisplayName = selected.DisplayName, Outcome = TestOutcome.Failed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, firstMessage);
        StringAssert.Contains(error.Message, secondMessage);
    }

    [TestMethod]
    public void DifferentResultCase_DoesNotHideAdapterError()
    {
        TestCase selected = CreateXunitCase();
        TestCase other = CreateXunitCase();
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, "Additional infrastructure error.");
        Complete(handler, new TestResult(other) { DisplayName = other.DisplayName, Outcome = TestOutcome.Failed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "different adapter case");
        StringAssert.Contains(error.Message, "Additional infrastructure error.");
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("canceled")]
    [DataRow("aborted")]
    [DataRow("completion-error")]
    [DataRow("zero")]
    [DataRow("multiple")]
    [DataRow("different")]
    public void XunitBanner_DoesNotOverrideInvalidRun(string scenario)
    {
        TestCase selected = CreateXunitCase();
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, "[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL]");
        TestResult result = new(scenario == "different" ? CreateXunitCase() : selected)
        {
            DisplayName = selected.DisplayName,
            Outcome = TestOutcome.Failed,
        };
        TestResult[] results = scenario switch
        {
            "zero" => [],
            "multiple" => [result, result],
            _ => [result],
        };
        TestRunChangedEventArgs chunk = new(null!, results, null!);
        if (scenario == "missing")
        {
            handler.HandleTestRunStatsChange(chunk);
        }
        else
        {
            TestRunCompleteEventArgs complete = new(null!, scenario == "canceled", scenario == "aborted",
                scenario == "completion-error" ? new InvalidOperationException("Completion failed.") : null!,
                null!, TimeSpan.Zero);
            handler.HandleTestRunComplete(complete, chunk, null, null);
        }

        Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
    }

    [TestMethod]
    [DataRow("[xUnit.net 00:00:01.12]    Sample.XunitTests.Other [FAIL]")]
    [DataRow("[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [FAIL] extra")]
    [DataRow("[xUnit.net invalid]     Sample.XunitTests.Other [FAIL]")]
    [DataRow("[xUnit.net 00:00:01.12]     Sample.XunitTests.Other [fail]")]
    public void SimilarXunitMessages_RemainErrors(string message)
    {
        TestCase selected = CreateXunitCase();
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, message);
        Complete(handler, new TestResult(selected) { DisplayName = selected.DisplayName, Outcome = TestOutcome.Failed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, message);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t\r\n")]
    public void ErrorWithoutMessageDuringCaseExecution_IsRejected(string? message)
    {
        TestCase selected = CreateCase(Guid.NewGuid());
        VSTestDiscoveryService.RunHandler handler = new(selected);
        handler.HandleLogMessage(TestMessageLevel.Error, message);
        Complete(handler, new TestResult(selected) { Outcome = TestOutcome.Passed });

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "VSTest reported an error without a message.");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t\r\n")]
    public void ErrorWithoutMessageDuringDiscovery_IsRejected(string? message)
    {
        VSTestDiscoveryService.DiscoveryHandler handler = new();
        handler.HandleDiscoveredTests([CreateCase(Guid.NewGuid())]);
        handler.HandleLogMessage(TestMessageLevel.Error, message);
        handler.HandleDiscoveryComplete(new DiscoveryCompleteEventArgs(1, false), null);

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "VSTest reported an error without a message.");
    }

    [TestMethod]
    public void DiscoveryWarningsWithoutMessages_AreIgnored()
    {
        VSTestDiscoveryService.DiscoveryHandler handler = new();
        handler.HandleLogMessage(TestMessageLevel.Warning, null);
        handler.HandleLogMessage(TestMessageLevel.Warning, "  ");
        handler.HandleLogMessage(TestMessageLevel.Warning, "Adapter warning.");
        handler.HandleDiscoveryComplete(new DiscoveryCompleteEventArgs(0, false), null);

        CollectionAssert.AreEqual(new[] { "Adapter warning." }, handler.GetResult().Warnings.ToArray());
    }

    [TestMethod]
    [DataRow(true, false, false)]
    [DataRow(true, false, true)]
    [DataRow(false, true, false)]
    [DataRow(false, true, true)]
    public void CanceledOrAbortedRunWithPartialResult_IsRejected(bool canceled, bool aborted, bool finalChunk)
    {
        TestCase selected = CreateCase(Guid.NewGuid());
        VSTestDiscoveryService.RunHandler handler = new(selected);
        TestRunChangedEventArgs chunk = new(null!, [new TestResult(selected) { Outcome = TestOutcome.Passed }], null!);
        if (!finalChunk)
        {
            handler.HandleTestRunStatsChange(chunk);
        }
        TestRunCompleteEventArgs complete = new(null!, canceled, aborted, null!, null!, TimeSpan.Zero);
        handler.HandleTestRunComplete(complete, finalChunk ? chunk : null, null, null);

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "did not complete successfully");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LateCanceledRunCallbacks_DoNotChangeAnotherRun(bool finalChunk)
    {
        TestCase oldCase = CreateCase(Guid.NewGuid());
        TestCase currentCase = CreateCase(Guid.NewGuid());
        VSTestDiscoveryService.RunHandler oldHandler = new(oldCase);
        VSTestDiscoveryService.RunHandler currentHandler = new(currentCase);
        Complete(currentHandler, new TestResult(currentCase) { Outcome = TestOutcome.Passed });

        TestRunChangedEventArgs late = new(null!, [new TestResult(oldCase) { Outcome = TestOutcome.Passed }], null!);
        if (!finalChunk)
        {
            oldHandler.HandleTestRunStatsChange(late);
        }
        oldHandler.HandleTestRunComplete(
            new TestRunCompleteEventArgs(null!, true, false, null!, null!, TimeSpan.Zero),
            finalChunk ? late : null, null, null);

        Assert.ThrowsExactly<InvalidOperationException>(() => oldHandler.GetResult());
        TestRunSummary current = currentHandler.GetResult();
        Assert.AreEqual(TestRunOutcome.Passed, current.Outcome);
        Assert.AreEqual(currentCase.Id.ToString(), current.Cases.Single().TestId);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AbortedDiscoveryWithPartialCases_IsRejected(bool finalChunk)
    {
        TestCase[] cases = [CreateCase(Guid.NewGuid())];
        VSTestDiscoveryService.DiscoveryHandler handler = new();
        if (!finalChunk)
        {
            handler.HandleDiscoveredTests(cases);
        }
        handler.HandleDiscoveryComplete(new DiscoveryCompleteEventArgs(1, true), finalChunk ? cases : null);

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "discovery did not complete successfully");
    }

    [TestMethod]
    public void RunCompletionErrorWithPartialResult_IsFailure()
    {
        TestCase selected = CreateCase(Guid.NewGuid());
        VSTestDiscoveryService.RunHandler handler = new(selected);
        TestRunChangedEventArgs chunk = new(null!, [new TestResult(selected) { Outcome = TestOutcome.Passed }], null!);
        TestRunCompleteEventArgs complete = new(null!, false, false, new InvalidOperationException("adapter error"), null!, TimeSpan.Zero);
        handler.HandleTestRunComplete(complete, chunk, null, null);

        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => handler.GetResult());
        StringAssert.Contains(error.Message, "adapter error");
    }

    [TestMethod]
    public async Task PreCanceledRequests_ThrowCancellationBeforeStartingVSTest()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        VSTestDiscoveryService service = new();
        DiscoveredTestCase selected = new("id", "executor://example", "sample.dll", "Example.Theory", "Example", null, null);
        bool attached = false;

        OperationCanceledException discovery = await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => service.DiscoverAsync("missing-runner", "missing-assembly", [], cancellation.Token));
        OperationCanceledException run = await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => service.RunCaseAsync("missing-runner", "missing-assembly", [], selected, cancellation.Token));
        OperationCanceledException debug = await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => service.DebugCaseAsync("missing-runner", "missing-assembly", [], selected, (_, _) =>
            {
                attached = true;
                throw new InvalidOperationException("Debugger should not attach.");
            }, cancellation.Token));

        Assert.AreEqual(cancellation.Token, discovery.CancellationToken);
        Assert.AreEqual(cancellation.Token, run.CancellationToken);
        Assert.AreEqual(cancellation.Token, debug.CancellationToken);
        Assert.IsFalse(attached);
    }

    [TestMethod]
    public async Task RunCaseAsync_ExecutesSelectedMSTestCase()
    {
        string assembly = typeof(VSTestRunResultTests).Assembly.Location;
        DotNetTestDiscoveryService service = new();
        TestDiscoveryResult discovery = await service.DiscoverAsync(assembly, AppContext.BaseDirectory);
        DiscoveredTestCase selected = discovery.Cases.Single(test =>
            test.FullyQualifiedName.EndsWith(
                ".VSTestRunResultTests.ResultForSelectedCase_IsAcceptedEvenWithDifferentDisplayName",
                StringComparison.Ordinal));

        TestRunSummary result = await service.RunCaseAsync(assembly, AppContext.BaseDirectory, selected);

        Assert.AreEqual(1, result.TotalCount);
        Assert.AreEqual(1, result.PassedCount);
        Assert.AreEqual(selected.Id, result.Cases.Single().TestId);
    }

    private static TestCase CreateCase(Guid id) =>
        new("Example.Theory", new Uri("executor://example"), "sample.dll") { Id = id };

    private static TestCase CreateXunitCase() =>
        new("Sample.XunitTests.Other", new Uri("executor://xunit/VsTestRunner3/netcore/"), "sample.dll")
        {
            Id = Guid.NewGuid(),
            DisplayName = "Sample.XunitTests.Other",
        };

    private static void Complete(VSTestDiscoveryService.RunHandler handler, TestResult result)
    {
        TestRunChangedEventArgs chunk = new(null!, [result], null!);
        TestRunCompleteEventArgs complete = new(null!, false, false, null!, null!, TimeSpan.Zero);
        handler.HandleTestRunComplete(complete, chunk, null, null);
    }
}
