using AA98_AvlnCodeStudio.AxamlDesigner.UI.Controls;
using AA98_AvlnCodeStudio.AxamlDesigner.UI.ViewModels;
using AA98_AvlnCodeStudio.Model.Workspaces;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class AxamlPasswordCharTests
{
    private const string IsolatedPreviewVariable = "AA98_PASSWORDCHAR_UI_ISOLATED";

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        if (Environment.GetEnvironmentVariable(IsolatedPreviewVariable) != "1")
        {
            return;
        }

        TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
        ready.Task.GetAwaiter().GetResult();
    }

    [TestMethod]
    public void TextBoxPasswordChar_IsCataloguedValidatedAndPreviewedSafely()
    {
        AxamlControlCapability capability = AxamlControlCatalog.All.Single(static item => item.TypeName == "TextBox");
        Assert.IsTrue(capability.EditableProperties.Contains("PasswordChar"));

        AxamlPreviewService service = new();
        AxamlPreviewNode node = service.Parse(
            "<TextBox xmlns='https://github.com/avaloniaui' PasswordChar='*' Text='secret' />");
        Assert.IsTrue(service.CanEditProperty(node, "PasswordChar"));
        Assert.AreEqual(AxamlPropertyEditorKind.Text,
            AxamlPropertyValueValidator.Describe(node, "PasswordChar").EditorKind);
        Assert.IsNull(AxamlPropertyValueValidator.Validate("TextBox", "PasswordChar", "*"));
        Assert.IsNull(AxamlPropertyValueValidator.Validate("TextBox", "PasswordChar", "•"));

        Assert.IsNull(AxamlPropertyValueValidator.Validate("TextBox", "PasswordChar", ""));
        foreach (string invalid in new[]
        {
            "**",
            "\n",
            " ",
            "\u200B",
            "\u0301",
            "\uD800",
            "{Binding Mask}",
            "{StaticResource Mask}",
        })
        {
            Assert.IsNotNull(AxamlPropertyValueValidator.Validate("TextBox", "PasswordChar", invalid), invalid);
        }

        foreach (string markup in new[]
        {
            "<TextBox xmlns='https://github.com/avaloniaui' xmlns:av='https://github.com/avaloniaui' av:PasswordChar='*' />",
            "<TextBox xmlns='https://github.com/avaloniaui' TextBox.PasswordChar='*' />",
            "<TextBox xmlns='https://github.com/avaloniaui'><TextBox.PasswordChar>*</TextBox.PasswordChar></TextBox>",
        })
        {
            AxamlPreviewNode protectedNode = service.Parse(markup);
            Assert.IsTrue(protectedNode.HasUnsafePasswordCharSource, markup);
            Assert.IsFalse(service.CanEditProperty(protectedNode, "PasswordChar"), markup);
            Assert.IsTrue(AxamlPropertyValueValidator.Describe(protectedNode, "PasswordChar").IsReadOnly, markup);
        }
    }

    [TestMethod]
    public Task TextBoxPasswordChar_PreviewAppliesOnlyLiteralChar() =>
        RunPreviewOnUiThreadAsync(
            TextBoxPasswordChar_PreviewAppliesOnlyLiteralCharCore,
            nameof(TextBoxPasswordChar_PreviewAppliesOnlyLiteralChar));

    private static void TextBoxPasswordChar_PreviewAppliesOnlyLiteralCharCore()
    {
        AxamlPreviewNode validNode = new AxamlPreviewService().Parse(
            "<TextBox xmlns='https://github.com/avaloniaui' PasswordChar='*' Text='secret' />");
        AxamlPreviewControl validPreview = new() { PreviewNode = validNode };
        TextBox rendered = validPreview.GetLogicalDescendants().OfType<TextBox>().Single();
        Assert.AreEqual('*', rendered.PasswordChar);

        foreach (string invalid in new[]
        {
            "**",
            " ",
            "\u200B",
            "\u0301",
            "{Binding Mask}",
            "{StaticResource Mask}",
        })
        {
            AxamlPreviewNode invalidNode = new AxamlPreviewService().Parse(
                $"<TextBox xmlns='https://github.com/avaloniaui' PasswordChar='{invalid}' Text='secret' />");
            AxamlPreviewControl invalidPreview = new() { PreviewNode = invalidNode };
            TextBox invalidRendered = invalidPreview.GetLogicalDescendants().OfType<TextBox>().Single();
            Assert.AreEqual('\0', invalidRendered.PasswordChar, invalid);
        }
    }

    [TestMethod]
    public void TextBoxPasswordChar_EditPreservesSourceAndSupportsUndoRedo()
    {
        const string original =
            "<av:TextBox xmlns:av='https://github.com/avaloniaui' Text='secret' PasswordChar='*' Name='MaskedInput'><!--keep exactly--></av:TextBox>";
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;

        AxamlPropertyRowViewModel row = viewModel.PropertyRows.Single(
            static property => property.Name == "PasswordChar");
        Assert.IsFalse(row.TrySetValue("**"));
        Assert.IsTrue(row.TrySetValue("•"));

        string edited = original.Replace("PasswordChar='*'", "PasswordChar='•'", StringComparison.Ordinal);
        viewModel.PropertyProvider.ApplyAsync().GetAwaiter().GetResult();
        Assert.AreEqual(edited, publishedMarkup);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, publishedMarkup);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, publishedMarkup);

        Assert.IsTrue(row.TrySetValue(string.Empty));
        viewModel.PropertyProvider.ApplyAsync().GetAwaiter().GetResult();
        Assert.IsNotNull(publishedMarkup);
        StringAssert.Contains(publishedMarkup, "Text='secret'");
        Assert.IsFalse(publishedMarkup.Contains("PasswordChar=", StringComparison.Ordinal));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(edited, publishedMarkup);
        viewModel.RedoCommand.Execute(null);
        Assert.IsFalse(publishedMarkup!.Contains("PasswordChar=", StringComparison.Ordinal));
    }

    private static async Task RunPreviewOnUiThreadAsync(Action test, string methodName)
    {
        if (Environment.GetEnvironmentVariable(IsolatedPreviewVariable) == "1")
        {
            await Dispatcher.UIThread.InvokeAsync(test);
            return;
        }

        string resultsDirectory = Path.Combine(
            Path.GetDirectoryName(typeof(AxamlPasswordCharTests).Assembly.Location)!,
            $"passwordchar-ui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(resultsDirectory);
        try
        {
            ProcessStartInfo start = new("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment[IsolatedPreviewVariable] = "1";
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(AxamlPasswordCharTests).Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(AxamlPasswordCharTests).FullName}.{methodName}");
            start.ArgumentList.Add("--logger:console;verbosity=normal");
            start.ArgumentList.Add($"--ResultsDirectory:{resultsDirectory}");
            using Process process = Process.Start(start)!;
            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string output = await outputTask + Environment.NewLine + await errorTask;
            Assert.AreEqual(0, process.ExitCode, output);
            StringAssert.Contains(output, methodName);
        }
        finally
        {
            Directory.Delete(resultsDirectory, recursive: true);
        }
    }
}
