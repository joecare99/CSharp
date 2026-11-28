#if NET10_0
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Versioning.Models;
using AA98_AvlnCodeStudio.Base.Versioning.Services;
using AA98_AvlnCodeStudio.Versioning.Git.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

/// <summary>
/// Verifies deterministic result mapping for the Git-backed version control service.
/// </summary>
[TestClass]
public class GitVersionControlServiceTests
{
    [TestMethod]
    [DataRow("R  new\0")]
    [DataRow("R  new\0old")]
    [DataRow("R  new\0M  source.txt")]
    [DataRow("C  copy\0M  source.txt")]
    [DataRow("C  copy\0\0")]
    [DataRow("?? file")]
    [DataRow("!! ignored\0bad\0")]
    [DataRow("ZZ file\0")]
    [DataRow("   file\0")]
    [DataRow("?? \0")]
    [DataRow("\0")]
    [DataRow("?? file\0\0")]
    [DataRow("!! ignored\0R  new\0")]
    public async Task GetStatusAsync_RejectsMalformedStatus(string output)
    {
        string root = Path.GetFullPath(".");
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult { StandardOutput = output });
        VersionControlStatusException error = await Assert.ThrowsExactlyAsync<VersionControlStatusException>(
            () => new GitVersionControlService(runner).GetStatusAsync(new VersionControlStatusRequest { RepositoryRootPath = root }));
        StringAssert.Contains(error.Message, "invalid or incomplete");
        Assert.IsFalse(error.Message.Contains(output, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task GetStatusAsync_StatusFailureIsExplicitAndDoesNotExposeStderr()
    {
        string root = Path.GetFullPath(".");
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult
        {
            ExitCode = 128,
            StandardError = "secret credential",
            StandardOutput = "?? file\0",
        });
        VersionControlStatusException error = await Assert.ThrowsExactlyAsync<VersionControlStatusException>(
            () => new GitVersionControlService(runner).GetStatusAsync(new VersionControlStatusRequest { RepositoryRootPath = root }));
        StringAssert.Contains(error.Message, "Git status failed");
        Assert.IsFalse(error.ToString().Contains("secret credential", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task GetStatusAsync_CancellationWinsOverStatusFailure()
    {
        string root = Path.GetFullPath(".");
        using CancellationTokenSource cancellation = new();
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult());
        runner.RunAsync(root, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                cancellation.Cancel();
                return Task.FromResult(new GitCommandResult { ExitCode = 128 });
            });
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => new GitVersionControlService(runner).GetStatusAsync(
                new VersionControlStatusRequest { RepositoryRootPath = root }, cancellation.Token));
    }

    [TestMethod]
    public async Task GetStatusAsync_PropagatesRunnerCancellation()
    {
        string root = Path.GetFullPath(".");
        using CancellationTokenSource cancellation = new();
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult());
        runner.RunAsync(root, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                cancellation.Cancel();
                return Task.FromCanceled<GitCommandResult>(cancellation.Token);
            });
        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            () => new GitVersionControlService(runner).GetStatusAsync(
                new VersionControlStatusRequest { RepositoryRootPath = root }, cancellation.Token));
    }

    [TestMethod]
    public async Task GetStatusAsync_AcceptsConflictAndCopyRecords()
    {
        string root = Path.GetFullPath(".");
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult
        {
            StandardOutput = "UU conflict\0AU added\0DD deleted\0C  copy\0source\0!! ignored\0",
        });
        VersionControlStatus status = await new GitVersionControlService(runner)
            .GetStatusAsync(new VersionControlStatusRequest { RepositoryRootPath = root });
        Assert.IsTrue(status.HasLocalChanges);
        Assert.AreEqual(5, status.Changes.Count);
        Assert.AreEqual(VersionControlChangeKind.Copied, status.Changes[3].ChangeKind);
        Assert.AreEqual("source", status.Changes[3].PreviousPath);
    }

    [TestMethod]
    public async Task GetStatusAsync_TreatsStatusLookingRenameAndCopySourcesAsPaths()
    {
        string root = Path.GetFullPath(".");
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult
        {
            StandardOutput = "R  renamed\0M  source.txt\0C  copied\0R  another.txt\0?? next.txt\0",
        });
        VersionControlStatus status = await new GitVersionControlService(runner)
            .GetStatusAsync(new VersionControlStatusRequest { RepositoryRootPath = root });

        Assert.AreEqual(3, status.Changes.Count);
        Assert.AreEqual("renamed", status.Changes[0].Path);
        Assert.AreEqual("M  source.txt", status.Changes[0].PreviousPath);
        Assert.AreEqual(VersionControlChangeKind.Renamed, status.Changes[0].ChangeKind);
        Assert.AreEqual("copied", status.Changes[1].Path);
        Assert.AreEqual("R  another.txt", status.Changes[1].PreviousPath);
        Assert.AreEqual(VersionControlChangeKind.Copied, status.Changes[1].ChangeKind);
        Assert.AreEqual("next.txt", status.Changes[2].Path);
        Assert.AreEqual(VersionControlChangeKind.Added, status.Changes[2].ChangeKind);
    }

    [TestMethod]
    [DataRow("R  destination\0M  source.txt\0", VersionControlChangeKind.Renamed)]
    [DataRow("C  destination\0M  source.txt\0", VersionControlChangeKind.Copied)]
    public async Task GetStatusAsync_AcceptsCompletePairWhoseSourceLooksLikeARecord(string output, VersionControlChangeKind kind)
    {
        string root = Path.GetFullPath(".");
        IGitCommandRunner runner = StatusRunner(root, new GitCommandResult { StandardOutput = output });
        VersionControlStatus status = await new GitVersionControlService(runner)
            .GetStatusAsync(new VersionControlStatusRequest { RepositoryRootPath = root });

        Assert.AreEqual(1, status.Changes.Count);
        Assert.AreEqual("destination", status.Changes[0].Path);
        Assert.AreEqual("M  source.txt", status.Changes[0].PreviousPath);
        Assert.AreEqual(kind, status.Changes[0].ChangeKind);
    }

    private static IGitCommandRunner StatusRunner(string root, GitCommandResult result)
    {
        IGitCommandRunner runner = Substitute.For<IGitCommandRunner>();
        runner.RunAsync(root, "rev-parse --show-toplevel", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult { StandardOutput = root }));
        runner.RunAsync(root, "branch --show-current", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult { StandardOutput = "main" }));
        runner.RunAsync(root, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result));
        return runner;
    }

    /// <summary>
    /// Verifies that a discovered branch repository is mapped to the shared versioning contract.
    /// </summary>
    [TestMethod]
    public async Task GetStatusAsync_MapsRepositoryBranchAndChanges()
    {
        IGitCommandRunner gitCommandRunner = Substitute.For<IGitCommandRunner>();
        string repositoryContextPath = Path.Combine(Path.GetTempPath(), "src", "AA98");
        string repositoryRootPath = repositoryContextPath;

        gitCommandRunner
            .RunAsync(repositoryContextPath, "rev-parse --show-toplevel", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = repositoryRootPath,
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "branch --show-current", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = "main",
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = "M  src/Program.cs\0 M README.md\0R  new.txt\0old.txt\0!! bin/Debug/temp.bin\0",
            }));

        GitVersionControlService service = new(gitCommandRunner);
        VersionControlStatus status = await service.GetStatusAsync(new VersionControlStatusRequest
        {
            RepositoryContextPath = repositoryContextPath,
        }).ConfigureAwait(false);

        Assert.AreEqual(repositoryRootPath, status.RepositoryRootPath);
        Assert.AreEqual("AA98", status.RepositoryName);
        Assert.IsTrue(status.IsRepositoryRootDiscovered);
        Assert.AreEqual("main", status.ActiveReferenceName);
        Assert.AreEqual(VersionControlReferenceKind.Branch, status.ActiveReferenceKind);
        Assert.IsFalse(status.IsDetached);
        Assert.IsTrue(status.HasLocalChanges);
        CollectionAssert.AreEquivalent(
            new[]
            {
                VersionControlCapability.InspectStatus,
                VersionControlCapability.InspectReferences,
                VersionControlCapability.EnumerateChanges,
                VersionControlCapability.DistinguishStagedChanges,
                VersionControlCapability.EvaluateIgnoreRules,
            },
            (System.Collections.ICollection)status.Capabilities);
        Assert.AreEqual(4, status.Changes.Count);
        Assert.AreEqual("src/Program.cs", status.Changes[0].Path);
        Assert.AreEqual(VersionControlChangeKind.Modified, status.Changes[0].ChangeKind);
        Assert.IsTrue(status.Changes[0].IsStaged);
        Assert.AreEqual("README.md", status.Changes[1].Path);
        Assert.IsFalse(status.Changes[1].IsStaged);
        Assert.AreEqual(VersionControlChangeKind.Modified, status.Changes[1].ChangeKind);
        Assert.AreEqual("old.txt", status.Changes[2].PreviousPath);
        Assert.AreEqual("new.txt", status.Changes[2].Path);
        Assert.AreEqual(VersionControlChangeKind.Renamed, status.Changes[2].ChangeKind);
        Assert.IsTrue(status.Changes[3].IsIgnored);
        Assert.IsFalse(status.Changes[3].IsStaged);
    }

    /// <summary>
    /// Verifies that a detached repository is mapped without branch information.
    /// </summary>
    [TestMethod]
    public async Task GetStatusAsync_MapsDetachedHeadWhenBranchIsUnavailable()
    {
        IGitCommandRunner gitCommandRunner = Substitute.For<IGitCommandRunner>();
        string repositoryRootPath = Path.Combine(Path.GetTempPath(), "src", "AA98");

        gitCommandRunner
            .RunAsync(repositoryRootPath, "rev-parse --show-toplevel", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = repositoryRootPath,
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "branch --show-current", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = string.Empty,
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "rev-parse --short HEAD", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = "abc1234",
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = string.Empty,
            }));

        GitVersionControlService service = new(gitCommandRunner);
        VersionControlStatus status = await service.GetStatusAsync(new VersionControlStatusRequest
        {
            RepositoryRootPath = repositoryRootPath,
        }).ConfigureAwait(false);

        Assert.AreEqual("abc1234", status.ActiveReferenceName);
        Assert.AreEqual(VersionControlReferenceKind.Detached, status.ActiveReferenceKind);
        Assert.IsTrue(status.IsDetached);
        Assert.IsFalse(status.HasLocalChanges);
        Assert.AreEqual(0, status.Changes.Count);
    }

    /// <summary>
    /// Verifies that Git command failures return a conservative neutral status.
    /// </summary>
    [TestMethod]
    public async Task GetStatusAsync_ReturnsConservativeStatusWhenRepositoryDiscoveryFails()
    {
        IGitCommandRunner gitCommandRunner = Substitute.For<IGitCommandRunner>();
        string repositoryContextPath = Path.Combine(Path.GetTempPath(), "src", "NoRepo");

        gitCommandRunner
            .RunAsync(repositoryContextPath, "rev-parse --show-toplevel", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 128,
                StandardError = "fatal: not a git repository",
            }));

        GitVersionControlService service = new(gitCommandRunner);
        VersionControlStatus status = await service.GetStatusAsync(new VersionControlStatusRequest
        {
            RepositoryContextPath = repositoryContextPath,
        }).ConfigureAwait(false);

        Assert.AreEqual(repositoryContextPath, status.RepositoryRootPath);
        Assert.AreEqual("NoRepo", status.RepositoryName);
        Assert.IsFalse(status.IsRepositoryRootDiscovered);
        Assert.IsNull(status.ActiveReferenceName);
        Assert.AreEqual(VersionControlReferenceKind.Unknown, status.ActiveReferenceKind);
        Assert.IsFalse(status.HasLocalChanges);
        Assert.AreEqual(0, status.Changes.Count);
        Assert.AreEqual(0, status.Capabilities.Count);
    }

    /// <summary>
    /// Verifies that capability population can be suppressed independently from repository inspection.
    /// </summary>
    [TestMethod]
    public async Task GetStatusAsync_DoesNotPopulateCapabilitiesWhenDisabled()
    {
        IGitCommandRunner gitCommandRunner = Substitute.For<IGitCommandRunner>();
        string repositoryRootPath = Path.Combine(Path.GetTempPath(), "src", "AA98");

        gitCommandRunner
            .RunAsync(repositoryRootPath, "rev-parse --show-toplevel", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = repositoryRootPath,
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "branch --show-current", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = "main",
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = "",
            }));

        GitVersionControlService service = new(gitCommandRunner);
        VersionControlStatus status = await service.GetStatusAsync(new VersionControlStatusRequest
        {
            RepositoryRootPath = repositoryRootPath,
            IncludeCapabilities = false,
        }).ConfigureAwait(false);

        Assert.AreEqual(0, status.Capabilities.Count);
        Assert.AreEqual("main", status.ActiveReferenceName);
        Assert.AreEqual(VersionControlReferenceKind.Branch, status.ActiveReferenceKind);
    }

    /// <summary>
    /// Verifies that detailed change enumeration can be skipped while repository discovery still succeeds.
    /// </summary>
    [TestMethod]
    public async Task GetStatusAsync_SkipsChangeEnumerationWhenDisabled()
    {
        IGitCommandRunner gitCommandRunner = Substitute.For<IGitCommandRunner>();
        string repositoryRootPath = Path.Combine(Path.GetTempPath(), "src", "AA98");

        gitCommandRunner
            .RunAsync(repositoryRootPath, "rev-parse --show-toplevel", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = repositoryRootPath,
            }));
        gitCommandRunner
            .RunAsync(repositoryRootPath, "branch --show-current", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult
            {
                ExitCode = 0,
                StandardOutput = "main",
            }));

        GitVersionControlService service = new(gitCommandRunner);
        VersionControlStatus status = await service.GetStatusAsync(new VersionControlStatusRequest
        {
            RepositoryRootPath = repositoryRootPath,
            IncludeChanges = false,
        }).ConfigureAwait(false);

        Assert.IsFalse(status.HasLocalChanges);
        Assert.AreEqual(0, status.Changes.Count);
        await gitCommandRunner.DidNotReceive()
            .RunAsync(repositoryRootPath, "status --porcelain=v1 -z --ignored", Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Verifies porcelain parsing for representative local Git states.
    /// </summary>
    [TestMethod]
    public void ParseChanges_MapsRepresentativePorcelainStates()
    {
        IReadOnlyList<VersionControlChangeSummary> changes = GitVersionControlService.ParseChanges("A  src/NewFile.cs\n D src/OldFile.cs\n?? notes.txt\n!! obj/cache.bin");

        Assert.AreEqual(4, changes.Count);
        Assert.AreEqual(VersionControlChangeKind.Added, changes[0].ChangeKind);
        Assert.IsTrue(changes[0].IsStaged);
        Assert.AreEqual(VersionControlChangeKind.Deleted, changes[1].ChangeKind);
        Assert.IsFalse(changes[1].IsStaged);
        Assert.AreEqual(VersionControlChangeKind.Added, changes[2].ChangeKind);
        Assert.IsFalse(changes[2].IsIgnored);
        Assert.IsTrue(changes[3].IsIgnored);
        Assert.AreEqual(VersionControlChangeKind.Unknown, changes[3].ChangeKind);
    }
}
#endif
