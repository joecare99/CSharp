using AA98_AvlnCodeStudio.AxamlDesigner.UI.Controls;
using AA98_AvlnCodeStudio.AxamlDesigner.UI.ViewModels;
using AA98_AvlnCodeStudio.Model.Workspaces;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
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
public sealed class AxamlBoxShadowTests
{
    private const string IsolatedPreviewVariable = "AA98_BOXSHADOW_UI_ISOLATED";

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
    public void BorderBoxShadow_IsCataloguedAndUsesBoundedSingleLiteralGrammar()
    {
        AxamlControlCapability capability = AxamlControlCatalog.All.Single(static item => item.TypeName == "Border");
        Assert.IsTrue(capability.EditableProperties.Contains("BoxShadow"));
        Assert.IsFalse(AxamlControlCatalog.All.Single(static item => item.TypeName == "Button")
            .EditableProperties.Contains("BoxShadow"));

        const string sample = "0 8 18 0 #55000000";
        AxamlPreviewNode node = new AxamlPreviewService().Parse(
            $"<Border xmlns='https://github.com/avaloniaui' BoxShadow='{sample}' />");
        AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "BoxShadow");
        Assert.IsFalse(descriptor.IsReadOnly);
        Assert.AreEqual(AxamlPropertyEditorKind.Text, descriptor.EditorKind);
        Assert.IsNull(descriptor.ValidationError);
        Assert.AreEqual(sample, node.BorderBoxShadow?.Literal);
        Assert.AreEqual(string.Empty, AxamlPropertyValueValidator.Describe(
            new AxamlPreviewService().Parse("<Border />"), "BoxShadow").Value);

        foreach (string valid in new[]
        {
            "-10000 10000 #FFFFFFFF",
            "1.25 -2e1 0 #55000000",
            "-1e2 +3.5 10 10000 #00abcdef",
            "0 0 10000 -10000 #FFFFFFFF",
            "0 8 18 0 #55000000",
        })
        {
            Assert.IsNull(AxamlPropertyValueValidator.Validate("Border", "BoxShadow", valid), valid);
        }

        Assert.IsTrue(AxamlPropertyValueValidator.TryParseBoxShadow(
            $"{new string(' ', 115)}0 0 #FFFFFFFF", out _));
        Assert.IsTrue(AxamlPropertyValueValidator.TryParseBoxShadow(
            $"{new string('0', 32)} 0 #FFFFFFFF", out _));

