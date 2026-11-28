#if NET10_0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Versioning.Models;
using AA98_AvlnCodeStudio.Versioning.Git.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class GitStatusPathIntegrationTests
{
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
            await File.WriteAllTextAsync(Path.Combine(root, "modified space.txt"), "original\n");
            await Git(root, "add", "--all");
            await Git(root, "commit", "--quiet", "-m", "fixture");

            await Git(root, "mv", "old ä.txt", "new ä.txt");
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
            StringAssert.Contains(raw.StandardOutput, $"?? {untrackedPath}\0");

            VersionControlStatus status = await new GitVersionControlService(new GitCommandRunner())
                .GetStatusAsync(new VersionControlStatusRequest { RepositoryContextPath = root });
            Assert.IsTrue(status.HasLocalChanges);
            AssertChange(status, "new ä.txt", VersionControlChangeKind.Renamed, staged: true, ignored: false, "old ä.txt");
            AssertChange(status, "modified space.txt", VersionControlChangeKind.Modified, staged: false, ignored: false);
            AssertChange(status, untrackedPath, VersionControlChangeKind.Added, staged: false, ignored: false);
            AssertChange(status, "ignored ä.txt", VersionControlChangeKind.Unknown, staged: false, ignored: true);
            if (OperatingSystem.IsLinux())
            {
                AssertChange(status, "quote\" back\\slash\nline.txt", VersionControlChangeKind.Added, staged: false, ignored: false);
            }
            Assert.AreEqual(OperatingSystem.IsLinux() ? 5 : 4, status.Changes.Count);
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
