using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Testing.Models;
using Microsoft.Testing.Platform.ServerMode.Client;

namespace AA98_AvlnCodeStudio.Base.Testing.Services;

/// <summary>
/// Discovers and runs selected cases from an explicitly selected MTP server-mode application.
/// </summary>
public sealed class MtpServerModeTestService : ITestDiscoveryService, ITestCaseExecutionService
{
    private const string MissingServerErrorMessage = "The MTP server reported an error without a message.";
    private readonly IMtpServerClientFactory _clientFactory;

    /// <summary>
    /// Initializes a service that launches applications through the official MTP server-mode client.
    /// </summary>
    public MtpServerModeTestService()
        : this(new MtpServerClientFactory())
    {
    }

    internal MtpServerModeTestService(IMtpServerClientFactory clientFactory)
    {
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
    }

    /// <inheritdoc/>
    public Task<TestDiscoveryResult> DiscoverAsync(
        string assemblyPath,
        string projectDirectory,
        CancellationToken cancellationToken = default)
    {
        string source = ValidateInputs(assemblyPath, projectDirectory, cancellationToken);
        return WithClientAsync(source, cancellationToken, async (client, token) =>
        {
            List<MtpTestNodeUpdate> updates = [];
            List<MtpLogEventArgs> logs = [];
            client.TestNodesUpdated += (_, args) => updates.AddRange(args.Changes);
            client.LogReceived += (_, args) => logs.Add(args);

            await client.DiscoverTestsAsync(token).ConfigureAwait(false);
            ThrowOnServerErrors(logs);
            DiscoveredTestCase[] cases = GetActionNodes(updates)
                .Select(update => ToDiscoveredCase(source, update))
                .ToArray();
            return new TestDiscoveryResult(cases, ToMessages(logs));
        });
    }

    /// <inheritdoc/>
    public Task<TestRunSummary> RunCaseAsync(
        string assemblyPath,
        string projectDirectory,
        DiscoveredTestCase testCase,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        string source = ValidateInputs(assemblyPath, projectDirectory, cancellationToken);
        if (testCase.Provider != TestCaseProvider.MicrosoftTestingPlatformServerMode)
        {
            throw new ArgumentException("The selected case was not discovered through MTP server mode.", nameof(testCase));
        }

        if (string.IsNullOrEmpty(testCase.Id))
        {
            throw new ArgumentException("The selected MTP case has no opaque test-node identity.", nameof(testCase));
        }

        if (!PathsEqual(testCase.Source, source))
        {
            throw new ArgumentException("The selected MTP case belongs to a different test application.", nameof(testCase));
        }

        return WithClientAsync(source, cancellationToken, async (client, token) =>
        {
            List<MtpTestNodeUpdate> updates = [];
            List<MtpLogEventArgs> logs = [];
            client.TestNodesUpdated += (_, args) => updates.AddRange(args.Changes);
            client.LogReceived += (_, args) => logs.Add(args);

            await client.DiscoverTestsAsync(token).ConfigureAwait(false);
            ThrowOnServerErrors(logs);
            MtpTestNodeUpdate[] matchingCases = GetActionNodes(updates)
                .Where(update => string.Equals(update.Uid, testCase.Id, StringComparison.Ordinal))
                .ToArray();
            if (matchingCases.Length != 1)
            {
                throw new InvalidOperationException(
                    matchingCases.Length == 0
                        ? "The selected MTP case identity was not present in fresh discovery."
                        : "The selected MTP case identity was ambiguous in fresh discovery.");
            }

            updates.Clear();
            logs.Clear();
            await client.RunTestsAsync([testCase.Id], token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            ThrowOnServerErrors(logs);

            MtpTestNodeUpdate? result = updates.LastOrDefault(update =>
                string.Equals(update.NodeType, "action", StringComparison.OrdinalIgnoreCase)
                && string.Equals(update.Uid, testCase.Id, StringComparison.Ordinal));
            if (result is null || !TryMapOutcome(result.ExecutionState, out TestRunOutcome outcome, out string testOutcome))
            {
                throw new InvalidOperationException(
                    "MTP completed the selected-case request without a final result for the selected test-node identity.");
            }

            TimeSpan? duration = result.DurationInMilliseconds is double milliseconds
                && double.IsFinite(milliseconds)
                && milliseconds >= 0
                && milliseconds <= TimeSpan.MaxValue.TotalMilliseconds
                    ? TimeSpan.FromMilliseconds(milliseconds)
                    : null;
            TestRunSummary summary = new()
            {
                Outcome = outcome,
                TotalCount = 1,
                PassedCount = outcome == TestRunOutcome.Passed ? 1 : 0,
                FailedCount = outcome is TestRunOutcome.Failed or TestRunOutcome.Canceled ? 1 : 0,
                SkippedCount = string.Equals(testOutcome, "Skipped", StringComparison.Ordinal) ? 1 : 0,
            };
            summary.Cases.Add(new TestCaseResult(
                result.DisplayName ?? testCase.DisplayName,
                testOutcome,
                duration,
                null,
                null,
                result.Uid,
                null));
            foreach (string message in ToMessages(logs))
            {
                summary.Messages.Add(message);
            }

            if (outcome is TestRunOutcome.Failed or TestRunOutcome.Canceled)
            {
                summary.Failures.Add(new TestRunFailure
                {
                    TestName = result.DisplayName ?? testCase.DisplayName,
                    Message = result.ErrorMessage ?? result.StandardError
                        ?? $"The MTP test case completed with state '{result.ExecutionState}'.",
                    StackTrace = result.ErrorStackTrace,
                    SourcePath = result.FilePath,
                    LineNumber = result.LineStart,
                });
            }

            return summary;
        });
    }

    private async Task<T> WithClientAsync<T>(
        string source,
        CancellationToken cancellationToken,
        Func<IMtpServerClient, CancellationToken, Task<T>> operation)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IMtpServerClient? client = null;
        try
        {
            client = await _clientFactory.LaunchAsync(source, cancellationToken).ConfigureAwait(false);
            MtpServerCapabilities capabilities = await client.InitializeAsync(cancellationToken).ConfigureAwait(false);
            if (!capabilities.SupportsDiscovery)
            {
                throw new NotSupportedException("The MTP server did not advertise test discovery support.");
            }

            T result = await operation(client, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await client.ExitAsync(CancellationToken.None).ConfigureAwait(false);
            return result;
        }
        catch (MtpServerErrorException exception)
        {
            throw new MtpServerModeException(exception.Message, exception.ErrorCode, exception);
        }
        catch (MtpServerClientException exception)
        {
            throw new MtpServerModeException(exception.Message, innerException: exception);
        }
        finally
        {
            if (client is not null)
            {
                await client.ShutdownAsync().ConfigureAwait(false);
            }
        }
    }

    private static string ValidateInputs(
        string assemblyPath,
        string projectDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        string source = Path.GetFullPath(assemblyPath);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("The built MTP test application does not exist.", source);
        }

        string projectRoot = Path.GetFullPath(projectDirectory);
        if (!Directory.Exists(projectRoot))
        {
            throw new DirectoryNotFoundException($"The test project directory '{projectRoot}' does not exist.");
        }

        return source;
    }

