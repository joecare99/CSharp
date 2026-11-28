using AA98_AvlnCodeStudio.Model.Workspaces;
using Microsoft.Build.Evaluation;
using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace AA98_AvlnCodeStudio.UI.Services;

internal sealed class BindingSemanticDiskSnapshot
{
    private readonly Dictionary<string, byte[]> _files;
    private readonly Dictionary<string, ProjectInputs> _projects;
    private readonly ProjectId _rootProjectId;

    private BindingSemanticDiskSnapshot(
        Dictionary<string, byte[]> files,
        Dictionary<string, ProjectInputs> projects,
        ProjectId rootProjectId)
    {
        _files = files;
        _projects = projects;
        _rootProjectId = rootProjectId;
    }

    internal static async Task<BindingSemanticDiskSnapshot> CaptureAsync(
        Microsoft.CodeAnalysis.Project root,
        IReadOnlyDictionary<string, string> overlays,
        CancellationToken cancellationToken,
        Action? beforeEvaluation = null)
    {
        Dictionary<string, byte[]> files = new(WorkspacePathIdentity.Comparer);
        Dictionary<string, ProjectInputs> projects = new(WorkspacePathIdentity.Comparer);
        HashSet<ProjectId> visited = [];
        Queue<ProjectId> pending = new();
        pending.Enqueue(root.Id);
        while (pending.TryDequeue(out ProjectId? id))
        {
            if (!visited.Add(id))
            {
                continue;
            }

            Microsoft.CodeAnalysis.Project project = root.Solution.GetProject(id)
                ?? throw new InvalidDataException("A referenced C# project is unavailable.");
            string projectPath = Normalize(project.FilePath);
            beforeEvaluation?.Invoke();
            byte[] projectHash = Hash(projectPath);
            HashSet<string> documents = new(WorkspacePathIdentity.Comparer);
            foreach (Document document in project.Documents)
            {
                string path = Normalize(document.FilePath);
                documents.Add(path);
                byte[] before = Hash(path);
                string diskText = File.ReadAllText(path);
                byte[] digest = Hash(path);
                if (!before.SequenceEqual(digest))
                {
                    throw new InvalidDataException($"The C# input '{path}' changed while it was being captured.");
                }
                if (!overlays.ContainsKey(path))
                {
                    string semanticText = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
                    if (!string.Equals(diskText, semanticText, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"The C# semantic snapshot for '{path}' differs from disk. Refresh the project context and retry.");
                    }
                }

                AddFile(files, path, digest);
            }

            HashSet<string> references = new(WorkspacePathIdentity.Comparer);
            foreach (ProjectReference reference in project.ProjectReferences)
            {
                Microsoft.CodeAnalysis.Project referenced = root.Solution.GetProject(reference.ProjectId)
                    ?? throw new InvalidDataException("A referenced C# project is unavailable.");
                references.Add(Normalize(referenced.FilePath));
                pending.Enqueue(reference.ProjectId);
            }

            ProjectInputs inputs = Evaluate(projectPath);
            if (!inputs.References.SetEquals(references)
                || !inputs.CompileFiles.IsSubsetOf(documents)
                || documents.Any(path => !inputs.CompileFiles.Contains(path) && !IsWithin(path, inputs.IntermediateDirectory)))
            {
                throw new InvalidDataException($"The saved C# project graph for '{projectPath}' differs from the semantic snapshot. Refresh the project context and retry.");
            }

            AddFile(files, projectPath, projectHash);
            AddFile(files, projectPath, Hash(projectPath));
            foreach ((string path, byte[] digest) in inputs.Imports)
            {
                AddFile(files, path, digest);
            }
            projects.Add(projectPath, inputs);
        }

        return new BindingSemanticDiskSnapshot(files, projects, root.Id);
    }

    internal bool IsCurrent()
    {
        try
        {
            return _files.All(entry => Hash(entry.Key).SequenceEqual(entry.Value))
                && _projects.All(entry => entry.Value.Matches(Evaluate(entry.Key)))
                && _files.All(entry => Hash(entry.Key).SequenceEqual(entry.Value));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or NotSupportedException
            or System.Security.SecurityException)
        {
            return false;
        }
    }