        foreach (string invalid in new[]
        {
            "0 #FFFFFFFF",
            "0 0 0 0 0 #FFFFFFFF",
            "10001 0 #FFFFFFFF",
            "0 -10001 #FFFFFFFF",
            "0 0 10001 #FFFFFFFF",
            "0 0 0 -10001 #FFFFFFFF",
            "0 0 -0.01 #FFFFFFFF",
            "NaN 0 #FFFFFFFF",
            "Infinity 0 #FFFFFFFF",
            "1e9999 0 #FFFFFFFF",
            "0 0 0 0 #FFFFFF",
            "0 0 0 0 red",
            "0 0 0 0 #GG000000",
            "0 0 0 0 #55000000 inset",
            "0px 0 #FFFFFFFF",
            "0, 8, 18, 0 #55000000",
            "0 8 18 0 #55000000, 1 2 #FFFFFFFF",
            "0 8 18 0 #55000000 extra",
            "{Binding Shadow}",
            "{StaticResource Shadow}",
            $"{new string(' ', 116)}0 0 #FFFFFFFF",
            $"{new string('0', 33)} 0 #FFFFFFFF",
            new string('1', 129),
        })
        {
            Assert.IsNotNull(AxamlPropertyValueValidator.Validate("Border", "BoxShadow", invalid), invalid);
            Assert.IsFalse(AxamlPropertyValueValidator.TryParseBoxShadow(invalid, out _), invalid);
        }
    }

    [TestMethod]
    public Task BorderBoxShadow_PreviewParsesOnlyValidatedLiteralSample() =>
        RunPreviewOnUiThreadAsync(
            BorderBoxShadow_PreviewParsesOnlyValidatedLiteralSampleCore,
            nameof(BorderBoxShadow_PreviewParsesOnlyValidatedLiteralSample));

    private static void BorderBoxShadow_PreviewParsesOnlyValidatedLiteralSampleCore()
    {
        const string sample = "0 8 18 0 #55000000";
        AxamlPreviewNode validNode = new AxamlPreviewService().Parse(
            $"<Border xmlns='https://github.com/avaloniaui' BoxShadow='{sample}' />");
        AxamlPreviewControl validPreview = new() { PreviewNode = validNode };
        Border rendered = validPreview.GetLogicalDescendants().OfType<Border>()
            .Single(static border => border.BoxShadow.Count > 0);
        Assert.AreEqual(1, rendered.BoxShadow.Count);
        Assert.AreEqual(0, rendered.BoxShadow[0].OffsetX);
        Assert.AreEqual(8, rendered.BoxShadow[0].OffsetY);
        Assert.AreEqual(18, rendered.BoxShadow[0].Blur);
        Assert.AreEqual(0, rendered.BoxShadow[0].Spread);
        Assert.AreEqual(Color.Parse("#55000000"), rendered.BoxShadow[0].Color);

        foreach (string literal in new[]
        {
            "{Binding Shadow}",
            "{StaticResource Shadow}",
            "0 8 18 0 #55000000, 1 2 #FFFFFFFF",
            "0 8 18 0 #55000000 inset",
            "0 8 -1 0 #55000000",
        })
        {
            AxamlPreviewNode invalidNode = new AxamlPreviewService().Parse(
                $"<Border xmlns='https://github.com/avaloniaui' BoxShadow='{literal}' />");
            Assert.IsNull(invalidNode.BorderBoxShadow, literal);
            AxamlPreviewControl invalidPreview = new() { PreviewNode = invalidNode };
            Assert.IsFalse(invalidPreview.GetLogicalDescendants().OfType<Border>()
                .Any(static border => border.BoxShadow.Count > 0), literal);
        }
    }

    [TestMethod]
    public void BorderBoxShadow_ProtectedFormsRemainReadOnlyAndUnpreviewed()
    {
        foreach (string markup in ProtectedMarkup())
        {
            AxamlPreviewNode node = new AxamlPreviewService().Parse(markup);
            Assert.IsTrue(node.IsSupported, markup);
            Assert.IsNull(node.BorderBoxShadow, markup);
            Assert.IsTrue(AxamlPropertyValueValidator.Describe(node, "BoxShadow").IsReadOnly, markup);
            Assert.IsFalse(new AxamlPreviewService().CanEditProperty(node, "BoxShadow"), markup);
            AxamlDesignerSession session = new();
            session.Load(markup);
            session.SelectNode(session.Root);
            Assert.ThrowsExactly<InvalidOperationException>(
                () => session.SelectProperty("BoxShadow"), markup);
            Assert.AreEqual(markup, session.Markup);
        }
    }

    [TestMethod]
    public Task BorderBoxShadow_ProtectedFormsRenderNoShadow() =>
        RunPreviewOnUiThreadAsync(
            BorderBoxShadow_ProtectedFormsRenderNoShadowCore,
            nameof(BorderBoxShadow_ProtectedFormsRenderNoShadow));

    private static void BorderBoxShadow_ProtectedFormsRenderNoShadowCore()
    {
        foreach (string markup in ProtectedMarkup())
        {
            AxamlPreviewNode node = new AxamlPreviewService().Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Assert.IsFalse(preview.GetLogicalDescendants().OfType<Border>()
                .Any(static border => border.BoxShadow.Count > 0), markup);
        }
    }

    private static string[] ProtectedMarkup() =>
        [
            "<Border xmlns='https://github.com/avaloniaui' BoxShadow='{Binding Shadow}' />",
            "<Border xmlns='https://github.com/avaloniaui' BoxShadow='{StaticResource Shadow}' />",
            "<Border xmlns='https://github.com/avaloniaui' xmlns:av='https://github.com/avaloniaui' av:BoxShadow='0 8 18 0 #55000000' />",
            "<Border xmlns='https://github.com/avaloniaui' Border.BoxShadow='0 8 18 0 #55000000' />",
            "<Border xmlns='https://github.com/avaloniaui'><Border.BoxShadow>0 8 18 0 #55000000</Border.BoxShadow></Border>",
            "<Border xmlns='https://github.com/avaloniaui' BoxShadow='0 8 18 0 #55000000'><Border.BoxShadow>0 1 #FFFFFFFF</Border.BoxShadow></Border>",
        ];

    [TestMethod]
    public async Task BorderBoxShadow_ViewModelEditsOnlyAttributeAndSupportsUndoRedo()
    {
        const string original = "<av:Border xmlns:av='https://github.com/avaloniaui' Background='Transparent' BoxShadow='0 8 18 0 #55000000' Padding='4'><!--keep exactly--></av:Border>";
        const string replacement = "-2 3 12 1 #66010203";
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;

        AxamlPropertyRowViewModel row = viewModel.PropertyRows.Single(
            static property => property.Name == "BoxShadow");
        Assert.IsFalse(row.TrySetValue("0 8 -1 #FFFFFFFF"));
        Assert.IsTrue(row.HasValidationError);
        Assert.IsTrue(row.TrySetValue(replacement));
        await viewModel.PropertyProvider.ApplyAsync();

        string edited = original.Replace(
            "BoxShadow='0 8 18 0 #55000000'",
            $"BoxShadow='{replacement}'",
            StringComparison.Ordinal);
        Assert.AreEqual(edited, publishedMarkup);
        Assert.IsTrue(viewModel.CanUndo);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, publishedMarkup);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, publishedMarkup);
    }

    private static async Task RunPreviewOnUiThreadAsync(Action test, string methodName)
    {
        if (Environment.GetEnvironmentVariable(IsolatedPreviewVariable) == "1")
        {
            await Dispatcher.UIThread.InvokeAsync(test);
            return;
        }

        string resultsDirectory = Path.Combine(
            Path.GetDirectoryName(typeof(AxamlBoxShadowTests).Assembly.Location)!,
            $"boxshadow-ui-{Guid.NewGuid():N}");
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
            start.ArgumentList.Add(typeof(AxamlBoxShadowTests).Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(AxamlBoxShadowTests).FullName}.{methodName}");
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
