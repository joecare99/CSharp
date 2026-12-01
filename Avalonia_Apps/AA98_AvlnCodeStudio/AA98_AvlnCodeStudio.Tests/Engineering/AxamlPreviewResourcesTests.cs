using AA98_AvlnCodeStudio.Model.Workspaces;
using AA98_AvlnCodeStudio.AxamlDesigner.UI.Controls;
using AA98_AvlnCodeStudio.AxamlDesigner.UI.ViewModels;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Shape = Avalonia.Controls.Shapes.Shape;
using PathShape = Avalonia.Controls.Shapes.Path;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class AxamlPreviewResourcesTests
{
    private const string IsolatedPreviewProcessVariable = "AA98_PREVIEW_UI_ISOLATED";

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        if (Environment.GetEnvironmentVariable(IsolatedPreviewProcessVariable) != "1")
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
    public void CanvasTranslationPreview_UsesOnlyInertLiteralsAndPreservesSource()
    {
        const string markup = """
            <av:Canvas xmlns:av='https://github.com/avaloniaui' Width='100'>
              <av:Canvas.RenderTransform><av:TranslateTransform X='-12.5' Y='3e1'/></av:Canvas.RenderTransform>
              <av:Button av:Canvas.Left='4'/>
            </av:Canvas>
            """;
        AxamlPreviewService service = new();
        AxamlPreviewNode node = service.Parse(markup);
        Assert.IsTrue(node.IsSupported);
        Assert.AreEqual(new AxamlPreviewTranslation(-12.5, 30), node.PreviewTranslation);
        Assert.AreEqual(1, node.Children.Count);
        Assert.IsFalse(node.CanAppendChildren);
        Assert.IsFalse(service.CanEditProperty(node, "RenderTransform"));
        Assert.ThrowsExactly<InvalidOperationException>(() => service.UpdateAttribute(markup, node.Children.Single(), "Canvas.Left", "5"));

        AxamlPreviewControl preview = new() { PreviewNode = node };
        Border wrapper = preview.GetLogicalDescendants().OfType<Border>().Single(border => ReferenceEquals(border.Tag, node));
        TranslateTransform transform = (TranslateTransform)wrapper.RenderTransform!;
        Assert.AreEqual(-12.5, transform.X);
        Assert.AreEqual(30d, transform.Y);
        Assert.IsFalse(preview.GetLogicalDescendants().OfType<Canvas>().Single().IsEnabled);
        string updated = service.UpdateAttribute(markup, node, "Width", "120");
        StringAssert.Contains(updated, "<av:Canvas.RenderTransform><av:TranslateTransform X='-12.5' Y='3e1'/></av:Canvas.RenderTransform>");
    }

    [TestMethod]
    public void CanvasTranslationPreview_RejectsDynamicMalformedAndCompoundForms()
    {
        string[] transforms =
        [
            "<TranslateTransform X='{Binding Left}' Y='{Binding Top}'/>",
            "<TranslateTransform X='{StaticResource X}' Y='1'/>",
            "<TranslateTransform X='NaN' Y='1'/>",
            "<TranslateTransform X='1e9999' Y='1'/>",
            "<TranslateTransform X='1'/>",
            "<TranslateTransform X='1' Y='2' Z='3'/>",
            "<TranslateTransform X='1' Y='2'><TranslateTransform.X>3</TranslateTransform.X></TranslateTransform>",
            "<TranslateTransform X='1' Y='2'/><TranslateTransform X='3' Y='4'/>",
            "<TransformGroup><TranslateTransform X='1' Y='2'/></TransformGroup>",
            "<RotateTransform Angle='45'/>",
            "<TranslateTransform X='1' Y='2'/><!-- protected -->",
            "<f:TranslateTransform xmlns:f='urn:foreign' X='1' Y='2'/>",
        ];
        AxamlPreviewService service = new();
        foreach (string transform in transforms)
        {
            string markup = $"<Canvas><Canvas.RenderTransform>{transform}</Canvas.RenderTransform><Button /></Canvas>";
            AxamlPreviewNode node = service.Parse(markup);
            Assert.IsFalse(node.IsSupported, markup);
            Assert.IsNull(node.PreviewTranslation, markup);
            StringAssert.Contains(node.Diagnostic!, "unpreviewed");
            Assert.IsFalse(service.CanEditProperty(node, "Width"), markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Assert.IsFalse(preview.GetLogicalDescendants().OfType<Canvas>().Any(), markup);
            Assert.IsTrue(preview.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text!.Contains("unpreviewed")), markup);
            AxamlDesignerSession session = new();
            session.Load(markup);
            Assert.AreEqual(markup, session.Markup);
        }

        foreach (string source in new[]
        {
            "<Canvas RenderTransform='translate(1,2)'><Canvas.RenderTransform><TranslateTransform X='1' Y='2'/></Canvas.RenderTransform></Canvas>",
            "<Canvas><Canvas.RenderTransform><TranslateTransform X='1' Y='2'/></Canvas.RenderTransform><Canvas.RenderTransform><TranslateTransform X='3' Y='4'/></Canvas.RenderTransform></Canvas>",
            "<Canvas xmlns:f='urn:foreign'><f:Canvas.RenderTransform><TranslateTransform X='1' Y='2'/></f:Canvas.RenderTransform></Canvas>",
        })
        {
            AxamlPreviewNode node = service.Parse(source);
            Assert.IsFalse(node.IsSupported, source);
            Assert.IsNull(node.PreviewTranslation, source);
        }

        AxamlPreviewNode other = service.Parse("<Button><Button.RenderTransform><RotateTransform Angle='45'/></Button.RenderTransform></Button>");
        Assert.IsFalse(other.IsSupported);
        Assert.IsNull(other.PreviewTranslation);
        StringAssert.Contains(other.Diagnostic!, "unpreviewed");
        Assert.IsTrue(other.PropertyElementNames.Contains("Button.RenderTransform"));

        string[] unsupportedSources =
        [
            "<Border><Border.RenderTransform><TranslateTransform X='{Binding PixelLeft}' Y='{Binding PixelTop}'/></Border.RenderTransform><Button /></Border>",
            "<Border RenderTransform='rotate(45deg)' />",
            "<Button><f:Button.RenderTransform xmlns:f='urn:foreign'><TranslateTransform X='5' Y='6'/></f:Button.RenderTransform></Button>",
        ];
        foreach (string source in unsupportedSources)
        {
            AxamlPreviewNode unsupported = service.Parse(source);
            Assert.IsFalse(unsupported.IsSupported, source);
            Assert.IsNull(unsupported.PreviewTranslation, source);
            StringAssert.Contains(unsupported.Diagnostic!, "unpreviewed");
            Assert.IsFalse(service.CanEditProperty(unsupported, "Width"), source);
            AxamlDesignerSession session = new();
            session.Load(source);
            Assert.AreEqual(source, session.Markup, source);
        }
    }

    [TestMethod]
    public void RepeatButtonPreview_TimingUsesOnlySafeLiterals()
    {
        RepeatButton defaults = new();
        foreach (string property in new[] { "Delay", "Interval" })
        {
            foreach (string source in new[]
            {
                $"<RepeatButton {property}='0' />",
                $"<RepeatButton {property}='{{Binding Time}}' />",
                $"<RepeatButton {property}='{{StaticResource Time}}' />",
                $"<RepeatButton xmlns:e='urn:other' {property}='250' e:{property}='400' />",
                $"<RepeatButton {property}='250'><RepeatButton.{property}>400</RepeatButton.{property}></RepeatButton>",
            })
            {
                AxamlPreviewControl preview = new() { PreviewNode = new AxamlPreviewService().Parse(source) };
                RepeatButton button = preview.GetLogicalDescendants().OfType<RepeatButton>().Single();
                Assert.AreEqual(property == "Delay" ? defaults.Delay : defaults.Interval, property == "Delay" ? button.Delay : button.Interval, source);
                Assert.IsFalse(button.IsEnabled);
                Assert.IsNull(button.Command);
            }
        }

        AxamlPreviewControl valid = new() { PreviewNode = new AxamlPreviewService().Parse("<RepeatButton Delay='250' Interval='50' />") };
        RepeatButton actual = valid.GetLogicalDescendants().OfType<RepeatButton>().Single();
        Assert.AreEqual(250, actual.Delay);
        Assert.AreEqual(50, actual.Interval);
        Assert.IsFalse(actual.IsEnabled);
        Assert.IsNull(actual.Command);
    }

    [TestMethod]
    public Task PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSources()
        => RunPreviewOnUiThreadAsync(
            PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSourcesCore,
            nameof(PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSources));

    private static void PathPreview_ParsesBoundedStaticGeometryAndRejectsDynamicOrAmbiguousSourcesCore()
    {
        AxamlPreviewService service = new();
        AxamlControlCapability capability = AxamlControlCatalog.All.Single(
            static item => item.TypeName == "Path");
        foreach (string data in new[]
        {
            "M 10,10 L 90,10 90,90 10,90 Z",
            "M 0,0 C 10,0 10,20 20,20",
            "M 0,0 A 10,10 0 0 1 20,20",
            "F1 M0,0 H100 V100 Z",
        })
        {
            AxamlPreviewNode node = service.Parse($"<Path xmlns='https://github.com/avaloniaui' Data='{data}' Fill='CornflowerBlue' Stroke='DarkBlue' />");
            AxamlPreviewControl preview = new() { PreviewNode = node };
            PathShape path = preview.GetLogicalDescendants().OfType<PathShape>().Single();

            Assert.IsTrue(node.IsSupported, data);
            Assert.IsNotNull(path.Data, data);
            Assert.AreEqual(Color.Parse("CornflowerBlue"), ((ISolidColorBrush)path.Fill!).Color, data);
            Assert.AreEqual(Color.Parse("DarkBlue"), ((ISolidColorBrush)path.Stroke!).Color, data);
            Assert.IsFalse(capability.EditableProperties.Contains("Data"));
        }

        string oversized = new('1', 4097);
        foreach (string markup in new[]
        {
            "<Path xmlns='https://github.com/avaloniaui' />",
            "<Path xmlns='https://github.com/avaloniaui' Data='invalid' />",
            "<Path xmlns='https://github.com/avaloniaui' Data='{Binding Geometry}' />",
            "<Path xmlns='https://github.com/avaloniaui' Data='{StaticResource Geometry}' />",
            $"<Path xmlns='https://github.com/avaloniaui' Data='{oversized}' />",
            "<Path xmlns='https://github.com/avaloniaui' Data='M 1e9999,0 L 10,10' />",
            "<Path xmlns='https://github.com/avaloniaui' Data='M 100001,0 L 10,10' />",
            "<Path xmlns='https://github.com/avaloniaui' Data='M 0,0 L 10,10' Path.Data='M 1,1 L 2,2' />",
            "<Path xmlns='https://github.com/avaloniaui' xmlns:a='https://github.com/avaloniaui' a:Data='M 0,0 L 10,10' />",
            "<Path xmlns='https://github.com/avaloniaui'><Path.Data><PathGeometry /></Path.Data></Path>",
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };

            Assert.IsTrue(node.IsSupported, markup);
            if (markup.Contains("{Binding", StringComparison.Ordinal)
                || markup.Contains("{StaticResource", StringComparison.Ordinal)
                || markup.Contains("Path.Data", StringComparison.Ordinal)
                || markup.Contains("a:Data", StringComparison.Ordinal))
            {
                Assert.IsTrue(node.HasUnsafePathDataSource || !node.Properties.ContainsKey("Data"), markup);
            }

            Assert.IsFalse(preview.GetLogicalDescendants().OfType<PathShape>().Any(), markup);
            Assert.IsTrue(preview.GetLogicalDescendants().OfType<TextBlock>()
                .Any(static text => text.Text == "Path preview requires a bounded static Data attribute."), markup);
            Assert.IsFalse(service.CanEditProperty(node, "Data"), markup);
            if (markup.Contains("<Path.Data>", StringComparison.Ordinal))
            {
                Assert.AreEqual(0, node.Children.Count, markup);
                Assert.IsTrue(node.PropertyElementNames.Contains("Path.Data"), markup);
            }
        }
    }

    [TestMethod]
    public Task ShapePreview_AppliesOnlyValidatedStaticStrokeDashArrays()
        => RunPreviewOnUiThreadAsync(
            ShapePreview_AppliesOnlyValidatedStaticStrokeDashArraysCore,
            nameof(ShapePreview_AppliesOnlyValidatedStaticStrokeDashArrays));

    private static void ShapePreview_AppliesOnlyValidatedStaticStrokeDashArraysCore()
    {
        AxamlPreviewService service = new();
        foreach (string shapeType in new[] { "Ellipse", "Line", "Polygon", "Polyline" })
        {
            AxamlPreviewControl preview = new()
            {
                PreviewNode = service.Parse(
                    $"<{shapeType} xmlns='https://github.com/avaloniaui' StrokeDashArray='2, 1.5, 3e1' />"),
            };
            Shape shape = preview.GetLogicalDescendants().OfType<Shape>().Single();
            CollectionAssert.AreEqual(new[] { 2d, 1.5d, 30d }, GetStrokeDashArray(shape), shapeType);
        }

        AxamlPreviewControl pathPreview = new()
        {
            PreviewNode = service.Parse(
                "<Path xmlns='https://github.com/avaloniaui' Data='M 0,0 L 10,10' StrokeDashArray='2,2' />"),
        };
        PathShape path = pathPreview.GetLogicalDescendants().OfType<PathShape>().Single();
        CollectionAssert.AreEqual(new[] { 2d, 2d }, GetStrokeDashArray(path));

        foreach (string markup in new[]
        {
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashArray='0,2' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashArray='2,,2' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashArray='{Binding Pattern}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashArray='{StaticResource Pattern}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' xmlns:a='https://github.com/avaloniaui' a:StrokeDashArray='2,2' />",
            "<Ellipse xmlns='https://github.com/avaloniaui'><Ellipse.StrokeDashArray>2,2</Ellipse.StrokeDashArray></Ellipse>",
        })
        {
            AxamlPreviewControl preview = new() { PreviewNode = service.Parse(markup) };
            Shape shape = preview.GetLogicalDescendants().OfType<Shape>().Single();
            Assert.AreEqual(0, GetStrokeDashArray(shape).Length, markup);
        }
    }

    [TestMethod]
    public Task ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwise()
        => RunPreviewOnUiThreadAsync(
            ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwiseCore,
            nameof(ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwise));

    private static void ShapePreview_AppliesOnlyValidatedStrokeDashOffsetsAndKeepsDefaultOtherwiseCore()
    {
        AxamlPreviewService service = new();
        double defaultOffset = new Avalonia.Controls.Shapes.Ellipse().StrokeDashOffset;
        Assert.AreEqual(0d, defaultOffset);

        foreach (string shapeType in new[] { "Ellipse", "Line", "Polygon", "Polyline", "Path" })
        {
            string data = shapeType == "Path" ? " Data='M 0,0 L 10,10'" : string.Empty;
            AxamlPreviewControl preview = new()
            {
                PreviewNode = service.Parse(
                    $"<{shapeType} xmlns='https://github.com/avaloniaui'{data} StrokeDashOffset='-12.5' />"),
            };
            Shape shape = preview.GetLogicalDescendants().OfType<Shape>().Single();
            Assert.AreEqual(-12.5, shape.StrokeDashOffset, shapeType);
        }

        foreach (string markup in new[]
        {
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashOffset='10001' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashOffset='NaN' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashOffset='{Binding Offset}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' StrokeDashOffset='{StaticResource Offset}' />",
            "<Ellipse xmlns='https://github.com/avaloniaui' xmlns:a='https://github.com/avaloniaui' a:StrokeDashOffset='12' />",
            "<Ellipse xmlns='https://github.com/avaloniaui'><Ellipse.StrokeDashOffset>12</Ellipse.StrokeDashOffset></Ellipse>",
        })
        {
            AxamlPreviewControl preview = new() { PreviewNode = service.Parse(markup) };
            Shape shape = preview.GetLogicalDescendants().OfType<Shape>().Single();
            Assert.AreEqual(defaultOffset, shape.StrokeDashOffset, markup);
        }
    }

    private static double[] GetStrokeDashArray(Shape shape)
    {
        return shape.StrokeDashArray?.ToArray() ?? [];
    }

    [TestMethod]
    public async Task SeparatorPreview_AppliesOnlySafeAppearanceLiterals()
    {
        await RunPreviewOnUiThreadAsync(SeparatorPreview_AppliesOnlySafeAppearanceLiteralsCore, nameof(SeparatorPreview_AppliesOnlySafeAppearanceLiterals));
    }

    private static void SeparatorPreview_AppliesOnlySafeAppearanceLiteralsCore()
    {
        Separator defaults = new();
        foreach ((string markup, bool valid) in new[]
        {
            ("<Separator Background='#FF123456' BorderBrush='Red' BorderThickness='1,2,3,4' CornerRadius='4,3,2,1' />", true),
            ("<Separator Background='Gradient' BorderBrush='{Binding Brush}' BorderThickness='-1' CornerRadius='{StaticResource Radius}' />", false),
            ("<Separator xmlns:a='https://github.com/avaloniaui' a:Background='Blue' />", false),
            ("<Separator xmlns:a='https://github.com/avaloniaui' a:Background='Blue' />", false),
            ("<Separator BorderThickness='2'><Separator.BorderThickness>4</Separator.BorderThickness></Separator>", false),
        })
        {
            AxamlPreviewControl preview = new() { PreviewNode = new AxamlPreviewService().Parse(markup) };
            Separator separator = preview.GetLogicalDescendants().OfType<Separator>().Single();
            if (valid)
            {
                Assert.IsTrue(
                    separator.Background is ISolidColorBrush background
                    && background.Color == Color.Parse("#FF123456"),
                    markup);
                Assert.IsTrue(separator.BorderBrush is ISolidColorBrush borderBrush && borderBrush.Color == Colors.Red, markup);
                Assert.AreEqual(new Thickness(1, 2, 3, 4), separator.BorderThickness, markup);
                Assert.AreEqual(new CornerRadius(4, 3, 2, 1), separator.CornerRadius, markup);
            }
            else
            {
                Assert.AreEqual(defaults.Background, separator.Background, markup);
                Assert.AreEqual(defaults.BorderBrush, separator.BorderBrush, markup);
                Assert.AreEqual(defaults.BorderThickness, separator.BorderThickness, markup);
                Assert.AreEqual(defaults.CornerRadius, separator.CornerRadius, markup);
            }
        }

        AxamlPreviewControl menuPreview = new()
        {
            PreviewNode = new AxamlPreviewService().Parse(
                "<Menu><MenuItem Header='File'><Separator Background='#FF123456' BorderBrush='Blue' BorderThickness='1,2,3,4' CornerRadius='4,2,4,2' /><Separator Background='{Binding Brush}' BorderBrush='{StaticResource Border}' BorderThickness='-1' CornerRadius='-1' /></MenuItem></Menu>"),
        };
        Separator[] menuSeparators = menuPreview.GetLogicalDescendants().OfType<Separator>().ToArray();
        Assert.AreEqual(2, menuSeparators.Length);
        Assert.IsTrue(
            menuSeparators[0].Background is ISolidColorBrush menuBackground
            && menuBackground.Color == Color.Parse("#FF123456"));
        Assert.IsTrue(menuSeparators[0].BorderBrush is ISolidColorBrush menuBorderBrush
            && menuBorderBrush.Color == Colors.Blue);
        Assert.AreEqual(new Thickness(1, 2, 3, 4), menuSeparators[0].BorderThickness);
        Assert.AreEqual(new CornerRadius(4, 2, 4, 2), menuSeparators[0].CornerRadius);
        Assert.AreEqual(defaults.Background, menuSeparators[1].Background);
        Assert.AreEqual(defaults.BorderBrush, menuSeparators[1].BorderBrush);
        Assert.AreEqual(defaults.BorderThickness, menuSeparators[1].BorderThickness);
        Assert.AreEqual(defaults.CornerRadius, menuSeparators[1].CornerRadius);
    }

    [TestMethod]
    public void TextBlockLetterSpacing_PreviewsOnlySafeFiniteLiterals()
    {
        AxamlPreviewService service = new();
        double nativeDefault = new TextBlock().LetterSpacing;
        foreach ((string markup, double expected, bool readOnly, bool invalid) in new[]
        {
            ("<TextBlock />", nativeDefault, false, false),
            ("<TextBlock LetterSpacing='0' />", 0d, false, false),
            ("<TextBlock LetterSpacing='2.5' />", 2.5, false, false),
            ("<TextBlock LetterSpacing='-1.25' />", -1.25, false, false),
            ("<TextBlock LetterSpacing='1e2' />", 100d, false, false),
            ("<TextBlock LetterSpacing='NaN' />", nativeDefault, false, true),
            ("<TextBlock LetterSpacing='Infinity' />", nativeDefault, false, true),
            ("<TextBlock LetterSpacing='1e9999' />", nativeDefault, false, true),
            ("<TextBlock LetterSpacing='1,5' />", nativeDefault, false, true),
            ("<TextBlock LetterSpacing='{Binding Spacing}' />", nativeDefault, true, false),
            ("<TextBlock LetterSpacing='{StaticResource Spacing}' />", nativeDefault, true, false),
            ("<TextBlock LetterSpacing='{DynamicResource Spacing}' />", nativeDefault, true, false),
            ("<TextBlock xmlns:a='https://github.com/avaloniaui' a:LetterSpacing='3' />", nativeDefault, true, false),
            ("<TextBlock xmlns:e='urn:foreign' LetterSpacing='3' e:LetterSpacing='2' />", nativeDefault, true, false),
            ("<TextBlock LetterSpacing='3' TextBlock.LetterSpacing='2' />", nativeDefault, true, false),
            ("<TextBlock><TextBlock.LetterSpacing>2</TextBlock.LetterSpacing></TextBlock>", nativeDefault, true, false),
            ("<TextBlock LetterSpacing='3'><TextBlock.LetterSpacing>2</TextBlock.LetterSpacing></TextBlock>", nativeDefault, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "LetterSpacing");
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(expected, ((TextBlock)wrapper.Children[0]).LetterSpacing, markup);
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBlock />")
            {
                Assert.AreEqual(nativeDefault.ToString(CultureInfo.InvariantCulture), descriptor.Value);
                Assert.AreEqual(AxamlPropertyEditorKind.Number, descriptor.EditorKind);
            }
        }

        const string resolvedResource = """
            <TextBlock xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' LetterSpacing='{StaticResource Spacing}'>
              <TextBlock.Resources><x:String x:Key='Spacing'>3.5</x:String></TextBlock.Resources>
            </TextBlock>
            """;
        AxamlPreviewNode resourceNode = service.Parse(resolvedResource);
        AxamlPreviewControl resourcePreview = new() { PreviewNode = resourceNode };
        Grid resourceWrapper = (Grid)resourcePreview.GetLogicalDescendants().OfType<Border>()
            .Single(border => ReferenceEquals(border.Tag, resourceNode)).Child!;
        Assert.IsTrue(AxamlPropertyValueValidator.Describe(resourceNode, "LetterSpacing").IsReadOnly);
        Assert.AreEqual(nativeDefault, ((TextBlock)resourceWrapper.Children[0]).LetterSpacing);
    }

    [TestMethod]
    public void TextBlockFontStretch_PreviewsOnlySafeNamedLiterals()
    {
        AxamlPreviewService service = new();
        FontStretch nativeDefault = new TextBlock().FontStretch;
        foreach ((string markup, FontStretch expected, bool readOnly, bool invalid) in new[]
        {
            ("<TextBlock />", nativeDefault, false, false),
            ("<TextBlock FontStretch='UltraCondensed' />", FontStretch.UltraCondensed, false, false),
            ("<TextBlock FontStretch='ExtraCondensed' />", FontStretch.ExtraCondensed, false, false),
            ("<TextBlock FontStretch='Condensed' />", FontStretch.Condensed, false, false),
            ("<TextBlock FontStretch='SemiCondensed' />", FontStretch.SemiCondensed, false, false),
            ("<TextBlock FontStretch='Normal' />", FontStretch.Normal, false, false),
            ("<TextBlock FontStretch='SemiExpanded' />", FontStretch.SemiExpanded, false, false),
            ("<TextBlock FontStretch='Expanded' />", FontStretch.Expanded, false, false),
            ("<TextBlock FontStretch='ExtraExpanded' />", FontStretch.ExtraExpanded, false, false),
            ("<TextBlock FontStretch='UltraExpanded' />", FontStretch.UltraExpanded, false, false),
            ("<TextBlock FontStretch='semiCondensed' />", FontStretch.SemiCondensed, false, false),
            ("<TextBlock FontStretch='Unsupported' />", nativeDefault, false, true),
            ("<TextBlock FontStretch='{Binding Stretch}' />", nativeDefault, true, false),
            ("<TextBlock FontStretch='{StaticResource Stretch}' />", nativeDefault, true, false),
            ("<TextBlock FontStretch='{DynamicResource Stretch}' />", nativeDefault, true, false),
            ("<TextBlock xmlns:a='https://github.com/avaloniaui' a:FontStretch='Expanded' />", nativeDefault, true, false),
            ("<TextBlock xmlns:e='urn:foreign' FontStretch='Expanded' e:FontStretch='Condensed' />", nativeDefault, true, false),
            ("<TextBlock FontStretch='Expanded' TextBlock.FontStretch='Condensed' />", nativeDefault, true, false),
            ("<TextBlock><TextBlock.FontStretch>Expanded</TextBlock.FontStretch></TextBlock>", nativeDefault, true, false),
            ("<TextBlock FontStretch='Expanded'><TextBlock.FontStretch>Condensed</TextBlock.FontStretch></TextBlock>", nativeDefault, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "FontStretch");
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            TextBlock textBlock = (TextBlock)wrapper.Children[0];

            Assert.AreEqual(expected, textBlock.FontStretch, markup);
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBlock />")
            {
                Assert.AreEqual(nativeDefault.ToString(), descriptor.Value);
                Assert.AreEqual(AxamlPropertyEditorKind.Enum, descriptor.EditorKind);
            }
        }
    }

    [TestMethod]
    public async Task TextBoxFontStretch_PreviewsOnlySafeNamedLiterals()
    {
        await RunPreviewOnUiThreadAsync(TextBoxFontStretch_PreviewsOnlySafeNamedLiteralsCore, nameof(TextBoxFontStretch_PreviewsOnlySafeNamedLiterals));
    }

    private static void TextBoxFontStretch_PreviewsOnlySafeNamedLiteralsCore()
    {
        AxamlPreviewService service = new();
        FontStretch nativeDefault = new TextBox().FontStretch;
        foreach ((string markup, FontStretch expected, bool readOnly, bool invalid) in new[]
        {
            ("<TextBox />", nativeDefault, false, false),
            ("<TextBox FontStretch='Condensed' />", FontStretch.Condensed, false, false),
            ("<TextBox FontStretch='Expanded' />", FontStretch.Expanded, false, false),
            ("<TextBox FontStretch='semiCondensed' />", FontStretch.SemiCondensed, false, false),
            ("<TextBox FontStretch='Unsupported' />", nativeDefault, false, true),
            ("<TextBox FontStretch='{Binding Stretch}' />", nativeDefault, true, false),
            ("<TextBox FontStretch='{StaticResource Stretch}' />", nativeDefault, true, false),
            ("<TextBox FontStretch='{DynamicResource Stretch}' />", nativeDefault, true, false),
            ("<TextBox xmlns:a='https://github.com/avaloniaui' a:FontStretch='Expanded' />", nativeDefault, true, false),
            ("<TextBox xmlns:e='urn:foreign' FontStretch='Expanded' e:FontStretch='Condensed' />", nativeDefault, true, false),
            ("<TextBox FontStretch='Expanded' TextBox.FontStretch='Condensed' />", nativeDefault, true, false),
            ("<TextBox><TextBox.FontStretch>Expanded</TextBox.FontStretch></TextBox>", nativeDefault, true, false),
            ("<TextBox FontStretch='Expanded'><TextBox.FontStretch>Condensed</TextBox.FontStretch></TextBox>", nativeDefault, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "FontStretch");
            AxamlPreviewControl preview = new() { PreviewNode = node };
            TextBox textBox = preview.GetLogicalDescendants().OfType<TextBox>().Single();

            Assert.AreEqual(expected, textBox.FontStretch, markup);
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBox />")
            {
                Assert.AreEqual(nativeDefault.ToString(), descriptor.Value);
                Assert.AreEqual(AxamlPropertyEditorKind.Enum, descriptor.EditorKind);
            }
        }
    }

    [TestMethod]
    public async Task StyledControlsExposeAndPreviewFontStretch()
    {
        await RunPreviewOnUiThreadAsync(StyledControlsExposeAndPreviewFontStretchCore, nameof(StyledControlsExposeAndPreviewFontStretch));
    }

    private static void StyledControlsExposeAndPreviewFontStretchCore()
    {
        AxamlPreviewService service = new();
        AxamlControlCapability[] styledControls = AxamlControlCatalog.All
            .Where(static capability =>
                capability.EditableProperties.Contains("FontFamily", StringComparer.Ordinal)
                && capability.EditableProperties.Contains("FontSize", StringComparer.Ordinal)
                && capability.EditableProperties.Contains("FontStyle", StringComparer.Ordinal)
                && capability.EditableProperties.Contains("FontWeight", StringComparer.Ordinal))
            .ToArray();

        Assert.IsTrue(styledControls.Length > 0);
        foreach (AxamlControlCapability capability in styledControls)
        {
            CollectionAssert.Contains(capability.EditableProperties.ToArray(), "FontStretch");
            AxamlPreviewNode node = CreateControl(capability.TypeName, "Expanded");
            AxamlPreviewNode targetNode = GetTargetNode(node, capability.TypeName);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(targetNode, "FontStretch");
            Assert.AreEqual("Expanded", descriptor.Value, capability.TypeName);
            Assert.AreEqual(AxamlPropertyEditorKind.Enum, descriptor.EditorKind, capability.TypeName);
            Assert.IsFalse(descriptor.IsReadOnly, capability.TypeName);
            Assert.AreEqual(FontStretch.Expanded, ReadRenderedFontStretch(node, capability.TypeName), capability.TypeName);

            AxamlPreviewNode boundNode = CreateControl(capability.TypeName, "{Binding Stretch}");
            AxamlPreviewNode boundTargetNode = GetTargetNode(boundNode, capability.TypeName);
            AxamlPropertyDescriptor boundDescriptor = AxamlPropertyValueValidator.Describe(boundTargetNode, "FontStretch");
            Assert.IsTrue(boundDescriptor.IsReadOnly, capability.TypeName);
            Assert.AreEqual(FontStretch.Normal, ReadRenderedFontStretch(boundNode, capability.TypeName), capability.TypeName);
        }

        AxamlPreviewNode CreateControl(string typeName, string fontStretch)
        {
            string control = $"<{typeName} FontStretch='{fontStretch}' />";
            return typeName switch
            {
                "TabItem" => service.Parse(
                    $"<TabControl xmlns='https://github.com/avaloniaui'>{control}</TabControl>"),
                "TreeViewItem" => service.Parse(
                    $"<TreeView xmlns='https://github.com/avaloniaui'>{control}</TreeView>"),
                _ => service.Parse(
                    $"<{typeName} xmlns='https://github.com/avaloniaui' FontStretch='{fontStretch}' />"),
            };
        }

        static AxamlPreviewNode GetTargetNode(AxamlPreviewNode previewRoot, string typeName)
        {
            return typeName is "TabItem" or "TreeViewItem"
                ? previewRoot.Children.Single()
                : previewRoot;
        }

        FontStretch ReadRenderedFontStretch(AxamlPreviewNode previewRoot, string typeName)
        {
            AxamlPreviewControl preview = new() { PreviewNode = previewRoot };
            if (typeName == "TabItem")
            {
                return preview.GetLogicalDescendants().OfType<TabItem>().Single().FontStretch;
            }

            if (typeName == "TreeViewItem")
            {
                return preview.GetLogicalDescendants().OfType<TreeViewItem>().Single().FontStretch;
            }

            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, previewRoot)).Child!;
            Control control = wrapper.Children[0];
            return control switch
            {
                TextBlock textBlock => textBlock.FontStretch,
                TemplatedControl templatedControl => templatedControl.FontStretch,
                _ => throw new InvalidOperationException($"Unexpected preview control: {control.GetType().Name}"),
            };
        }
    }

    private static async Task RunPreviewOnUiThreadAsync(Action test, string methodName)
    {
        if (Environment.GetEnvironmentVariable(IsolatedPreviewProcessVariable) == "1")
        {
            await Dispatcher.UIThread.InvokeAsync(test);
            return;
        }

        string resultsDirectory = Path.Combine(Path.GetTempPath(), $"fontstretch-ui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(resultsDirectory);
        try
        {
            ProcessStartInfo start = new("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment[IsolatedPreviewProcessVariable] = "1";
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(AxamlPreviewResourcesTests).Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(AxamlPreviewResourcesTests).FullName}.{methodName}");
            start.ArgumentList.Add("--logger:console;verbosity=normal");
            start.ArgumentList.Add($"--ResultsDirectory:{resultsDirectory}");
            using Process process = Process.Start(start)!;
            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                }
                await process.WaitForExitAsync();
                Assert.Fail($"Timed out running {methodName} in the isolated test host.");
            }

            string output = await outputTask + Environment.NewLine + await errorTask;
            Assert.AreEqual(0, process.ExitCode, output);
        }
        finally
        {
            Directory.Delete(resultsDirectory, recursive: true);
        }
    }

    [TestMethod]
    public void TextBlockLineSpacing_UsesNativeDefaultAndSafeLiterals()
    {
        AxamlPreviewService service = new();
        double nativeDefault = new TextBlock().LineSpacing;
        Assert.AreEqual(0d, nativeDefault);
        foreach ((string markup, double expected, bool readOnly, bool invalid) in new[]
        {
            ("<TextBlock />", nativeDefault, false, false),
            ("<TextBlock LineSpacing='2.5' />", 2.5, false, false),
            ("<TextBlock LineSpacing='-1' />", nativeDefault, false, true),
            ("<TextBlock LineSpacing='NaN' />", nativeDefault, false, true),
            ("<TextBlock LineSpacing='Infinity' />", nativeDefault, false, true),
            ("<TextBlock LineSpacing='{Binding Spacing}' />", nativeDefault, true, false),
            ("<TextBlock LineSpacing='{StaticResource Spacing}' />", nativeDefault, true, false),
            ("<TextBlock LineSpacing='{DynamicResource Spacing}' />", nativeDefault, true, false),
            ("<TextBlock xmlns:a='https://github.com/avaloniaui' a:LineSpacing='3' />", nativeDefault, true, false),
            ("<TextBlock xmlns:e='urn:foreign' LineSpacing='3' e:LineSpacing='2' />", nativeDefault, true, false),
            ("<TextBlock LineSpacing='3' TextBlock.LineSpacing='2' />", nativeDefault, true, false),
            ("<TextBlock LineSpacing='3'><TextBlock.LineSpacing>2</TextBlock.LineSpacing></TextBlock>", nativeDefault, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "LineSpacing");
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(expected, ((TextBlock)wrapper.Children[0]).LineSpacing, markup);
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBlock />")
            {
                Assert.AreEqual(nativeDefault.ToString(CultureInfo.InvariantCulture), descriptor.Value);
                Assert.AreEqual(AxamlPropertyEditorKind.Number, descriptor.EditorKind);
            }
        }
    }

    [TestMethod]
    public void TextBlockMaxLines_UsesNativeDefaultAndProtectsSources()
    {
        AxamlPreviewService service = new();
        int nativeDefault = new TextBlock().MaxLines;
        foreach ((string markup, int expected, bool readOnly, bool ambiguous, bool invalid) in new[]
        {
            ("<TextBlock />", nativeDefault, false, false, false),
            ("<TextBlock MaxLines='0' />", 0, false, false, false),
            ("<TextBlock MaxLines='003' />", 3, false, false, false),
            ("<TextBlock MaxLines='2147483647' />", int.MaxValue, false, false, false),
            ("<TextBlock MaxLines='-1' />", nativeDefault, false, false, true),
            ("<TextBlock MaxLines='1.5' />", nativeDefault, false, false, true),
            ("<TextBlock MaxLines='2147483648' />", nativeDefault, false, false, true),
            ("<TextBlock MaxLines='many' />", nativeDefault, false, false, true),
            ("<TextBlock MaxLines='{Binding Count}' />", nativeDefault, true, false, false),
            ("<TextBlock MaxLines='{DynamicResource Count}' />", nativeDefault, true, false, false),
            ("<TextBlock MaxLines='{Binding Broken' />", nativeDefault, true, false, false),
            ("<TextBlock xmlns:a='https://github.com/avaloniaui' a:MaxLines='3' />", nativeDefault, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' e:MaxLines='3' />", nativeDefault, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' MaxLines='3' e:MaxLines='2' />", nativeDefault, true, true, false),
            ("<TextBlock MaxLines='3' TextBlock.MaxLines='2' />", nativeDefault, true, true, false),
            ("<TextBlock><TextBlock.MaxLines>3</TextBlock.MaxLines></TextBlock>", nativeDefault, true, true, false),
            ("<TextBlock MaxLines='3'><TextBlock.MaxLines>2</TextBlock.MaxLines></TextBlock>", nativeDefault, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' MaxLines='3'><e:Other.MaxLines>2</e:Other.MaxLines></TextBlock>", nativeDefault, true, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(expected, ((TextBlock)wrapper.Children[0]).MaxLines, markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "MaxLines");
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBlock />")
            {
                Assert.AreEqual(nativeDefault.ToString(CultureInfo.InvariantCulture), descriptor.Value);
            }
            if (ambiguous)
            {
                Assert.AreEqual(string.Empty, descriptor.Value, markup);
                Assert.IsFalse(node.RenderProperties.ContainsKey("MaxLines"), markup);
            }
            if (readOnly)
            {
                Assert.ThrowsExactly<InvalidOperationException>(
                    () => service.UpdateAttribute(markup, node, "MaxLines", "2"), markup);
            }
        }
    }

    [TestMethod]
    public void TextBlockMaxLines_RecoveryAndStaleSourcesRemainSafe()
    {
        const string broken = "<StackPanel xmlns:e='urn:foreign'><TextBlock Text='recovery target' MaxLines='3' e:MaxLines='2' /><Button Content=broken /></StackPanel>";
        AxamlPreviewService service = new();
        AxamlPreviewNode root = service.ParseForPreview(broken).Root!;
        Assert.IsTrue(root.IsRecoveryRoot);
        AxamlPreviewNode node = root.Children.Single(child => child.TypeName == "TextBlock");
        AxamlPreviewControl preview = new() { PreviewNode = root };
        TextBlock rendered = preview.GetLogicalDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "recovery target");
        Assert.AreEqual(new TextBlock().MaxLines, rendered.MaxLines);
        Assert.IsFalse(service.CanEditProperty(node, "MaxLines"));

        const string original = "<TextBlock MaxLines='1'></TextBlock>";
        AxamlPreviewNode stale = service.Parse(original);
        Assert.ThrowsExactly<InvalidDataException>(() => service.UpdateAttribute(
            "<TextBlock MaxLines='1'><TextBlock.MaxLines>2</TextBlock.MaxLines></TextBlock>",
            stale, "MaxLines", "3"));
    }

    [TestMethod]
    public void TextBlockTrimming_UsesNativeDefaultAndRejectsAmbiguousSources()
    {
        AxamlPreviewService service = new();
        TextTrimming nativeDefault = new TextBlock().TextTrimming;
        Assert.AreSame(TextTrimming.None, nativeDefault);
        foreach ((string markup, TextTrimming expected, bool readOnly, bool ambiguous, bool invalid) in new[]
        {
            ("<TextBlock />", nativeDefault, false, false, false),
            ("<TextBlock TextTrimming='None' />", TextTrimming.None, false, false, false),
            ("<TextBlock TextTrimming='characterellipsis' />", TextTrimming.CharacterEllipsis, false, false, false),
            ("<TextBlock TextTrimming='WordEllipsis' />", TextTrimming.WordEllipsis, false, false, false),
            ("<TextBlock TextTrimming='0' />", nativeDefault, false, false, true),
            ("<TextBlock TextTrimming='1' />", nativeDefault, false, false, true),
            ("<TextBlock TextTrimming='-1' />", nativeDefault, false, false, true),
            ("<TextBlock TextTrimming='99' />", nativeDefault, false, false, true),
            ("<TextBlock TextTrimming='Unknown' />", nativeDefault, false, false, true),
            ("<TextBlock TextTrimming='{Binding Trimming}' />", nativeDefault, true, false, false),
            ("<TextBlock TextTrimming='{DynamicResource Trimming}' />", nativeDefault, true, false, false),
            ("<TextBlock TextTrimming='{Binding Broken' />", nativeDefault, true, false, false),
            ("<TextBlock xmlns:a='https://github.com/avaloniaui' a:TextTrimming='WordEllipsis' />", nativeDefault, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' e:TextTrimming='{Binding Trimming}' />", nativeDefault, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' TextTrimming='WordEllipsis' e:TextTrimming='None' />", nativeDefault, true, true, false),
            ("<TextBlock TextTrimming='WordEllipsis' TextBlock.TextTrimming='None' />", nativeDefault, true, true, false),
            ("<TextBlock><TextBlock.TextTrimming>WordEllipsis</TextBlock.TextTrimming></TextBlock>", nativeDefault, true, true, false),
            ("<TextBlock TextTrimming='WordEllipsis'><TextBlock.TextTrimming>None</TextBlock.TextTrimming></TextBlock>", nativeDefault, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' TextTrimming='WordEllipsis'><e:Other.TextTrimming>None</e:Other.TextTrimming></TextBlock>", nativeDefault, true, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreSame(expected, ((TextBlock)wrapper.Children[0]).TextTrimming, markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "TextTrimming");
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBlock />")
            {
                Assert.AreEqual("None", descriptor.Value);
            }
            if (ambiguous)
            {
                Assert.AreEqual(string.Empty, descriptor.Value, markup);
                Assert.IsFalse(node.RenderProperties.ContainsKey("TextTrimming"), markup);
            }
            if (readOnly)
            {
                Assert.ThrowsExactly<InvalidOperationException>(
                    () => service.UpdateAttribute(markup, node, "TextTrimming", "None"), markup);
            }
        }
    }

    [TestMethod]
    public void TextBlockTrimming_RecoveryAndStalePropertyElementRemainSafe()
    {
        const string broken = "<StackPanel xmlns:e='urn:foreign'><TextBlock Text='recovery target' TextTrimming='WordEllipsis' e:TextTrimming='None' /><Button Content=broken /></StackPanel>";
        AxamlPreviewService service = new();
        AxamlPreviewNode root = service.ParseForPreview(broken).Root!;
        Assert.IsTrue(root.IsRecoveryRoot);
        AxamlPreviewNode node = root.Children.Single(child => child.TypeName == "TextBlock");
        Assert.IsTrue(node.HasUnsafeTextTrimmingSource);
        AxamlPreviewControl preview = new() { PreviewNode = root };
        TextBlock rendered = preview.GetLogicalDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "recovery target");
        Assert.AreSame(new TextBlock().TextTrimming, rendered.TextTrimming);
        Assert.IsFalse(service.CanEditProperty(node, "TextTrimming"));

        const string original = "<TextBlock TextTrimming='None'></TextBlock>";
        AxamlPreviewNode stale = service.Parse(original);
        Assert.ThrowsExactly<InvalidDataException>(() => service.UpdateAttribute(
            "<TextBlock TextTrimming='None'><TextBlock.TextTrimming>WordEllipsis</TextBlock.TextTrimming></TextBlock>",
            stale, "TextTrimming", "CharacterEllipsis"));
        Assert.ThrowsExactly<InvalidDataException>(() => service.UpdateAttribute(
            "<TextBlock TextTrimming='{Binding Trimming}'></TextBlock>",
            stale, "TextTrimming", "CharacterEllipsis"));
    }

    [TestMethod]
    public void TextBlockDecorations_UseSafeLiteralsAndRejectAmbiguousSources()
    {
        AxamlPreviewService service = new();
        foreach ((string markup, TextDecorationCollection? expected, bool readOnly, bool ambiguous, bool invalid) in new[]
        {
            ("<TextBlock />", null, false, false, false),
            ("<TextBlock TextDecorations='None' />", null, false, false, false),
            ("<TextBlock TextDecorations='Underline' />", TextDecorations.Underline, false, false, false),
            ("<TextBlock TextDecorations='Strikethrough' />", TextDecorations.Strikethrough, false, false, false),
            ("<TextBlock TextDecorations='Overline' />", TextDecorations.Overline, false, false, false),
            ("<TextBlock TextDecorations='Baseline' />", TextDecorations.Baseline, false, false, false),
            ("<TextBlock TextDecorations='Unknown' />", null, false, false, true),
            ("<TextBlock TextDecorations='{Binding Decorations}' />", null, true, false, false),
            ("<TextBlock xmlns:a='https://github.com/avaloniaui' a:TextDecorations='Underline' />", null, true, true, false),
            ("<TextBlock xmlns:e='urn:foreign' TextDecorations='Underline' e:TextDecorations='None' />", null, true, true, false),
            ("<TextBlock TextDecorations='Underline'><TextBlock.TextDecorations>None</TextBlock.TextDecorations></TextBlock>", null, true, true, false),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreSame(expected, ((TextBlock)wrapper.Children[0]).TextDecorations, markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "TextDecorations");
            Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
            Assert.AreEqual(invalid, descriptor.ValidationError is not null, markup);
            if (markup == "<TextBlock />")
            {
                Assert.AreEqual("None", descriptor.Value);
            }
            if (ambiguous)
            {
                Assert.AreEqual(string.Empty, descriptor.Value, markup);
                Assert.IsFalse(node.RenderProperties.ContainsKey("TextDecorations"), markup);
                Assert.IsTrue(node.HasUnsafeTextDecorationsSource, markup);
                Assert.ThrowsExactly<InvalidOperationException>(
                    () => service.UpdateAttribute(markup, node, "TextDecorations", "None"), markup);
            }
        }
    }

    [TestMethod]
    public void OrientationSourceFlags_PreserveWrapPanelCompatibilityIncludingRecoveryAndInitializationOrder()
    {
        AxamlPreviewService service = new();
        foreach (string type in new[] { "StackPanel", "Slider", "ProgressBar", "WrapPanel" })
        {
            bool isWrapPanel = type == "WrapPanel";
            string child = $"<{type} Orientation='Vertical' e:Orientation='Horizontal' />";
            AxamlPreviewNode normal = service.Parse($"<{type} xmlns:e='urn:foreign' Orientation='Vertical' e:Orientation='Horizontal' />");
            AxamlPreviewNode root = service.ParseForPreview(
                $"<StackPanel xmlns:e='urn:foreign'>{child}<Button Content=broken /></StackPanel>").Root!;
            Assert.IsTrue(root.IsRecoveryRoot, type);
            AxamlPreviewNode recovery = root.Children.Single(node => node.TypeName == type);
            foreach (AxamlPreviewNode node in new[] { normal, recovery })
            {
                Assert.IsTrue(node.HasUnsafeOrientationSource, type);
                Assert.AreEqual(isWrapPanel, node.HasUnsafeWrapPanelOrientationSource, type);
            }

            AxamlPreviewNode safe = service.Parse($"<{type} Orientation='Vertical' />");
            AxamlPreviewNode safeRoot = service.ParseForPreview(
                $"<StackPanel><{type} Orientation='Vertical' /><Button Content=broken /></StackPanel>").Root!;
            Assert.IsTrue(safeRoot.IsRecoveryRoot, type);
            AxamlPreviewNode safeRecovery = safeRoot.Children.Single(node => node.TypeName == type);
            foreach (AxamlPreviewNode node in new[] { safe, safeRecovery })
            {
                Assert.IsFalse(node.HasUnsafeOrientationSource, type);
                Assert.IsFalse(node.HasUnsafeWrapPanelOrientationSource, type);
            }

            foreach (AxamlPreviewNode node in new[]
            {
                new AxamlPreviewNode { TypeName = type, HasUnsafeOrientationSource = true },
                new AxamlPreviewNode { HasUnsafeOrientationSource = true, TypeName = type },
                new AxamlPreviewNode { TypeName = type, HasUnsafeWrapPanelOrientationSource = true },
                new AxamlPreviewNode { HasUnsafeWrapPanelOrientationSource = true, TypeName = type },
            })
            {
                Assert.IsTrue(node.HasUnsafeOrientationSource, type);
                Assert.AreEqual(isWrapPanel, node.HasUnsafeWrapPanelOrientationSource, type);
            }
        }
    }

    [TestMethod]
    public void PanelAndRangeOrientation_UsesNativeDefaultForInvalidAndAmbiguousSources()
    {
        AxamlPreviewService service = new();
        foreach ((string type, Orientation nativeDefault) in new[]
        {
            ("StackPanel", new StackPanel().Orientation),
            ("Slider", new Slider().Orientation),
            ("ProgressBar", new ProgressBar().Orientation),
        })
        {
            Assert.AreEqual(type == "StackPanel" ? Orientation.Vertical : Orientation.Horizontal, nativeDefault);
            foreach ((string attributes, string content, Orientation expected, bool readOnly) in new[]
            {
                ("", "", nativeDefault, false),
                ("Orientation='Horizontal'", "", Orientation.Horizontal, false),
                ("Orientation='vertical'", "", Orientation.Vertical, false),
                ("Orientation='{Binding Direction}'", "", nativeDefault, true),
                ("xmlns:a='https://github.com/avaloniaui' a:Orientation='Horizontal'", "", nativeDefault, true),
                ("xmlns:e='urn:foreign' Orientation='Horizontal' e:Orientation='Vertical'", "", nativeDefault, true),
                ("Orientation='Horizontal' Other.Orientation='Vertical'", "", nativeDefault, true),
                ("Orientation='Horizontal'", "<Other.Orientation>Vertical</Other.Orientation>", nativeDefault, true),
                ("", $"<{type}.Orientation>Horizontal</{type}.Orientation>", nativeDefault, true),
                ("Orientation='Vertical'", $"<{type}.Orientation>Horizontal</{type}.Orientation>", nativeDefault, true),
                ("Orientation='1'", "", nativeDefault, false),
                ("Orientation='0'", "", nativeDefault, false),
                ("Orientation='99'", "", nativeDefault, false),
                ("Orientation='Diagonal'", "", nativeDefault, false),
            })
            {
                string markup = $"<{type} {attributes}>{content}</{type}>";
                AxamlPreviewNode node = service.Parse(markup);
                AxamlPreviewControl preview = new() { PreviewNode = node };
                Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                    .Single(border => ReferenceEquals(border.Tag, node)).Child!;
                Orientation actual = wrapper.Children[0] switch
                {
                    StackPanel stack => stack.Orientation,
                    Slider slider => slider.Orientation,
                    ProgressBar progress => progress.Orientation,
                    _ => throw new InvalidOperationException(type),
                };
                Assert.AreEqual(expected, actual, markup);
                AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "Orientation");
                Assert.AreEqual(readOnly, descriptor.IsReadOnly, markup);
                if (attributes.Length == 0 && content.Length == 0)
                {
                    Assert.AreEqual(nativeDefault.ToString(), descriptor.Value, markup);
                }
                if (node.HasUnsafeOrientationSource)
                {
                    Assert.AreEqual(string.Empty, descriptor.Value, markup);
                    Assert.IsFalse(node.RenderProperties.ContainsKey("Orientation"), markup);
                    Assert.ThrowsExactly<InvalidOperationException>(
                        () => service.UpdateAttribute(markup, node, "Orientation", "Vertical"), markup);
                }
                if (attributes.Contains("'1'", StringComparison.Ordinal) || attributes.Contains("'0'", StringComparison.Ordinal)
                    || attributes.Contains("'99'", StringComparison.Ordinal)
                    || attributes.Contains("'Diagonal'", StringComparison.Ordinal))
                {
                    Assert.IsNotNull(descriptor.ValidationError, markup);
                }
            }
        }
    }

    [TestMethod]
    public void PanelAndRangeOrientation_RecoveryPreservesAmbiguityProtection()
    {
        foreach (string type in new[] { "StackPanel", "Slider", "ProgressBar" })
        {
            string markup = $"<StackPanel xmlns:e='urn:foreign'><{type} Orientation='Horizontal' e:Orientation='Vertical' />"
                + "<Button Content=broken /></StackPanel>";
            AxamlPreviewNode root = new AxamlPreviewService().ParseForPreview(markup).Root!;
            Assert.IsTrue(root.IsRecoveryRoot, markup);
            AxamlPreviewNode node = root.Children.Single(child => child.TypeName == type);
            Assert.IsTrue(node.HasUnsafeOrientationSource, markup);
            Assert.IsFalse(new AxamlPreviewService().CanEditProperty(node, "Orientation"), markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Orientation actual = type switch
            {
                "StackPanel" => preview.GetLogicalDescendants().OfType<StackPanel>().Single().Orientation,
                "Slider" => preview.GetLogicalDescendants().OfType<Slider>().Single().Orientation,
                "ProgressBar" => preview.GetLogicalDescendants().OfType<ProgressBar>().Single().Orientation,
                _ => throw new InvalidOperationException(type),
            };
            Assert.AreEqual(type == "StackPanel" ? Orientation.Vertical : Orientation.Horizontal, actual, markup);
        }
    }

    [TestMethod]
    public void WrapPanelOrientation_AmbiguousSourcesFallBackInInertPreview()
    {
        AxamlPreviewService service = new();
        foreach (string markup in new[]
        {
            "<WrapPanel xmlns:e='urn:foreign' Orientation='Vertical' e:Orientation='Horizontal' />",
            "<WrapPanel xmlns:a='https://github.com/avaloniaui' a:Orientation='Vertical' />",
            "<WrapPanel xmlns:e='urn:foreign' e:Orientation='{Binding Direction}' />",
            "<WrapPanel Orientation='Vertical' WrapPanel.Orientation='Horizontal' />",
            "<WrapPanel Orientation='Vertical'><WrapPanel.Orientation>Horizontal</WrapPanel.Orientation></WrapPanel>",
            "<WrapPanel Orientation='Vertical'><Other.Orientation>Horizontal</Other.Orientation></WrapPanel>",
            "<WrapPanel Orientation='{Binding Direction}' />",
            "<WrapPanel Orientation='{Binding Broken' />",
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(Orientation.Horizontal, ((WrapPanel)wrapper.Children[0]).Orientation, markup);
            Assert.IsFalse(service.CanEditProperty(node, "Orientation"), markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "Orientation");
            Assert.IsTrue(descriptor.IsReadOnly, markup);
            if (node.HasUnsafeWrapPanelOrientationSource)
            {
                Assert.AreEqual(string.Empty, descriptor.Value, markup);
                Assert.IsFalse(node.RenderProperties.ContainsKey("Orientation"), markup);
            }
            Assert.ThrowsExactly<InvalidOperationException>(
                () => service.UpdateAttribute(markup, node, "Orientation", "Horizontal"), markup);
        }
    }

    [TestMethod]
    public void WrapPanelOrientation_RecoveryPreviewRetainsAmbiguityProtection()
    {
        const string markup = "<StackPanel xmlns='https://github.com/avaloniaui' xmlns:e='urn:foreign'>"
            + "<WrapPanel Orientation='Vertical' e:Orientation='Horizontal' /><Button Content=broken /></StackPanel>";
        AxamlPreviewNode root = new AxamlPreviewService().ParseForPreview(markup).Root!;
        Assert.IsTrue(root.IsRecoveryRoot);
        AxamlPreviewNode node = root.Children.Single(child => child.TypeName == "WrapPanel");
        Assert.IsTrue(node.HasUnsafeWrapPanelOrientationSource);
        AxamlPreviewControl preview = new() { PreviewNode = root };
        Assert.AreEqual(Orientation.Horizontal, preview.GetLogicalDescendants().OfType<WrapPanel>().Single().Orientation);
    }

    [TestMethod]
    public void WrapPanelOrientation_InspectorAndPreviewUseNativeDefaultAndRejectInvalidLiterals()
    {
        AxamlPreviewService service = new();
        Orientation nativeDefault = new WrapPanel().Orientation;
        Assert.AreEqual(Orientation.Horizontal, nativeDefault);
        foreach ((string markup, Orientation expected) in new[]
        {
            ("<WrapPanel />", nativeDefault),
            ("<WrapPanel Orientation='Vertical' />", Orientation.Vertical),
            ("<WrapPanel Orientation='1' />", nativeDefault),
            ("<WrapPanel Orientation='99' />", nativeDefault),
            ("<WrapPanel Orientation='Diagonal' />", nativeDefault),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPropertyDescriptor descriptor = AxamlPropertyValueValidator.Describe(node, "Orientation");
            if (!node.Properties.ContainsKey("Orientation"))
            {
                Assert.AreEqual(nativeDefault.ToString(), descriptor.Value);
            }
            else if (node.Properties["Orientation"] is "1" or "99" or "Diagonal")
            {
                Assert.IsNotNull(descriptor.ValidationError, markup);
            }

            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(expected, ((WrapPanel)wrapper.Children[0]).Orientation, markup);
        }
    }

    [TestMethod]
    public void TextAlignment_PreviewIgnoresAmbiguousSources()
    {
        AxamlPreviewService service = new();
        foreach (string type in new[] { "TextBox", "TextBlock" })
        {
            foreach ((string attributes, TextAlignment expected) in new[]
            {
                ("TextAlignment='Right'", TextAlignment.Right),
                ("TextAlignment='2'", TextAlignment.Left),
                ("TextAlignment='{Binding Alignment}'", TextAlignment.Left),
                ("xmlns:e='urn:foreign' TextAlignment='Right' e:TextAlignment='Center'", TextAlignment.Left),
            })
            {
                string markup = $"<{type} {attributes} />";
                AxamlPreviewNode node = service.Parse(markup);
                AxamlPreviewControl preview = new() { PreviewNode = node };
                Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                    .Single(border => ReferenceEquals(border.Tag, node)).Child!;
                TextAlignment alignment = wrapper.Children[0] is TextBox textBox
                    ? textBox.TextAlignment
                    : ((TextBlock)wrapper.Children[0]).TextAlignment;
                Assert.AreEqual(expected, alignment, markup);
            }
        }
    }

    [TestMethod]
    public void TextBlockWrapping_PreviewUsesNativeDefaultAndSafeLiterals()
    {
        AxamlPreviewService service = new();
        foreach ((string markup, TextWrapping expected) in new[]
        {
            ("<TextBlock Text='example' />", new TextBlock().TextWrapping),
            ("<TextBlock Text='example' TextWrapping='Wrap' />", TextWrapping.Wrap),
            ("<TextBlock Text='example' TextWrapping='{Binding Broken' />", TextWrapping.NoWrap),
            ("<TextBlock xmlns:e='urn:foreign' TextWrapping='Wrap' e:TextWrapping='NoWrap' />", TextWrapping.NoWrap),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(expected, ((TextBlock)wrapper.Children[0]).TextWrapping, markup);
        }
    }

    [TestMethod]
    public void TextBoxWrapping_PreviewUsesNativeDefaultAndSafeLiterals()
    {
        AxamlPreviewService service = new();
        foreach ((string markup, TextWrapping expected) in new[]
        {
            ("<TextBox />", new TextBox().TextWrapping),
            ("<TextBox TextWrapping='Wrap' />", TextWrapping.Wrap),
            ("<TextBox TextWrapping='2' />", TextWrapping.NoWrap),
            ("<TextBox TextWrapping='{Binding Wrapping}' />", TextWrapping.NoWrap),
            ("<TextBox xmlns:e='urn:foreign' TextWrapping='Wrap' e:TextWrapping='NoWrap' />", TextWrapping.NoWrap),
            ("<TextBox TextWrapping='Wrap'><TextBox.TextWrapping>Wrap</TextBox.TextWrapping></TextBox>", TextWrapping.NoWrap),
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
                .Single(border => ReferenceEquals(border.Tag, node)).Child!;
            Assert.AreEqual(expected, ((TextBox)wrapper.Children[0]).TextWrapping, markup);
        }
    }

    [TestMethod]
    public void BorderGradient_UsesOnlyUnambiguousBoundedLiteralResources()
    {
        const string markup = """
            <StackPanel xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
              <StackPanel.Resources>
                <LinearGradientBrush x:Key='Good' StartPoint='0,0' EndPoint='220,0'>
                  <LinearGradientBrush.GradientStops><GradientStop Offset='0' Color='#FF000040'/><GradientStop Offset='1' Color='#FF000000'/></LinearGradientBrush.GradientStops>
                </LinearGradientBrush>
                <LinearGradientBrush x:Key='Duplicate' StartPoint='0,0' EndPoint='1,0'/><x:String x:Key='Duplicate'>bad</x:String>
                <LinearGradientBrush x:Key='BadPoint' StartPoint='NaN,0' EndPoint='1,0'><LinearGradientBrush.GradientStops><GradientStop Offset='0' Color='#FF000000'/><GradientStop Offset='1' Color='#FFFFFFFF'/></LinearGradientBrush.GradientStops></LinearGradientBrush>
                <LinearGradientBrush x:Key='BadStop' StartPoint='0,0' EndPoint='1,0'><LinearGradientBrush.GradientStops><GradientStop Offset='0' Color='#FF000000'/><GradientStop Offset='2' Color='#FFFFFFFF'/></LinearGradientBrush.GradientStops></LinearGradientBrush>
                <LinearGradientBrush x:Key='Extra' StartPoint='0,0' EndPoint='1,0' Opacity='0.5'><LinearGradientBrush.GradientStops><GradientStop Offset='0' Color='#FF000000'/><GradientStop Offset='1' Color='#FFFFFFFF'/></LinearGradientBrush.GradientStops></LinearGradientBrush>
                <x:String x:Key='Alias'>{StaticResource Good}</x:String>
              </StackPanel.Resources>
              <Border Background='{DynamicResource ResourceKey=Good}'/>
              <Border Background='{StaticResource Duplicate}'/><Border Background='{StaticResource BadPoint}'/>
              <Border Background='{StaticResource BadStop}'/><Border Background='{StaticResource Extra}'/>
              <Border Background='{StaticResource Alias}'/><Border Background='{Binding Dangerous}'/>
              <Border Background='#FF123456'/>
              <StackPanel><StackPanel.Resources><x:String x:Key='Good'>shadow</x:String></StackPanel.Resources><Border Background='{StaticResource Good}'/></StackPanel>
              <StackPanel><StackPanel.Resources><ResourceDictionary/></StackPanel.Resources><Border Background='{StaticResource Good}'/></StackPanel>
            </StackPanel>
            """;
        AxamlPreviewNode root = new AxamlPreviewService().Parse(markup);
        AxamlPreviewControl preview = new() { PreviewNode = root };
        Border Rendered(AxamlPreviewNode node) => (Border)((Grid)preview.GetLogicalDescendants()
            .OfType<Border>().Single(border => ReferenceEquals(border.Tag, node)).Child!).Children[0];
        LinearGradientBrush brush = (LinearGradientBrush)Rendered(root.Children[0]).Background!;
        Assert.AreEqual(new RelativePoint(220, 0, RelativeUnit.Absolute), brush.EndPoint);
        Assert.AreEqual(2, brush.GradientStops.Count);
        Assert.AreEqual(Color.Parse("#FF000040"), brush.GradientStops[0].Color);
        Assert.AreEqual(1d, brush.GradientStops[1].Offset);
        Assert.AreEqual("{DynamicResource ResourceKey=Good}", root.Children[0].Properties["Background"]);
        foreach (AxamlPreviewNode child in root.Children.Skip(1).Take(6))
        {
            Assert.IsNull(Rendered(child).Background);
        }

        Assert.AreEqual(Color.Parse("#FF123456"), ((ISolidColorBrush)Rendered(root.Children[7]).Background!).Color);
        Assert.IsNull(Rendered(root.Children[8].Children[0]).Background);
        Assert.IsNull(Rendered(root.Children[9].Children[0]).Background);
    }

    [TestMethod]
    public void ReportedCalculatorShell_RendersApplicationSidebarGradient()
    {
        string root = Environment.GetEnvironmentVariable("AA98_CALCULATOR_SAMPLE_ROOT")
            ?? @"C:\Projekte\CSharp\Avalonia_Apps\AA05_CommandParCalc\AA05_CommandParCalc";
        string view = Path.Combine(root, "Views", "CommandParCalcView.axaml");
        if (!File.Exists(view))
        {
            Assert.Inconclusive("The external read-only calculator sample is not present.");
        }

        AxamlPreviewNode node = new AxamlPreviewService().Parse(File.ReadAllText(view), view, root);
        AxamlPreviewNode sidebar = Descendants(node).Single(n => n.TypeName == "Border");
        Assert.AreEqual("{DynamicResource ResourceKey=SideBarBackground}", sidebar.Properties["Background"]);
        AxamlPreviewControl preview = new() { PreviewNode = node };
        Grid wrapper = (Grid)preview.GetLogicalDescendants().OfType<Border>()
            .Single(border => ReferenceEquals(border.Tag, sidebar)).Child!;
        LinearGradientBrush brush = (LinearGradientBrush)((Border)wrapper.Children[0]).Background!;
        Assert.AreEqual(new RelativePoint(220, 0, RelativeUnit.Absolute), brush.EndPoint);
        Assert.AreEqual(4, brush.GradientStops.Count);
        Assert.AreEqual(Color.Parse("#FF000040"), brush.GradientStops[0].Color);
        Assert.AreEqual(0.7d, brush.GradientStops[2].Offset);
        AxamlPreviewNode home = Descendants(node).Single(n => n.StableName == "btnHome");
        Button menu = preview.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, home.Text));
        Assert.IsInstanceOfType<LinearGradientBrush>(menu.Background);
        LinearGradientBrush menuBrush = (LinearGradientBrush)menu.Background!;
        Assert.AreEqual(new RelativePoint(220, 0, RelativeUnit.Absolute), menuBrush.EndPoint);
        Assert.AreEqual(4, menuBrush.GradientStops.Count);
        Assert.AreEqual(Color.Parse("#FF000040"), menuBrush.GradientStops[0].Color);
    }

    [TestMethod]
    public void ButtonStyleGradient_RejectsConflictsAndRespectsOverridesAndRefresh()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "preview-button-gradient-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Styles"));
            Directory.CreateDirectory(Path.Combine(root, "Views"));
            File.WriteAllText(Path.Combine(root, "Sample.csproj"), "<Project />");
            string document = Path.Combine(root, "Views", "View.axaml");
            File.WriteAllText(document, "");
            string app = Path.Combine(root, "App.axaml");
            const string appMarkup = """
                <Application xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                  <Application.Resources>
                    <LinearGradientBrush x:Key='Gradient' StartPoint='0,0' EndPoint='220,0'>
                      <LinearGradientBrush.GradientStops><GradientStop Offset='0' Color='#FF000040'/><GradientStop Offset='1' Color='#FF000000'/></LinearGradientBrush.GradientStops>
                    </LinearGradientBrush>
                  </Application.Resources>
                  <Application.Styles><StyleInclude Source='Styles/Default.axaml'/></Application.Styles>
                </Application>
                """;
            File.WriteAllText(app, appMarkup);
            File.WriteAllText(Path.Combine(root, "Styles", "Default.axaml"), """
                <Styles xmlns='https://github.com/avaloniaui'>
                  <Style Selector='Button.Menu'><Setter Property='Background' Value='{DynamicResource Gradient}'/></Style>
                  <Style Selector='Button.Later'><Setter Property='Background' Value='#FF123456'/></Style>
                  <Style Selector='Button.Unknown'><Setter Property='Background' Value='{Binding Unsafe}'/></Style>
                </Styles>
                """);
            const string markup = """
                <UserControl xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                  <StackPanel>
                    <Button Classes='Menu' Content='Good'/>
                    <Button Classes='Menu Later' Content='Later'/>
                    <Button Classes='Menu Unknown' Content='Unknown'/>
                    <Button Classes='Menu' Content='Literal' Background='#FFABCDEF'/>
                    <Button Classes='Menu' Content='Binding' Background='{Binding Unsafe}'/>
                    <Button Classes='Menu' Content='Property'><Button.Background><SolidColorBrush Color='Red'/></Button.Background></Button>
                    <StackPanel><StackPanel.Resources><x:String x:Key='Gradient'>shadow</x:String></StackPanel.Resources><Button Classes='Menu' Content='Shadow'/></StackPanel>
                    <StackPanel><StackPanel.Resources><ResourceDictionary/></StackPanel.Resources><Button Classes='Menu' Content='Dictionary'/></StackPanel>
                    <StackPanel><StackPanel.Styles><Style Selector='Button'><Setter Property='Background' Value='Blue'/></Style></StackPanel.Styles><Button Classes='Menu' Content='Local'/></StackPanel>
                  </StackPanel>
                </UserControl>
                """;
            AxamlPreviewNode node = new AxamlPreviewService().Parse(markup, document, root);
            AxamlPreviewNode[] buttons = Descendants(node).Where(n => n.TypeName == "Button").ToArray();
            Assert.IsNotNull(buttons[0].ButtonBackgroundGradient);
            Assert.IsFalse(buttons[0].Properties.ContainsKey("Background"));
            foreach (AxamlPreviewNode button in buttons.Skip(1))
            {
                Assert.IsNull(button.ButtonBackgroundGradient, button.Text);
            }

            Assert.AreEqual("#FF123456", buttons[1].RenderProperties["Background"]);
            Assert.AreEqual("#FFABCDEF", buttons[3].RenderProperties["Background"]);
            Assert.AreEqual("{Binding Unsafe}", buttons[4].Properties["Background"]);
            Assert.AreEqual("Blue", buttons[8].RenderProperties["Background"]);

            string manyResources = string.Concat(Enumerable.Range(0, 513)
                .Select(i => $"<x:String x:Key='K{i}'>value</x:String>"));
            string oversizedScope = markup.Replace("<StackPanel>",
                "<StackPanel><StackPanel.Resources>" + manyResources + "</StackPanel.Resources>");
            node = new AxamlPreviewService().Parse(oversizedScope, document, root);
            Assert.IsNull(Descendants(node).First(n => n.TypeName == "Button").ButtonBackgroundGradient);

            File.WriteAllText(app, appMarkup.Replace("</Application.Resources>",
                "<x:String x:Key='Gradient'>duplicate</x:String></Application.Resources>"));
            node = new AxamlPreviewService().Parse(markup, document, root);
            Assert.IsNull(Descendants(node).First(n => n.TypeName == "Button").ButtonBackgroundGradient);
            File.WriteAllText(app, appMarkup.Replace("EndPoint='220,0'", "EndPoint='NaN,0'"));
            node = new AxamlPreviewService().Parse(markup, document, root);
            Assert.IsNull(Descendants(node).First(n => n.TypeName == "Button").ButtonBackgroundGradient);
            File.WriteAllText(app, appMarkup.Replace("<LinearGradientBrush x:Key='Gradient' StartPoint='0,0' EndPoint='220,0'>",
                "<LinearGradientBrush x:Key='Gradient' StartPoint='0,0' EndPoint='220,0' Opacity='0.5'>"));
            node = new AxamlPreviewService().Parse(markup, document, root);
            Assert.IsNull(Descendants(node).First(n => n.TypeName == "Button").ButtonBackgroundGradient);
            File.WriteAllText(app, appMarkup.Replace("<LinearGradientBrush x:Key='Gradient' StartPoint='0,0' EndPoint='220,0'>",
                "<LinearGradientBrush x:Key='Other' StartPoint='0,0' EndPoint='220,0'>")
                .Replace("</Application.Resources>",
                    "<x:String x:Key='Gradient'>{StaticResource Other}</x:String></Application.Resources>"));
            node = new AxamlPreviewService().Parse(markup, document, root);
            Assert.IsNull(Descendants(node).First(n => n.TypeName == "Button").ButtonBackgroundGradient);
            File.WriteAllText(app, appMarkup.Replace("EndPoint='220,0'", "EndPoint='120,0'"));
            node = new AxamlPreviewService().Parse(markup, document, root);
            Assert.AreEqual(120d, Descendants(node).First(n => n.TypeName == "Button").ButtonBackgroundGradient!.EndX);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void ReportedCalculatorShell_LocalizesMenuAlongsideGradient()
    {
        string root = Environment.GetEnvironmentVariable("AA98_CALCULATOR_SAMPLE_ROOT")
            ?? @"C:\Projekte\CSharp\Avalonia_Apps\AA05_CommandParCalc\AA05_CommandParCalc";
        string view = Path.Combine(root, "Views", "CommandParCalcView.axaml");
        if (!File.Exists(view))
        {
            Assert.Inconclusive("The external read-only calculator sample is not present.");
        }

        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach ((string culture, string expected) in new[] { ("de-CH", "Anfang"), ("en", "Home"), ("", "Home") })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                AxamlPreviewNode node = new AxamlPreviewService().Parse(File.ReadAllText(view), view, root);
                AxamlPreviewNode home = Descendants(node).Single(n => n.StableName == "btnHome");
                Assert.AreEqual(expected, home.Text);
                Assert.AreEqual("{x:Static p:Resources.btnHome}", home.Properties["Content"]);
                Assert.IsNotNull(home.ButtonBackgroundGradient);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [TestMethod]
    public void GridBackground_EditingProtectsAmbiguousAndExpressionSources()
    {
        AxamlPreviewService service = new();
        AxamlPreviewNode sample = service.Parse("<Grid Background='Transparent' />");
        Assert.IsTrue(AxamlControlCatalog.All.Single(static capability => capability.TypeName == "Grid")
            .EditableProperties.Contains("Background"));
        Assert.IsTrue(service.CanEditProperty(sample, "Background"));
        foreach (string value in new[] { "Transparent", "#123", "#1234", "#123456", "#FF123456", "Red", "" })
        {
            Assert.IsNull(AxamlPropertyValueValidator.Validate("Grid", "Background", value), value);
        }
        foreach (string value in new[] { "#12", "not-a-color", "{Binding Brush}", "{StaticResource Brush}" })
        {
            Assert.IsNotNull(AxamlPropertyValueValidator.Validate("Grid", "Background", value), value);
        }

        foreach (string markup in new[]
        {
            "<Grid Background='{Binding Brush}' />",
            "<Grid Background='{StaticResource Brush}' />",
            "<Grid Background='{DynamicResource Brush}' />",
            "<Grid xmlns:av='https://github.com/avaloniaui' av:Background='Red' />",
            "<Grid Background='Red' Grid.Background='Blue' />",
            "<Grid Background='Red'><Grid.Background>Blue</Grid.Background></Grid>",
            "<Grid Background='Red'><Panel.Background>Blue</Panel.Background></Grid>",
        })
        {
            AxamlPreviewNode node = service.Parse(markup);
            Assert.IsFalse(service.CanEditProperty(node, "Background"), markup);
            Assert.IsTrue(AxamlPropertyValueValidator.Describe(node, "Background").IsReadOnly, markup);
            Assert.ThrowsExactly<InvalidOperationException>(() => service.UpdateAttribute(markup, node, "Background", "Blue"), markup);
        }
    }

    [TestMethod]
    public void GridBackground_EditPreservesSourceAndSupportsUndoRedo()
    {
        const string original = "<av:Grid xmlns:av='https://github.com/avaloniaui' Background='Transparent' Name='BoardSurface'><!--keep--></av:Grid>";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        AxamlPropertyRowViewModel row = viewModel.PropertyRows.Single(static property => property.Name == "Background");
        Assert.IsFalse(row.TrySetValue("not-a-color"));
        Assert.IsTrue(row.TrySetValue("#FF123456"));
        viewModel.PropertyProvider.ApplyAsync().GetAwaiter().GetResult();
        string edited = original.Replace("Background='Transparent'", "Background='#FF123456'", StringComparison.Ordinal);
        Assert.AreEqual(edited, published);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, published);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);
        Assert.IsTrue(row.TrySetValue(""));
        viewModel.PropertyProvider.ApplyAsync().GetAwaiter().GetResult();
        Assert.IsFalse(published!.Contains("Background=", StringComparison.Ordinal));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(edited, published);
        viewModel.RedoCommand.Execute(null);
        Assert.IsFalse(published!.Contains("Background=", StringComparison.Ordinal));
    }

    [TestMethod]
    public Task GridBackground_PreviewSuppressesAmbiguousSource() =>
        RunPreviewOnUiThreadAsync(GridBackground_PreviewSuppressesAmbiguousSourceCore, nameof(GridBackground_PreviewSuppressesAmbiguousSource));

    private static void GridBackground_PreviewSuppressesAmbiguousSourceCore()
    {
        foreach ((string markup, bool expectedBackground) in new[]
        {
            ("<Grid Background='Transparent' />", true),
            ("<Grid Background='#FF123456' />", true),
            ("<Grid Background='not-a-color' />", false),
            ("<Grid Background='{Binding Brush}' />", false),
            ("<Grid Background='Red' Grid.Background='Blue' />", false),
            ("<Grid Background='Red'><Grid.Background>Blue</Grid.Background></Grid>", false),
            ("<Grid xmlns:av='https://github.com/avaloniaui' Background='Red' av:Background='Blue' />", false),
        })
        {
            AxamlPreviewNode node = new AxamlPreviewService().Parse(markup);
            AxamlPreviewControl preview = new() { PreviewNode = node };
            Border wrapper = preview.GetLogicalDescendants().OfType<Border>().Single(border => ReferenceEquals(border.Tag, node));
            Grid grid = (Grid)((Grid)wrapper.Child!).Children[0];
            Assert.AreEqual(expectedBackground, grid.Background is not null, markup);
        }
    }

    [TestMethod]
    public void GridBackground_RendersSafeResourcesAndIgnoresUnresolvedValues()
    {
        const string markup = """
            <StackPanel xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
              <StackPanel.Resources><SolidColorBrush x:Key='Color' Color='#FF204020'/></StackPanel.Resources>
              <StackPanel.Styles><Style Selector='Grid'><Setter Property='Background' Value='{DynamicResource Color}'/></Style></StackPanel.Styles>
              <Grid/><Grid Background='#FF123456'/><Grid Background='{Binding Dangerous}'/>
              <Grid Background='{StaticResource Missing}'/><Grid Background='not-a-color'/>
              <Grid Background='{StaticResource Color}'/>
            </StackPanel>
            """;
        AxamlPreviewNode root = new AxamlPreviewService().Parse(markup);
        AxamlPreviewControl preview = new() { PreviewNode = root };
        Grid[] grids = root.Children.Select(node => preview.GetLogicalDescendants().OfType<Border>()
            .Single(border => ReferenceEquals(border.Tag, node)).Child)
            .Cast<Grid>().Select(wrapper => (Grid)wrapper.Children[0]).ToArray();
        Assert.AreEqual(6, grids.Length);
        Assert.AreEqual(Color.Parse("#FF204020"), ((ISolidColorBrush)grids[0].Background!).Color);
        Assert.AreEqual(Color.Parse("#FF123456"), ((ISolidColorBrush)grids[1].Background!).Color);
        Assert.IsNull(grids[2].Background);
        Assert.IsNull(grids[3].Background);
        Assert.IsNull(grids[4].Background);
        Assert.AreEqual(Color.Parse("#FF204020"), ((ISolidColorBrush)grids[5].Background!).Color);
        Assert.AreEqual("{Binding Dangerous}", root.Children[2].Properties["Background"]);
        Assert.IsFalse(new AxamlPreviewService().CanEditProperty(root.Children[5], "Background"));
    }

    [TestMethod]
    public void RepeatButtonPreview_IsInertAndDisplaysLiteralContent()
    {
        AxamlPreviewNode root = new AxamlPreviewService().Parse(
            "<StackPanel><RepeatButton Content='More' Width='42' Command='{Binding Execute}' CommandParameter='next' /></StackPanel>");
        AxamlPreviewControl preview = new() { PreviewNode = root };
        RepeatButton button = preview.GetLogicalDescendants().OfType<RepeatButton>().Single();
        Assert.AreEqual("More", button.Content);
        Assert.AreEqual(42d, button.Width);
        Assert.IsFalse(button.IsEnabled);
        Assert.IsNull(button.Command);
        Assert.AreEqual("next", button.CommandParameter);
        root = new AxamlPreviewService().Parse("<RepeatButton Width='-1' Height='Infinity' />");
        preview = new AxamlPreviewControl { PreviewNode = root };
        button = preview.GetLogicalDescendants().OfType<RepeatButton>().Single();
        Assert.IsTrue(double.IsNaN(button.Width));
        Assert.IsTrue(double.IsNaN(button.Height));

        foreach (string source in new[]
        {
            "<RepeatButton CommandParameter='{Binding Parameter}' />",
            "<RepeatButton CommandParameter='{StaticResource Parameter}' />",
            "<RepeatButton xmlns:e='urn:other' CommandParameter='safe' e:CommandParameter='other' />",
            "<RepeatButton CommandParameter='safe'><RepeatButton.CommandParameter>other</RepeatButton.CommandParameter></RepeatButton>",
        })
        {
            preview = new AxamlPreviewControl { PreviewNode = new AxamlPreviewService().Parse(source) };
            button = preview.GetLogicalDescendants().OfType<RepeatButton>().Single();
            Assert.IsNull(button.CommandParameter);
            Assert.IsNull(button.Command);
            Assert.IsFalse(button.IsEnabled);
        }
    }

    [TestMethod]
    public void ToggleButtonPreview_DisplaysLiteralStateWithoutExecutingBindings()
    {
        AxamlPreviewNode root = new AxamlPreviewService().Parse(
            "<StackPanel><ToggleButton Content='Pin' IsChecked='True' IsThreeState='True' Command='{Binding PinCommand}' /></StackPanel>");
        AxamlPreviewControl preview = new() { PreviewNode = root };
        ToggleButton button = preview.GetLogicalDescendants().OfType<ToggleButton>().Single();
        Assert.AreEqual("Pin", button.Content);
        Assert.AreEqual(true, button.IsChecked);
        Assert.IsTrue(button.IsThreeState);
        Assert.IsFalse(button.IsEnabled);
        Assert.IsNull(button.Command);

        root = new AxamlPreviewService().Parse("<StackPanel><ToggleButton /></StackPanel>");
        preview = new AxamlPreviewControl { PreviewNode = root };
        button = preview.GetLogicalDescendants().OfType<ToggleButton>().Single();
        Assert.AreEqual(false, button.IsChecked);
    }

    [TestMethod]
    public void LocalStylesAndResources_AreInertScopedAndDoNotChangeSourceProperties()
    {
        const string markup = """
            <UserControl xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:evil='clr-namespace:Evil'>
              <UserControl.Resources>
                <x:String x:Key='Caption'>Hello</x:String>
                <x:String x:Key='LoopA'>{StaticResource LoopB}</x:String>
                <x:String x:Key='LoopB'>{StaticResource LoopA}</x:String>
                <ResourceDictionary Source='https://example.invalid/resources.axaml' />
                <evil:Converter x:Key='Danger' />
              </UserControl.Resources>
              <UserControl.Styles><Style Selector='Button'><Setter Property='Margin' Value='-5'/><Setter Property='Padding' Value='10'/></Style>
                <Style Selector='Button.hot'><Setter Property='Margin' Value='2'/></Style>
                <Style Selector='Button:pointerover'><Setter Property='Padding' Value='99'/></Style>
                <StyleInclude Source='https://example.invalid/styles.axaml'/></UserControl.Styles>
              <UserControl.DataContext><evil:ViewModel/></UserControl.DataContext>
              <StackPanel><Button Classes='hot' Content='{StaticResource Caption}' Padding='3'/>
                <Button Content='{StaticResource LoopA}'/><Button Content='{StaticResource Danger}'/></StackPanel>
            </UserControl>
            """;
        AxamlPreviewNode root = new AxamlPreviewService().Parse(markup);
        Assert.AreEqual("StackPanel", root.TypeName);
        AxamlPreviewNode button = root.Children[0];
        Assert.AreEqual("Hello", button.Text);
        Assert.AreEqual("{StaticResource Caption}", button.Properties["Content"]);
        Assert.AreEqual("2", button.RenderProperties["Margin"]);
        Assert.AreEqual("3", button.RenderProperties["Padding"]);
        Assert.AreEqual("10", root.Children[1].RenderProperties["Padding"]);
        StringAssert.Contains(root.Children[1].Text!, "StaticResource LoopA");
        StringAssert.Contains(root.Children[2].Text!, "StaticResource Danger");
    }

    [TestMethod]
    public void ApplicationIncludes_UseOnlyBoundedLocalStylesAndLiteralResources()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "preview-app-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Styles"));
            Directory.CreateDirectory(Path.Combine(root, "Views"));
            File.WriteAllText(Path.Combine(root, "Sample.csproj"), "<Project />");
            string document = Path.Combine(root, "Views", "View.axaml");
            File.WriteAllText(document, "");
            string app = Path.Combine(root, "App.axaml");
            File.WriteAllText(app, """
                <Application xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                  <Application.Resources>
                    <SolidColorBrush x:Key='Color' Color='#FF204020'/>
                    <x:String x:Key='Alias'>{DynamicResource Color}</x:String>
                    <x:String x:Key='LoopA'>{StaticResource LoopB}</x:String>
                    <x:String x:Key='LoopB'>{StaticResource LoopA}</x:String>
                    <x:String x:Key='Duplicate'>A</x:String><x:String x:Key='Duplicate'>B</x:String>
                  </Application.Resources>
                  <Application.Styles>
                    <StyleInclude Source='Styles/Default.axaml'/>
                    <StyleInclude Source='Styles/Later.axaml'/>
                    <StyleInclude Source='Styles/Duplicate.axaml'/><StyleInclude Source='Styles/Duplicate.axaml'/>
                    <StyleInclude Source='Styles/../outside.axaml'/>
                    <StyleInclude Source='Styles/Dtd.axaml'/>
                    <StyleInclude Source='Styles/Extra.axaml' Other='ignored'/>
                    <StyleInclude Source='../outside.axaml'/><StyleInclude Source='https://example.invalid/a.axaml'/>
                  </Application.Styles>
                </Application>
                """);
            File.WriteAllText(Path.Combine(root, "Styles", "Default.axaml"), """
                <Styles xmlns='https://github.com/avaloniaui' xmlns:evil='clr-namespace:Evil'>
                  <Style Selector='Button.Number'><Setter Property='Background' Value='{DynamicResource Alias}'/>
                    <Setter Property='FontSize' Value='35'/><Setter Property='Margin' Value='5'/></Style>
                  <Style Selector='Button:pointerover'><Setter Property='FontSize' Value='99'/></Style>
                  <evil:Style Selector='Button.Number'><Setter Property='FontSize' Value='98'/></evil:Style>
                  <StyleInclude Source='Nested.axaml'/>
                </Styles>
                """);
            File.WriteAllText(Path.Combine(root, "Styles", "Duplicate.axaml"),
                "<Styles><Style Selector='Button.Number'><Setter Property='FontSize' Value='90'/></Style></Styles>");
            File.WriteAllText(Path.Combine(root, "Styles", "Later.axaml"),
                "<Styles><Style Selector='Button.Number'><Setter Property='FontSize' Value='36'/></Style></Styles>");
            File.WriteAllText(Path.Combine(root, "outside.axaml"),
                "<Styles><Style Selector='Button.Number'><Setter Property='FontSize' Value='91'/></Style></Styles>");
            File.WriteAllText(Path.Combine(root, "Styles", "Extra.axaml"),
                "<Styles><Style Selector='Button.Number'><Setter Property='FontSize' Value='92'/></Style></Styles>");
            File.WriteAllText(Path.Combine(root, "Styles", "Dtd.axaml"),
                "<!DOCTYPE Styles [<!ENTITY x '93'>]><Styles><Style Selector='Button.Number'><Setter Property='FontSize' Value='&x;'/></Style></Styles>");
            const string markup = """
                <UserControl xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                  <UserControl.Styles><Style Selector='Button'><Setter Property='Margin' Value='-5'/></Style></UserControl.Styles>
                  <StackPanel><Button Classes='Number' Content='{StaticResource Color}'/>
                    <Button Classes='Number' FontSize='40' Background='{Binding Dangerous}' Content='{StaticResource LoopA}'/>
                    <Button Content='{StaticResource Duplicate}'/><Button Content='{StaticResource Missing}'/>
                    <StackPanel><StackPanel.Resources><x:String x:Key='Color'>local</x:String></StackPanel.Resources>
                      <Button Classes='Number' Content='{StaticResource Color}'/></StackPanel>
                    <StackPanel><StackPanel.Resources><ResourceDictionary><x:String x:Key='Color'>dictionary</x:String></ResourceDictionary></StackPanel.Resources>
                      <Button Classes='Number'/></StackPanel>
                  </StackPanel>
                </UserControl>
                """;
            AxamlPreviewNode preview = new AxamlPreviewService().Parse(markup, document, root);
            Assert.AreEqual("#FF204020", preview.Children[0].Text);
            Assert.AreEqual("#FF204020", preview.Children[0].RenderProperties["Background"]);
            Assert.AreEqual("36", preview.Children[0].RenderProperties["FontSize"]);
            Assert.AreEqual("-5", preview.Children[0].RenderProperties["Margin"]);
            Assert.AreEqual("40", preview.Children[1].RenderProperties["FontSize"]);
            Assert.AreEqual("{Binding Dangerous}", preview.Children[1].RenderProperties["Background"]);
            Assert.AreEqual("[StaticResource LoopA]", preview.Children[1].Text);
            Assert.AreEqual("[StaticResource Duplicate]", preview.Children[2].Text);
            Assert.AreEqual("[StaticResource Missing]", preview.Children[3].Text);
            Assert.AreEqual("local", preview.Children[4].Children[0].Text);
            Assert.IsFalse(preview.Children[4].Children[0].RenderProperties.ContainsKey("Background"));
            Assert.AreEqual("36", preview.Children[4].Children[0].RenderProperties["FontSize"]);
            Assert.IsFalse(preview.Children[5].Children[0].RenderProperties.ContainsKey("Background"));
            File.WriteAllText(app, "<Application xmlns='clr-namespace:Evil'><Application.Resources /></Application>");
            preview = new AxamlPreviewService().Parse(markup, document, root);
            Assert.AreEqual("[StaticResource Color]", preview.Children[0].Text);
            Assert.IsFalse(preview.Children[0].RenderProperties.ContainsKey("FontSize"));
            File.WriteAllText(app, "<!DOCTYPE Application [<!ENTITY x SYSTEM 'https://example.invalid/x'>]><Application>&x;</Application>");
            preview = new AxamlPreviewService().Parse(markup, document, root);
            Assert.AreEqual("[StaticResource Color]", preview.Children[0].Text);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void Resx_UsesCultureFallbackAndIgnoresTypedDataExternalAndDtd()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "preview-resources-" + Guid.NewGuid().ToString("N"));
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Properties"));
            Directory.CreateDirectory(Path.Combine(root, "Views"));
            File.WriteAllText(Path.Combine(root, "Sample.csproj"), "<Project />");
            string document = Path.Combine(root, "Views", "View.axaml");
            File.WriteAllText(document, "");
            File.WriteAllText(Path.Combine(root, "Properties", "Resources.resx"),
                "<root><data name='Neutral'><value>neutral</value></data><data name='Typed' type='System.String'><value>unsafe</value></data><data name='Duplicate'><value>A</value></data><data name='Duplicate' type='System.String'><value>B</value></data></root>");
            File.WriteAllText(Path.Combine(root, "Properties", "Resources.de.resx"),
                "<root><data name='Greeting'><value>Hallo</value></data></root>");
            File.WriteAllText(Path.Combine(root, "Properties", "Resources.de-CH.resx"),
                "<!DOCTYPE root [<!ENTITY x SYSTEM 'https://example.invalid/evil'>]><root><data name='Greeting'><value>&x;</value></data></root>");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-CH");
            const string markup = """
                <StackPanel xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:p='clr-namespace:Sample.Properties'>
                  <Button Content='{x:Static p:Resources.Greeting}'/><Button Content='{x:Static p:Resources.Neutral}'/>
                  <Button Content='{x:Static p:Resources.Typed}'/><Button Content='{x:Static p:Resources.Duplicate}'/>
                  <Button Content='{x:Static p:Resources.Missing}'/>
                </StackPanel>
                """;
            AxamlPreviewNode preview = new AxamlPreviewService().Parse(markup, document, root);
            Assert.AreEqual("Hallo", preview.Children[0].Text);
            Assert.AreEqual("neutral", preview.Children[1].Text);
            Assert.AreEqual("{x:Static p:Resources.Typed}", preview.Children[2].Text);
            Assert.AreEqual("{x:Static p:Resources.Duplicate}", preview.Children[3].Text);
            Assert.AreEqual("{x:Static p:Resources.Missing}", preview.Children[4].Text);
            AxamlDesignerSession session = new();
            session.Load(markup);
            session.SetResourceContext(document, root);
            Assert.AreEqual("Hallo", session.Root!.Children[0].Text);
            session.SelectNode(session.Root.Children[0]);
            session.SelectProperty("Margin");
            Assert.IsTrue(session.ApplySelectedValue("4"));
            Assert.AreEqual("Hallo", session.Root!.Children[0].Text);
            AxamlPreviewNode noContext = new AxamlPreviewService().Parse(markup, document, Path.Combine(root, "Views"));
            Assert.AreEqual("{x:Static p:Resources.Greeting}", noContext.Children[0].Text);
            AxamlPreviewNode external = new AxamlPreviewService().Parse(markup.Replace("clr-namespace:Sample.Properties", "clr-namespace:Other.Properties"), document, root);
            Assert.AreEqual("{x:Static p:Resources.Greeting}", external.Children[0].Text);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void DesignerContextChange_RefreshesPreviewAndPreservesEditHistory()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "preview-context-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Properties"));
            Directory.CreateDirectory(Path.Combine(root, "Views"));
            File.WriteAllText(Path.Combine(root, "Sample.csproj"), "<Project />");
            string document = Path.Combine(root, "Views", "View.axaml");
            File.WriteAllText(document, "");
            File.WriteAllText(Path.Combine(root, "Properties", "Resources.resx"),
                "<root><data name='Caption'><value>Localized</value></data></root>");
            string markup = "<StackPanel xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' "
                + "xmlns:p='clr-namespace:Sample.Properties'>"
                + "<Button Width='100' Content='{x:Static p:Resources.Caption}'/></StackPanel>";
            AxamlDesignerViewModel designer = new();
            designer.MarkupChanged += (_, args) => markup = args.Markup;
            designer.LoadMarkup(markup);
            designer.SelectedNode = designer.PreviewRoot!.Children[0];
            designer.SelectedProperty = "Width";
            designer.SelectedValue = "120";
            designer.ApplySelectedValueCommand.Execute(null);
            Assert.IsTrue(designer.CanUndo);

            designer.SetResourceContext(document, root);
            Assert.AreEqual("Localized", designer.PreviewRoot!.Children[0].Text);
            Assert.AreEqual("120", designer.SelectedValue);
            Assert.IsTrue(designer.CanUndo);
            designer.UndoCommand.Execute(null);
            Assert.AreEqual("100", designer.SelectedValue);
            Assert.AreEqual("Localized", designer.PreviewRoot!.Children[0].Text);
            Assert.IsTrue(designer.CanRedo);
            designer.RedoCommand.Execute(null);
            Assert.AreEqual("120", designer.SelectedValue);

            designer.SetResourceContext(null, null);
            Assert.AreEqual("{x:Static p:Resources.Caption}", designer.PreviewRoot!.Children[0].Text);
            Assert.IsTrue(designer.CanUndo);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [TestMethod]
    public void ReportedCalculator_ResolvesRealNeutralResxAndLocalStyle()
    {
        string root = Environment.GetEnvironmentVariable("AA98_CALCULATOR_SAMPLE_ROOT")
            ?? @"C:\Projekte\CSharp\Avalonia_Apps\AA05_CommandParCalc\AA05_CommandParCalc";
        string view = Path.Combine(root, "Views", "CommandParCalculatorView.axaml");
        if (!File.Exists(view))
        {
            Assert.Inconclusive("The external read-only calculator sample is not present.");
        }

        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            AxamlPreviewNode preview = new AxamlPreviewService().Parse(File.ReadAllText(view), view, root);
            AxamlPreviewNode button = Descendants(preview).Single(node => node.StableName == "btn7");
            Assert.AreEqual("7", button.Text);
            Assert.AreEqual("-5", button.RenderProperties["Margin"]);
            Assert.AreEqual("10", button.RenderProperties["Padding"]);
            Assert.AreEqual("35", button.RenderProperties["FontSize"]);
            Assert.AreEqual("#FF204020", button.RenderProperties["Background"]);
            Assert.AreEqual("#FF000020", preview.RenderProperties["Background"]);
            AxamlPreviewControl control = new() { PreviewNode = preview };
            Grid renderedGrid = control.GetLogicalDescendants().OfType<Grid>()
                .Single(grid => grid.RowDefinitions.Count == 6 && grid.ColumnDefinitions.Count == 10);
            Assert.AreEqual(Color.Parse("#FF000020"), ((ISolidColorBrush)renderedGrid.Background!).Color);
            Button renderedButton = control.GetLogicalDescendants().OfType<Button>()
                .Single(item => Equals(item.Content, "7"));
            Assert.AreEqual(new Thickness(-5), renderedButton.Margin);
            Assert.AreEqual(new Thickness(10), renderedButton.Padding);
            Assert.AreEqual("C/CE", Descendants(preview).Single(node => node.StableName == "btnC_CE").Text);
            Assert.AreEqual(".", Descendants(preview).Single(node => node.StableName == "btnDecp").Text);
            Assert.IsFalse(Descendants(preview).Any(node => node.TypeName is "DoubleValueConverter" or "CommandParCalculatorViewModel"));
            Assert.AreEqual(6, preview.RowDefinitions.Count);
            Assert.AreEqual(10, preview.ColumnDefinitions.Count);
            Assert.IsTrue(preview.RowDefinitions.All(value => value == "*"));
            Assert.IsTrue(preview.ColumnDefinitions.All(value => value == "*"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [TestMethod]
    public Task ImagePreview_LiteralSourceLoadsOrFallsBackWithoutDynamicExecution()
        => RunPreviewOnUiThreadAsync(
            ImagePreview_LiteralSourceLoadsOrFallsBackWithoutDynamicExecutionCore,
            nameof(ImagePreview_LiteralSourceLoadsOrFallsBackWithoutDynamicExecution));

    private static void ImagePreview_LiteralSourceLoadsOrFallsBackWithoutDynamicExecutionCore()
    {
        _ = System.Reflection.Assembly.Load("AA98_AvlnCodeStudio.UI");
        AxamlPreviewNode loaded = new AxamlPreviewService().Parse(
            "<Image xmlns='https://github.com/avaloniaui' Source='avares://AA98_AvlnCodeStudio.UI/Assets/Icons/workspace-open.png' />");
        AxamlPreviewControl loadedPreview = new() { PreviewNode = loaded };
        Assert.IsNotNull(loadedPreview.GetLogicalDescendants().OfType<Image>().Single().Source);

        AxamlPreviewNode projectAsset = new AxamlPreviewService().Parse(
            "<Image xmlns='https://github.com/avaloniaui' Source='/Assets/Icons/workspace-open.png' />");
        AxamlPreviewControl projectAssetPreview = new() { PreviewNode = projectAsset };
        Assert.IsNotNull(projectAssetPreview.GetLogicalDescendants().OfType<Image>().Single().Source);

        AxamlPreviewNode missing = new AxamlPreviewService().Parse(
            "<Image xmlns='https://github.com/avaloniaui' Source='/Assets/Icons/missing.png' />");
        AxamlPreviewControl missingPreview = new() { PreviewNode = missing };
        Assert.IsTrue(missingPreview.GetLogicalDescendants().OfType<TextBlock>()
            .Any(item => item.Text?.Contains("only valid literal sources") == true));

        foreach (string source in new[]
        {
            "{Binding Logo}",
            "{StaticResource Logo}",
            "{DynamicResource Logo}",
            "https://example.invalid/image.png",
            "file:///C:/Windows/win.ini",
            "custom://Example/Assets/logo.png",
            "avares://Sample/Assets/../Secrets/logo.png",
        })
        {
            AxamlPreviewNode dynamic = new AxamlPreviewService().Parse(
                $"<Image xmlns='https://github.com/avaloniaui' Source='{source}' />");
            AxamlPreviewControl preview = new() { PreviewNode = dynamic };
            Assert.IsTrue(preview.GetLogicalDescendants().OfType<TextBlock>()
                .Any(item => item.Text?.Contains("only valid literal sources") == true));
            Assert.AreEqual(source, dynamic.Properties["Source"]);
        }
    }

    private static System.Collections.Generic.IEnumerable<AxamlPreviewNode> Descendants(AxamlPreviewNode node) =>
        new[] { node }.Concat(node.Children.SelectMany(Descendants));
}