    internal bool Matches(BindingSemanticDiskSnapshot other) =>
        _files.Count == other._files.Count
        && _files.All(entry => other._files.TryGetValue(entry.Key, out byte[]? hash) && entry.Value.SequenceEqual(hash))
        && _projects.Count == other._projects.Count
        && _projects.All(entry => other._projects.TryGetValue(entry.Key, out ProjectInputs? inputs) && entry.Value.Matches(inputs));

    internal bool HasSameSemanticContext(BindingSemanticDiskSnapshot other) => _rootProjectId == other._rootProjectId;

    private static ProjectInputs Evaluate(string projectPath)
    {
        try
        {
            byte[] projectHash = Hash(projectPath);
            ProjectInputs first = EvaluateCore(projectPath);
            if (!projectHash.SequenceEqual(Hash(projectPath))
                || !first.Imports.All(entry => Hash(entry.Key).SequenceEqual(entry.Value)))
            {
                throw new InvalidDataException($"The project inputs for '{projectPath}' changed during evaluation.");
            }

            ProjectInputs second = EvaluateCore(projectPath);
            if (!first.Matches(second)
                || !projectHash.SequenceEqual(Hash(projectPath))
                || !first.Imports.All(entry => Hash(entry.Key).SequenceEqual(entry.Value)))
            {
                throw new InvalidDataException($"The project inputs for '{projectPath}' changed during evaluation.");
            }

            return second;
        }
        catch (Microsoft.Build.Exceptions.InvalidProjectFileException exception)
        {
            throw new InvalidDataException("The saved C# project inputs could not be evaluated safely.", exception);
        }
    }

