#if NET10_0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Versioning.Models;
using AA98_AvlnCodeStudio.Base.Versioning.Services;
using AA98_AvlnCodeStudio.Versioning.Git.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class GitStatusPathIntegrationTests
{
    [TestMethod]
    public async Task GetStatusAsync_DiscoversRealRepositoryFromUnusualDirectories()
    {
        DirectoryInfo? projectRoot = new(Environment.CurrentDirectory);
        while (projectRoot is not null && !File.Exists(Path.Combine(projectRoot.FullName, "AA98_AvlnCodeStudio.slnx")))
        {
            projectRoot = projectRoot.Parent;
        }
        Assert.IsNotNull(projectRoot, "The fixture must run inside the workspace.");
        string fixture = Path.Combine(projectRoot.FullName, ".git-root-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            string[] names = OperatingSystem.IsLinux()
                ? [" Repo ä space ", " Repo ä newline\n", " Repo ä back\\slash ", " Repo ä quote\"and\r"]
                : ["Repo ä space"];
            foreach (string name in names)
            {
                string root = Path.Combine(fixture, name);
                try
                {
                    Directory.CreateDirectory(root);
                }
                catch (IOException exception) when (IsUnsupportedUnixName(exception))
                {
                    Assert.Inconclusive("The fixture filesystem does not support the tested Unix directory names.");
                    throw;
                }
                string nested = Path.Combine(root, OperatingSystem.IsLinux() ? " sub ä\\dir\n " : "sub ä space");
                try
                {
                    Directory.CreateDirectory(nested);
                }
                catch (IOException exception) when (IsUnsupportedUnixName(exception))
                {
                    Assert.Inconclusive("The fixture filesystem does not support the tested Unix directory names.");
                    throw;
                }
                await Git(root, "init", "--quiet");
                await Git(root, "config", "--local", "user.name", "Fixture");
                await Git(root, "config", "--local", "user.email", "fixture@example.invalid");
                await Git(root, "config", "--local", "commit.gpgsign", "false");
                await Git(root, "checkout", "--quiet", "-b", "fixture-branch");
                await File.WriteAllTextAsync(Path.Combine(root, "tracked ä.txt"), "initial\n");
                await Git(root, "add", "--all");
                await Git(root, "commit", "--quiet", "-m", "fixture");
                await File.AppendAllTextAsync(Path.Combine(root, "tracked ä.txt"), "modified\n");

                GitVersionControlService service = new(new GitCommandRunner());
                VersionControlStatus status = await service.GetStatusAsync(new VersionControlStatusRequest { RepositoryContextPath = nested });
                Assert.IsTrue(status.IsRepositoryRootDiscovered);
                AssertRepositoryRoot(root, fixture, status.RepositoryRootPath);
                Assert.AreEqual(name, status.RepositoryName);
                Assert.AreEqual("fixture-branch", status.ActiveReferenceName);
                Assert.AreEqual(VersionControlReferenceKind.Branch, status.ActiveReferenceKind);
                Assert.IsTrue(status.HasLocalChanges);
                AssertChange(status, "tracked ä.txt", VersionControlChangeKind.Modified, staged: false, ignored: false);
                Assert.AreEqual(1, status.Changes.Count);

                VersionControlStatus fromRoot = await service.GetStatusAsync(new VersionControlStatusRequest { RepositoryRootPath = root });
                AssertRepositoryRoot(root, fixture, fromRoot.RepositoryRootPath);
                Assert.AreEqual("fixture-branch", fromRoot.ActiveReferenceName);
                AssertChange(fromRoot, "tracked ä.txt", VersionControlChangeKind.Modified, staged: false, ignored: false);

                await Assert.ThrowsExactlyAsync<System.ComponentModel.Win32Exception>(
                    () => service.GetStatusAsync(new VersionControlStatusRequest { RepositoryContextPath = Path.Combine(nested, "missing") }));
            }
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(fixture, recursive: true);
        }
    }

    private static bool IsUnsupportedUnixName(IOException exception)
        => OperatingSystem.IsLinux() && (exception.HResult & 0xFFFF) is 22 or 38 or 95;

    private static void AssertRepositoryRoot(string expected, string fixture, string actual)
    {
        string fullActual = Path.GetFullPath(actual);
        if (OperatingSystem.IsWindows())
        {
            // Git may resolve a substituted drive or junction to its physical path.
            Assert.AreEqual(Path.GetFileName(expected), Path.GetFileName(fullActual));
            Assert.AreEqual(Path.GetFileName(fixture), Path.GetFileName(Path.GetDirectoryName(fullActual)));
            Assert.IsTrue(File.Exists(Path.Combine(fullActual, ".git", "HEAD")));
        }
        else
        {
            Assert.AreEqual(Path.GetFullPath(expected), fullActual);
        }
    }

    [TestMethod]
    public async Task GetStatusAsync_PreservesRealGitPathsAndRenameDirection()
    {
        DirectoryInfo? projectRoot = new(Environment.CurrentDirectory);
        while (projectRoot is not null && !File.Exists(Path.Combine(projectRoot.FullName, "AA98_AvlnCodeStudio.slnx")))
        {
            projectRoot = projectRoot.Parent;
        }
        Assert.IsNotNull(projectRoot, "The fixture must run inside the workspace.");
        string root = Path.Combine(projectRoot.FullName, ".git-status-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await Git(root, "init", "--quiet");
            await Git(root, "config", "--local", "user.name", "Fixture");
            await Git(root, "config", "--local", "user.email", "fixture@example.invalid");
            await Git(root, "config", "--local", "core.quotepath", "true");
            await Git(root, "config", "--local", "core.autocrlf", "false");
            await Git(root, "config", "--local", "status.renames", "true");
            await Git(root, "config", "--local", "commit.gpgsign", "false");
            await File.WriteAllTextAsync(Path.Combine(root, ".gitignore"), "ignored*\n");
            await File.WriteAllTextAsync(Path.Combine(root, "old ä.txt"), "rename content\n");
            await File.WriteAllTextAsync(Path.Combine(root, "M  source.txt"), "different rename content\n");
            await File.WriteAllTextAsync(Path.Combine(root, "modified space.txt"), "original\n");
            await Git(root, "add", "--all");
            await Git(root, "commit", "--quiet", "-m", "fixture");

            await Git(root, "mv", "old ä.txt", "new ä.txt");
            await Git(root, "mv", "M  source.txt", "edge destination.txt");
            await File.AppendAllTextAsync(Path.Combine(root, "new ä.txt"), "unstaged\n");
            await File.AppendAllTextAsync(Path.Combine(root, "modified space.txt"), "modified\n");
            string untrackedPath = OperatingSystem.IsWindows() ? "untracked space ä.txt" : "untracked -> space ä.txt";
            await File.WriteAllTextAsync(Path.Combine(root, untrackedPath), "new\n");
            await File.WriteAllTextAsync(Path.Combine(root, "ignored ä.txt"), "ignored\n");
            if (OperatingSystem.IsLinux())
            {
                await File.WriteAllTextAsync(Path.Combine(root, "quote\" back\\slash\nline.txt"), "new\n");
            }

            GitCommandResult raw = await new GitCommandRunner().RunAsync(root, "status --porcelain=v1 -z --ignored");
            Assert.AreEqual(0, raw.ExitCode, raw.StandardError);
            StringAssert.Contains(raw.StandardOutput, "RM new ä.txt\0old ä.txt\0");
            StringAssert.Contains(raw.StandardOutput, "R  edge destination.txt\0M  source.txt\0");
            StringAssert.Contains(raw.StandardOutput, $"?? {untrackedPath}\0");

            VersionControlStatus status = await new GitVersionControlService(new GitCommandRunner())
                .GetStatusAsync(new VersionControlStatusRequest { RepositoryContextPath = root });
            Assert.IsTrue(status.HasLocalChanges);
            AssertChange(status, "new ä.txt", VersionControlChangeKind.Renamed, staged: true, ignored: false, "old ä.txt");
            AssertChange(status, "edge destination.txt", VersionControlChangeKind.Renamed, staged: true, ignored: false, "M  source.txt");
            AssertChange(status, "modified space.txt", VersionControlChangeKind.Modified, staged: false, ignored: false);
            AssertChange(status, untrackedPath, VersionControlChangeKind.Added, staged: false, ignored: false);
            AssertChange(status, "ignored ä.txt", VersionControlChangeKind.Unknown, staged: false, ignored: true);
            if (OperatingSystem.IsLinux())
            {
                AssertChange(status, "quote\" back\\slash\nline.txt", VersionControlChangeKind.Added, staged: false, ignored: false);
            }
            Assert.AreEqual(OperatingSystem.IsLinux() ? 6 : 5, status.Changes.Count);

            await File.WriteAllTextAsync(Path.Combine(root, ".git", "index"), "broken index");
            GitCommandResult failed = await new GitCommandRunner().RunAsync(root, "status --porcelain=v1 -z --ignored");
            Assert.AreNotEqual(0, failed.ExitCode);
            await Assert.ThrowsExactlyAsync<VersionControlStatusException>(
                () => new GitVersionControlService(new GitCommandRunner()).GetStatusAsync(
                    new VersionControlStatusRequest { RepositoryContextPath = root }));
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertChange(VersionControlStatus status, string path, VersionControlChangeKind kind, bool staged, bool ignored, string? previousPath = null)
    {
        VersionControlChangeSummary? change = status.Changes.SingleOrDefault(change => change.Path == path);
        Assert.IsNotNull(change, $"Missing path: {path}");
        Assert.AreEqual(kind, change.ChangeKind);
        Assert.AreEqual(staged, change.IsStaged);
        Assert.AreEqual(ignored, change.IsIgnored);
        Assert.AreEqual(previousPath, change.PreviousPath);
    }

    private static async Task Git(string root, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.AreEqual(0, process.ExitCode, $"{await output}\n{await error}");
    }
}
#endif
