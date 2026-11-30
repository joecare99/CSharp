using AA98_AvlnCodeStudio.Model.Workspaces;
using AA98_AvlnCodeStudio.UI.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class CSharpIncompleteSignatureHelpTests
{
    [TestMethod]
    public async Task SignatureHelp_UsesUniqueCandidateForIncompleteCall()
    {
        string root = Path.Combine(
            Environment.GetEnvironmentVariable("AA98_LANGUAGE_TEST_ROOT") ?? AppContext.BaseDirectory,
            $"LanguageIncompleteSignature_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string projectPath = Path.Combine(root, "Sample.csproj");
            string sourcePath = Path.Combine(root, "Sample.cs");
            const string savedSource = "public class Saved { }";
            await File.WriteAllTextAsync(projectPath,
                $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(sourcePath, savedSource);
            await RestoreAsync(projectPath);
            CSharpWorkspace workspace = new CSharpWorkspaceLoader().Load(projectPath);
            using CSharpSyntaxDiagnosticService service = new();

            foreach (string argument in new[] { "", "42" })
            {
                string source = $"public class Sample {{ void Draft(int number) {{ }} void Read() {{ Draft({argument}); }} }}";
                int position = source.IndexOf("Draft(", source.IndexOf("void Read", StringComparison.Ordinal), StringComparison.Ordinal)
                    + "Draft(".Length + argument.Length;
                CSharpSignatureHelp? help = await service.GetSignatureHelpAsync(source, sourcePath, position, workspace);
                Assert.IsNotNull(help, $"No signature help for argument '{argument}'.");
                Assert.AreEqual("Sample.Draft(int number)", help.Signatures[help.SelectedSignatureIndex]);
                Assert.AreEqual(0, help.ActiveParameterIndex);
                Assert.AreEqual("number", help.ActiveParameterName);
            }

            const string constructor = "public class Sample { public Sample(int number) { } void Read() { var item = new Sample(); } }";
            int constructorPosition = constructor.IndexOf("new Sample(", StringComparison.Ordinal) + "new Sample(".Length;
            CSharpSignatureHelp? constructorHelp = await service.GetSignatureHelpAsync(
                constructor, sourcePath, constructorPosition, workspace);
            Assert.IsNotNull(constructorHelp);
            Assert.AreEqual("Sample(int number)", constructorHelp.Signatures[constructorHelp.SelectedSignatureIndex]);
            Assert.AreEqual("number", constructorHelp.ActiveParameterName);

            const string ambiguous = "public class Sample { void Draft(int number) { } void Draft(string text) { } void Read() { Draft(); } }";
            int ambiguousPosition = ambiguous.LastIndexOf("Draft(", StringComparison.Ordinal) + "Draft(".Length;
            Assert.IsNull(await service.GetSignatureHelpAsync(ambiguous, sourcePath, ambiguousPosition, workspace));
            const string inaccessible = "class Other { private void Draft(int number) { } } class Sample { void Read(Other other) { other.Draft(); } }";
            int inaccessiblePosition = inaccessible.LastIndexOf("Draft(", StringComparison.Ordinal) + "Draft(".Length;
            Assert.IsNull(await service.GetSignatureHelpAsync(inaccessible, sourcePath, inaccessiblePosition, workspace));

            const string mixedAccess = "class Other { public void Draft(int number) { } private void Draft(string secret) { } } class Sample { void Read(Other other) { other.Draft(); } }";
            int mixedPosition = mixedAccess.LastIndexOf("Draft(", StringComparison.Ordinal) + "Draft(".Length;
            CSharpSignatureHelp? mixedHelp = await service.GetSignatureHelpAsync(mixedAccess, sourcePath, mixedPosition, workspace);
            Assert.IsNotNull(mixedHelp);
            Assert.AreEqual(1, mixedHelp.Signatures.Count);
            Assert.AreEqual("Other.Draft(int number)", mixedHelp.Signatures[0]);

            const string ambiguousConstructor = "class Sample { Sample(int number) { } Sample(string text) { } void Read() { var item = new Sample(); } }";
            int ambiguousConstructorPosition = ambiguousConstructor.IndexOf("new Sample(", StringComparison.Ordinal) + "new Sample(".Length;
            Assert.IsNull(await service.GetSignatureHelpAsync(ambiguousConstructor, sourcePath, ambiguousConstructorPosition, workspace));
            const string inaccessibleConstructor = "class Other { private Other(int number) { } } class Sample { void Read() { var item = new Other(); } }";
            int inaccessibleConstructorPosition = inaccessibleConstructor.IndexOf("new Other(", StringComparison.Ordinal) + "new Other(".Length;
            Assert.IsNull(await service.GetSignatureHelpAsync(inaccessibleConstructor, sourcePath, inaccessibleConstructorPosition, workspace));
            Assert.AreEqual(savedSource, await File.ReadAllTextAsync(sourcePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task RestoreAsync(string projectPath)
    {
        ProcessStartInfo start = new("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(projectPath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("restore");
        start.ArgumentList.Add(projectPath);
        start.ArgumentList.Add("--verbosity");
        start.ArgumentList.Add("quiet");
        foreach (string variable in new[]
        {
            "MSBuildSDKsPath", "MSBuildExtensionsPath", "MSBuildExtensionsPath32", "MSBuildToolsPath",
            "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR",
        })
        {
            start.Environment.Remove(variable);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start fixture restore.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.AreEqual(0, process.ExitCode, $"Fixture restore failed: {await output}{await error}");
    }
}
