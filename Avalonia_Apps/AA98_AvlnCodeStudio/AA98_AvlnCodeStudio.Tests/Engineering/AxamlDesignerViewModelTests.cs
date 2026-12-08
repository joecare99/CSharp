using AA98_AvlnCodeStudio.AxamlDesigner.UI.ViewModels;
using AA98_AvlnCodeStudio.Model.Workspaces;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Property.Editor;
using Property.Editor.Avalonia;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class AxamlDesignerViewModelTests
{
    [TestMethod]
    public void CaretSelection_UsesInnermostElementAndPreservesSource()
    {
        const string markup = "<UserControl xmlns='https://github.com/avaloniaui'>\r\n"
            + " <StackPanel><Button Content='a > b' /><TextBlock>hello</TextBlock></StackPanel>\r\n"
            + "</UserControl>";
        AxamlDesignerViewModel viewModel = new();
        int changes = 0;
        viewModel.MarkupChanged += (_, _) => changes++;
        viewModel.LoadMarkup(markup);

        viewModel.SelectAtCaret(markup, markup.IndexOf("a > b", StringComparison.Ordinal));
        Assert.AreEqual("Button", viewModel.SelectedNode?.TypeName);
        Assert.IsTrue(viewModel.PropertyProvider.Properties.Any(property => property.Name == "Content"));

        viewModel.SelectAtCaret(markup, markup.IndexOf("hello", StringComparison.Ordinal));
        Assert.AreEqual("TextBlock", viewModel.SelectedNode?.TypeName);
        viewModel.SelectAtCaret(markup, markup.IndexOf("</StackPanel>", StringComparison.Ordinal));
        Assert.AreEqual("StackPanel", viewModel.SelectedNode?.TypeName);
        Assert.AreEqual(0, changes);
    }

    [TestMethod]
    public void CaretSelection_IgnoresStaleInvalidAndUnmappedMarkup()
    {
        const string markup = "<UserControl xmlns='https://github.com/avaloniaui'>"
            + "<UserControl.Resources><ResourceDictionary /></UserControl.Resources>"
            + "<Button /></UserControl>";
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(markup);
        viewModel.SelectAtCaret(markup, markup.IndexOf("<Button", StringComparison.Ordinal));
        AxamlPreviewNode? selected = viewModel.SelectedNode;
        Assert.AreEqual("Button", selected?.TypeName);

        viewModel.SelectAtCaret(markup, markup.IndexOf("ResourceDictionary", StringComparison.Ordinal));
        Assert.AreSame(selected, viewModel.SelectedNode);
        viewModel.SelectAtCaret(markup + " ", 0);
        Assert.AreSame(selected, viewModel.SelectedNode);

        viewModel.LoadMarkup("<UserControl><Button");
        AxamlPreviewNode? recoveredSelection = viewModel.SelectedNode;
        viewModel.SelectAtCaret("<UserControl><Button", 2);
        Assert.AreSame(recoveredSelection, viewModel.SelectedNode);
    }

    [TestMethod]
    public void CaretSelection_RespectsBoundariesAndReloadedMarkup()
    {
        const string markup = " \n<StackPanel><Button /><TextBlock /></StackPanel> ";
        AxamlDesignerViewModel viewModel = new();
        int changes = 0;
        viewModel.MarkupChanged += (_, _) => changes++;
        viewModel.LoadMarkup(markup);
        int button = markup.IndexOf("<Button", StringComparison.Ordinal);
        int textBlock = markup.IndexOf("<TextBlock", StringComparison.Ordinal);

        viewModel.SelectAtCaret(markup, button);
        Assert.AreEqual("Button", viewModel.SelectedNode?.TypeName);
        Assert.IsTrue(viewModel.IsSelectionInMarkup(markup));
        viewModel.SelectAtCaret(markup, textBlock - 1);
        Assert.AreEqual("Button", viewModel.SelectedNode?.TypeName);
        viewModel.SelectAtCaret(markup, textBlock);
        Assert.AreEqual("TextBlock", viewModel.SelectedNode?.TypeName);
        AxamlPreviewNode? selected = viewModel.SelectedNode;
        foreach (int offset in new[] { -1, 0, markup.Length, markup.Length + 1 })
        {
            viewModel.SelectAtCaret(markup, offset);
            Assert.AreSame(selected, viewModel.SelectedNode);
        }

        string edited = markup.Replace("<Button />", "<Button Width='20' />", StringComparison.Ordinal);
        Assert.IsFalse(viewModel.IsSelectionInMarkup(edited));
        viewModel.LoadMarkup(edited);
        viewModel.SelectAtCaret(markup, button);
        viewModel.SelectAtCaret(edited, edited.IndexOf("<Button", StringComparison.Ordinal));
        Assert.AreEqual("Button", viewModel.SelectedNode?.TypeName);
        Assert.IsTrue(viewModel.IsSelectionInMarkup(edited));
        viewModel.LoadMarkup("<StackPanel><Button");
        Assert.IsFalse(viewModel.IsSelectionInMarkup("<StackPanel><Button"));
        Assert.AreEqual(0, changes);
    }

    [TestMethod]
    public void DesignerViewModel_ApplyUndoRedo_PublishesUpdatedMarkup()
    {
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup(
            "<UserControl xmlns='https://github.com/avaloniaui'><StackPanel><TextBlock Text='Before' /></StackPanel></UserControl>");
        viewModel.SelectedNode = viewModel.PreviewRoot?.Children[0];
        viewModel.SelectedProperty = "Text";
        viewModel.SelectedValue = "After & updated";

        viewModel.ApplySelectedValueCommand.Execute(null);

        Assert.IsNotNull(publishedMarkup);
        StringAssert.Contains(publishedMarkup, "Text='After &amp; updated'");
        Assert.IsTrue(viewModel.CanUndo);
        viewModel.UndoCommand.Execute(null);
        StringAssert.Contains(publishedMarkup, "Text='Before'");
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(publishedMarkup, "Text='After &amp; updated'");
        Assert.IsFalse(string.IsNullOrWhiteSpace(viewModel.StatusText));
    }

    [TestMethod]
    public async Task NumericUpDownValueAndToggleSwitchContent_AreEditableAndUndoable()
    {
        const string markup = "<StackPanel xmlns='https://github.com/avaloniaui'>"
            + "<NumericUpDown Value='12.5' /><ToggleSwitch Content='Alerts' /></StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(markup);

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var numericValue = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Value");
        Assert.IsTrue(numericValue.TrySetValue("14.75"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("14.75", viewModel.PreviewRoot!.Children[0].Properties["Value"]);

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        var toggleContent = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Content");
        Assert.IsTrue(toggleContent.TrySetValue("Notifications"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Notifications", viewModel.PreviewRoot.Children[1].Text);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Alerts", viewModel.PreviewRoot!.Children[1].Text);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("12.5", viewModel.PreviewRoot!.Children[0].Properties["Value"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("14.75", viewModel.PreviewRoot!.Children[0].Properties["Value"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Notifications", viewModel.PreviewRoot!.Children[1].Text);
    }

    [TestMethod]
    public async Task NumericUpDownIncrement_RequiresPositiveValueAndSupportsUndoRedo()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<NumericUpDown xmlns='https://github.com/avaloniaui' Increment='0.5' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var increment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Increment");

        Assert.IsFalse(increment.TrySetValue("0"));
        Assert.IsTrue(viewModel.HasInvalidPropertyDraft);
        Assert.IsTrue(increment.TrySetValue("2.5"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2.5", viewModel.PreviewRoot!.Properties["Increment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0.5", viewModel.PreviewRoot!.Properties["Increment"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2.5", viewModel.PreviewRoot!.Properties["Increment"]);
    }

    [TestMethod]
    public async Task NumericUpDownOptions_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<NumericUpDown xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        foreach ((string propertyName, string value, string invalidValue) in new[]
        {
            ("AllowSpin", "False", "enabled"),
            ("ShowButtonSpinner", "False", "enabled"),
            ("ClipValueToMinMax", "True", "enabled"),
            ("ButtonSpinnerLocation", "Left", "Top"),
            ("TextAlignment", "Center", "Baseline"),
            ("ParsingNumberStyle", "Integer", "AllowHexSpecifier"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsFalse(property.TrySetValue(invalidValue), propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["AllowSpin"]);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["ShowButtonSpinner"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["ClipValueToMinMax"]);
        Assert.AreEqual("Left", viewModel.PreviewRoot.Properties["ButtonSpinnerLocation"]);
        Assert.AreEqual("Center", viewModel.PreviewRoot.Properties["TextAlignment"]);
        Assert.AreEqual("Integer", viewModel.PreviewRoot.Properties["ParsingNumberStyle"]);
        for (int index = 0; index < 6; index++)
        {
            viewModel.UndoCommand.Execute(null);
        }

        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("AllowSpin"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ShowButtonSpinner"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ClipValueToMinMax"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ButtonSpinnerLocation"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("TextAlignment"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ParsingNumberStyle"));
        for (int index = 0; index < 6; index++)
        {
            viewModel.RedoCommand.Execute(null);
        }

        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["AllowSpin"]);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["ShowButtonSpinner"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["ClipValueToMinMax"]);
        Assert.AreEqual("Left", viewModel.PreviewRoot.Properties["ButtonSpinnerLocation"]);
        Assert.AreEqual("Center", viewModel.PreviewRoot.Properties["TextAlignment"]);
        Assert.AreEqual("Integer", viewModel.PreviewRoot.Properties["ParsingNumberStyle"]);
    }

    [TestMethod]
    public async Task NumericUpDownMargin_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<NumericUpDown xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var margin = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Margin");

        Assert.IsTrue(margin.TrySetValue("3,4"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("3,4", viewModel.PreviewRoot!.Properties["Margin"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("Margin"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("3,4", viewModel.PreviewRoot!.Properties["Margin"]);
    }

    [TestMethod]
    public async Task NumericUpDownAlignment_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<NumericUpDown xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var horizontal = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "HorizontalAlignment");
        var vertical = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "VerticalAlignment");

        Assert.IsTrue(horizontal.TrySetValue("Right"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(vertical.TrySetValue("Center"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["HorizontalAlignment"]);
        Assert.AreEqual("Center", viewModel.PreviewRoot.Properties["VerticalAlignment"]);

        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("VerticalAlignment"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("HorizontalAlignment"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["HorizontalAlignment"]);
        Assert.AreEqual("Center", viewModel.PreviewRoot.Properties["VerticalAlignment"]);
    }

    [TestMethod]
    public async Task SliderTickSettings_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Slider xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var frequency = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TickFrequency");
        var snap = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsSnapToTickEnabled");
        var placement = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TickPlacement");

        Assert.IsTrue(frequency.TrySetValue("5"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(snap.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(placement.TrySetValue("Outside"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("5", viewModel.PreviewRoot!.Properties["TickFrequency"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["IsSnapToTickEnabled"]);
        Assert.AreEqual("Outside", viewModel.PreviewRoot.Properties["TickPlacement"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("TickPlacement"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("IsSnapToTickEnabled"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("TickFrequency"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Outside", viewModel.PreviewRoot!.Properties["TickPlacement"]);
    }

    [TestMethod]
    public async Task RangeControlDisplayFlags_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<StackPanel xmlns='https://github.com/avaloniaui'><ProgressBar /><Slider /></StackPanel>");

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var showProgressText = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "ShowProgressText");
        Assert.IsTrue(showProgressText.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        var reverseDirection = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsDirectionReversed");
        Assert.IsTrue(reverseDirection.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("True", viewModel.PreviewRoot.Children[0].Properties["ShowProgressText"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Children[1].Properties["IsDirectionReversed"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Children[1].Properties.ContainsKey("IsDirectionReversed"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Children[0].Properties.ContainsKey("ShowProgressText"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Children[1].Properties["IsDirectionReversed"]);
    }

    [TestMethod]
    public async Task TextBoxIsReadOnlySourceValue_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' IsReadOnly='True' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var isReadOnly = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsReadOnly");

        Assert.IsTrue(isReadOnly.TrySetValue(false));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsReadOnly"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsReadOnly"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsReadOnly"]);
    }

    [TestMethod]
    public async Task NumericAndProgressFormats_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<StackPanel xmlns='https://github.com/avaloniaui'><NumericUpDown FormatString='N2' /><ProgressBar /></StackPanel>");

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var numericFormat = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FormatString");
        Assert.IsTrue(numericFormat.TrySetValue("F1"));
        await viewModel.PropertyProvider.ApplyAsync();

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        var progressFormat = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "ProgressTextFormat");
        Assert.IsTrue(progressFormat.TrySetValue("{1:0.0}%"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("F1", viewModel.PreviewRoot.Children[0].Properties["FormatString"]);
        Assert.AreEqual("{}{1:0.0}%", viewModel.PreviewRoot.Children[1].Properties["ProgressTextFormat"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Children[1].Properties.ContainsKey("ProgressTextFormat"));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("N2", viewModel.PreviewRoot.Children[0].Properties["FormatString"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("{}{1:0.0}%", viewModel.PreviewRoot.Children[1].Properties["ProgressTextFormat"]);
    }

    [TestMethod]
    public async Task ComboBoxPlaceholder_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ComboBox xmlns='https://github.com/avaloniaui' PlaceholderText='Choose an option' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var placeholder = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "PlaceholderText");

        Assert.IsTrue(placeholder.TrySetValue("Select a value"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Select a value", viewModel.PreviewRoot!.Properties["PlaceholderText"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Choose an option", viewModel.PreviewRoot!.Properties["PlaceholderText"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Select a value", viewModel.PreviewRoot!.Properties["PlaceholderText"]);
    }

    [TestMethod]
    public async Task ProgressBarValue_RejectsNonFiniteDraftAndSupportsUndoRedo()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ProgressBar xmlns='https://github.com/avaloniaui' Value='25.5' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var value = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Value");

        Assert.IsFalse(value.TrySetValue("NaN"));
        Assert.IsTrue(viewModel.HasInvalidPropertyDraft);
        Assert.IsTrue(value.TrySetValue("42.5"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("42.5", viewModel.PreviewRoot!.Properties["Value"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("25.5", viewModel.PreviewRoot!.Properties["Value"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("42.5", viewModel.PreviewRoot!.Properties["Value"]);
    }

    [TestMethod]
    public async Task SliderValue_RejectsNonFiniteDraftAndSupportsUndoRedo()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Slider xmlns='https://github.com/avaloniaui' Value='25.5' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var value = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Value");

        Assert.IsFalse(value.TrySetValue("Infinity"));
        Assert.IsTrue(viewModel.HasInvalidPropertyDraft);
        Assert.IsTrue(value.TrySetValue("42.5"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("42.5", viewModel.PreviewRoot!.Properties["Value"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("25.5", viewModel.PreviewRoot!.Properties["Value"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("42.5", viewModel.PreviewRoot!.Properties["Value"]);
    }

    [TestMethod]
    public async Task RepeatButton_PaletteAndLiteralEditsPreserveSourceAndUndoRedo()
    {
        const string original = "<av:StackPanel xmlns:av='https://github.com/avaloniaui'><!--keep--></av:StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        string? markup = null;
        viewModel.MarkupChanged += (_, e) => markup = e.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddRepeatButtonCommand.Execute(null);
        string inserted = markup!;
        StringAssert.Contains(inserted, "<!--keep-->");
        StringAssert.Contains(inserted, "<av:RepeatButton />");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, markup);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(inserted, markup);

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        var width = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Width");
        Assert.IsFalse(width.TrySetValue("Infinity"));
        Assert.IsFalse(width.TrySetValue("-1"));
        Assert.IsTrue(width.TrySetValue("42.5"));
        await viewModel.PropertyProvider.ApplyAsync();
        StringAssert.Contains(markup, "Width=\"42.5\"");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(inserted, markup);
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(markup, "Width=\"42.5\"");
        string resized = markup!;
        var content = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Content");
        Assert.IsTrue(content.TrySetValue("More & more"));
        await viewModel.PropertyProvider.ApplyAsync();
        StringAssert.Contains(markup, "Content=\"More &amp; more\"");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(resized, markup);
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(markup, "Content=\"More &amp; more\"");
    }

    [TestMethod]
    public async Task ToggleButton_PaletteAndPropertiesPreserveSourceAndUndoRedo()
    {
        const string original = "<av:StackPanel xmlns:av='https://github.com/avaloniaui'><!--keep--></av:StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        string? markup = null;
        viewModel.MarkupChanged += (_, e) => markup = e.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddToggleButtonCommand.Execute(null);
        string inserted = markup!;
        StringAssert.Contains(inserted, "<!--keep-->");
        StringAssert.Contains(inserted, "<av:ToggleButton />");

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, markup);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(inserted, markup);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        var isChecked = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsChecked");
        Assert.IsFalse(isChecked.TrySetValue("sometimes"));
        Assert.IsTrue(isChecked.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("True", viewModel.SelectedNode!.Properties["IsChecked"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(inserted, markup);
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(markup, "IsChecked=\"True\"");

        viewModel.LoadMarkup("<ToggleButton IsChecked='{Binding Busy}' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        isChecked = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsChecked");
        Assert.IsFalse(isChecked.TrySetValue("False"));

        viewModel.LoadMarkup("<Border><TextBlock /></Border>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddToggleButtonCommand.Execute(null);
        Assert.AreEqual("TextBlock", viewModel.PreviewRoot!.Children.Single().TypeName);
        Assert.IsFalse(viewModel.CanUndo);
    }

    [TestMethod]
    public async Task ProgressBarIndeterminate_RequiresBooleanAndSupportsUndoRedo()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ProgressBar xmlns='https://github.com/avaloniaui' IsIndeterminate='False' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var indeterminate = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsIndeterminate");

        Assert.IsFalse(indeterminate.TrySetValue("sometimes"));
        Assert.IsTrue(viewModel.HasInvalidPropertyDraft);
        Assert.IsTrue(indeterminate.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsIndeterminate"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsIndeterminate"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsIndeterminate"]);
    }

    [TestMethod]
    public async Task RangeControlOrientation_AppliesAndSupportsUndoRedo()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel xmlns='https://github.com/avaloniaui'><Slider /><ProgressBar /></StackPanel>");

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var sliderOrientation = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Orientation");
        Assert.IsTrue(sliderOrientation.TrySetValue("Vertical"));
        await viewModel.PropertyProvider.ApplyAsync();

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        var progressOrientation = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Orientation");
        Assert.IsTrue(progressOrientation.TrySetValue("Vertical"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Vertical", viewModel.PreviewRoot.Children[0].Properties["Orientation"]);
        Assert.AreEqual("Vertical", viewModel.PreviewRoot.Children[1].Properties["Orientation"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Children[1].Properties.ContainsKey("Orientation"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Children[0].Properties.ContainsKey("Orientation"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Vertical", viewModel.PreviewRoot.Children[0].Properties["Orientation"]);
    }

    [TestMethod]
    public async Task PanelAndRangeOrientation_EditorPreservesAmbiguityAndHistory()
    {
        foreach (string type in new[] { "StackPanel", "Slider", "ProgressBar" })
        {
            string original = $"<{type} />";
            AxamlDesignerViewModel editable = new();
            string? published = null;
            editable.MarkupChanged += (_, args) => published = args.Markup;
            editable.LoadMarkup(original);
            editable.SelectedNode = editable.PreviewRoot;
            var orientation = editable.PropertyProvider.Properties.Single(row => row.Name == "Orientation");
            Assert.IsFalse(orientation.TrySetValue("99"), type);
            Assert.IsFalse(orientation.TrySetValue("1"), type);
            Assert.IsTrue(orientation.TrySetValue(type == "StackPanel" ? "Horizontal" : "Vertical"), type);
            await editable.PropertyProvider.ApplyAsync();
            string edited = published!;
            editable.UndoCommand.Execute(null);
            Assert.AreEqual(original, published, type);
            editable.RedoCommand.Execute(null);
            Assert.AreEqual(edited, published, type);

            foreach (string source in new[]
            {
                $"<{type} xmlns:a='https://github.com/avaloniaui' a:Orientation='Horizontal' />",
                $"<{type} xmlns:e='urn:foreign' Orientation='Horizontal' e:Orientation='Vertical' />",
                $"<{type} Orientation='Horizontal'><{type}.Orientation>Vertical</{type}.Orientation></{type}>",
                $"<{type} Orientation='{{Binding Direction}}' />",
            })
            {
                AxamlDesignerViewModel viewModel = new();
                string? changed = null;
                viewModel.MarkupChanged += (_, args) => changed = args.Markup;
                viewModel.LoadMarkup(source);
                viewModel.SelectedNode = viewModel.PreviewRoot;
                var row = viewModel.PropertyProvider.Properties.Single(property => property.Name == "Orientation");
                Assert.IsFalse(row.IsEditable, source);
                Assert.IsFalse(row.TrySetValue("Vertical"), source);
                await viewModel.PropertyProvider.DiscardAsync();
                var width = viewModel.PropertyProvider.Properties.Single(property => property.Name == "Width");
                Assert.IsTrue(width.TrySetValue("40"), source);
                await viewModel.PropertyProvider.ApplyAsync();
                string modified = changed!;
                Assert.AreEqual(source.Replace(" />", "/>", StringComparison.Ordinal),
                    modified.Replace(" Width=\"40\"", string.Empty, StringComparison.Ordinal)
                        .Replace(" />", "/>", StringComparison.Ordinal), source);
                viewModel.UndoCommand.Execute(null);
                Assert.AreEqual(source, changed, source);
                viewModel.RedoCommand.Execute(null);
                Assert.AreEqual(modified, changed, source);
            }
        }
    }

    [TestMethod]
    public async Task RangeControlBounds_AreEditableAndUndoable()
    {
        foreach (string controlType in new[] { "NumericUpDown", "ProgressBar", "Slider" })
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup($"<{controlType} xmlns='https://github.com/avaloniaui' Minimum='10' Maximum='80' />");
            viewModel.SelectedNode = viewModel.PreviewRoot;

            var minimum = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Minimum");
            var maximum = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Maximum");
            Assert.IsTrue(minimum.TrySetValue("12.5"), $"{controlType}.Minimum");
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.IsTrue(maximum.TrySetValue("90.5"), $"{controlType}.Maximum");
            await viewModel.PropertyProvider.ApplyAsync();

            Assert.AreEqual("12.5", viewModel.PreviewRoot!.Properties["Minimum"], $"{controlType}.Minimum");
            Assert.AreEqual("90.5", viewModel.PreviewRoot.Properties["Maximum"], $"{controlType}.Maximum");
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("80", viewModel.PreviewRoot!.Properties["Maximum"], $"{controlType}.Maximum undo");
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("10", viewModel.PreviewRoot!.Properties["Minimum"], $"{controlType}.Minimum undo");
            viewModel.RedoCommand.Execute(null);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual("12.5", viewModel.PreviewRoot!.Properties["Minimum"], $"{controlType}.Minimum redo");
            Assert.AreEqual("90.5", viewModel.PreviewRoot.Properties["Maximum"], $"{controlType}.Maximum redo");
        }
    }

    [TestMethod]
    public async Task SelectorControlCheckedStates_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<StackPanel xmlns='https://github.com/avaloniaui'><CheckBox /><RadioButton /><ToggleSwitch /></StackPanel>");

        for (int index = 0; index < viewModel.PreviewRoot!.Children.Count; index++)
        {
            viewModel.SelectedNode = viewModel.PreviewRoot.Children[index];
            var isChecked = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsChecked");
            Assert.IsTrue(isChecked.TrySetValue(true));
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.AreEqual("True", viewModel.PreviewRoot.Children[index].Properties["IsChecked"]);
        }

        for (int index = viewModel.PreviewRoot.Children.Count - 1; index >= 0; index--)
        {
            viewModel.UndoCommand.Execute(null);
            Assert.IsFalse(viewModel.PreviewRoot.Children[index].Properties.ContainsKey("IsChecked"));
        }

        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Children[0].Properties["IsChecked"]);
    }

    [TestMethod]
    public async Task SelectorControlAppearance_IsEditableAndUndoable()
    {
        foreach (string controlType in new[] { "CheckBox", "RadioButton", "ToggleSwitch" })
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup(
                $"<{controlType} xmlns='https://github.com/avaloniaui' Background='Red' CornerRadius='2' />");
            viewModel.SelectedNode = viewModel.PreviewRoot;
            var background = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Background");
            var cornerRadius = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "CornerRadius");

            Assert.IsTrue(background.TrySetValue("Blue"));
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.IsTrue(cornerRadius.TrySetValue("6,4,2,8"));
            await viewModel.PropertyProvider.ApplyAsync();

            Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"], controlType);
            Assert.AreEqual("6,4,2,8", viewModel.PreviewRoot.Properties["CornerRadius"], controlType);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["CornerRadius"], controlType);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("Red", viewModel.PreviewRoot!.Properties["Background"], controlType);
            viewModel.RedoCommand.Execute(null);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"], controlType);
            Assert.AreEqual("6,4,2,8", viewModel.PreviewRoot.Properties["CornerRadius"], controlType);
        }
    }

    [TestMethod]
    public async Task RangeAndComboAppearance_IsEditableAndUndoable()
    {
        foreach (string controlType in new[] { "ComboBox", "NumericUpDown", "ProgressBar", "Slider" })
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup(
                $"<{controlType} xmlns='https://github.com/avaloniaui' Background='Red' CornerRadius='2' />");
            viewModel.SelectedNode = viewModel.PreviewRoot;
            var background = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Background");
            var cornerRadius = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "CornerRadius");

            Assert.IsTrue(background.TrySetValue("Blue"));
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.IsTrue(cornerRadius.TrySetValue("6,4,2,8"));
            await viewModel.PropertyProvider.ApplyAsync();

            Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"], controlType);
            Assert.AreEqual("6,4,2,8", viewModel.PreviewRoot.Properties["CornerRadius"], controlType);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["CornerRadius"], controlType);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("Red", viewModel.PreviewRoot!.Properties["Background"], controlType);
            viewModel.RedoCommand.Execute(null);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"], controlType);
            Assert.AreEqual("6,4,2,8", viewModel.PreviewRoot.Properties["CornerRadius"], controlType);
        }
    }

    [TestMethod]
    public async Task CheckBoxThreeState_IsBooleanEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<CheckBox xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var threeState = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsThreeState");

        Assert.IsTrue(threeState.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsThreeState"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("IsThreeState"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsThreeState"]);
    }

    [TestMethod]
    public async Task ToggleSwitchThreeState_IsBooleanEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ToggleSwitch xmlns='https://github.com/avaloniaui' IsThreeState='False' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var threeState = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsThreeState");

        Assert.IsTrue(threeState.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsThreeState"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["IsThreeState"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["IsThreeState"]);
    }

    [TestMethod]
    public async Task ToggleSwitchOnOffContent_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ToggleSwitch xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var onContent = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "OnContent");
        Assert.IsTrue(onContent.TrySetValue("Available"));
        await viewModel.PropertyProvider.ApplyAsync();
        var offContent = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "OffContent");
        Assert.IsTrue(offContent.TrySetValue("Unavailable"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Available", viewModel.PreviewRoot!.Properties["OnContent"]);
        Assert.AreEqual("Unavailable", viewModel.PreviewRoot.Properties["OffContent"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("OffContent"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("OnContent"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Available", viewModel.PreviewRoot.Properties["OnContent"]);
    }

    [TestMethod]
    public async Task RadioButtonGroupName_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<RadioButton xmlns='https://github.com/avaloniaui' GroupName='Before' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var groupName = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "GroupName");

        Assert.IsTrue(groupName.TrySetValue("Options"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Options", viewModel.PreviewRoot!.Properties["GroupName"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Before", viewModel.PreviewRoot!.Properties["GroupName"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Options", viewModel.PreviewRoot!.Properties["GroupName"]);
    }

    [TestMethod]
    public async Task TextBoxInputConstraints_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' MaxLength='40' AcceptsReturn='False' TextAlignment='Left' TextWrapping='NoWrap' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var maxLength = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "MaxLength");
        Assert.IsTrue(maxLength.TrySetValue("120"));
        await viewModel.PropertyProvider.ApplyAsync();
        var acceptsReturn = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "AcceptsReturn");
        Assert.IsTrue(acceptsReturn.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();
        var alignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextAlignment");
        Assert.IsTrue(alignment.TrySetValue("Center"));
        await viewModel.PropertyProvider.ApplyAsync();
        var wrapping = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextWrapping");
        Assert.IsTrue(wrapping.TrySetValue("Wrap"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("120", viewModel.PreviewRoot!.Properties["MaxLength"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["AcceptsReturn"]);
        Assert.AreEqual("Center", viewModel.PreviewRoot.Properties["TextAlignment"]);
        Assert.AreEqual("Wrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("NoWrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Left", viewModel.PreviewRoot.Properties["TextAlignment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["AcceptsReturn"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("40", viewModel.PreviewRoot.Properties["MaxLength"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("120", viewModel.PreviewRoot.Properties["MaxLength"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Center", viewModel.PreviewRoot.Properties["TextAlignment"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Wrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
    }

    [TestMethod]
    public async Task TextBoxAlignment_Aa05SourceBaselineAndHistoryArePreserved()
    {
        const string baseline = "<TextBox Grid.Row='1' Margin='5,2,5,2' Text='{Binding Memory}' TextAlignment='Right' TextWrapping='Wrap' />";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(baseline);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var alignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextAlignment");
        Assert.IsTrue(alignment.TrySetValue("Center"));
        await viewModel.PropertyProvider.ApplyAsync();
        string edited = baseline.Replace("TextAlignment='Right'", "TextAlignment='Center'", StringComparison.Ordinal);
        Assert.AreEqual(edited, published);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(baseline, published);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);

        const string external = "<TextBox Text='{Binding Memory}' TextAlignment='{DynamicResource Alignment}' />";
        viewModel.LoadMarkup(external);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        alignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextAlignment");
        Assert.IsFalse(alignment.TrySetValue("Left"));
        Assert.IsFalse(viewModel.UndoCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task TextBlockTextAlignment_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Align me' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var alignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextAlignment");

        Assert.IsTrue(alignment.TrySetValue("Right"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["TextAlignment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("TextAlignment"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Right", viewModel.PreviewRoot.Properties["TextAlignment"]);
    }

    [TestMethod]
    public async Task ButtonDefaultAndCancel_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button xmlns='https://github.com/avaloniaui' Content='Dialog action' IsDefault='False' IsCancel='False' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var isDefault = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsDefault");
        Assert.IsTrue(isDefault.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();
        var isCancel = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsCancel");
        Assert.IsTrue(isCancel.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsDefault"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["IsCancel"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["IsCancel"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["IsDefault"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["IsDefault"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["IsCancel"]);
    }

    [TestMethod]
    public async Task CommandParameter_IsEditableAndUndoableForButtonAndMenuItem()
    {
        (string Markup, string InitialValue)[] cases =
        [
            ("<Button xmlns='https://github.com/avaloniaui' Command='{Binding SaveCommand}' CommandParameter='DocumentId' />", "DocumentId"),
            ("<RepeatButton xmlns='https://github.com/avaloniaui' Command='{Binding NextCommand}' CommandParameter='Next' />", "Next"),
            ("<CheckBox xmlns='https://github.com/avaloniaui' Command='{Binding SaveCommand}' CommandParameter='RememberMe' />", "RememberMe"),
            ("<Menu xmlns='https://github.com/avaloniaui'><MenuItem Command='{Binding OpenCommand}' CommandParameter='ProjectPath' /></Menu>", "ProjectPath"),
            ("<RadioButton xmlns='https://github.com/avaloniaui' Command='{Binding SelectCommand}' CommandParameter='Personal' />", "Personal"),
            ("<ToggleSwitch xmlns='https://github.com/avaloniaui' Command='{Binding ToggleCommand}' CommandParameter='Notifications' />", "Notifications"),
        ];

        foreach ((string markup, string initialValue) in cases)
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup(markup);
            viewModel.SelectedNode = viewModel.PreviewRoot!.TypeName == "Menu"
                ? viewModel.PreviewRoot.Children.Single()
                : viewModel.PreviewRoot;
            AxamlPropertyRowViewModel commandParameter = viewModel.PropertyRows.Single(
                static row => row.Name == "CommandParameter");

            Assert.IsTrue(commandParameter.TrySetValue("UpdatedValue"));
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.AreEqual("UpdatedValue", viewModel.SelectedNode!.Properties["CommandParameter"]);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(initialValue,
                AxamlPropertyValueValidator.Describe(viewModel.SelectedNode, "CommandParameter").Value);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual("UpdatedValue", viewModel.SelectedNode.Properties["CommandParameter"]);
        }
    }

    [TestMethod]
    public async Task ButtonAppearance_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Button xmlns='https://github.com/avaloniaui' Background='Red' BorderBrush='Black' BorderThickness='1' CornerRadius='2' Foreground='White' Padding='2' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var background = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Background");
        var borderBrush = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "BorderBrush");
        var borderThickness = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "BorderThickness");
        var cornerRadius = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "CornerRadius");
        var foreground = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Foreground");
        var padding = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Padding");

        Assert.IsTrue(background.TrySetValue("Blue"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(borderBrush.TrySetValue("Green"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(foreground.TrySetValue("Yellow"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(padding.TrySetValue("8,4"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(borderThickness.TrySetValue("3"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(cornerRadius.TrySetValue("6,4,2,8"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"]);
        Assert.AreEqual("Green", viewModel.PreviewRoot.Properties["BorderBrush"]);
        Assert.AreEqual("Yellow", viewModel.PreviewRoot.Properties["Foreground"]);
        Assert.AreEqual("8,4", viewModel.PreviewRoot.Properties["Padding"]);
        Assert.AreEqual("3", viewModel.PreviewRoot.Properties["BorderThickness"]);
        Assert.AreEqual("6,4,2,8", viewModel.PreviewRoot.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot!.Properties["BorderThickness"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["Padding"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("White", viewModel.PreviewRoot!.Properties["Foreground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Black", viewModel.PreviewRoot!.Properties["BorderBrush"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Red", viewModel.PreviewRoot!.Properties["Background"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"]);
        Assert.AreEqual("Green", viewModel.PreviewRoot.Properties["BorderBrush"]);
        Assert.AreEqual("Yellow", viewModel.PreviewRoot.Properties["Foreground"]);
        Assert.AreEqual("8,4", viewModel.PreviewRoot.Properties["Padding"]);
        Assert.AreEqual("3", viewModel.PreviewRoot.Properties["BorderThickness"]);
        Assert.AreEqual("6,4,2,8", viewModel.PreviewRoot.Properties["CornerRadius"]);
    }

    [TestMethod]
    public async Task ButtonTypography_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Button xmlns='https://github.com/avaloniaui' FontSize='12' FontStyle='Normal' FontWeight='Normal' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontSize = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontSize");
        var fontStyle = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontStyle");
        var fontWeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontWeight");

        Assert.IsTrue(fontSize.TrySetValue("18"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(fontStyle.TrySetValue("Italic"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(fontWeight.TrySetValue("SemiBold"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("18", viewModel.PreviewRoot!.Properties["FontSize"]);
        Assert.AreEqual("Italic", viewModel.PreviewRoot.Properties["FontStyle"]);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot!.Properties["FontWeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot!.Properties["FontStyle"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("12", viewModel.PreviewRoot!.Properties["FontSize"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("18", viewModel.PreviewRoot!.Properties["FontSize"]);
        Assert.AreEqual("Italic", viewModel.PreviewRoot.Properties["FontStyle"]);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
    }

    [TestMethod]
    public async Task LabelTypography_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Label xmlns='https://github.com/avaloniaui' FontSize='12' FontStyle='Normal' FontWeight='Normal' Foreground='Black' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontSize = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontSize");
        var fontStyle = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontStyle");
        var fontWeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontWeight");
        var foreground = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Foreground");

        Assert.IsTrue(fontSize.TrySetValue("18"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(fontStyle.TrySetValue("Italic"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(fontWeight.TrySetValue("SemiBold"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(foreground.TrySetValue("Blue"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("18", viewModel.PreviewRoot!.Properties["FontSize"]);
        Assert.AreEqual("Italic", viewModel.PreviewRoot.Properties["FontStyle"]);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
        Assert.AreEqual("Blue", viewModel.PreviewRoot.Properties["Foreground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Black", viewModel.PreviewRoot!.Properties["Foreground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot!.Properties["FontWeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot!.Properties["FontStyle"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("12", viewModel.PreviewRoot!.Properties["FontSize"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("18", viewModel.PreviewRoot!.Properties["FontSize"]);
        Assert.AreEqual("Italic", viewModel.PreviewRoot.Properties["FontStyle"]);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
        Assert.AreEqual("Blue", viewModel.PreviewRoot.Properties["Foreground"]);
    }

    [TestMethod]
    public async Task TreeViewFontFamily_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TreeView xmlns='https://github.com/avaloniaui' FontFamily='Arial' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontFamily = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontFamily");

        Assert.IsTrue(fontFamily.TrySetValue("DejaVu Sans"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("DejaVu Sans", viewModel.PreviewRoot!.Properties["FontFamily"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Arial", viewModel.PreviewRoot!.Properties["FontFamily"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("DejaVu Sans", viewModel.PreviewRoot!.Properties["FontFamily"]);
    }

    [TestMethod]
    public async Task TextBlockFontFamily_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' FontFamily='Arial' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontFamily = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontFamily");

        Assert.IsTrue(fontFamily.TrySetValue("DejaVu Sans"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("DejaVu Sans", viewModel.PreviewRoot!.Properties["FontFamily"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Arial", viewModel.PreviewRoot!.Properties["FontFamily"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("DejaVu Sans", viewModel.PreviewRoot!.Properties["FontFamily"]);
    }

    [TestMethod]
    public async Task RectangleFill_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Rectangle xmlns='https://github.com/avaloniaui' Fill='Red' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fill = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Fill");

        Assert.IsTrue(fill.TrySetValue("CornflowerBlue"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("CornflowerBlue", viewModel.PreviewRoot!.Properties["Fill"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Red", viewModel.PreviewRoot!.Properties["Fill"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("CornflowerBlue", viewModel.PreviewRoot!.Properties["Fill"]);
    }

    [TestMethod]
    public async Task LineStartPoint_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Line xmlns='https://github.com/avaloniaui' StartPoint='0,0' EndPoint='80,40' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var startPoint = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "StartPoint");

        Assert.IsTrue(startPoint.TrySetValue("5.5,10"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("5.5,10", viewModel.PreviewRoot!.Properties["StartPoint"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0,0", viewModel.PreviewRoot!.Properties["StartPoint"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("5.5,10", viewModel.PreviewRoot!.Properties["StartPoint"]);
    }

    [TestMethod]
    public async Task PolygonPoints_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Polygon xmlns='https://github.com/avaloniaui' Points='40,0 80,60 0,60' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var points = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Points");

        Assert.IsTrue(points.TrySetValue("50,0 80,70 0,70"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("50,0 80,70 0,70", viewModel.PreviewRoot!.Properties["Points"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("40,0 80,60 0,60", viewModel.PreviewRoot!.Properties["Points"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("50,0 80,70 0,70", viewModel.PreviewRoot!.Properties["Points"]);
    }

    [TestMethod]
    public async Task LabelTextLayout_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Label xmlns='https://github.com/avaloniaui' LineHeight='12' MaxLines='1' TextAlignment='Left' TextTrimming='None' TextWrapping='Wrap' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var lineHeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "LineHeight");
        var maxLines = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "MaxLines");
        var alignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextAlignment");
        var trimming = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextTrimming");
        var wrapping = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextWrapping");

        Assert.IsTrue(lineHeight.TrySetValue("24"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(maxLines.TrySetValue("3"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(alignment.TrySetValue("Right"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(trimming.TrySetValue("CharacterEllipsis"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(wrapping.TrySetValue("NoWrap"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("24", viewModel.PreviewRoot!.Properties["LineHeight"]);
        Assert.AreEqual("3", viewModel.PreviewRoot.Properties["MaxLines"]);
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["TextAlignment"]);
        Assert.AreEqual("CharacterEllipsis", viewModel.PreviewRoot.Properties["TextTrimming"]);
        Assert.AreEqual("NoWrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Wrap", viewModel.PreviewRoot!.Properties["TextWrapping"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("None", viewModel.PreviewRoot!.Properties["TextTrimming"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Left", viewModel.PreviewRoot!.Properties["TextAlignment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot!.Properties["MaxLines"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("12", viewModel.PreviewRoot!.Properties["LineHeight"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("24", viewModel.PreviewRoot!.Properties["LineHeight"]);
        Assert.AreEqual("3", viewModel.PreviewRoot.Properties["MaxLines"]);
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["TextAlignment"]);
        Assert.AreEqual("CharacterEllipsis", viewModel.PreviewRoot.Properties["TextTrimming"]);
        Assert.AreEqual("NoWrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
    }

    [TestMethod]
    public async Task ContentControlAppearance_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<ContentControl xmlns='https://github.com/avaloniaui' Background='White' BorderBrush='Black' BorderThickness='1' CornerRadius='2' FontSize='12' FontStyle='Normal' FontWeight='Normal' Foreground='White' Padding='3' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        (string Name, string Value, string InitialValue)[] edits =
        [
            ("Background", "AliceBlue", "White"),
            ("BorderBrush", "Blue", "Black"),
            ("BorderThickness", "1,2,3,4", "1"),
            ("CornerRadius", "4,2,4,2", "2"),
            ("FontSize", "18", "12"),
            ("FontStyle", "Italic", "Normal"),
            ("FontWeight", "SemiBold", "Normal"),
            ("Foreground", "Yellow", "White"),
            ("Padding", "6,3", "3"),
        ];

        foreach (var (name, value, _) in edits)
        {
            var property = viewModel.PropertyProvider.Properties.Single(item => item.Name == name);
            Assert.IsTrue(property.TrySetValue(value), name);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        foreach (var (name, value, _) in edits)
        {
            Assert.AreEqual(value, viewModel.PreviewRoot!.Properties[name]);
        }

        for (int index = edits.Length - 1; index >= 0; index--)
        {
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(edits[index].InitialValue, viewModel.PreviewRoot!.Properties[edits[index].Name]);
        }

        foreach (var (name, value, _) in edits)
        {
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual(value, viewModel.PreviewRoot!.Properties[name]);
        }
    }

    [TestMethod]
    public async Task ListBoxSelectedIndex_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<ListBox xmlns='https://github.com/avaloniaui' SelectedIndex='0'><TextBlock Text='First' /><TextBlock Text='Second' /></ListBox>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectedIndex = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedIndex");

        Assert.IsTrue(selectedIndex.TrySetValue("1"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("1", viewModel.PreviewRoot!.Properties["SelectedIndex"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0", viewModel.PreviewRoot.Properties["SelectedIndex"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot.Properties["SelectedIndex"]);
    }

    [TestMethod]
    public async Task ComboBoxSelectedIndex_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<ComboBox xmlns='https://github.com/avaloniaui' SelectedIndex='0'><TextBlock Text='First' /><TextBlock Text='Second' /></ComboBox>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectedIndex = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedIndex");

        Assert.IsTrue(selectedIndex.TrySetValue("1"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("1", viewModel.PreviewRoot!.Properties["SelectedIndex"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0", viewModel.PreviewRoot.Properties["SelectedIndex"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot.Properties["SelectedIndex"]);
    }

    [TestMethod]
    public async Task DatePickerSelectedDate_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<DatePicker xmlns='https://github.com/avaloniaui' SelectedDate='2024-02-28' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectedDate = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedDate");

        Assert.IsTrue(selectedDate.TrySetValue("2024-02-29"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2024-02-29", viewModel.PreviewRoot!.Properties["SelectedDate"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2024-02-28", viewModel.PreviewRoot.Properties["SelectedDate"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2024-02-29", viewModel.PreviewRoot.Properties["SelectedDate"]);
    }

    [TestMethod]
    public async Task CalendarDatePickerSelectedDate_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<CalendarDatePicker xmlns='https://github.com/avaloniaui' SelectedDate='2024-02-28' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectedDate = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedDate");

        Assert.IsTrue(selectedDate.TrySetValue("2024-02-29"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2024-02-29", viewModel.PreviewRoot!.Properties["SelectedDate"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2024-02-28", viewModel.PreviewRoot.Properties["SelectedDate"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2024-02-29", viewModel.PreviewRoot.Properties["SelectedDate"]);
    }

    [TestMethod]
    public async Task CalendarDatePickerPlaceholderSettings_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<CalendarDatePicker xmlns='https://github.com/avaloniaui' PlaceholderText='Choose a day' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var floatingPlaceholder = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "UseFloatingPlaceholder");
        var placeholderForeground = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "PlaceholderForeground");

        Assert.IsTrue(floatingPlaceholder.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(placeholderForeground.TrySetValue("DarkGray"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["UseFloatingPlaceholder"]);
        Assert.AreEqual("DarkGray", viewModel.PreviewRoot.Properties["PlaceholderForeground"]);

        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("PlaceholderForeground"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("UseFloatingPlaceholder"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["UseFloatingPlaceholder"]);
        Assert.AreEqual("DarkGray", viewModel.PreviewRoot.Properties["PlaceholderForeground"]);
    }

    [TestMethod]
    public async Task DatePickerVisibility_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<DatePicker xmlns='https://github.com/avaloniaui' DayVisible='True' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var dayVisible = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "DayVisible");

        Assert.IsTrue(dayVisible.TrySetValue("False"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["DayVisible"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["DayVisible"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["DayVisible"]);
    }

    [TestMethod]
    public async Task DatePickerFormats_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<DatePicker xmlns='https://github.com/avaloniaui' DayFormat='d' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var dayFormat = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "DayFormat");

        Assert.IsTrue(dayFormat.TrySetValue("dd"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("dd", viewModel.PreviewRoot!.Properties["DayFormat"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("d", viewModel.PreviewRoot.Properties["DayFormat"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("dd", viewModel.PreviewRoot.Properties["DayFormat"]);
    }

    [TestMethod]
    public async Task DatePickerYearRange_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<DatePicker xmlns='https://github.com/avaloniaui' MinYear='2020-01-01' MaxYear='2030-12-31' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var minYear = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "MinYear");

        Assert.IsTrue(minYear.TrySetValue("2021-01-01"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2021-01-01", viewModel.PreviewRoot!.Properties["MinYear"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2020-01-01", viewModel.PreviewRoot.Properties["MinYear"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2021-01-01", viewModel.PreviewRoot.Properties["MinYear"]);
    }

    [TestMethod]
    public async Task TimePickerSelectedTime_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TimePicker xmlns='https://github.com/avaloniaui' SelectedTime='09:15' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectedTime = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedTime");

        Assert.IsTrue(selectedTime.TrySetValue("09:30:45"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("09:30:45", viewModel.PreviewRoot!.Properties["SelectedTime"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("09:15", viewModel.PreviewRoot.Properties["SelectedTime"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("09:30:45", viewModel.PreviewRoot.Properties["SelectedTime"]);
    }

    [TestMethod]
    public async Task CalendarSelectedDate_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Calendar xmlns='https://github.com/avaloniaui' SelectedDate='2024-02-28' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectedDate = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedDate");

        Assert.IsTrue(selectedDate.TrySetValue("2024-02-29"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2024-02-29", viewModel.PreviewRoot!.Properties["SelectedDate"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2024-02-28", viewModel.PreviewRoot.Properties["SelectedDate"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2024-02-29", viewModel.PreviewRoot.Properties["SelectedDate"]);
    }

    [TestMethod]
    public async Task CalendarSelectionMode_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Calendar xmlns='https://github.com/avaloniaui' SelectionMode='SingleDate' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selectionMode = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectionMode");

        Assert.IsTrue(selectionMode.TrySetValue("MultipleRange"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("MultipleRange", viewModel.PreviewRoot!.Properties["SelectionMode"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("SingleDate", viewModel.PreviewRoot.Properties["SelectionMode"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("MultipleRange", viewModel.PreviewRoot.Properties["SelectionMode"]);
    }

    [TestMethod]
    public async Task CalendarDisplayMode_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Calendar xmlns='https://github.com/avaloniaui' DisplayMode='Month' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var displayMode = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "DisplayMode");

        Assert.IsTrue(displayMode.TrySetValue("Year"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Year", viewModel.PreviewRoot!.Properties["DisplayMode"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Month", viewModel.PreviewRoot.Properties["DisplayMode"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Year", viewModel.PreviewRoot.Properties["DisplayMode"]);
    }

    [TestMethod]
    public async Task SelectorDropdownState_IsEditableAndUndoable()
    {
        foreach (string typeName in new[] { "AutoCompleteBox", "ComboBox", "CalendarDatePicker" })
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup($"<{typeName} xmlns='https://github.com/avaloniaui' IsDropDownOpen='False' />");
            viewModel.SelectedNode = viewModel.PreviewRoot;
            var dropdown = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsDropDownOpen");

            Assert.IsTrue(dropdown.TrySetValue("True"), typeName);
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsDropDownOpen"], typeName);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual("False", viewModel.PreviewRoot.Properties["IsDropDownOpen"], typeName);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual("True", viewModel.PreviewRoot.Properties["IsDropDownOpen"], typeName);
        }
    }

    [TestMethod]
    public async Task ColorPickerColor_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ColorPicker xmlns='https://github.com/avaloniaui' Color='#FF112233' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var color = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Color");

        Assert.IsTrue(color.TrySetValue("#80445566"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("#80445566", viewModel.PreviewRoot!.Properties["Color"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("#FF112233", viewModel.PreviewRoot.Properties["Color"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("#80445566", viewModel.PreviewRoot.Properties["Color"]);
    }

    [TestMethod]
    public async Task AutoCompleteBoxText_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<AutoCompleteBox xmlns='https://github.com/avaloniaui' Text='Par' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var text = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Text");

        Assert.IsTrue(text.TrySetValue("Paris"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Paris", viewModel.PreviewRoot!.Properties["Text"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Par", viewModel.PreviewRoot.Properties["Text"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Paris", viewModel.PreviewRoot.Properties["Text"]);
    }

    [TestMethod]
    public async Task TabControlSelection_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<TabControl xmlns='https://github.com/avaloniaui' SelectedIndex='0'><TabItem Header='General' /><TabItem Header='Advanced' /></TabControl>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var selection = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "SelectedIndex");

        Assert.IsTrue(selection.TrySetValue("1"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("1", viewModel.PreviewRoot!.Properties["SelectedIndex"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0", viewModel.PreviewRoot.Properties["SelectedIndex"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot.Properties["SelectedIndex"]);
    }

    [TestMethod]
    public async Task TabItemHeader_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<TabControl xmlns='https://github.com/avaloniaui'><TabItem Header='General' /></TabControl>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        AxamlPropertyRowViewModel header = viewModel.PropertyRows.Single(static row => row.Name == "Header");

        Assert.IsTrue(header.TrySetValue("Configuration"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Configuration", viewModel.SelectedNode!.Properties["Header"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("General", viewModel.SelectedNode.Properties["Header"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Configuration", viewModel.SelectedNode.Properties["Header"]);
    }

    [TestMethod]
    public async Task MenuItemHeader_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Menu xmlns='https://github.com/avaloniaui'><MenuItem Header='File' /></Menu>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        AxamlPropertyRowViewModel header = viewModel.PropertyRows.Single(static row => row.Name == "Header");

        Assert.IsTrue(header.TrySetValue("Project"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Project", viewModel.SelectedNode!.Properties["Header"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("File", viewModel.SelectedNode.Properties["Header"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Project", viewModel.SelectedNode.Properties["Header"]);
    }

    [TestMethod]
    public async Task MenuItemIcon_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Menu xmlns='https://github.com/avaloniaui'><MenuItem Header='File' Icon='F' /></Menu>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        AxamlPropertyRowViewModel icon = viewModel.PropertyRows.Single(static row => row.Name == "Icon");

        Assert.IsTrue(icon.TrySetValue("P"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("P", viewModel.SelectedNode!.Properties["Icon"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("F", viewModel.SelectedNode.Properties["Icon"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("P", viewModel.SelectedNode.Properties["Icon"]);
    }

    [TestMethod]
    public async Task MenuItemCheckState_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Menu xmlns='https://github.com/avaloniaui'><MenuItem Header='File' ToggleType='None' HotKey='Ctrl+K' IsChecked='False' IsSubMenuOpen='False' StaysOpenOnClick='False' /></Menu>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        AxamlPropertyRowViewModel toggleType = viewModel.PropertyRows.Single(static row => row.Name == "ToggleType");
        AxamlPropertyRowViewModel hotKey = viewModel.PropertyRows.Single(static row => row.Name == "HotKey");
        AxamlPropertyRowViewModel groupName = viewModel.PropertyRows.Single(static row => row.Name == "GroupName");
        AxamlPropertyRowViewModel isChecked = viewModel.PropertyRows.Single(static row => row.Name == "IsChecked");
        AxamlPropertyRowViewModel isSubMenuOpen = viewModel.PropertyRows.Single(static row => row.Name == "IsSubMenuOpen");
        AxamlPropertyRowViewModel staysOpenOnClick = viewModel.PropertyRows.Single(static row => row.Name == "StaysOpenOnClick");

        Assert.IsTrue(toggleType.TrySetValue("CheckBox"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(hotKey.TrySetValue("Ctrl+Shift+Q"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(groupName.TrySetValue("QuickActions"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(isChecked.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(isSubMenuOpen.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(staysOpenOnClick.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("CheckBox", viewModel.SelectedNode!.Properties["ToggleType"]);
        Assert.AreEqual("Ctrl+Shift+Q", viewModel.SelectedNode.Properties["HotKey"]);
        Assert.AreEqual("QuickActions", viewModel.SelectedNode.Properties["GroupName"]);
        Assert.AreEqual("True", viewModel.SelectedNode.Properties["IsChecked"]);
        Assert.AreEqual("True", viewModel.SelectedNode.Properties["IsSubMenuOpen"]);
        Assert.AreEqual("True", viewModel.SelectedNode.Properties["StaysOpenOnClick"]);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.SelectedNode.Properties["StaysOpenOnClick"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.SelectedNode.Properties["IsSubMenuOpen"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.SelectedNode.Properties["IsChecked"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(
            string.Empty,
            AxamlPropertyValueValidator.Describe(viewModel.SelectedNode, "GroupName").Value);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Ctrl+K", AxamlPropertyValueValidator.Describe(viewModel.SelectedNode, "HotKey").Value);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("None", viewModel.SelectedNode.Properties["ToggleType"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("CheckBox", viewModel.SelectedNode.Properties["ToggleType"]);
        Assert.AreEqual("Ctrl+Shift+Q", viewModel.SelectedNode.Properties["HotKey"]);
        Assert.AreEqual("QuickActions", viewModel.SelectedNode.Properties["GroupName"]);
        Assert.AreEqual("True", viewModel.SelectedNode.Properties["IsChecked"]);
        Assert.AreEqual("True", viewModel.SelectedNode.Properties["IsSubMenuOpen"]);
        Assert.AreEqual("True", viewModel.SelectedNode.Properties["StaysOpenOnClick"]);
    }

    [TestMethod]
    public async Task BorderAppearance_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Border xmlns='https://github.com/avaloniaui' BorderBrush='Black' CornerRadius='2' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var borderBrush = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "BorderBrush");
        var cornerRadius = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "CornerRadius");

        Assert.IsTrue(borderBrush.TrySetValue("Purple"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(cornerRadius.TrySetValue("12,4,8,2"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Purple", viewModel.PreviewRoot!.Properties["BorderBrush"]);
        Assert.AreEqual("12,4,8,2", viewModel.PreviewRoot.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Black", viewModel.PreviewRoot.Properties["BorderBrush"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Purple", viewModel.PreviewRoot!.Properties["BorderBrush"]);
        Assert.AreEqual("12,4,8,2", viewModel.PreviewRoot.Properties["CornerRadius"]);
    }

    [TestMethod]
    public async Task TextBlockFontStyle_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Style me' FontStyle='Normal' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontStyle = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontStyle");

        Assert.IsTrue(fontStyle.TrySetValue("Italic"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Italic", viewModel.PreviewRoot!.Properties["FontStyle"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot.Properties["FontStyle"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Italic", viewModel.PreviewRoot.Properties["FontStyle"]);
    }

    [TestMethod]
    public async Task TextBlockFontWeight_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Weight me' FontWeight='Normal' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontWeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontWeight");

        Assert.IsTrue(fontWeight.TrySetValue("SemiBold"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot!.Properties["FontWeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot.Properties["FontWeight"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
    }

    [TestMethod]
    public async Task TextBlockWrappingAndForeground_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Style me' TextWrapping='Wrap' Foreground='Red' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var wrapping = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextWrapping");
        Assert.IsTrue(wrapping.TrySetValue("NoWrap"));
        await viewModel.PropertyProvider.ApplyAsync();
        var foreground = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Foreground");
        Assert.IsTrue(foreground.TrySetValue("Blue"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("NoWrap", viewModel.PreviewRoot!.Properties["TextWrapping"]);
        Assert.AreEqual("Blue", viewModel.PreviewRoot.Properties["Foreground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Red", viewModel.PreviewRoot.Properties["Foreground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Wrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("NoWrap", viewModel.PreviewRoot.Properties["TextWrapping"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Blue", viewModel.PreviewRoot.Properties["Foreground"]);
    }

    [TestMethod]
    public async Task TextBlockWrapping_DefaultBaselineAndLiteralSurviveUndoRedo()
    {
        const string markup = "<TextBlock xmlns='https://github.com/avaloniaui' Text='Example' />";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var wrapping = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextWrapping");
        Assert.IsTrue(wrapping.TrySetValue("Wrap"));
        await viewModel.PropertyProvider.ApplyAsync();
        StringAssert.Contains(published!, "TextWrapping=\"Wrap\"");
        Assert.AreEqual("Wrap", viewModel.PreviewRoot!.Properties["TextWrapping"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(markup, published);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("TextWrapping"));
        Assert.AreEqual("NoWrap", AxamlPropertyValueValidator.Describe(viewModel.PreviewRoot, "TextWrapping").Value);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Wrap", viewModel.PreviewRoot!.Properties["TextWrapping"]);

        const string literal = "<TextBlock xmlns='https://github.com/avaloniaui' TextWrapping='NoWrap' />";
        viewModel.LoadMarkup(literal);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("NoWrap", viewModel.PreviewRoot!.Properties["TextWrapping"]);
        wrapping = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextWrapping");
        Assert.IsTrue(wrapping.TrySetValue("Wrap"));
        await viewModel.PropertyProvider.ApplyAsync();
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(literal, published);
    }

    [TestMethod]
    public async Task TextBoxForeground_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' Text='Read-only preview' Foreground='Red' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var foreground = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Foreground");

        Assert.IsTrue(foreground.TrySetValue("Blue"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Foreground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Red", viewModel.PreviewRoot.Properties["Foreground"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Blue", viewModel.PreviewRoot.Properties["Foreground"]);
    }

    [TestMethod]
    public async Task TextBoxBackgroundAndPadding_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' Background='Red' BorderBrush='Black' Padding='2' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var background = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Background");
        var borderBrush = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "BorderBrush");
        var padding = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Padding");

        Assert.IsTrue(background.TrySetValue("Blue"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(borderBrush.TrySetValue("Green"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(padding.TrySetValue("8,4"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"]);
        Assert.AreEqual("Green", viewModel.PreviewRoot.Properties["BorderBrush"]);
        Assert.AreEqual("8,4", viewModel.PreviewRoot.Properties["Padding"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["Padding"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Black", viewModel.PreviewRoot!.Properties["BorderBrush"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Red", viewModel.PreviewRoot!.Properties["Background"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Blue", viewModel.PreviewRoot!.Properties["Background"]);
        Assert.AreEqual("Green", viewModel.PreviewRoot.Properties["BorderBrush"]);
        Assert.AreEqual("8,4", viewModel.PreviewRoot.Properties["Padding"]);
    }

    [TestMethod]
    public async Task TextBoxFrame_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<TextBox xmlns='https://github.com/avaloniaui' BorderThickness='1' CornerRadius='2' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var borderThickness = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "BorderThickness");
        var cornerRadius = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "CornerRadius");

        Assert.IsTrue(borderThickness.TrySetValue("2,3"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(cornerRadius.TrySetValue("1,2,3,4"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("2,3", viewModel.PreviewRoot!.Properties["BorderThickness"]);
        Assert.AreEqual("1,2,3,4", viewModel.PreviewRoot.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot!.Properties["BorderThickness"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2,3", viewModel.PreviewRoot!.Properties["BorderThickness"]);
        Assert.AreEqual("1,2,3,4", viewModel.PreviewRoot.Properties["CornerRadius"]);
    }

    [TestMethod]
    public async Task TextBoxFontStyleAndWeight_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' FontStyle='Normal' FontWeight='Normal' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontStyle = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontStyle");
        var fontWeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontWeight");

        Assert.IsTrue(fontStyle.TrySetValue("Italic"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(fontWeight.TrySetValue("SemiBold"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("Italic", viewModel.PreviewRoot!.Properties["FontStyle"]);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot.Properties["FontWeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Normal", viewModel.PreviewRoot.Properties["FontStyle"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Italic", viewModel.PreviewRoot.Properties["FontStyle"]);
        Assert.AreEqual("SemiBold", viewModel.PreviewRoot.Properties["FontWeight"]);
    }

    [TestMethod]
    public async Task TextBoxFontSizeAndControlAlignment_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' FontSize='14' HorizontalAlignment='Stretch' VerticalAlignment='Stretch' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var fontSize = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FontSize");
        var horizontalAlignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "HorizontalAlignment");
        var verticalAlignment = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "VerticalAlignment");

        Assert.IsTrue(fontSize.TrySetValue("18"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(horizontalAlignment.TrySetValue("Right"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(verticalAlignment.TrySetValue("Bottom"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("18", viewModel.PreviewRoot!.Properties["FontSize"]);
        Assert.AreEqual("Right", viewModel.PreviewRoot.Properties["HorizontalAlignment"]);
        Assert.AreEqual("Bottom", viewModel.PreviewRoot.Properties["VerticalAlignment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Stretch", viewModel.PreviewRoot.Properties["VerticalAlignment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Stretch", viewModel.PreviewRoot.Properties["HorizontalAlignment"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("14", viewModel.PreviewRoot.Properties["FontSize"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("18", viewModel.PreviewRoot.Properties["FontSize"]);
        Assert.AreEqual("Right", viewModel.PreviewRoot.Properties["HorizontalAlignment"]);
        Assert.AreEqual("Bottom", viewModel.PreviewRoot.Properties["VerticalAlignment"]);
    }

    [TestMethod]
    public async Task ControlSizeProperties_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<NumericUpDown xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        foreach ((string propertyName, string value) in new[]
        {
            ("Width", "200"),
            ("Height", "60"),
            ("MinWidth", "40"),
            ("MaxWidth", "120"),
            ("MinHeight", "20"),
            ("MaxHeight", "80"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        Assert.AreEqual("200", viewModel.PreviewRoot!.Properties["Width"]);
        Assert.AreEqual("60", viewModel.PreviewRoot.Properties["Height"]);
        Assert.AreEqual("40", viewModel.PreviewRoot!.Properties["MinWidth"]);
        Assert.AreEqual("120", viewModel.PreviewRoot.Properties["MaxWidth"]);
        Assert.AreEqual("20", viewModel.PreviewRoot.Properties["MinHeight"]);
        Assert.AreEqual("80", viewModel.PreviewRoot.Properties["MaxHeight"]);

        for (int index = 0; index < 6; index++)
        {
            viewModel.UndoCommand.Execute(null);
        }

        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("Width"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("Height"));
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("MinWidth"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("MaxWidth"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("MinHeight"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("MaxHeight"));

        for (int index = 0; index < 6; index++)
        {
            viewModel.RedoCommand.Execute(null);
        }

        Assert.AreEqual("200", viewModel.PreviewRoot!.Properties["Width"]);
        Assert.AreEqual("60", viewModel.PreviewRoot.Properties["Height"]);
        Assert.AreEqual("40", viewModel.PreviewRoot!.Properties["MinWidth"]);
        Assert.AreEqual("120", viewModel.PreviewRoot.Properties["MaxWidth"]);
        Assert.AreEqual("20", viewModel.PreviewRoot.Properties["MinHeight"]);
        Assert.AreEqual("80", viewModel.PreviewRoot.Properties["MaxHeight"]);
    }

    [TestMethod]
    public async Task WrapPanelOrientation_AmbiguousSourcesRemainUnchangedDuringOtherEdits()
    {
        foreach (string markup in new[]
        {
            "<WrapPanel xmlns:a='https://github.com/avaloniaui' a:Orientation='Vertical' />",
            "<WrapPanel xmlns:e='urn:foreign' e:Orientation='{Binding Direction}' />",
            "<WrapPanel xmlns:e='urn:foreign' Orientation='Vertical' e:Orientation='Horizontal' />",
            "<WrapPanel Orientation='Vertical' WrapPanel.Orientation='Horizontal' />",
            "<WrapPanel Orientation='Vertical'><WrapPanel.Orientation>Horizontal</WrapPanel.Orientation></WrapPanel>",
            "<WrapPanel Orientation='Vertical'><Other.Orientation>Horizontal</Other.Orientation></WrapPanel>",
            "<WrapPanel Orientation='{Binding Direction}' />",
        })
        {
            AxamlDesignerViewModel viewModel = new();
            string? published = null;
            viewModel.MarkupChanged += (_, args) => published = args.Markup;
            viewModel.LoadMarkup(markup);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            Assert.IsTrue(viewModel.PropertyProvider.Properties.Any(row => row.Name == "Orientation"), markup);
            var orientation = viewModel.PropertyProvider.Properties.Single(row => row.Name == "Orientation");
            Assert.IsFalse(orientation.IsEditable, markup);
            Assert.IsFalse(orientation.TrySetValue("Horizontal"), markup);
            Assert.ThrowsExactly<InvalidOperationException>(() => viewModel.PropertyProvider.ApplyAsync(), markup);
            Assert.IsNull(published, markup);
            await viewModel.PropertyProvider.DiscardAsync();

            var spacing = viewModel.PropertyProvider.Properties.Single(row => row.Name == "ItemSpacing");
            Assert.IsTrue(spacing.TrySetValue("4"), markup);
            await viewModel.PropertyProvider.ApplyAsync();
            string edited = published!;
            Assert.IsNotNull(edited, markup);
            Assert.AreEqual(
                markup.Replace(" />", "/>", StringComparison.Ordinal),
                edited.Replace(" ItemSpacing=\"4\"", string.Empty, StringComparison.Ordinal)
                    .Replace(" />", "/>", StringComparison.Ordinal));
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(markup, published);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual(edited, published);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(markup, published);
        }
    }

    [TestMethod]
    public async Task WrapPanelOrientation_DefaultAndEditSupportUndoRedo()
    {
        const string markup = "<WrapPanel xmlns='https://github.com/avaloniaui' />";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var orientation = viewModel.PropertyProvider.Properties.Single(row => row.Name == "Orientation");
        Assert.AreEqual("Horizontal", AxamlPropertyValueValidator.Describe(viewModel.PreviewRoot!, "Orientation").Value);
        Assert.IsFalse(orientation.TrySetValue("99"));
        Assert.IsTrue(orientation.TrySetValue("Vertical"));
        await viewModel.PropertyProvider.ApplyAsync();
        string edited = published!;
        Assert.AreEqual("Vertical", viewModel.PreviewRoot!.Properties["Orientation"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(markup, published);
        Assert.AreEqual("Horizontal", AxamlPropertyValueValidator.Describe(viewModel.PreviewRoot!, "Orientation").Value);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);
        Assert.AreEqual("Vertical", viewModel.PreviewRoot!.Properties["Orientation"]);
    }

    [TestMethod]
    public async Task WrapPanelLayoutOptions_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<WrapPanel xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        foreach ((string propertyName, string value) in new[]
        {
            ("ItemSpacing", "4"),
            ("LineSpacing", "6"),
            ("ItemWidth", "40"),
            ("ItemHeight", "20"),
            ("ItemsAlignment", "Center"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        foreach ((string property, string expected) in new[]
        {
            ("ItemSpacing", "4"),
            ("LineSpacing", "6"),
            ("ItemWidth", "40"),
            ("ItemHeight", "20"),
            ("ItemsAlignment", "Center"),
        })
        {
            Assert.AreEqual(expected, viewModel.PreviewRoot!.Properties[property], property);
        }

        for (int index = 0; index < 5; index++)
        {
            viewModel.UndoCommand.Execute(null);
        }

        foreach (string property in new[] { "ItemSpacing", "LineSpacing", "ItemWidth", "ItemHeight", "ItemsAlignment" })
        {
            Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey(property), property);
        }

        for (int index = 0; index < 5; index++)
        {
            viewModel.RedoCommand.Execute(null);
        }

        Assert.AreEqual("Center", viewModel.PreviewRoot!.Properties["ItemsAlignment"]);
        Assert.AreEqual("4", viewModel.PreviewRoot.Properties["ItemSpacing"]);
    }

    [TestMethod]
    public async Task StackPanelSpacing_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel xmlns='https://github.com/avaloniaui' Spacing='2' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var spacing = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Spacing");

        Assert.IsFalse(spacing.TrySetValue("-1"));
        Assert.IsTrue(spacing.TrySetValue("8"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("8", viewModel.PreviewRoot!.Properties["Spacing"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["Spacing"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("8", viewModel.PreviewRoot!.Properties["Spacing"]);
    }

    [TestMethod]
    public async Task DockPanelLayoutOptions_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<DockPanel xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        foreach ((string propertyName, string value) in new[]
        {
            ("HorizontalSpacing", "4"),
            ("VerticalSpacing", "6"),
            ("LastChildFill", "False"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        Assert.AreEqual("4", viewModel.PreviewRoot!.Properties["HorizontalSpacing"]);
        Assert.AreEqual("6", viewModel.PreviewRoot.Properties["VerticalSpacing"]);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["LastChildFill"]);
        for (int index = 0; index < 3; index++)
        {
            viewModel.UndoCommand.Execute(null);
        }
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("HorizontalSpacing"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("VerticalSpacing"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("LastChildFill"));
        for (int index = 0; index < 3; index++)
        {
            viewModel.RedoCommand.Execute(null);
        }
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["LastChildFill"]);
    }

    [TestMethod]
    public async Task DockPanelChildPlacement_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<DockPanel xmlns='https://github.com/avaloniaui'><Button DockPanel.Dock='Top' /></DockPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        var placement = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "DockPanel.Dock");

        Assert.IsTrue(placement.TrySetValue("Right"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Right", viewModel.SelectedNode!.Properties["DockPanel.Dock"]);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Top", viewModel.SelectedNode!.Properties["DockPanel.Dock"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Right", viewModel.SelectedNode!.Properties["DockPanel.Dock"]);
    }

    [TestMethod]
    public async Task GridCellPlacement_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Grid xmlns='https://github.com/avaloniaui' RowDefinitions='*,*' ColumnDefinitions='*,*'>"
            + "<Button Grid.Row='0' Grid.Column='0' /><TextBlock Grid.Row='1' Grid.Column='1' /></Grid>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var row = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Grid.Row");

        Assert.IsTrue(row.TrySetValue("1"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("1", viewModel.SelectedNode!.Properties["Grid.Row"]);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0", viewModel.SelectedNode!.Properties["Grid.Row"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.SelectedNode!.Properties["Grid.Row"]);
    }

    [TestMethod]
    public async Task GridCellSpan_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Grid xmlns='https://github.com/avaloniaui' RowDefinitions='*,*' ColumnDefinitions='*,*'>"
            + "<Button Grid.Row='0' Grid.Column='0' /><TextBlock Grid.Row='1' Grid.Column='1' /></Grid>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var columnSpan = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "Grid.ColumnSpan");

        Assert.IsTrue(columnSpan.TrySetValue("2"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2", viewModel.SelectedNode!.Properties["Grid.ColumnSpan"]);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("1", AxamlPropertyValueValidator.Describe(viewModel.SelectedNode!, "Grid.ColumnSpan").Value);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.SelectedNode!.Properties["Grid.ColumnSpan"]);
    }

    [TestMethod]
    public async Task UniformGridSpacing_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<UniformGrid xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        foreach ((string propertyName, string value) in new[]
        {
            ("RowSpacing", "3"),
            ("ColumnSpacing", "5"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        Assert.AreEqual("3", viewModel.PreviewRoot!.Properties["RowSpacing"]);
        Assert.AreEqual("5", viewModel.PreviewRoot.Properties["ColumnSpacing"]);
        viewModel.UndoCommand.Execute(null);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("RowSpacing"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ColumnSpacing"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("3", viewModel.PreviewRoot!.Properties["RowSpacing"]);
        Assert.AreEqual("5", viewModel.PreviewRoot.Properties["ColumnSpacing"]);
    }

    [TestMethod]
    public async Task TextBoxAutomationHelpText_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<TextBox xmlns='https://github.com/avaloniaui' AutomationProperties.HelpText='Password input; characters are masked.' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var helpText = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "AutomationProperties.HelpText");
        Assert.IsTrue(helpText.TrySetValue("Password input."));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Password input.", viewModel.PreviewRoot!.Properties["AutomationProperties.HelpText"]);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(
            "Password input; characters are masked.",
            viewModel.PreviewRoot!.Properties["AutomationProperties.HelpText"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Password input.", viewModel.PreviewRoot!.Properties["AutomationProperties.HelpText"]);
    }

    [TestMethod]
    public async Task TextBoxAutomationName_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<TextBox xmlns='https://github.com/avaloniaui' AutomationProperties.Name='Session API key' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var name = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "AutomationProperties.Name");
        Assert.IsTrue(name.TrySetValue("Credential key"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Credential key", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
        Assert.IsFalse(viewModel.PreviewRoot.RenderProperties.ContainsKey("AutomationProperties.Name"));

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Session API key", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Credential key", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
    }

    [TestMethod]
    public async Task ComboBoxAutomationName_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<ComboBox xmlns='https://github.com/avaloniaui' AutomationProperties.Name='Inspect profile' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var name = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "AutomationProperties.Name");
        Assert.IsTrue(name.TrySetValue("Profile selector"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Profile selector", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
        Assert.IsFalse(viewModel.PreviewRoot.RenderProperties.ContainsKey("AutomationProperties.Name"));

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Inspect profile", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Profile selector", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
    }

    [TestMethod]
    public async Task ButtonAutomationName_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Button xmlns='https://github.com/avaloniaui' Content='x' AutomationProperties.Name='Close editor tab' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var name = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "AutomationProperties.Name");
        Assert.IsTrue(name.TrySetValue("Close tab"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Close tab", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
        Assert.IsFalse(viewModel.PreviewRoot.RenderProperties.ContainsKey("AutomationProperties.Name"));

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Close editor tab", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Close tab", viewModel.PreviewRoot!.Properties["AutomationProperties.Name"]);
    }

    [TestMethod]
    public async Task TextBlockAutomationLiveSetting_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<TextBlock xmlns='https://github.com/avaloniaui' AutomationProperties.LiveSetting='Polite' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var liveSetting = viewModel.PropertyProvider.Properties.Single(
            static property => property.Name == "AutomationProperties.LiveSetting");
        Assert.IsTrue(liveSetting.TrySetValue("Assertive"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Assertive", viewModel.PreviewRoot!.Properties["AutomationProperties.LiveSetting"]);
        Assert.IsFalse(viewModel.PreviewRoot.RenderProperties.ContainsKey("AutomationProperties.LiveSetting"));

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Polite", viewModel.PreviewRoot!.Properties["AutomationProperties.LiveSetting"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Assertive", viewModel.PreviewRoot!.Properties["AutomationProperties.LiveSetting"]);
    }

    [TestMethod]
    public async Task GridSpacing_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Grid xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        foreach ((string propertyName, string value) in new[]
        {
            ("RowSpacing", "2"),
            ("ColumnSpacing", "4"),
            ("ShowGridLines", "True"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["RowSpacing"]);
        Assert.AreEqual("4", viewModel.PreviewRoot.Properties["ColumnSpacing"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["ShowGridLines"]);
        for (int index = 0; index < 3; index++)
        {
            viewModel.UndoCommand.Execute(null);
        }
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("RowSpacing"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ColumnSpacing"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("ShowGridLines"));
        for (int index = 0; index < 3; index++)
        {
            viewModel.RedoCommand.Execute(null);
        }
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["RowSpacing"]);
        Assert.AreEqual("4", viewModel.PreviewRoot.Properties["ColumnSpacing"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["ShowGridLines"]);
    }

    [TestMethod]
    public async Task ClipToBounds_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button xmlns='https://github.com/avaloniaui' Content='Clipped' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var clipToBounds = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "ClipToBounds");
        Assert.IsTrue(clipToBounds.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["ClipToBounds"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("ClipToBounds"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["ClipToBounds"]);
    }

    [TestMethod]
    public async Task IsVisible_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button xmlns='https://github.com/avaloniaui' Content='Visibility' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var isVisible = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsVisible");
        Assert.IsTrue(isVisible.TrySetValue("False"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsVisible"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("IsVisible"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsVisible"]);
    }

    [TestMethod]
    public async Task IsEnabled_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button xmlns='https://github.com/avaloniaui' Content='Enabled state' IsEnabled='True' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var isEnabled = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "IsEnabled");
        Assert.AreEqual(true, isEnabled.Value);
        Assert.IsTrue(isEnabled.TrySetValue("False"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsEnabled"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["IsEnabled"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot!.Properties["IsEnabled"]);
    }

    [TestMethod]
    public async Task TreeViewCornerRadius_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TreeView xmlns='https://github.com/avaloniaui' CornerRadius='2' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var cornerRadius = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "CornerRadius");
        Assert.IsTrue(cornerRadius.TrySetValue("4,2,4,2"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("4,2,4,2", viewModel.PreviewRoot!.Properties["CornerRadius"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["CornerRadius"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("4,2,4,2", viewModel.PreviewRoot!.Properties["CornerRadius"]);
    }

    [TestMethod]
    public async Task ButtonContentAlignment_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button xmlns='https://github.com/avaloniaui' Content='Aligned' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var horizontal = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "HorizontalContentAlignment");
        var vertical = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "VerticalContentAlignment");

        Assert.IsTrue(horizontal.TrySetValue("Right"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(vertical.TrySetValue("Top"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["HorizontalContentAlignment"]);
        Assert.AreEqual("Top", viewModel.PreviewRoot.Properties["VerticalContentAlignment"]);

        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("VerticalContentAlignment"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("HorizontalContentAlignment"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Right", viewModel.PreviewRoot!.Properties["HorizontalContentAlignment"]);
        Assert.AreEqual("Top", viewModel.PreviewRoot.Properties["VerticalContentAlignment"]);
    }

    [TestMethod]
    public async Task TextBoxLineLimits_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' Text='Multiline' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var minLines = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "MinLines");
        var maxLines = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "MaxLines");

        Assert.IsTrue(minLines.TrySetValue("2"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(maxLines.TrySetValue("5"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["MinLines"]);
        Assert.AreEqual("5", viewModel.PreviewRoot.Properties["MaxLines"]);

        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("MaxLines"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("MinLines"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["MinLines"]);
        Assert.AreEqual("5", viewModel.PreviewRoot.Properties["MaxLines"]);
    }

    [TestMethod]
    public async Task TextBoxLineHeightAndFloatingPlaceholder_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' Text='Placeholder' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var lineHeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "LineHeight");
        var floatingPlaceholder = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "UseFloatingPlaceholder");

        Assert.IsTrue(lineHeight.TrySetValue("22"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.IsTrue(floatingPlaceholder.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("22", viewModel.PreviewRoot!.Properties["LineHeight"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["UseFloatingPlaceholder"]);

        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("UseFloatingPlaceholder"));
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("LineHeight"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("22", viewModel.PreviewRoot!.Properties["LineHeight"]);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["UseFloatingPlaceholder"]);
    }

    [TestMethod]
    public async Task TextBoxPlaceholderForeground_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' PlaceholderText='Enter a value' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var placeholderForeground = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "PlaceholderForeground");

        Assert.IsTrue(placeholderForeground.TrySetValue("DarkGray"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("DarkGray", viewModel.PreviewRoot!.Properties["PlaceholderForeground"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("PlaceholderForeground"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("DarkGray", viewModel.PreviewRoot!.Properties["PlaceholderForeground"]);
    }

    [TestMethod]
    public async Task SelectorAndNumericPlaceholderForeground_IsEditableAndUndoable()
    {
        foreach (string typeName in new[] { "AutoCompleteBox", "ComboBox", "NumericUpDown" })
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup($"<{typeName} xmlns='https://github.com/avaloniaui' />");
            viewModel.SelectedNode = viewModel.PreviewRoot;
            var placeholderForeground = viewModel.PropertyProvider.Properties.Single(
                static property => property.Name == "PlaceholderForeground");

            Assert.IsTrue(placeholderForeground.TrySetValue("DarkGray"), typeName);
            await viewModel.PropertyProvider.ApplyAsync();
            Assert.AreEqual("DarkGray", viewModel.PreviewRoot!.Properties["PlaceholderForeground"], typeName);
            viewModel.UndoCommand.Execute(null);
            Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("PlaceholderForeground"), typeName);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual("DarkGray", viewModel.PreviewRoot!.Properties["PlaceholderForeground"], typeName);
        }
    }

    [TestMethod]
    public async Task FlowDirection_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Direction' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var flowDirection = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "FlowDirection");

        Assert.IsTrue(flowDirection.TrySetValue("RightToLeft"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("RightToLeft", viewModel.PreviewRoot!.Properties["FlowDirection"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("FlowDirection"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("RightToLeft", viewModel.PreviewRoot!.Properties["FlowDirection"]);
    }

    [TestMethod]
    public async Task UseLayoutRounding_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button xmlns='https://github.com/avaloniaui' Content='Pixel aligned' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var useLayoutRounding = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "UseLayoutRounding");

        Assert.IsTrue(useLayoutRounding.TrySetValue("True"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["UseLayoutRounding"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("UseLayoutRounding"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["UseLayoutRounding"]);
    }

    [TestMethod]
    public async Task ScrollViewerVisibility_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<ScrollViewer xmlns='https://github.com/avaloniaui' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        foreach ((string propertyName, string value) in new[]
        {
            ("HorizontalScrollBarVisibility", "Hidden"),
            ("VerticalScrollBarVisibility", "Disabled"),
        })
        {
            var property = viewModel.PropertyProvider.Properties.Single(row => row.Name == propertyName);
            Assert.IsTrue(property.TrySetValue(value), propertyName);
            await viewModel.PropertyProvider.ApplyAsync();
        }

        Assert.AreEqual("Hidden", viewModel.PreviewRoot!.Properties["HorizontalScrollBarVisibility"]);
        Assert.AreEqual("Disabled", viewModel.PreviewRoot.Properties["VerticalScrollBarVisibility"]);
        viewModel.UndoCommand.Execute(null);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("HorizontalScrollBarVisibility"));
        Assert.IsFalse(viewModel.PreviewRoot.Properties.ContainsKey("VerticalScrollBarVisibility"));
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Hidden", viewModel.PreviewRoot!.Properties["HorizontalScrollBarVisibility"]);
        Assert.AreEqual("Disabled", viewModel.PreviewRoot.Properties["VerticalScrollBarVisibility"]);
    }

    [TestMethod]
    public async Task ViewboxStretchDirection_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Viewbox xmlns='https://github.com/avaloniaui'><TextBlock Text='Scale me' /></Viewbox>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var direction = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "StretchDirection");
        Assert.IsTrue(direction.TrySetValue("DownOnly"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("DownOnly", viewModel.PreviewRoot!.Properties["StretchDirection"]);
        viewModel.UndoCommand.Execute(null);
        Assert.IsFalse(viewModel.PreviewRoot!.Properties.ContainsKey("StretchDirection"));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("DownOnly", viewModel.PreviewRoot!.Properties["StretchDirection"]);
    }

    [TestMethod]
    public async Task TextBlockAndTextBoxOpacity_AreEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<StackPanel xmlns='https://github.com/avaloniaui'><TextBlock Opacity='1' /><TextBox Opacity='1' /></StackPanel>");

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        var textBlockOpacity = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Opacity");
        Assert.IsTrue(textBlockOpacity.TrySetValue("0.5"));
        await viewModel.PropertyProvider.ApplyAsync();

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[1];
        var textBoxOpacity = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Opacity");
        Assert.IsTrue(textBoxOpacity.TrySetValue("0.75"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("0.5", viewModel.PreviewRoot!.Children[0].Properties["Opacity"]);
        Assert.AreEqual("0.75", viewModel.PreviewRoot.Children[1].Properties["Opacity"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot!.Children[1].Properties["Opacity"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("1", viewModel.PreviewRoot!.Children[0].Properties["Opacity"]);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("0.5", viewModel.PreviewRoot!.Children[0].Properties["Opacity"]);
        Assert.AreEqual("0.75", viewModel.PreviewRoot.Children[1].Properties["Opacity"]);
    }

    [TestMethod]
    public async Task TextBlockLetterSpacing_EditingPreservesSourceAndHistory()
    {
        const string original = "<TextBlock LetterSpacing='02.50' />";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var spacing = viewModel.PropertyProvider.Properties.Single(row => row.Name == "LetterSpacing");
        Assert.IsFalse(spacing.TrySetValue("NaN"));
        Assert.IsFalse(spacing.TrySetValue("Infinity"));
        Assert.IsTrue(spacing.TrySetValue("-1.25"));
        await viewModel.PropertyProvider.ApplyAsync();
        string edited = published!;
        StringAssert.Contains(edited, "LetterSpacing='-1.25'");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, published);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);

        AxamlDesignerViewModel omitted = new();
        omitted.LoadMarkup("<TextBlock />");
        omitted.SelectedNode = omitted.PreviewRoot;
        var defaultSpacing = omitted.PropertyProvider.Properties.Single(row => row.Name == "LetterSpacing");
        Assert.IsTrue(defaultSpacing.TrySetValue("1.5"));
        await omitted.PropertyProvider.ApplyAsync();
        Assert.AreEqual("1.5", omitted.PreviewRoot!.Properties["LetterSpacing"]);
        omitted.UndoCommand.Execute(null);
        Assert.IsFalse(omitted.PreviewRoot!.Properties.ContainsKey("LetterSpacing"));
        omitted.RedoCommand.Execute(null);
        Assert.AreEqual("1.5", omitted.PreviewRoot!.Properties["LetterSpacing"]);

        foreach (string source in new[]
        {
            "<TextBlock LetterSpacing='{Binding Spacing}' />",
            "<TextBlock LetterSpacing='{StaticResource Spacing}' />",
            "<TextBlock LetterSpacing='{DynamicResource Spacing}' />",
            "<TextBlock xmlns:e='urn:foreign' LetterSpacing='3' e:LetterSpacing='2' />",
            "<TextBlock LetterSpacing='3'><TextBlock.LetterSpacing>2</TextBlock.LetterSpacing></TextBlock>",
        })
        {
            AxamlDesignerViewModel other = new();
            string? changed = null;
            other.MarkupChanged += (_, args) => changed = args.Markup;
            other.LoadMarkup(source);
            other.SelectedNode = other.PreviewRoot;
            var row = other.PropertyProvider.Properties.Single(property => property.Name == "LetterSpacing");
            Assert.IsFalse(row.IsEditable, source);
            Assert.IsFalse(row.TrySetValue("5"), source);
            await other.PropertyProvider.DiscardAsync();
            var width = other.PropertyProvider.Properties.Single(property => property.Name == "Width");
            Assert.IsTrue(width.TrySetValue("40"), source);
            await other.PropertyProvider.ApplyAsync();
            string modified = changed!;
            Assert.AreEqual(source.Replace(" />", "/>", StringComparison.Ordinal),
                modified.Replace(" Width=\"40\"", string.Empty, StringComparison.Ordinal)
                    .Replace(" />", "/>", StringComparison.Ordinal), source);
            other.UndoCommand.Execute(null);
            Assert.AreEqual(source, changed, source);
            other.RedoCommand.Execute(null);
            Assert.AreEqual(modified, changed, source);
        }
    }

    [TestMethod]
    public async Task TextBlockLineSpacing_EditingPreservesSourceAndHistory()
    {
        const string original = "<TextBlock LineSpacing='02.50' />";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var spacing = viewModel.PropertyProvider.Properties.Single(row => row.Name == "LineSpacing");
        Assert.IsFalse(spacing.TrySetValue("-1"));
        Assert.IsFalse(spacing.TrySetValue("NaN"));
        Assert.IsTrue(spacing.TrySetValue("4.25"));
        await viewModel.PropertyProvider.ApplyAsync();
        string edited = published!;
        StringAssert.Contains(edited, "LineSpacing='4.25'");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, published);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);

        AxamlDesignerViewModel omitted = new();
        omitted.LoadMarkup("<TextBlock />");
        omitted.SelectedNode = omitted.PreviewRoot;
        var defaultSpacing = omitted.PropertyProvider.Properties.Single(row => row.Name == "LineSpacing");
        Assert.IsTrue(defaultSpacing.TrySetValue("1.5"));
        await omitted.PropertyProvider.ApplyAsync();
        Assert.AreEqual("1.5", omitted.PreviewRoot!.Properties["LineSpacing"]);
        omitted.UndoCommand.Execute(null);
        Assert.IsFalse(omitted.PreviewRoot!.Properties.ContainsKey("LineSpacing"));
        omitted.RedoCommand.Execute(null);
        Assert.AreEqual("1.5", omitted.PreviewRoot!.Properties["LineSpacing"]);

        foreach (string source in new[]
        {
            "<TextBlock LineSpacing='{Binding Spacing}' />",
            "<TextBlock xmlns:e='urn:foreign' LineSpacing='3' e:LineSpacing='2' />",
            "<TextBlock LineSpacing='3'><TextBlock.LineSpacing>2</TextBlock.LineSpacing></TextBlock>",
        })
        {
            AxamlDesignerViewModel other = new();
            string? changed = null;
            other.MarkupChanged += (_, args) => changed = args.Markup;
            other.LoadMarkup(source);
            other.SelectedNode = other.PreviewRoot;
            var row = other.PropertyProvider.Properties.Single(property => property.Name == "LineSpacing");
            Assert.IsFalse(row.IsEditable, source);
            Assert.IsFalse(row.TrySetValue("5"), source);
            await other.PropertyProvider.DiscardAsync();
            var width = other.PropertyProvider.Properties.Single(property => property.Name == "Width");
            Assert.IsTrue(width.TrySetValue("40"), source);
            await other.PropertyProvider.ApplyAsync();
            string modified = changed!;
            Assert.AreEqual(source.Replace(" />", "/>", StringComparison.Ordinal),
                modified.Replace(" Width=\"40\"", string.Empty, StringComparison.Ordinal)
                    .Replace(" />", "/>", StringComparison.Ordinal), source);
            other.UndoCommand.Execute(null);
            Assert.AreEqual(source, changed, source);
            other.RedoCommand.Execute(null);
            Assert.AreEqual(modified, changed, source);
        }
    }

    [TestMethod]
    public async Task TextBlockMaxLines_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Two lines' MaxLines='0' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var maxLines = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "MaxLines");

        Assert.IsTrue(maxLines.TrySetValue("2"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("2", viewModel.PreviewRoot!.Properties["MaxLines"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("0", viewModel.PreviewRoot.Properties["MaxLines"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("2", viewModel.PreviewRoot.Properties["MaxLines"]);
    }

    [TestMethod]
    public async Task TextBlockMaxLines_EditorPreservesAmbiguousSourcesAndHistory()
    {
        const string original = "<TextBlock MaxLines='003' />";
        AxamlDesignerViewModel editable = new();
        string? published = null;
        editable.MarkupChanged += (_, args) => published = args.Markup;
        editable.LoadMarkup(original);
        editable.SelectedNode = editable.PreviewRoot;
        var maxLines = editable.PropertyProvider.Properties.Single(row => row.Name == "MaxLines");
        Assert.IsFalse(maxLines.TrySetValue("-1"));
        Assert.IsFalse(maxLines.TrySetValue("1.5"));
        Assert.IsTrue(maxLines.TrySetValue("5"));
        await editable.PropertyProvider.ApplyAsync();
        string edited = published!;
        editable.UndoCommand.Execute(null);
        Assert.AreEqual(original, published);
        editable.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);

        foreach (string source in new[]
        {
            "<TextBlock MaxLines='{Binding Count}' />",
            "<TextBlock xmlns:a='https://github.com/avaloniaui' a:MaxLines='3' />",
            "<TextBlock xmlns:e='urn:foreign' MaxLines='3' e:MaxLines='2' />",
            "<TextBlock MaxLines='3'><TextBlock.MaxLines>2</TextBlock.MaxLines></TextBlock>",
        })
        {
            AxamlDesignerViewModel viewModel = new();
            string? changed = null;
            viewModel.MarkupChanged += (_, args) => changed = args.Markup;
            viewModel.LoadMarkup(source);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            var row = viewModel.PropertyProvider.Properties.Single(property => property.Name == "MaxLines");
            Assert.IsFalse(row.IsEditable, source);
            Assert.IsFalse(row.TrySetValue("5"), source);
            await viewModel.PropertyProvider.DiscardAsync();
            var width = viewModel.PropertyProvider.Properties.Single(property => property.Name == "Width");
            Assert.IsTrue(width.TrySetValue("40"), source);
            await viewModel.PropertyProvider.ApplyAsync();
            string modified = changed!;
            Assert.AreEqual(source.Replace(" />", "/>", StringComparison.Ordinal),
                modified.Replace(" Width=\"40\"", string.Empty, StringComparison.Ordinal)
                    .Replace(" />", "/>", StringComparison.Ordinal), source);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(source, changed, source);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual(modified, changed, source);
        }
    }

    [TestMethod]
    public async Task TextBlockLineHeight_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' LineHeight='20' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var lineHeight = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "LineHeight");

        Assert.IsTrue(lineHeight.TrySetValue("28"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("28", viewModel.PreviewRoot!.Properties["LineHeight"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("20", viewModel.PreviewRoot!.Properties["LineHeight"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("28", viewModel.PreviewRoot!.Properties["LineHeight"]);
    }

    [TestMethod]
    public async Task TextBlockTextTrimming_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBlock xmlns='https://github.com/avaloniaui' Text='Truncate me' TextTrimming='None' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var trimming = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "TextTrimming");

        Assert.IsTrue(trimming.TrySetValue("CharacterEllipsis"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("CharacterEllipsis", viewModel.PreviewRoot!.Properties["TextTrimming"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("None", viewModel.PreviewRoot.Properties["TextTrimming"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("CharacterEllipsis", viewModel.PreviewRoot.Properties["TextTrimming"]);
    }

    [TestMethod]
    public async Task TextBlockTrimming_EditorPreservesSourceAndHistory()
    {
        const string original = "<TextBlock TextTrimming='WordEllipsis' />";
        AxamlDesignerViewModel editable = new();
        string? published = null;
        editable.MarkupChanged += (_, args) => published = args.Markup;
        editable.LoadMarkup(original);
        editable.SelectedNode = editable.PreviewRoot;
        var trimming = editable.PropertyProvider.Properties.Single(row => row.Name == "TextTrimming");
        Assert.IsFalse(trimming.TrySetValue("1"));
        Assert.IsFalse(trimming.TrySetValue("Unknown"));
        Assert.IsTrue(trimming.TrySetValue("CharacterEllipsis"));
        await editable.PropertyProvider.ApplyAsync();
        string edited = published!;
        editable.UndoCommand.Execute(null);
        Assert.AreEqual(original, published);
        editable.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);

        foreach (string source in new[]
        {
            "<TextBlock TextTrimming='{Binding Trimming}' />",
            "<TextBlock xmlns:a='https://github.com/avaloniaui' a:TextTrimming='WordEllipsis' />",
            "<TextBlock xmlns:e='urn:foreign' TextTrimming='WordEllipsis' e:TextTrimming='None' />",
            "<TextBlock TextTrimming='WordEllipsis'><TextBlock.TextTrimming>None</TextBlock.TextTrimming></TextBlock>",
        })
        {
            AxamlDesignerViewModel viewModel = new();
            string? changed = null;
            viewModel.MarkupChanged += (_, args) => changed = args.Markup;
            viewModel.LoadMarkup(source);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            Assert.IsTrue(viewModel.PropertyProvider.Properties.Any(property => property.Name == "TextTrimming"),
                $"{source}; root={viewModel.PreviewRoot?.TypeName}; selected={viewModel.SelectedNode?.TypeName}; error={viewModel.ErrorText}");
            var row = viewModel.PropertyProvider.Properties.Single(property => property.Name == "TextTrimming");
            Assert.IsFalse(row.IsEditable, source);
            Assert.IsFalse(row.TrySetValue("None"), source);
            await viewModel.PropertyProvider.DiscardAsync();
            var width = viewModel.PropertyProvider.Properties.Single(property => property.Name == "Width");
            Assert.IsTrue(width.TrySetValue("40"), source);
            await viewModel.PropertyProvider.ApplyAsync();
            string modified = changed!;
            Assert.AreEqual(source.Replace(" />", "/>", StringComparison.Ordinal),
                modified.Replace(" Width=\"40\"", string.Empty, StringComparison.Ordinal)
                    .Replace(" />", "/>", StringComparison.Ordinal), source);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(source, changed, source);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual(modified, changed, source);
        }
    }

    [TestMethod]
    public async Task TextBlockTextDecorations_AreEditableAndUndoable()
    {
        const string original = "<TextBlock TextDecorations='Underline' />";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var decorations = viewModel.PropertyProvider.Properties.Single(property => property.Name == "TextDecorations");

        Assert.IsFalse(decorations.TrySetValue("Blink"));
        Assert.IsTrue(decorations.TrySetValue("Strikethrough"));
        await viewModel.PropertyProvider.ApplyAsync();
        string edited = published!;
        Assert.IsTrue(edited.Contains("TextDecorations='Strikethrough'", StringComparison.Ordinal));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, published);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, published);
    }

    [TestMethod]
    public async Task TextBoxAcceptsTab_IsEditableAndUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox xmlns='https://github.com/avaloniaui' AcceptsTab='False' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var acceptsTab = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "AcceptsTab");

        Assert.IsTrue(acceptsTab.TrySetValue(true));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("True", viewModel.PreviewRoot!.Properties["AcceptsTab"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("False", viewModel.PreviewRoot.Properties["AcceptsTab"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("True", viewModel.PreviewRoot.Properties["AcceptsTab"]);
    }

    [TestMethod]
    public void StructureCommands_UpdateTheSharedMarkupSelectionAndUndo()
    {
        const string markup = "<StackPanel xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
            + "<TextBox x:Name='First' /><Button x:Name='Second' /></StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(markup);
        Assert.AreSame(viewModel.PreviewRoot, viewModel.StructureRoots.Single());
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[1];

        Assert.IsTrue(viewModel.MoveStructureEarlierCommand.CanExecute(null));
        viewModel.MoveStructureEarlierCommand.Execute(null);
        Assert.AreEqual("Second", viewModel.SelectedNode!.StableName);
        Assert.AreEqual("Second", viewModel.PreviewRoot!.Children[0].StableName);
        Assert.IsNotNull(published);
        viewModel.RemoveStructureCommand.Execute(null);
        Assert.AreEqual("StackPanel", viewModel.SelectedNode!.TypeName);
        Assert.AreEqual("First", viewModel.PreviewRoot!.Children.Single().StableName);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Second", viewModel.SelectedNode!.StableName);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(markup, published);
        Assert.AreEqual("Second", viewModel.SelectedNode!.StableName);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("Second", viewModel.PreviewRoot!.Children[0].StableName);
    }

    [TestMethod]
    public void DockPanelStructureCommands_KeepLastChildFillClientLast()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<DockPanel><Button DockPanel.Dock='Top' /><Separator DockPanel.Dock='Bottom' /><TextBlock /></DockPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[1];

        Assert.IsTrue(viewModel.MoveStructureEarlierCommand.CanExecute(null));
        Assert.IsFalse(viewModel.MoveStructureLaterCommand.CanExecute(null));
        viewModel.MoveStructureEarlierCommand.Execute(null);
        CollectionAssert.AreEqual(
            new[] { "Separator", "Button", "TextBlock" },
            viewModel.PreviewRoot!.Children.Select(static child => child.TypeName).ToArray());
        Assert.IsTrue(viewModel.UndoCommand.CanExecute(null));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("Button", viewModel.PreviewRoot!.Children[0].TypeName);

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[^1];
        Assert.IsFalse(viewModel.MoveStructureEarlierCommand.CanExecute(null));
        Assert.IsFalse(viewModel.MoveStructureLaterCommand.CanExecute(null));
        Assert.IsTrue(viewModel.RemoveStructureCommand.CanExecute(null));
        viewModel.RemoveStructureCommand.Execute(null);
        Assert.AreEqual(2, viewModel.PreviewRoot!.Children.Count);
    }

    [TestMethod]
    public void GridDefinitionCommands_AddAutoTracksAndRespectSelection()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Grid><Button /></Grid>");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        Assert.IsTrue(viewModel.IsSelectedGrid);
        Assert.IsTrue(viewModel.AddGridRowDefinitionCommand.CanExecute(null));
        Assert.IsTrue(viewModel.AddGridColumnDefinitionCommand.CanExecute(null));
        viewModel.AddGridRowDefinitionCommand.Execute(null);
        viewModel.AddGridColumnDefinitionCommand.Execute(null);
        Assert.AreEqual(2, viewModel.PreviewRoot!.RowDefinitions.Count);
        Assert.AreEqual(2, viewModel.PreviewRoot.ColumnDefinitions.Count);
        Assert.IsTrue(viewModel.UndoCommand.CanExecute(null));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(0, viewModel.PreviewRoot!.ColumnDefinitions.Count);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(0, viewModel.PreviewRoot!.RowDefinitions.Count);
        Assert.AreEqual(0, viewModel.PreviewRoot.ColumnDefinitions.Count);

        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.IsTrue(viewModel.RemoveGridRowDefinitionCommand.CanExecute(null));
        Assert.IsTrue(viewModel.RemoveGridColumnDefinitionCommand.CanExecute(null));
        viewModel.RemoveGridRowDefinitionCommand.Execute(null);
        Assert.AreEqual(1, viewModel.PreviewRoot!.RowDefinitions.Count);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(2, viewModel.PreviewRoot!.RowDefinitions.Count);
        viewModel.RemoveGridColumnDefinitionCommand.Execute(null);
        Assert.AreEqual(1, viewModel.PreviewRoot!.ColumnDefinitions.Count);

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        Assert.IsFalse(viewModel.IsSelectedGrid);
        Assert.IsFalse(viewModel.AddGridRowDefinitionCommand.CanExecute(null));
        Assert.IsFalse(viewModel.AddGridColumnDefinitionCommand.CanExecute(null));
        Assert.IsFalse(viewModel.RemoveGridRowDefinitionCommand.CanExecute(null));
        Assert.IsFalse(viewModel.RemoveGridColumnDefinitionCommand.CanExecute(null));
    }

    [TestMethod]
    public void GridTrackSizeEditor_ResizesSelectedExplicitTrackAndValidatesInput()
    {
        AxamlDesignerViewModel viewModel = new();
        string? changedMarkup = null;
        viewModel.MarkupChanged += (_, eventArgs) => changedMarkup = eventArgs.Markup;
        viewModel.LoadMarkup("<Grid RowDefinitions='*,Auto' ColumnDefinitions='Auto,2*'><Button /></Grid>");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        Assert.AreEqual(4, viewModel.GridTrackOptions.Count);
        Assert.AreEqual("Row 0: *", viewModel.SelectedGridTrackOption);
        Assert.IsFalse(viewModel.ApplyGridTrackSizeCommand.CanExecute(null));

        viewModel.SelectedGridTrackOption = "Row 1: Auto";
        viewModel.GridTrackSizeValue = "NaN";
        Assert.IsTrue(viewModel.HasGridTrackSizeValidationError);
        Assert.IsFalse(viewModel.ApplyGridTrackSizeCommand.CanExecute(null));

        viewModel.GridTrackSizeValue = "120";
        Assert.IsFalse(viewModel.HasGridTrackSizeValidationError);
        Assert.IsTrue(viewModel.ApplyGridTrackSizeCommand.CanExecute(null));
        viewModel.ApplyGridTrackSizeCommand.Execute(null);
        StringAssert.Contains(changedMarkup, "RowDefinitions='*,120'");
        Assert.AreEqual("Row 1: 120", viewModel.SelectedGridTrackOption);
        Assert.IsTrue(viewModel.UndoCommand.CanExecute(null));
        viewModel.UndoCommand.Execute(null);
        StringAssert.Contains(changedMarkup, "RowDefinitions='*,Auto'");

        viewModel.SelectedGridTrackOption = "Column 1: 2*";
        viewModel.GridTrackSizeValue = "Auto";
        Assert.IsTrue(viewModel.ApplyGridTrackSizeCommand.CanExecute(null));
        viewModel.ApplyGridTrackSizeCommand.Execute(null);
        StringAssert.Contains(changedMarkup, "ColumnDefinitions='Auto,Auto'");

        viewModel.LoadMarkup("<Grid><Button /></Grid>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        Assert.AreEqual(0, viewModel.GridTrackOptions.Count);
        Assert.IsFalse(viewModel.HasGridTrackOptions);
        Assert.IsFalse(viewModel.ApplyGridTrackSizeCommand.CanExecute(null));
    }

    [TestMethod]
    public void TabPaletteCommandsBuildAValidTabHierarchy()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        viewModel.AddTabControlCommand.Execute(null);
        AxamlPreviewNode tabControl = viewModel.PreviewRoot!.Children.Single();
        Assert.AreEqual("TabControl", tabControl.TypeName);
        viewModel.SelectedNode = tabControl;
        viewModel.AddTabItemCommand.Execute(null);
        AxamlPreviewNode tabItem = viewModel.PreviewRoot.Children.Single().Children.Single();
        Assert.AreEqual("TabItem", tabItem.TypeName);
        viewModel.SelectedNode = tabItem;
        viewModel.AddTextBlockCommand.Execute(null);

        AxamlPreviewNode content = viewModel.PreviewRoot.Children.Single().Children.Single();
        Assert.AreEqual("TextBlock", content.Children.Single().TypeName);
        Assert.IsTrue(viewModel.PreviewRoot.IsSupported);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(0, viewModel.PreviewRoot.Children.Single().Children.Single().Children.Count);
    }

    [TestMethod]
    public void MenuPaletteCommandsBuildSafeNestedItems()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        viewModel.AddMenuCommand.Execute(null);
        AxamlPreviewNode menu = viewModel.PreviewRoot!.Children.Single();
        viewModel.SelectedNode = menu;
        viewModel.AddMenuItemCommand.Execute(null);
        AxamlPreviewNode menuItem = viewModel.PreviewRoot.Children.Single().Children.Single();
        viewModel.SelectedNode = menuItem;
        viewModel.AddMenuItemCommand.Execute(null);
        viewModel.AddSeparatorCommand.Execute(null);

        AxamlPreviewNode selectedMenuItem = viewModel.PreviewRoot.Children.Single().Children.Single();
        Assert.AreEqual(2, selectedMenuItem.Children.Count);
        Assert.AreEqual("MenuItem", selectedMenuItem.Children[0].TypeName);
        Assert.AreEqual("Separator", selectedMenuItem.Children[1].TypeName);
        Assert.IsTrue(viewModel.PreviewRoot.IsSupported);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(1, viewModel.PreviewRoot.Children.Single().Children.Single().Children.Count);
    }

    [TestMethod]
    public void ContextMenuPaletteCommand_AddsMenuItemsAndUndoRestoresTheSource()
    {
        const string markup = "<StackPanel><Button Content='Save' /></StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();

        viewModel.AddContextMenuCommand.Execute(null);

        AxamlPreviewNode button = viewModel.PreviewRoot!.Children.Single();
        AxamlPreviewNode contextMenu = button.Children.Single();
        Assert.AreEqual("ContextMenu", contextMenu.TypeName);
        Assert.IsTrue(contextMenu.IsSupported);
        Assert.AreEqual("ContextMenu", viewModel.SelectedNode!.TypeName);
        Assert.IsTrue(viewModel.SelectedNode.CanAppendChildren);
        StringAssert.Contains(publishedMarkup!, "<Button.ContextMenu>");

        viewModel.AddMenuItemCommand.Execute(null);
        Assert.AreEqual("MenuItem", viewModel.SelectedNode!.Children.Single().TypeName);
        Assert.IsTrue(viewModel.PreviewRoot.IsSupported);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(0, viewModel.PreviewRoot!.Children.Single().Children.Single().Children.Count);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(markup, publishedMarkup);
        viewModel.RedoCommand.Execute(null);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(
            "MenuItem",
            viewModel.PreviewRoot!.Children.Single().Children.Single().Children.Single().TypeName);

        const string textBoxMarkup = "<StackPanel><TextBox Text='Search' /></StackPanel>";
        viewModel.LoadMarkup(textBoxMarkup);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        viewModel.AddContextMenuCommand.Execute(null);
        AxamlPreviewNode textBox = viewModel.PreviewRoot!.Children.Single();
        Assert.AreEqual("TextBox", textBox.TypeName);
        Assert.AreEqual("ContextMenu", textBox.Children.Single().TypeName);
        StringAssert.Contains(publishedMarkup!, "<TextBox.ContextMenu>");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(textBoxMarkup, publishedMarkup);

        const string tooltipMarkup = "<StackPanel><Button Content='Save' /></StackPanel>";
        viewModel.LoadMarkup(tooltipMarkup);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        viewModel.AddToolTipCommand.Execute(null);
        AxamlPreviewNode tooltip = viewModel.PreviewRoot!.Children.Single().Children.Single();
        Assert.AreEqual("ToolTip", tooltip.TypeName);
        Assert.AreEqual("TextBlock", tooltip.Children.Single().TypeName);
        StringAssert.Contains(publishedMarkup!, "<Button.ToolTip>");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(tooltipMarkup, publishedMarkup);

        const string boundToolTipMarkup = "<Button ToolTip='{Binding Help}' />";
        viewModel.LoadMarkup(boundToolTipMarkup);
        publishedMarkup = null;
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddToolTipCommand.Execute(null);
        Assert.IsNull(publishedMarkup);
        StringAssert.Contains(viewModel.StatusText, "supported control");

        const string boundMarkup = "<Button ContextMenu='{Binding Actions}' />";
        viewModel.LoadMarkup(boundMarkup);
        publishedMarkup = null;
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddContextMenuCommand.Execute(null);
        Assert.IsNull(publishedMarkup);
        StringAssert.Contains(viewModel.StatusText, "supported control");
    }

    [TestMethod]
    public void ToolTipPaletteCommandsAllowSafeContentReplacement()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel><Button Content='Save' /></StackPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();
        viewModel.AddToolTipCommand.Execute(null);

        AxamlPreviewNode toolTip = viewModel.SelectedNode!;
        AxamlPreviewNode textBlock = toolTip.Children.Single();
        viewModel.SelectedNode = textBlock;
        Assert.IsTrue(viewModel.RemoveStructureCommand.CanExecute(null));
        viewModel.RemoveStructureCommand.Execute(null);

        Assert.AreEqual("ToolTip", viewModel.SelectedNode!.TypeName);
        Assert.IsTrue(viewModel.SelectedNode.CanAppendChildren);
        viewModel.AddBorderCommand.Execute(null);
        AxamlPreviewNode border = viewModel.SelectedNode!.Children.Single();
        viewModel.SelectedNode = border;
        viewModel.AddStackPanelCommand.Execute(null);
        AxamlPreviewNode stackPanel = viewModel.SelectedNode!.Children.Single();
        viewModel.SelectedNode = stackPanel;
        viewModel.AddTextBlockCommand.Execute(null);
        viewModel.AddTextBlockCommand.Execute(null);
        Assert.AreEqual(
            2,
            viewModel.PreviewRoot!.Children.Single().Children.Single().Children.Single().Children.Single().Children.Count);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(
            1,
            viewModel.PreviewRoot!.Children.Single().Children.Single().Children.Single().Children.Single().Children.Count);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(
            2,
            viewModel.PreviewRoot!.Children.Single().Children.Single().Children.Single().Children.Single().Children.Count);
    }

    [TestMethod]
    public void StructureCommands_BlockDraftsFromOtherTargetsAndProtectUndo()
    {
        const string markup = "<StackPanel><TextBox Width='100' /><Button /></StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddTextBlockCommand.Execute(null);
        string beforeDraft = published!;
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        AxamlPropertyRowViewModel width = viewModel.PropertyRows.Single(row => row.Name == "Width");
        Assert.IsFalse(width.TrySetValue("-2"));
        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];

        Assert.AreEqual(1, viewModel.UnappliedDrafts.Count);
        Assert.IsFalse(viewModel.RemoveStructureCommand.CanExecute(null));
        Assert.IsFalse(viewModel.MoveStructureEarlierCommand.CanExecute(null));
        Assert.IsFalse(viewModel.UndoCommand.CanExecute(null));
        viewModel.RemoveStructureCommand.Execute(null);
        viewModel.MoveStructureEarlierCommand.Execute(null);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(beforeDraft, published);
        Assert.AreEqual("-2", viewModel.UnappliedDrafts.Single().Value);
        StringAssert.Contains(viewModel.StructureAvailabilityText, "all property drafts");

        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddButtonCommand.Execute(null);
        Assert.AreEqual(beforeDraft, published);
        viewModel.DiscardStoredDraft(viewModel.UnappliedDrafts.Single());
        Assert.IsTrue(viewModel.UndoCommand.CanExecute(null));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(markup, published);
    }

    [TestMethod]
    public void StructureCommands_ExplainProtectedCommentsWithoutChangingMarkup()
    {
        const string markup = "<StackPanel><!-- keep --><Button /><TextBlock /></StackPanel>";
        AxamlDesignerViewModel viewModel = new();
        int changes = 0;
        viewModel.MarkupChanged += (_, _) => changes++;
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];

        viewModel.RemoveStructureCommand.Execute(null);

        Assert.AreEqual(0, changes);
        Assert.IsFalse(viewModel.CanUndo);
        StringAssert.Contains(viewModel.StatusText, "comments");
    }

    [TestMethod]
    public void GridCommands_MoveSpansAndBlockDraftsFromAnyTarget()
    {
        const string markup = "<Grid RowDefinitions='*,*' ColumnDefinitions='*,*,*'>"
            + "<TextBox Width='100' Grid.RowSpan='2' /><Button Grid.Column='2' /></Grid>";
        AxamlDesignerViewModel viewModel = new();
        string? published = null;
        viewModel.MarkupChanged += (_, args) => published = args.Markup;
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];

        Assert.IsTrue(viewModel.IsSelectedGridChild);
        Assert.IsTrue(viewModel.MoveGridColumnLaterCommand.CanExecute(null));
        Assert.IsFalse(viewModel.MoveGridRowLaterCommand.CanExecute(null));
        Assert.IsFalse(viewModel.MoveStructureLaterCommand.CanExecute(null));
        viewModel.MoveGridColumnLaterCommand.Execute(null);
        Assert.AreEqual("1", viewModel.SelectedNode!.Properties["Grid.Column"]);
        Assert.AreEqual("2", viewModel.SelectedNode.Properties["Grid.RowSpan"]);
        Assert.IsFalse(viewModel.MoveGridColumnLaterCommand.CanExecute(null));
        Assert.IsTrue(viewModel.MoveGridColumnEarlierCommand.CanExecute(null));
        string moved = published!;

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[1];
        AxamlPropertyRowViewModel width = viewModel.PropertyRows.Single(row => row.Name == "Width");
        Assert.IsFalse(width.TrySetValue("-2"));
        Assert.IsFalse(viewModel.RemoveStructureCommand.CanExecute(null));
        viewModel.SelectedNode = viewModel.PreviewRoot.Children[0];
        Assert.AreEqual(1, viewModel.UnappliedDrafts.Count);
        Assert.IsFalse(viewModel.MoveGridColumnEarlierCommand.CanExecute(null));
        Assert.IsFalse(viewModel.RemoveStructureCommand.CanExecute(null));
        Assert.IsFalse(viewModel.UndoCommand.CanExecute(null));
        viewModel.MoveGridColumnEarlierCommand.Execute(null);
        viewModel.RemoveStructureCommand.Execute(null);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(moved, published);
        Assert.AreEqual("-2", viewModel.UnappliedDrafts.Single().Value);

        viewModel.DiscardStoredDraft(viewModel.UnappliedDrafts.Single());
        Assert.IsTrue(viewModel.UndoCommand.CanExecute(null));
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(markup, published);
        Assert.IsTrue(viewModel.RedoCommand.CanExecute(null));
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(moved, published);
    }

    [TestMethod]
    public void PropertyRows_DebouncedEditsAreUndoableAndDraftFollowsItsOwnTarget()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel Width='100'><TextBlock Text='Hello' /></StackPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        AxamlPropertyRowViewModel width = viewModel.PropertyRows.Single(static row => row.Name == "Width");
        Assert.IsFalse(viewModel.PropertyRows.Single(static row => row.Name == "Height").HasValidationError);

        width.Value = "120";
        viewModel.BeginPropertyDraft(width, hasChanged: true);
        viewModel.ApplyPropertyRow(width, finalize: false);
        width.Value = "140";
        viewModel.BeginPropertyDraft(width, hasChanged: true);
        viewModel.ApplyPropertyRow(width, finalize: true);

        StringAssert.Contains(viewModel.PreviewRoot!.Properties["Width"], "140");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("100", viewModel.PreviewRoot!.Properties["Width"]);

        width = viewModel.PropertyRows.Single(static row => row.Name == "Width");
        width.Value = "-2";
        viewModel.BeginPropertyDraft(width, hasChanged: true);
        Assert.IsTrue(width.HasValidationError);
        AxamlPreviewNode selectedNode = viewModel.SelectedNode!;
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        Assert.AreNotSame(selectedNode, viewModel.SelectedNode);
        Assert.AreEqual(1, viewModel.UnappliedDrafts.Count);
        Assert.AreEqual("-2", viewModel.UnappliedDrafts[0].Value);
        viewModel.SelectedNode = selectedNode;
        width = viewModel.PropertyRows.Single(static row => row.Name == "Width");
        Assert.AreEqual("-2", width.Value);
        Assert.IsTrue(viewModel.HasInvalidPropertyDraft);

        viewModel.DiscardPropertyDraft(width);
        Assert.IsFalse(viewModel.HasInvalidPropertyDraft);
        Assert.AreEqual("100", width.Value);
    }

    [TestMethod]
    public void PropertyDrafts_ChangedOrMissingTargetRequiresExplicitRecovery()
    {
        const string original = """
            <StackPanel xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <TextBox x:Name="First" Width="100" />
              <TextBox x:Name="Second" Width="300" />
            </StackPanel>
            """;
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        PropertyEditorItemViewModel width = viewModel.PropertyEditor.Items.Single(item => item.PropertyItem.Name == "Width");
        width.ScalarValue = "-2";
        Assert.IsTrue(width.HasValidationError);

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        Assert.AreEqual("300", viewModel.PropertyRows.Single(row => row.Name == "Width").Value);
        string changed = original.Replace("Width=\"100\"", "Width=\"200\"", StringComparison.Ordinal);
        viewModel.LoadMarkup(changed);
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        AxamlPropertyDraft draft = viewModel.UnappliedDrafts.Single();
        Assert.IsTrue(draft.CanRestore);
        Assert.AreEqual("200", viewModel.PropertyRows.Single(row => row.Name == "Width").Value);
        Assert.IsTrue(viewModel.RestoreDraft(draft));
        Assert.AreEqual("-2", viewModel.PropertyRows.Single(row => row.Name == "Width").Value);
        Assert.AreEqual("200", viewModel.PreviewRoot.Children[0].Properties["Width"]);

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        viewModel.LoadMarkup("<StackPanel><TextBox Width='300' /></StackPanel>");
        draft = viewModel.UnappliedDrafts.Single();
        Assert.IsFalse(draft.CanRestore);
        Assert.AreEqual("-2", draft.Value);
        Assert.IsTrue(viewModel.HasUnappliedPropertyDrafts);
        viewModel.DiscardStoredDraft(draft);
        Assert.IsFalse(viewModel.HasUnappliedPropertyDrafts);
    }

    [TestMethod]
    public async Task PropertyProvider_UsesSharedPropertyContractAndPreservesUndo()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel Width='100' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var width = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Width");
        PropertyEditorViewModel sharedEditor = new();
        sharedEditor.SetItems(viewModel.PropertyProvider.Properties);

        Assert.AreEqual(PropertyScope.Session, viewModel.PropertyProvider.Context.Scope);
        Assert.AreEqual(1, sharedEditor.Items.Count(static item => item.PropertyItem.Name == "Width"));
        Assert.IsTrue(width.TrySetValue("120"));
        await viewModel.PropertyProvider.ApplyAsync();

        Assert.AreEqual("120", viewModel.PreviewRoot!.Properties["Width"]);
        Assert.IsTrue(viewModel.CanUndo);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("100", viewModel.PreviewRoot!.Properties["Width"]);
    }

    [TestMethod]
    public void SharedPropertyEditor_EditCompletionAppliesValueAsUndoableDesignerChange()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel Width='100' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var width = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Width");
        viewModel.PropertyEditor.SetItems(viewModel.PropertyProvider.Properties);
        viewModel.PropertyEditor.NotifyEditStarted(width);

        Assert.IsTrue(width.TrySetValue("120"));
        viewModel.PropertyEditor.NotifyEditCompleted(width);

        Assert.AreEqual("120", viewModel.PreviewRoot!.Properties["Width"]);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("100", viewModel.PreviewRoot!.Properties["Width"]);
    }

    [TestMethod]
    public async Task PropertyProvider_InvalidDraftBlocksApplyAndCanBeDiscarded()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel Width='100' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        var width = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Width");

        Assert.IsFalse(width.TrySetValue("-2"));
        Assert.IsTrue(viewModel.HasInvalidPropertyDraft);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => viewModel.PropertyProvider.ApplyAsync());

        await viewModel.PropertyProvider.DiscardAsync();
        Assert.IsFalse(viewModel.HasInvalidPropertyDraft);
        Assert.AreEqual("100", viewModel.PropertyRows.Single(static row => row.Name == "Width").Value);
    }

    [TestMethod]
    public void PropertyRows_ChangingSelectedControlDoesNotDuplicateSharedProperties()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<StackPanel xmlns='https://github.com/avaloniaui'><TextBox /></StackPanel>");
        AxamlPreviewNode stackPanel = viewModel.PreviewRoot!;
        AxamlPreviewNode textBox = stackPanel.Children[0];
        viewModel.SelectedNode = stackPanel;
        viewModel.SelectedNode = textBox;

        Assert.AreEqual(
            viewModel.PropertyRows.Count,
            viewModel.PropertyRows.Select(static row => row.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.IsTrue(viewModel.PropertyRows.All(static row => row.ControlType == "TextBox"));
        Assert.AreEqual(1, viewModel.PropertyRows.Count(static row => row.Name == "Height"));
        Assert.AreEqual(1, viewModel.PropertyRows.Count(static row => row.Name == "Width"));

        AxamlBindingRowViewModel binding = viewModel.BindingRows.Single();
        binding.NewMemberName = "Caption";
        viewModel.ApplyBindingRow(binding);

        StringAssert.Contains(viewModel.SelectedNode!.Properties["Text"], "Binding Caption");
    }

    [TestMethod]
    public void BindingRows_ContextRefreshRecognizesExistingBoundMember()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox Text='{Binding Caption}' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        Assert.IsTrue(viewModel.BindingRows.Single().IsCreatingNewMember);
        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
        ]);
        AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
        Assert.IsTrue(row.IsSelectingExistingMember);
        Assert.AreEqual("Caption", row.SelectedMember);

        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("Other", "string", IsCommand: false, IsWritable: true),
        ]);
        Assert.IsTrue(row.IsCreatingNewMember);
        Assert.AreEqual("Caption", row.GetRequestedMember());
        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
            new AxamlMvvmSemanticMember("Other", "string", IsCommand: false, IsWritable: true),
        ]);
        Assert.IsTrue(row.IsSelectingExistingMember);
        Assert.AreEqual("Caption", row.SelectedMember);

        viewModel.SetBindingContext([]);
        Assert.AreEqual("Caption", row.GetRequestedMember());
        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
        ]);
        Assert.IsTrue(row.IsSelectingExistingMember);
        Assert.AreEqual("Caption", row.SelectedMember);

        row.NewMemberName = "DraftName";
        row.BindingMode = AxamlBindingMode.TwoWay;
        row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
            new AxamlMvvmSemanticMember("DraftName", "string", IsCommand: false, IsWritable: true),
        ]);
        Assert.AreEqual("DraftName", row.GetRequestedMember());
        Assert.AreEqual(AxamlBindingMode.TwoWay, row.BindingMode);
        Assert.AreEqual(AxamlBindingUpdateSourceTrigger.LostFocus, row.UpdateSourceTrigger);
        viewModel.ApplyBindingRow(row);
        StringAssert.Contains(viewModel.PreviewRoot!.Properties["Text"], "Binding DraftName");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("{Binding Caption}", viewModel.PreviewRoot!.Properties["Text"]);
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(viewModel.PreviewRoot!.Properties["Text"], "Binding DraftName");
        Assert.AreEqual(AxamlBindingUpdateSourceTrigger.LostFocus, viewModel.BindingRows.Single().UpdateSourceTrigger);
        viewModel.LoadMarkup("<TextBox Text='{Binding NewDocument}' />");
        viewModel.ApplyBindingRow(row);
        Assert.AreEqual("{Binding NewDocument}", viewModel.PreviewRoot!.Properties["Text"]);
    }

    [TestMethod]
    public void BindingRows_OfferCompatibleMembersAndApplyExplicitNewBinding()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Button Command='{Binding OldCommand}' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("SaveCommand", "ICommand", IsCommand: true, IsWritable: false),
            new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
        ]);

        AxamlBindingRowViewModel command = viewModel.BindingRows.Single();
        Assert.AreEqual("Command (ICommand)", command.MemberKindLabel);
        Assert.AreEqual("New command member name", command.NewMemberPlaceholder);
        CollectionAssert.AreEqual(new[] { "SaveCommand" }, command.AvailableMembers.ToArray());
        Assert.IsTrue(command.IsCreatingNewMember);
        Assert.IsFalse(command.IsSelectingExistingMember);
        command.NewMemberName = string.Empty;
        Assert.IsNull(command.GetRequestedMember());
        command.SelectExistingMemberSource();
        Assert.IsTrue(command.IsSelectingExistingMember);
        command.SelectedMember = "SaveCommand";
        Assert.AreEqual("SaveCommand", command.GetRequestedMember());
        command.NewMemberName = "DeleteCommand";
        Assert.IsTrue(command.IsCreatingNewMember);
        viewModel.ApplyBindingRow(command);

        StringAssert.Contains(viewModel.PreviewRoot!.Properties["Command"], "DeleteCommand");
        Assert.IsTrue(viewModel.CanUndo);
        Assert.IsFalse(viewModel.BindingRows.Single().HasDiagnostic);

        AxamlDesignerViewModel modeViewModel = new();
        modeViewModel.LoadMarkup("<TextBox Text='{Binding ExistingText, Mode=OneWay}' />");
        modeViewModel.SelectedNode = modeViewModel.PreviewRoot;
        modeViewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("ExistingText", "string", IsCommand: false, IsWritable: true),
        ]);
        AxamlBindingRowViewModel textBinding = modeViewModel.BindingRows.Single();
        Assert.AreEqual(AxamlBindingMode.OneWay, textBinding.BindingMode);
        textBinding.BindingMode = AxamlBindingMode.TwoWay;
        textBinding.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.PropertyChanged;
        modeViewModel.ApplyBindingRow(textBinding);
        StringAssert.Contains(modeViewModel.PreviewRoot!.Properties["Text"], "Mode=TwoWay");
        StringAssert.Contains(modeViewModel.PreviewRoot!.Properties["Text"], "UpdateSourceTrigger=PropertyChanged");
        Assert.AreEqual(AxamlBindingMode.TwoWay, modeViewModel.BindingRows.Single().BindingMode);
        Assert.AreEqual(
            AxamlBindingUpdateSourceTrigger.PropertyChanged,
            modeViewModel.BindingRows.Single().UpdateSourceTrigger);
        Assert.IsTrue(modeViewModel.UndoCommand.CanExecute(null));
        modeViewModel.UndoCommand.Execute(null);
        StringAssert.Contains(modeViewModel.PreviewRoot!.Properties["Text"], "Mode=OneWay");
        Assert.IsFalse(modeViewModel.PreviewRoot!.Properties["Text"].Contains(
            "UpdateSourceTrigger",
            StringComparison.Ordinal));

        AxamlDesignerViewModel advancedViewModel = new();
        advancedViewModel.LoadMarkup("<TextBox Text='{Binding User.Name, Mode=TwoWay}' />");
        advancedViewModel.SelectedNode = advancedViewModel.PreviewRoot;
        AxamlBindingRowViewModel advancedBinding = advancedViewModel.BindingRows.Single();
        Assert.IsFalse(advancedBinding.CanEditBinding);
        Assert.IsTrue(advancedBinding.HasUnsupportedBindingExpression);
        Assert.IsNotNull(advancedBinding.BindingExpressionDiagnostic);
        Assert.IsNull(AxamlBindingRowViewModel.ReadBindingPath(
            "{Binding UserName, Mode=OneWay, Mode=TwoWay}"));
        Assert.IsNull(AxamlBindingRowViewModel.ReadBindingPath(
            "{Binding UserName, Converter=Example}"));
        Assert.AreEqual(
            "UserName",
            AxamlBindingRowViewModel.ReadBindingPath("{Binding Path=UserName}", out AxamlBindingMode simplePathMode));
        Assert.AreEqual(AxamlBindingMode.Default, simplePathMode);
        Assert.AreEqual(
            "UserName",
            AxamlBindingRowViewModel.ReadBindingPath(
                "{Binding, Path=UserName, Mode=TwoWay}",
                out AxamlBindingMode explicitPathMode));
        Assert.AreEqual(AxamlBindingMode.TwoWay, explicitPathMode);
        Assert.AreEqual(
            "UserName",
            AxamlBindingRowViewModel.ReadBindingPath(
                "{Binding UserName, Mode=Default}",
                out AxamlBindingMode explicitDefaultMode));
        Assert.AreEqual(AxamlBindingMode.Default, explicitDefaultMode);
        Assert.AreEqual(
            "UserName",
            AxamlBindingRowViewModel.ReadBindingPath(
                "{Binding UserName, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
                out AxamlBindingMode updateMode,
                out AxamlBindingUpdateSourceTrigger updateTrigger));
        Assert.AreEqual(AxamlBindingMode.TwoWay, updateMode);
        Assert.AreEqual(AxamlBindingUpdateSourceTrigger.PropertyChanged, updateTrigger);
        Assert.AreEqual(
            "UserName",
            AxamlBindingRowViewModel.ReadBindingPath(
                "{Binding UserName, UpdateSourceTrigger=DataValidation}",
                out _,
                out AxamlBindingUpdateSourceTrigger validationTrigger));
        Assert.AreEqual(AxamlBindingUpdateSourceTrigger.DataValidation, validationTrigger);
        Assert.IsNull(AxamlBindingRowViewModel.ReadBindingPath(
            "{Binding UserName, UpdateSourceTrigger=PropertyChanged, UpdateSourceTrigger=LostFocus}"));

        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("SaveCommand", "ICommand", IsCommand: true, IsWritable: false),
            new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
        ]);
        command = viewModel.BindingRows.Single();
        command.NewMemberName = "Caption";
        viewModel.ApplyBindingRow(command);

        StringAssert.Contains(viewModel.PreviewRoot!.Properties["Command"], "DeleteCommand");
        StringAssert.Contains(command.Diagnostic, "incompatible");

        AxamlDesignerViewModel propertyViewModel = new();
        propertyViewModel.LoadMarkup("<TextBox />");
        propertyViewModel.SelectedNode = propertyViewModel.PreviewRoot;
        propertyViewModel.SetBindingContext([]);
        AxamlBindingRowViewModel property = propertyViewModel.BindingRows.Single();
        Assert.AreEqual("Property (string)", property.MemberKindLabel);
        Assert.AreEqual("New string property name", property.NewMemberPlaceholder);
        CollectionAssert.AreEqual(new[] { "Create new member" }, property.MemberSources.ToArray());
        Assert.IsTrue(property.IsCreatingNewMember);
        Assert.AreEqual(AxamlBindingMode.TwoWay, property.BindingMode);
        Assert.IsTrue(property.SupportsUpdateSourceTrigger);

        AxamlDesignerViewModel displayViewModel = new();
        displayViewModel.LoadMarkup("<TextBlock />");
        displayViewModel.SelectedNode = displayViewModel.PreviewRoot;
        Assert.AreEqual(AxamlBindingMode.OneWay, displayViewModel.BindingRows.Single().BindingMode);
        Assert.IsFalse(displayViewModel.BindingRows.Single().SupportsUpdateSourceTrigger);
    }

    [TestMethod]
    public async Task BindingRows_RejectChangedRequestDuringMemberPlanning()
    {
        foreach ((string kind, string change) in
            from kind in new[] { "Binding", "CompiledBinding", "ReflectionBinding" }
            from change in new[] { "member", "mode", "trigger" }
            select (kind, change))
        {
            string original = $"<TextBox Text='{{{kind} Caption}}' />";
            AxamlDesignerViewModel viewModel = new();
            string? snapshot = null;
            viewModel.MarkupChanged += (_, e) => snapshot = e.Markup;
            viewModel.LoadMarkup(original);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
            row.NewMemberName = "PlannedMember";
            TaskCompletionSource planningStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource resumePlanning = new(TaskCreationOptions.RunContinuationsAsynchronously);
            bool reviewed = false;
            viewModel.ApplyMissingBindingAsync = async requested =>
            {
                string plannedMember = requested.GetRequestedMember()!;
                planningStarted.SetResult();
                await resumePlanning.Task;
                string proposedMarkup = viewModel.CreateBindingMarkupForRow(requested);
                StringAssert.Contains(proposedMarkup, "{" + kind + " " + plannedMember);
                reviewed = true;
                return false;
            };
            Task apply = viewModel.ApplyBindingRowAsync(row);
            await planningStarted.Task;
            await viewModel.ApplyBindingRowAsync(row);
            StringAssert.Contains(row.Diagnostic, "already being planned");
            if (change == "member")
            {
                row.NewMemberName = "DifferentMember";
            }
            else if (change == "mode")
            {
                row.BindingMode = AxamlBindingMode.TwoWay;
            }
            else
            {
                row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
            }
            viewModel.ApplyBindingRow(row);
            Assert.IsFalse(viewModel.CanUndo, change);
            resumePlanning.SetResult();
            await apply;

            Assert.IsFalse(reviewed, change);
            Assert.IsNotNull(row.Diagnostic);
            Assert.IsNull(snapshot);
            Assert.AreEqual("{" + kind + " Caption}", viewModel.PreviewRoot!.Properties["Text"]);

            viewModel.ApplyBindingRow(row);
            string edited = snapshot!;
            StringAssert.Contains(edited, "{" + kind + " ");
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(original, snapshot);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual(edited, snapshot);
        }
    }

    [TestMethod]
    public async Task BindingRows_PreserveAmbiguousEmptyBindingArguments()
    {
        foreach ((string control, string property, string expression) in new[]
        {
            ("TextBox", "Text", "{Binding Caption,, Mode=TwoWay}"),
            ("TextBox", "Text", "{Binding Caption,}"),
            ("TextBox", "Text", "{Binding,, Path=Caption}"),
            ("Button", "Command", "{Binding SaveCommand,, Mode=OneWay}"),
        })
        {
            string markup = $"<{control} {property}='{expression}' Tag='keep' />";
            AxamlDesignerViewModel viewModel = new();
            string? changedMarkup = null;
            int changes = 0;
            viewModel.MarkupChanged += (_, e) => { changedMarkup = e.Markup; changes++; };
            viewModel.LoadMarkup(markup);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
            Assert.IsFalse(row.CanEditBinding, expression);
            row.NewMemberName = "Replacement";
            bool reviewCalled = false;
            viewModel.ApplyMissingBindingAsync = _ => { reviewCalled = true; return Task.FromResult(true); };
            await viewModel.ApplyBindingRowAsync(row);
            viewModel.ApplyBindingRow(row);
            Assert.ThrowsExactly<InvalidOperationException>(() => viewModel.CreateBindingMarkupForRow(row));
            Assert.IsFalse(reviewCalled, expression);
            Assert.AreEqual(expression, viewModel.PreviewRoot!.Properties[property]);
            Assert.AreEqual(0, changes);
            Assert.IsFalse(viewModel.CanUndo);
            Assert.IsNull(changedMarkup);
        }
    }

    [TestMethod]
    public void BindingRows_ValidExplicitPathPreservesSourceAcrossUndoRedo()
    {
        const string original = "<TextBox Text='{Binding, Path=Caption}' Tag='keep' />";
        AxamlDesignerViewModel viewModel = new();
        string? snapshot = null;
        viewModel.MarkupChanged += (_, e) => snapshot = e.Markup;
        viewModel.LoadMarkup(original);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
        Assert.IsTrue(row.CanEditBinding);
        row.NewMemberName = "Replacement";
        viewModel.ApplyBindingRow(row);
        string? edited = snapshot;
        Assert.IsNotNull(edited);
        StringAssert.Contains(edited, "Tag='keep'");
        StringAssert.Contains(edited, "{Binding Replacement}");
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(original, snapshot);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual(edited, snapshot);
    }

    [TestMethod]
    public async Task BindingRows_PreserveBindingKindsThroughReviewApplyAndHistory()
    {
        foreach (string kind in new[] { "CompiledBinding", "ReflectionBinding" })
        {
            string original = $"<a:TextBox xmlns:a='https://github.com/avaloniaui' Text='{{{kind}, Path=Caption, Mode=OneWay}}' Tag='keep' />";
            AxamlDesignerViewModel viewModel = new();
            string? snapshot = null;
            viewModel.MarkupChanged += (_, e) => snapshot = e.Markup;
            viewModel.LoadMarkup(original);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
            Assert.IsTrue(row.CanEditBinding, kind);
            Assert.AreEqual("Caption", row.MemberName);
            Assert.AreEqual(AxamlBindingMode.OneWay, row.BindingMode);
            row.NewMemberName = "Replacement";
            row.BindingMode = AxamlBindingMode.TwoWay;
            row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
            string expected = $"{{{kind} Replacement, Mode=TwoWay, UpdateSourceTrigger=LostFocus}}";
            bool reviewed = false;
            viewModel.ApplyMissingBindingAsync = requested =>
            {
                reviewed = true;
                StringAssert.Contains(viewModel.CreateBindingMarkupForRow(requested), expected);
                return Task.FromResult(false);
            };
            await viewModel.ApplyBindingRowAsync(row);
            Assert.IsTrue(reviewed);
            Assert.IsNull(snapshot);
            viewModel.ApplyBindingRow(row);
            string edited = snapshot!;
            StringAssert.Contains(edited, "<a:TextBox");
            StringAssert.Contains(edited, expected);
            StringAssert.Contains(edited, "Tag='keep'");
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(original, snapshot);
            viewModel.RedoCommand.Execute(null);
            Assert.AreEqual(edited, snapshot);
        }
    }

    [TestMethod]
    public async Task BindingRows_RejectUnsafeKindsAndScopes()
    {
        foreach (string kind in new[] { "CompiledBinding", "ReflectionBinding" })
        {
            foreach (string args in new[] { "Caption, , Mode=TwoWay", "Caption,", ", , Path=Caption",
                "Caption, Converter=Thing", "Caption, Source={StaticResource X}", "Caption, ElementName=Other",
                "Caption, RelativeSource={RelativeSource Self}", "User.Name", "Caption, Mode=2",
                "Caption, Mode=OneWay, Mode=TwoWay", "Caption, UpdateSourceTrigger=" })
            {
                string expression = $"{{{kind} {args}}}";
                Assert.IsNull(AxamlBindingRowViewModel.ReadBindingPath(expression), expression);
                AxamlDesignerViewModel vm = new();
                vm.LoadMarkup($"<TextBox Text='{expression}' />");
                vm.SelectedNode = vm.PreviewRoot;
                AxamlBindingRowViewModel row = vm.BindingRows.Single();
                Assert.IsFalse(row.CanEditBinding, expression);
                row.NewMemberName = "Replacement";
                bool reviewed = false;
                vm.ApplyMissingBindingAsync = _ => { reviewed = true; return Task.FromResult(true); };
                await vm.ApplyBindingRowAsync(row);
                vm.ApplyBindingRow(row);
                Assert.IsFalse(reviewed);
                Assert.AreEqual(expression, vm.PreviewRoot!.Properties["Text"]);
                Assert.IsFalse(vm.CanUndo);
            }
        }

        foreach (string scope in new[] { "DataContext='other'", "x:DataType='vm:Other'" })
        {
            string markup = $"<StackPanel xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:vm='using:Demo'><StackPanel {scope}><TextBox Text='{{CompiledBinding Caption}}' /></StackPanel></StackPanel>";
            AxamlDesignerViewModel vm = new();
            vm.LoadMarkup(markup);
            vm.SelectedNode = vm.PreviewRoot!.Children[0].Children[0];
            AxamlBindingRowViewModel row = vm.BindingRows.Single();
            Assert.IsFalse(row.CanEditBinding, scope);
            row.NewMemberName = "Replacement";
            vm.ApplyBindingRow(row);
            Assert.IsFalse(vm.CanUndo);
        }

        AxamlDesignerViewModel ambiguous = new();
        ambiguous.LoadMarkup("<TextBox xmlns:a='https://github.com/avaloniaui' Text='{ReflectionBinding Caption}' a:Text='other' />");
        ambiguous.SelectedNode = ambiguous.PreviewRoot;
        Assert.IsFalse(ambiguous.BindingRows.Single().CanEditBinding);

        AxamlDesignerViewModel rootType = new();
        rootType.LoadMarkup("<TextBox xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' x:DataType='Root' Text='{CompiledBinding Caption}' />");
        rootType.SelectedNode = rootType.PreviewRoot;
        Assert.IsTrue(rootType.BindingRows.Single().CanEditBinding);
    }

    [TestMethod]
    public void BindingRows_AllowGeneratedRootDataContextAndPreserveBindingKinds()
    {
        const string input = """
            <Window xmlns="https://github.com/avaloniaui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:vm="using:Other"
                    x:Class="Sample.LoginView">
              <StackPanel><TextBox x:Name="NameTextBox" Text="initial" /></StackPanel>
            </Window>
            """;
        string generated = new AxamlMvvmGenerator().Generate("LoginView.axaml", input)[0].ProposedContent;
        StringAssert.Contains(generated, "<Window.DataContext>");
        StringAssert.Contains(generated, "x:DataType=\"vm1:LoginViewViewModel\"");
        foreach (string kind in new[] { "Binding", "CompiledBinding", "ReflectionBinding" })
        {
            string original = generated.Replace("{Binding Name,", "{" + kind + " Name,", StringComparison.Ordinal);
            if (kind != "Binding")
            {
                Assert.AreNotEqual(generated, original, kind);
            }
            AxamlDesignerViewModel vm = new();
            string? snapshot = null;
            vm.MarkupChanged += (_, e) => snapshot = e.Markup;
            vm.LoadMarkup(original);
            vm.SelectedNode = vm.PreviewRoot!.Children.Single();
            AxamlBindingRowViewModel row = vm.BindingRows.Single();
            Assert.IsTrue(row.CanEditBinding, kind);
            row.NewMemberName = "Replacement";
            vm.ApplyBindingRow(row);
            StringAssert.Contains(snapshot, "{" + kind + " Replacement, Mode=TwoWay}");
            StringAssert.Contains(snapshot, "x:DataType=\"vm1:LoginViewViewModel\"");
            vm.UndoCommand.Execute(null);
            Assert.AreEqual(original, snapshot);
            vm.RedoCommand.Execute(null);
            StringAssert.Contains(snapshot, "{" + kind + " Replacement, Mode=TwoWay}");
        }
    }

    [TestMethod]
    public void BindingRows_RecognizeGeneratedBindingThroughShadowedAvaloniaAlias()
    {
        const string input = """
            <av:Window xmlns:av="https://github.com/avaloniaui"
                       xmlns:controls="https://github.com/avaloniaui"
                       xmlns="using:Sample"
                       xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                       x:Class="Sample.MainWindow">
              <controls:StackPanel xmlns:av="urn:shadowed">
                <controls:TextBox x:Name="NameTextBox" />
              </controls:StackPanel>
            </av:Window>
            """;
        string generated = new AxamlMvvmGenerator()
            .Generate("MainWindow.axaml", input)
            [0]
            .ProposedContent;
        AxamlDesignerViewModel viewModel = new();
        string? snapshot = null;
        viewModel.MarkupChanged += (_, args) => snapshot = args.Markup;
        viewModel.LoadMarkup(generated);
        AxamlPreviewNode selected = viewModel.PreviewRoot!;
        while (selected.TypeName != "TextBox")
        {
            selected = selected.Children.Single();
        }
        viewModel.SelectedNode = selected;

        AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
        Assert.AreEqual("Name", row.MemberName);
        Assert.IsTrue(row.CanEditBinding);
        row.NewMemberName = "Replacement";
        viewModel.ApplyBindingRow(row);

        StringAssert.Contains(snapshot, "{controls:Binding Replacement, Mode=TwoWay}");
    }

    [TestMethod]
    public void BindingRows_EditPrefixedBindingAndPreserveNamespaceScopeAcrossUndoRedo()
    {
        foreach (string kind in new[] { "Binding", "CompiledBinding", "ReflectionBinding" })
        {
            string originalExpression = $"{{controls:{kind} Existing, Mode=TwoWay}}";
            string original = $$"""
                <av:Window xmlns:av="https://github.com/avaloniaui"
                           xmlns:controls="https://github.com/avaloniaui"
                           xmlns="using:Sample"
                           xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                           xmlns:vm="using:Sample"
                           x:DataType="vm:Root">
                  <controls:StackPanel xmlns:av="urn:shadowed">
                    <controls:TextBox x:Name="NameTextBox" Text='{{originalExpression}}' />
                  </controls:StackPanel>
                </av:Window>
                """;
            AxamlDesignerViewModel viewModel = new();
            string? snapshot = null;
            viewModel.MarkupChanged += (_, args) => snapshot = args.Markup;
            viewModel.LoadMarkup(original);
            AxamlPreviewNode selected = viewModel.PreviewRoot!;
            while (selected.TypeName != "TextBox")
            {
                selected = selected.Children.Single();
            }
            viewModel.SelectedNode = selected;

            AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
            Assert.IsTrue(row.CanEditBinding, kind);
            Assert.AreEqual("Existing", row.MemberName, kind);
            Assert.AreEqual(AxamlBindingMode.TwoWay, row.BindingMode, kind);
            Assert.AreEqual("https://github.com/avaloniaui", selected.NamespaceBindings["controls"], kind);
            Assert.AreEqual("urn:shadowed", selected.NamespaceBindings["av"], kind);

            row.NewMemberName = "Replacement";
            viewModel.ApplyBindingRow(row);

            string editedExpression = $"{{controls:{kind} Replacement, Mode=TwoWay}}";
            Assert.AreEqual(editedExpression, viewModel.SelectedNode!.Properties["Text"], kind);
            Assert.AreEqual("Replacement", viewModel.BindingRows.Single().MemberName, kind);
            Assert.IsNotNull(snapshot, kind);
            StringAssert.Contains(snapshot!, $"Text='{editedExpression}'", kind);
            Assert.AreEqual("https://github.com/avaloniaui", viewModel.SelectedNode.NamespaceBindings["controls"], kind);
            Assert.AreEqual("urn:shadowed", viewModel.SelectedNode.NamespaceBindings["av"], kind);

            viewModel.UndoCommand.Execute(null);

            Assert.AreEqual(originalExpression, viewModel.SelectedNode!.Properties["Text"], kind);
            Assert.AreEqual("Existing", viewModel.BindingRows.Single().MemberName, kind);
            Assert.AreEqual("https://github.com/avaloniaui", viewModel.SelectedNode.NamespaceBindings["controls"], kind);
            Assert.AreEqual("urn:shadowed", viewModel.SelectedNode.NamespaceBindings["av"], kind);
            Assert.AreEqual(original, snapshot, kind);

            viewModel.RedoCommand.Execute(null);

            Assert.AreEqual(editedExpression, viewModel.SelectedNode!.Properties["Text"], kind);
            Assert.AreEqual("Replacement", viewModel.BindingRows.Single().MemberName, kind);
            Assert.AreEqual("https://github.com/avaloniaui", viewModel.SelectedNode.NamespaceBindings["controls"], kind);
            Assert.AreEqual("urn:shadowed", viewModel.SelectedNode.NamespaceBindings["av"], kind);
            StringAssert.Contains(snapshot!, $"Text='{editedExpression}'", kind);
        }
    }

    [TestMethod]
    public async Task BindingRows_RejectUnverifiedRootAndNestedDataContexts()
    {
        const string prefix = "<Window xmlns='https://github.com/avaloniaui' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:vm='using:Sample' x:DataType='vm:Root'";
        foreach (string markup in new[]
        {
            prefix + " DataContext='{Binding Other}'><StackPanel><TextBox Text='{CompiledBinding Name}' /></StackPanel></Window>",
            prefix + "><Window.DataContext><vm:Other /></Window.DataContext><StackPanel><TextBox Text='{CompiledBinding Name}' /></StackPanel></Window>",
            prefix + "><Window.DataContext><vm:Root Value='{Binding Other}' /></Window.DataContext><StackPanel><TextBox Text='{CompiledBinding Name}' /></StackPanel></Window>",
            prefix + "><Window.DataContext><vm:Root /><vm:Root /></Window.DataContext><StackPanel><TextBox Text='{CompiledBinding Name}' /></StackPanel></Window>",
            prefix + "><Window.DataContext><vm:Root /></Window.DataContext><StackPanel DataContext='other'><TextBox Text='{ReflectionBinding Name}' /></StackPanel></Window>",
            prefix + "><Window.DataContext><vm:Root /></Window.DataContext><StackPanel x:DataType='vm:Other'><TextBox Text='{ReflectionBinding Name}' /></StackPanel></Window>",
            prefix + "><Window.DataContext><vm:Root /></Window.DataContext><StackPanel><StackPanel.DataContext><vm:Other /></StackPanel.DataContext><TextBox Text='{ReflectionBinding Name}' /></StackPanel></Window>",
        })
        {
            AxamlDesignerViewModel vm = new();
            vm.LoadMarkup(markup);
            vm.SelectedNode = vm.PreviewRoot!.Children.Single();
            AxamlBindingRowViewModel row = vm.BindingRows.Single();
            Assert.IsFalse(row.CanEditBinding, markup);
            row.NewMemberName = "Replacement";
            bool reviewed = false;
            vm.ApplyMissingBindingAsync = _ => { reviewed = true; return Task.FromResult(true); };
            await vm.ApplyBindingRowAsync(row);
            vm.ApplyBindingRow(row);
            Assert.IsFalse(reviewed, markup);
            Assert.IsFalse(vm.CanUndo, markup);
        }
    }

    [TestMethod]
    public void BindingRows_CreatePrefixedBindingForAvaloniaControlUnderCustomDefaultNamespace()
    {
        const string markup = """
            <av:Button xmlns:av="https://github.com/avaloniaui"
                       xmlns="using:Sample" />
            """;
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(markup);
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.SetBindingContext(
        [
            new AxamlMvvmSemanticMember("SaveCommand", "ICommand", IsCommand: true, IsWritable: false),
        ]);
        string? updatedMarkup = null;
        viewModel.MarkupChanged += (_, args) => updatedMarkup = args.Markup;
        AxamlBindingRowViewModel command = viewModel.BindingRows.Single(row => row.PropertyName == "Command");
        command.NewMemberName = "SaveCommand";

        viewModel.ApplyBindingRow(command);

        Assert.IsNotNull(updatedMarkup);
        StringAssert.Contains(updatedMarkup!, "{av:Binding SaveCommand}");
        Assert.AreEqual("{av:Binding SaveCommand}", viewModel.PreviewRoot!.Properties["Command"]);
    }

    [TestMethod]
    public async Task BindingRows_SendMissingMemberToWorkspaceReviewHandler()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<TextBox Text='unsaved draft' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.SetBindingContext([]);
        AxamlBindingRowViewModel row = viewModel.BindingRows.Single();
        row.NewMemberName = "Caption";
        bool invoked = false;
        viewModel.ApplyMissingBindingAsync = requestedRow =>
        {
            invoked = ReferenceEquals(requestedRow, row);
            return Task.FromResult(false);
        };

        await viewModel.ApplyBindingRowAsync(row);

        Assert.IsTrue(invoked);
        Assert.AreEqual("unsaved draft", viewModel.PreviewRoot!.Properties["Text"]);
        Assert.IsFalse(viewModel.CanUndo);
    }

    [TestMethod]
    public void DesignerViewModel_InvalidMarkupSurfacesErrorAndCanRecover()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel>");

        Assert.IsNull(viewModel.PreviewRoot);
        Assert.IsTrue(viewModel.HasPreview);
        Assert.IsFalse(string.IsNullOrWhiteSpace(viewModel.ErrorText));

        viewModel.LoadMarkup("<StackPanel />");

        Assert.IsNotNull(viewModel.PreviewRoot);
        Assert.IsTrue(viewModel.HasPreview);
        Assert.AreEqual(string.Empty, viewModel.ErrorText);
    }

    [TestMethod]
    public void DesignerViewModel_PreservesValidPreviewElementsWhenMarkupIsMalformed()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<StackPanel xmlns='https://github.com/avaloniaui'><TextBlock Text='Visible' /><Button Content=broken /><Label Content='Also visible' /></StackPanel>");

        Assert.IsNotNull(viewModel.PreviewRoot);
        Assert.IsTrue(viewModel.PreviewRoot.IsRecoveryRoot);
        Assert.AreEqual(3, viewModel.PreviewRoot.Children.Count);
        Assert.IsFalse(viewModel.PreviewRoot.Children[1].IsSupported);
        Assert.IsTrue(viewModel.HasPreview);
        StringAssert.Contains(viewModel.ErrorText, "Partial preview");
        Assert.IsFalse(viewModel.CanUndo);
    }

    [TestMethod]
    public void DesignerViewModel_ReportsCapabilitiesForSupportedAndUnknownControls()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup(
            "<Window xmlns='https://github.com/avaloniaui' xmlns:custom='using:Sample'><TextBox /><custom:SpecialEditor /></Window>");

        viewModel.SelectedNode = viewModel.PreviewRoot!.Children[0];
        StringAssert.Contains(viewModel.SelectedCapabilityText, "Editable: AcceptsReturn, AcceptsTab, AutomationProperties.HelpText, AutomationProperties.LabeledBy, AutomationProperties.Name, Background, BorderBrush, BorderThickness, ClipToBounds, CornerRadius, FlowDirection, FontFamily, FontSize, FontStretch, FontStyle, FontWeight, Foreground, Height, HorizontalAlignment, HorizontalContentAlignment, IsReadOnly, IsVisible, LineHeight, Margin, MaxHeight, MaxLength, MaxLines, MaxWidth, MinHeight, MinLines, MinWidth, Opacity, Padding, PasswordChar, PlaceholderForeground, PlaceholderText, Text, TextAlignment, TextWrapping, UseFloatingPlaceholder, UseLayoutRounding, VerticalAlignment, VerticalContentAlignment, Width, IsEnabled");
        StringAssert.Contains(viewModel.SelectedCapabilityText, "Binding analysis: Text");
        StringAssert.Contains(viewModel.SelectedCapabilityText, "MVVM generation: supported for named controls");

        viewModel.SelectedNode = viewModel.PreviewRoot.Children[1];
        StringAssert.Contains(viewModel.SelectedCapabilityText, "Safe placeholder preview only");
        StringAssert.Contains(viewModel.SelectedCapabilityText, "MVVM generation are unavailable");

        viewModel.LoadMarkup(
            "<Window xmlns='https://github.com/avaloniaui' xmlns:custom='urn:sample'><custom:Button /></Window>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "Safe placeholder preview only");

        viewModel.LoadMarkup("<StackPanel><TextBlock /></StackPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "appending supported");

        viewModel.LoadMarkup("<StackPanel>unmodeled text<TextBlock /></StackPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "correct invalid or unsupported markup");
        viewModel.AddButtonCommand.Execute(null);
        StringAssert.Contains(viewModel.StatusText, "Correct invalid inline text");

        viewModel.LoadMarkup("<DockPanel><TextBlock /></DockPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "docked children stay before Client");
        Assert.IsTrue(viewModel.IsDockPanelSelected);

        viewModel.LoadMarkup("<DockPanel LastChildFill='False'><TextBlock /></DockPanel>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "LastChildFill is disabled");

        viewModel.LoadMarkup("<Grid />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "next unoccupied cell");

        viewModel.LoadMarkup("<Grid RowDefinitions='Auto,,*' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "correct invalid or unsupported markup");
    }

    [TestMethod]
    public void DesignerViewModel_DockPanelPaletteKeepsClientLastAndAddsDockedChildren()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<DockPanel />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        Assert.IsTrue(viewModel.IsDockPanelSelected);
        Assert.AreEqual(AxamlDockPanelPlacement.Client, viewModel.SelectedDockPanelPlacement);
        viewModel.AddTextBlockCommand.Execute(null);

        viewModel.SelectedDockPanelPlacement = AxamlDockPanelPlacement.Top;
        viewModel.AddButtonCommand.Execute(null);
        viewModel.SelectedDockPanelPlacement = AxamlDockPanelPlacement.Bottom;
        viewModel.AddSeparatorCommand.Execute(null);

        Assert.AreEqual("Button", viewModel.PreviewRoot?.Children[0].TypeName);
        Assert.AreEqual("Top", viewModel.PreviewRoot?.Children[0].Properties["DockPanel.Dock"]);
        Assert.AreEqual("Separator", viewModel.PreviewRoot?.Children[1].TypeName);
        Assert.AreEqual("Bottom", viewModel.PreviewRoot?.Children[1].Properties["DockPanel.Dock"]);
        Assert.AreEqual("TextBlock", viewModel.PreviewRoot?.Children[2].TypeName);
        Assert.IsTrue(viewModel.CanUndo);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual(2, viewModel.PreviewRoot?.Children.Count);
    }

    [TestMethod]
    public void DesignerViewModel_AddControlPublishesMarkupAndReportsInvalidContainer()
    {
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup("<StackPanel />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        viewModel.AddTextBlockCommand.Execute(null);

        StringAssert.Contains(publishedMarkup, "<TextBlock />");
        StringAssert.Contains(viewModel.StatusText, "inserted");
        Assert.IsTrue(viewModel.CanUndo);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("<StackPanel />", publishedMarkup);

        viewModel.LoadMarkup("<TextBlock />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        viewModel.AddButtonCommand.Execute(null);
        StringAssert.Contains(viewModel.StatusText, "cannot contain another child");
    }

    [TestMethod]
    public void DesignerViewModel_RemovesSingleChildContentAndUndoRestoresIt()
    {
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup("<Border><Button /></Border>");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        StringAssert.Contains(viewModel.SelectedCapabilityText, "safe removal");
        viewModel.SelectedNode = viewModel.PreviewRoot!.Children.Single();

        Assert.IsTrue(viewModel.RemoveStructureCommand.CanExecute(null));
        viewModel.RemoveStructureCommand.Execute(null);

        Assert.AreEqual("<Border></Border>", publishedMarkup);
        Assert.IsTrue(viewModel.CanUndo);
        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("<Border><Button /></Border>", publishedMarkup);
    }

    [TestMethod]
    public void DesignerViewModel_PaletteAddsCatalogInputAndLayoutControls()
    {
        (string Markup, Action<AxamlDesignerViewModel> Execute)[] paletteActions =
        [
            ("<AutoCompleteBox />", viewModel => viewModel.AddAutoCompleteBoxCommand.Execute(null)),
            ("<Calendar />", viewModel => viewModel.AddCalendarCommand.Execute(null)),
            ("<CalendarDatePicker />", viewModel => viewModel.AddCalendarDatePickerCommand.Execute(null)),
            ("<ColorPicker />", viewModel => viewModel.AddColorPickerCommand.Execute(null)),
            ("<DatePicker />", viewModel => viewModel.AddDatePickerCommand.Execute(null)),
            ("<Image", viewModel => viewModel.AddImageCommand.Execute(null)),
            ("<Label />", viewModel => viewModel.AddLabelCommand.Execute(null)),
            ("<ItemsControl />", viewModel => viewModel.AddItemsControlCommand.Execute(null)),
            ("<ListBox />", viewModel => viewModel.AddListBoxCommand.Execute(null)),
            ("<Ellipse", viewModel => viewModel.AddEllipseCommand.Execute(null)),
            ("<Line", viewModel => viewModel.AddLineCommand.Execute(null)),
            ("<Polygon", viewModel => viewModel.AddPolygonCommand.Execute(null)),
            ("<Polyline", viewModel => viewModel.AddPolylineCommand.Execute(null)),
            ("<Rectangle", viewModel => viewModel.AddRectangleCommand.Execute(null)),
            ("<CheckBox />", viewModel => viewModel.AddCheckBoxCommand.Execute(null)),
            ("<ComboBox />", viewModel => viewModel.AddComboBoxCommand.Execute(null)),
            ("<NumericUpDown />", viewModel => viewModel.AddNumericUpDownCommand.Execute(null)),
            ("<RadioButton />", viewModel => viewModel.AddRadioButtonCommand.Execute(null)),
            ("<Slider />", viewModel => viewModel.AddSliderCommand.Execute(null)),
            ("<ToggleSwitch />", viewModel => viewModel.AddToggleSwitchCommand.Execute(null)),
            ("<Border />", viewModel => viewModel.AddBorderCommand.Execute(null)),
            ("<Canvas", viewModel => viewModel.AddCanvasCommand.Execute(null)),
            ("<ContentControl />", viewModel => viewModel.AddContentControlCommand.Execute(null)),
            ("<DockPanel />", viewModel => viewModel.AddDockPanelCommand.Execute(null)),
            ("<Expander />", viewModel => viewModel.AddExpanderCommand.Execute(null)),
            ("<GroupBox />", viewModel => viewModel.AddGroupBoxCommand.Execute(null)),
            ("<Grid />", viewModel => viewModel.AddGridCommand.Execute(null)),
            ("<ProgressBar />", viewModel => viewModel.AddProgressBarCommand.Execute(null)),
            ("<ScrollViewer />", viewModel => viewModel.AddScrollViewerCommand.Execute(null)),
            ("<Separator />", viewModel => viewModel.AddSeparatorCommand.Execute(null)),
            ("<StackPanel />", viewModel => viewModel.AddStackPanelCommand.Execute(null)),
            ("<TimePicker />", viewModel => viewModel.AddTimePickerCommand.Execute(null)),
            ("<TreeView />", viewModel => viewModel.AddTreeViewCommand.Execute(null)),
            ("<WrapPanel />", viewModel => viewModel.AddWrapPanelCommand.Execute(null)),
            ("<Viewbox />", viewModel => viewModel.AddViewboxCommand.Execute(null)),
            ("<UniformGrid />", viewModel => viewModel.AddUniformGridCommand.Execute(null)),
        ];

        foreach ((string expectedControl, Action<AxamlDesignerViewModel> execute) in paletteActions)
        {
            AxamlDesignerViewModel viewModel = new();
            viewModel.LoadMarkup("<StackPanel />");
            viewModel.SelectedNode = viewModel.PreviewRoot;

            execute(viewModel);

            StringAssert.Contains(viewModel.PreviewRoot?.Children.Single().SourceStartTag, expectedControl);
            Assert.IsTrue(viewModel.CanUndo);
            Assert.IsFalse(string.IsNullOrWhiteSpace(viewModel.StatusText));
        }

    }

    [TestMethod]
    public void SeparatorAppearance_ChangesAreUndoable()
    {
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup("<Menu><Separator BorderBrush='Blue' /></Menu>");
        viewModel.SelectedNode = viewModel.PreviewRoot?.Children.Single();
        viewModel.SelectedProperty = "BorderBrush";
        viewModel.SelectedValue = "Red";

        viewModel.ApplySelectedValueCommand.Execute(null);

        StringAssert.Contains(publishedMarkup, "<Separator BorderBrush='Red' />");
        viewModel.UndoCommand.Execute(null);
        StringAssert.Contains(publishedMarkup, "<Separator BorderBrush='Blue' />");
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(publishedMarkup, "<Separator BorderBrush='Red' />");
    }

    [TestMethod]
    public async Task DesignerViewModel_ImageSourceEditsAreUndoableAndBindingsRemainReadOnly()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<Image xmlns='https://github.com/avaloniaui' Source='avares://Sample/Assets/old.png' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;

        var source = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Source");
        Assert.IsTrue(source.TrySetValue("avares://Sample/Assets/new.png"));
        await viewModel.PropertyProvider.ApplyAsync();
        Assert.AreEqual("avares://Sample/Assets/new.png", viewModel.PreviewRoot!.Properties["Source"]);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("avares://Sample/Assets/old.png", viewModel.PreviewRoot!.Properties["Source"]);
        viewModel.RedoCommand.Execute(null);
        Assert.AreEqual("avares://Sample/Assets/new.png", viewModel.PreviewRoot!.Properties["Source"]);

        viewModel.LoadMarkup("<Image xmlns='https://github.com/avaloniaui' Source='{Binding Logo}' />");
        viewModel.SelectedNode = viewModel.PreviewRoot;
        source = viewModel.PropertyProvider.Properties.Single(static property => property.Name == "Source");
        Assert.IsFalse(source.TrySetValue("avares://Sample/Assets/new.png"));
    }

    [TestMethod]
    public void DesignerViewModel_PaletteAddsStaticItemsToMatchingContainers()
    {
        (string Markup, string ItemType, Func<AxamlDesignerViewModel, bool> CanExecute, Action<AxamlDesignerViewModel> Execute)[] paletteActions =
        [
            ("<ComboBox />", "ComboBoxItem", viewModel => viewModel.AddComboBoxItemCommand.CanExecute(null), viewModel => viewModel.AddComboBoxItemCommand.Execute(null)),
            ("<ListBox />", "ListBoxItem", viewModel => viewModel.AddListBoxItemCommand.CanExecute(null), viewModel => viewModel.AddListBoxItemCommand.Execute(null)),
            ("<TreeView />", "TreeViewItem", viewModel => viewModel.AddTreeViewItemCommand.CanExecute(null), viewModel => viewModel.AddTreeViewItemCommand.Execute(null)),
        ];

        foreach ((string markup, string itemType, Func<AxamlDesignerViewModel, bool> canExecute, Action<AxamlDesignerViewModel> execute) in paletteActions)
        {
            AxamlDesignerViewModel viewModel = new();
            string? publishedMarkup = null;
            viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
            viewModel.LoadMarkup("<StackPanel />");
            viewModel.SelectedNode = viewModel.PreviewRoot;
            Assert.IsFalse(canExecute(viewModel), itemType);

            viewModel.LoadMarkup(markup);
            viewModel.SelectedNode = viewModel.PreviewRoot;
            Assert.IsTrue(canExecute(viewModel), itemType);
            Assert.AreEqual(itemType == "ComboBoxItem", viewModel.AddComboBoxItemCommand.CanExecute(null), itemType);
            Assert.AreEqual(itemType == "ListBoxItem", viewModel.AddListBoxItemCommand.CanExecute(null), itemType);
            Assert.AreEqual(itemType == "TreeViewItem", viewModel.AddTreeViewItemCommand.CanExecute(null), itemType);

            execute(viewModel);

            Assert.AreEqual(itemType, viewModel.PreviewRoot!.Children.Single().TypeName);
            Assert.IsTrue(viewModel.PreviewRoot.IsSupported, itemType);
            viewModel.UndoCommand.Execute(null);
            Assert.AreEqual(markup, publishedMarkup, itemType);
        }

        AxamlDesignerViewModel unsupportedViewModel = new();
        unsupportedViewModel.LoadMarkup("<ComboBox ItemsSource='{Binding Options}' />");
        unsupportedViewModel.SelectedNode = unsupportedViewModel.PreviewRoot;
        Assert.IsFalse(unsupportedViewModel.AddComboBoxItemCommand.CanExecute(null));

        AxamlDesignerViewModel nestedTreeViewModel = new();
        nestedTreeViewModel.LoadMarkup("<TreeView><TreeViewItem Header='Parent' /></TreeView>");
        nestedTreeViewModel.SelectedNode = nestedTreeViewModel.PreviewRoot!.Children.Single();
        Assert.IsTrue(nestedTreeViewModel.AddTreeViewItemCommand.CanExecute(null));
        nestedTreeViewModel.AddTreeViewItemCommand.Execute(null);
        Assert.AreEqual("TreeViewItem", nestedTreeViewModel.SelectedNode!.Children.Single().TypeName);
    }

    [TestMethod]
    public void DesignerViewModel_ResizeElementPublishesOneUndoableLayoutEdit()
    {
        AxamlDesignerViewModel viewModel = new();
        string? publishedMarkup = null;
        viewModel.MarkupChanged += (_, args) => publishedMarkup = args.Markup;
        viewModel.LoadMarkup("<StackPanel><TextBlock Text='Resize me' /></StackPanel>");
        AxamlPreviewNode node = viewModel.PreviewRoot!;

        Assert.IsTrue(viewModel.ResizeElement(node, 180.5, 72.5));
        StringAssert.Contains(publishedMarkup, "Width=\"180.5\"");
        StringAssert.Contains(publishedMarkup, "Height=\"72.5\"");
        Assert.AreEqual("Width", viewModel.SelectedProperty);

        viewModel.UndoCommand.Execute(null);
        Assert.AreEqual("<StackPanel><TextBlock Text='Resize me' /></StackPanel>", publishedMarkup);
        viewModel.RedoCommand.Execute(null);
        StringAssert.Contains(publishedMarkup, "Width=\"180.5\"");
        StringAssert.Contains(publishedMarkup, "Height=\"72.5\"");
    }

    [TestMethod]
    public void DesignerViewModel_ResizeElementClampsDimensionsAndRejectsUnsupportedMarkup()
    {
        AxamlDesignerViewModel viewModel = new();
        viewModel.LoadMarkup("<StackPanel />");

        Assert.IsTrue(viewModel.ResizeElement(viewModel.PreviewRoot!, 9000, 0));
        StringAssert.Contains(viewModel.PreviewRoot!.SourceStartTag, "Width=\"4096\"");
        StringAssert.Contains(viewModel.PreviewRoot.SourceStartTag, "Height=\"16\"");

        viewModel.LoadMarkup("<StackPanel xmlns='https://github.com/avaloniaui'><StackPanel.Width>120</StackPanel.Width></StackPanel>");
        string originalMarkup = viewModel.PreviewRoot!.SourceStartTag!;
        Assert.IsFalse(viewModel.ResizeElement(viewModel.PreviewRoot, 200, 80));
        Assert.IsFalse(viewModel.CanUndo);
        Assert.AreEqual(originalMarkup, viewModel.PreviewRoot.SourceStartTag);
        StringAssert.Contains(viewModel.StatusText, "resize failed");
    }
}