    private static ProjectInputs EvaluateCore(string projectPath)
    {
        using ProjectCollection collection = new();
        Microsoft.Build.Evaluation.Project evaluation = collection.LoadProject(projectPath);
        Dictionary<string, byte[]> imports = new(WorkspacePathIdentity.Comparer);
        CaptureImports(evaluation, imports);
        string[] frameworks = evaluation.GetPropertyValue("TargetFrameworks")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (frameworks.Length > 1)
        {
            throw new InvalidDataException($"The referenced project '{projectPath}' targets multiple frameworks.");
        }

        string framework = frameworks.SingleOrDefault() ?? evaluation.GetPropertyValue("TargetFramework");
        collection.UnloadAllProjects();
        if (!string.IsNullOrWhiteSpace(framework))
        {
            collection.SetGlobalProperty("TargetFramework", framework);
        }

        evaluation = collection.LoadProject(projectPath);
        CaptureImports(evaluation, imports);
        CaptureDesignTimeImports(projectPath, framework, imports);
        string projectDirectory = Path.GetDirectoryName(projectPath)!;
        string intermediatePath = evaluation.GetPropertyValue("BaseIntermediateOutputPath");
        if (string.IsNullOrWhiteSpace(intermediatePath))
        {
            throw new InvalidDataException($"The intermediate directory for '{projectPath}' is unknown.");
        }

        string intermediate = Path.GetFullPath(intermediatePath.Replace('\\', Path.DirectorySeparatorChar), projectDirectory);
        HashSet<string> compile = evaluation.GetItems("Compile")
            .Select(item => Normalize(item.GetMetadataValue("FullPath")))
            .ToHashSet(WorkspacePathIdentity.Comparer);
        ProjectItem[] referenceItems = evaluation.GetItems("ProjectReference")
            .Where(item => !string.Equals(item.GetMetadataValue("ReferenceOutputAssembly"), "false", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        RejectReferenceOverrides(referenceItems, projectPath);

        HashSet<string> references = referenceItems
            .Select(item => Normalize(item.GetMetadataValue("FullPath")))
            .ToHashSet(WorkspacePathIdentity.Comparer);
        return new ProjectInputs(compile, references, intermediate, imports);
    }

    private static void CaptureImports(Microsoft.Build.Evaluation.Project evaluation, Dictionary<string, byte[]> imports)
    {
        foreach (ResolvedImport import in evaluation.Imports)
        {
            string path = Normalize(import.ImportedProject.FullPath);
            AddFile(imports, path, Hash(path));
        }
    }

    private static void CaptureDesignTimeImports(
        string projectPath,
        string framework,
        Dictionary<string, byte[]> imports)
    {
        using ProjectCollection collection = new();
        collection.SetGlobalProperty("DesignTimeBuild", "true");
        collection.SetGlobalProperty("NonExistentFile", @"__NonExistentSubDir__\__NonExistentFile__");
        collection.SetGlobalProperty("BuildProjectReferences", "false");
        collection.SetGlobalProperty("BuildingProject", "false");
        collection.SetGlobalProperty("ProvideCommandLineArgs", "true");
        collection.SetGlobalProperty("SkipCompilerExecution", "true");
        collection.SetGlobalProperty("ContinueOnError", "ErrorAndContinue");
        collection.SetGlobalProperty("ShouldUnsetParentConfigurationAndPlatform", "false");
        Microsoft.Build.Evaluation.Project evaluation = collection.LoadProject(projectPath);
        CaptureImports(evaluation, imports);
        string[] frameworks = evaluation.GetPropertyValue("TargetFrameworks")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (frameworks.Length > 1)
        {
            throw new InvalidDataException($"The design-time target framework for '{projectPath}' cannot be verified.");
        }

        string designFramework = frameworks.SingleOrDefault() ?? evaluation.GetPropertyValue("TargetFramework");
        if (!string.Equals(framework, designFramework, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The design-time target framework for '{projectPath}' cannot be verified.");
        }

        collection.UnloadAllProjects();
        if (!string.IsNullOrWhiteSpace(framework))
        {
            collection.SetGlobalProperty("TargetFramework", framework);
        }

        evaluation = collection.LoadProject(projectPath);
        CaptureImports(evaluation, imports);
        RejectReferenceOverrides(evaluation.GetItems("ProjectReference"), projectPath);
    }

    private static void RejectReferenceOverrides(IEnumerable<ProjectItem> items, string projectPath)
    {
        string[] properties = ["AdditionalProperties", "SetConfiguration", "SetPlatform", "SetTargetFramework", "GlobalPropertiesToRemove", "UndefineProperties"];
        if (items.Any(item => properties.Any(name => !string.IsNullOrWhiteSpace(item.GetMetadataValue(name)))))
        {
            throw new InvalidDataException($"The project references for '{projectPath}' override evaluation properties and cannot be verified.");
        }
    }

    private static bool IsWithin(string path, string directory)
    {
        string relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static string Normalize(string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? throw new InvalidDataException("A C# semantic input has no file path.")
            : WorkspacePathIdentity.Normalize(path);

    private static byte[] Hash(string path) => SHA256.HashData(File.ReadAllBytes(path));

    private static void AddFile(Dictionary<string, byte[]> files, string path, byte[] digest)
    {
        if (files.TryGetValue(path, out byte[]? previous) && !previous.SequenceEqual(digest))
        {
            throw new InvalidDataException($"The C# input '{path}' changed while it was being captured.");
        }

        files[path] = digest;
    }

    private sealed record ProjectInputs(
        HashSet<string> CompileFiles,
        HashSet<string> References,
        string IntermediateDirectory,
        Dictionary<string, byte[]> Imports)
    {
        internal bool Matches(ProjectInputs other) =>
            CompileFiles.SetEquals(other.CompileFiles)
            && References.SetEquals(other.References)
            && WorkspacePathIdentity.AreEqual(IntermediateDirectory, other.IntermediateDirectory)
            && Imports.Count == other.Imports.Count
            && Imports.All(entry => other.Imports.TryGetValue(entry.Key, out byte[]? hash)
                && entry.Value.SequenceEqual(hash));
    }
}
