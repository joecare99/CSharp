using AA98_AvlnCodeStudio.AxamlDesigner.UI.Controls;
using AA98_AvlnCodeStudio.AxamlDesigner.UI.ViewModels;
using AA98_AvlnCodeStudio.Model.Workspaces;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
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
public sealed class AxamlHitTestVisibilityTests
{
    private const string IsolatedPreviewVariable = "AA98_HITTEST_UI_ISOLATED";
    private const string ArtifactRootVariable = "AA98_RAD_TEST_ARTIFACT_ROOT";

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
    public void EllipseHitTestVisibility_IsEditableAsALiteralBoolean()
    {
        AxamlControlCapability ellipseCapability = AxamlControlCatalog.All
            .Single(static capability => capability.TypeName == "Ellipse");
        Assert.IsTrue(ellipseCapability.EditableProperties.Contains("IsHitTestVisible"));
        Assert.IsFalse(AxamlControlCatalog.All.Single(static capability => capability.TypeName == "Canvas")
            .EditableProperties.Contains("IsHitTestVisible"));

        AxamlPreviewService service = new();
        AxamlPreviewNode node = service.Parse(
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='False' />");
        AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "IsHitTestVisible");
        Assert.IsFalse(descriptor.IsReadOnly);
        Assert.AreEqual(AxamlPropertyEditorKind.Boolean, descriptor.EditorKind);
        Assert.AreEqual("False", descriptor.Value);
        Assert.IsNull(descriptor.ValidationError);
        Assert.AreEqual("True", AxamlPropertyValueValidator.Describe(
            service.Parse("<Ellipse />"), "IsHitTestVisible").Value);

        Assert.IsNull(AxamlPropertyValueValidator.Validate("Ellipse", "IsHitTestVisible", "True"));
        Assert.IsNull(AxamlPropertyValueValidator.Validate("Ellipse", "IsHitTestVisible", "False"));
        Assert.IsNotNull(AxamlPropertyValueValidator.Validate("Ellipse", "IsHitTestVisible", "sometimes"));
        Assert.IsFalse(service.CanEditProperty(service.Parse("<Grid />"), "IsHitTestVisible"));
    }

    [TestMethod]
    public void EllipseHitTestVisibility_ProtectsBindingsResourcesAndAmbiguousSource()
    {
        AxamlPreviewService service = new();
        string[] unsafeMarkup =
        [
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='{Binding Visibility}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='{StaticResource Visibility}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='{DynamicResource Visibility}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' xmlns:av='https://github.com/avaloniaui' av:IsHitTestVisible='True' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' Ellipse.IsHitTestVisible='True' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' xmlns:e='urn:other' e:IsHitTestVisible='True' />",
            "<Ellipse xmlns='https://github.com/avaloniaui'><Ellipse.IsHitTestVisible>True</Ellipse.IsHitTestVisible></Ellipse>",
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='True'><Ellipse.IsHitTestVisible>False</Ellipse.IsHitTestVisible></Ellipse>",
            "<Ellipse xmlns='https://github.com/avaloniaui' xmlns:e='urn:other'><e:Other.IsHitTestVisible>True</e:Other.IsHitTestVisible></Ellipse>",
        ];

        foreach (string markup in unsafeMarkup)
        {
            AxamlPreviewNode node = service.Parse(markup);
            Assert.IsTrue(node.IsSupported, markup);
            Assert.IsTrue(AxamlPropertyValueValidator.Describe(node, "IsHitTestVisible").IsReadOnly, markup);
            Assert.IsFalse(service.CanEditProperty(node, "IsHitTestVisible"), markup);
            Assert.ThrowsExactly<InvalidOperationException>(
                () => service.UpdateAttribute(markup, node, "IsHitTestVisible", "False"), markup);
        }
    }

    [TestMethod]
    public async Task EllipseHitTestVisibility_PreviewAppliesOnlySafeLiteral()
    {
        await RunPreviewOnUiThreadAsync(
            EllipseHitTestVisibility_PreviewAppliesOnlySafeLiteralCore,
            nameof(EllipseHitTestVisibility_PreviewAppliesOnlySafeLiteral));
    }

    [TestMethod]
    public async Task EllipseHitTestVisibility_EditorSupportsUndoAndRedo()
    {
        const string original = "<av:Ellipse xmlns:av='https://github.com/avaloniaui' IsHitTestVisible='True' Fill='#12000000' />";
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;

        AxamlPropertyRowViewModel row = viewModel.PropertyRows.Single(
            static property => property.Name == "IsHitTestVisible");
        Assert.IsTrue(row.TrySetValue("False"));
        await viewModel.PropertyProvider.ApplyAsync();

        const string edited = "<av:Ellipse xmlns:av='https://github.com/avaloniaui' IsHitTestVisible='False' Fill='#12000000' />";
        Assert.AreEqual(edited, publishedMarkup);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, publishedMarkup);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, publishedMarkup);
    }

    private static void EllipseHitTestVisibility_PreviewAppliesOnlySafeLiteralCore()
    {
        foreach ((string value, bool expected) in new[] { ("True", true), ("False", false) })
        {
            AxamlPreviewNode node = new AxamlPreviewService().Parse(
                $"<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='{value}' />");
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Assert.AreEqual(expected, preview.GetLogicalDescendants().OfType<Ellipse>().Single().IsHitTestVisible);
        }

        AxamlPreviewNode bound = new AxamlPreviewService().Parse(
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='{Binding Visibility}' />");
        AxamlPreviewControl boundPreview = new() { PreviewNode = bound };
        Assert.IsFalse(boundPreview.GetLogicalDescendants().OfType<Ellipse>().Single().IsHitTestVisible);

        AxamlPreviewNode resource = new AxamlPreviewService().Parse(
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='{StaticResource Visibility}' />");
        AxamlPreviewControl resourcePreview = new() { PreviewNode = resource };
        Assert.IsFalse(resourcePreview.GetLogicalDescendants().OfType<Ellipse>().Single().IsHitTestVisible);

        AxamlPreviewNode ambiguous = new AxamlPreviewService().Parse(
            "<Ellipse xmlns='https://github.com/avaloniaui' IsHitTestVisible='True' Ellipse.IsHitTestVisible='False' />");
        AxamlPreviewControl ambiguousPreview = new() { PreviewNode = ambiguous };
        Assert.IsFalse(ambiguousPreview.GetLogicalDescendants().OfType<Ellipse>().Single().IsHitTestVisible);
    }

    private static async Task RunPreviewOnUiThreadAsync(Action test, string methodName)
    {
        if (Environment.GetEnvironmentVariable(IsolatedPreviewVariable) == "1")
        {
            await Dispatcher.UIThread.InvokeAsync(test);
            return;
        }

        string artifactRoot = Environment.GetEnvironmentVariable(ArtifactRootVariable)
            ?? System.IO.Path.GetDirectoryName(typeof(AxamlHitTestVisibilityTests).Assembly.Location)!;
        string resultsDirectory = System.IO.Path.Combine(artifactRoot, $"hit-test-ui-{Guid.NewGuid():N}");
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
            start.Environment[ArtifactRootVariable] = artifactRoot;
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(AxamlHitTestVisibilityTests).Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(AxamlHitTestVisibilityTests).FullName}.{methodName}");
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