    private static IEnumerable<MtpTestNodeUpdate> GetActionNodes(IEnumerable<MtpTestNodeUpdate> updates)
    {
        Dictionary<string, MtpTestNodeUpdate> cases = new(StringComparer.Ordinal);
        foreach (MtpTestNodeUpdate update in updates)
        {
            if (!string.Equals(update.NodeType, "action", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrEmpty(update.Uid))
            {
                throw new InvalidOperationException("MTP reported a test action without an opaque test-node identity.");
            }

            if (cases.TryGetValue(update.Uid, out MtpTestNodeUpdate? existing)
                && (!string.Equals(existing.DisplayName, update.DisplayName, StringComparison.Ordinal)
                    || !string.Equals(existing.ParentUid, update.ParentUid, StringComparison.Ordinal)
                    || !string.Equals(existing.FilePath, update.FilePath, StringComparison.Ordinal)
                    || existing.LineStart != update.LineStart))
            {
                throw new InvalidOperationException("MTP reported ambiguous test actions with the same opaque identity.");
            }

            cases[update.Uid] = update;
        }

        return cases.Values;
    }

    private static DiscoveredTestCase ToDiscoveredCase(string source, MtpTestNodeUpdate update)
    {
        return new DiscoveredTestCase(
            update.Uid!,
            string.Empty,
            source,
            string.Empty,
            update.DisplayName ?? string.Empty,
            update.FilePath,
            update.LineStart is > 0 ? update.LineStart : null)
        {
            Provider = TestCaseProvider.MicrosoftTestingPlatformServerMode,
        };
    }

    private static bool TryMapOutcome(string? state, out TestRunOutcome outcome, out string testOutcome)
    {
        switch (state)
        {
            case "passed":
                outcome = TestRunOutcome.Passed;
                testOutcome = "Passed";
                return true;
            case "failed":
            case "error":
            case "timed-out":
                outcome = TestRunOutcome.Failed;
                testOutcome = state == "timed-out" ? "Timeout" : state == "error" ? "Error" : "Failed";
                return true;
            case "skipped":
                outcome = TestRunOutcome.Partial;
                testOutcome = "Skipped";
                return true;
            case "canceled":
                outcome = TestRunOutcome.Canceled;
                testOutcome = "Canceled";
                return true;
            default:
                outcome = TestRunOutcome.Unknown;
                testOutcome = string.Empty;
                return false;
        }
    }

    private static string[] ToMessages(IEnumerable<MtpLogEventArgs> logs)
    {
        return logs
            .Where(static log => !string.IsNullOrWhiteSpace(log.Message))
            .Select(static log => $"{log.Level}: {log.Message}")
            .ToArray();
    }

    private static void ThrowOnServerErrors(IEnumerable<MtpLogEventArgs> logs)
    {
        string[] errors = logs
            .Where(static log => string.Equals(log.Level, "error", StringComparison.OrdinalIgnoreCase))
            .Select(static log => string.IsNullOrWhiteSpace(log.Message) ? MissingServerErrorMessage : log.Message)
            .ToArray();
        if (errors.Length != 0)
        {
            throw new InvalidOperationException("The MTP server reported an error: " + string.Join(Environment.NewLine, errors));
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
    }
}

internal interface IMtpServerClientFactory
{
    Task<IMtpServerClient> LaunchAsync(string source, CancellationToken cancellationToken);
}

internal sealed class MtpServerClientFactory : IMtpServerClientFactory
{
    public async Task<IMtpServerClient> LaunchAsync(string source, CancellationToken cancellationToken)
    {
        MtpServerClient client = await MtpServerClient.LaunchAsync(source, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return client;
    }
}
