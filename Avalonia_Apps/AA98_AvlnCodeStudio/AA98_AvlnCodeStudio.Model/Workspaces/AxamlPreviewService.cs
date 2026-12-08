using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AA98_AvlnCodeStudio.Model.Workspaces;

/// <summary>
/// Parses AXAML into a bounded safe preview tree without loading or instantiating user types.
/// </summary>
public sealed class AxamlPreviewService
{
    private static readonly XNamespace s_avaloniaNamespace = "https://github.com/avaloniaui";
    private static readonly XNamespace s_xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const int MaximumDocumentCharacters = 1_000_000;
    private const int MaximumTreeDepth = 64;
    private const int MaximumControls = 2_000;
    private const int MaximumGridCells = 100_000;
    /// <summary>
    /// Parses an AXAML document and returns its preview tree.
    /// </summary>
    public AxamlPreviewNode Parse(string axaml) => Parse(axaml, null, null);

    public AxamlPreviewNode Parse(string axaml, string? documentPath, string? projectRoot)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        XDocument document = LoadDocument(axaml);
        XElement root = document.Root
            ?? throw new InvalidDataException("The AXAML document has no root element.");
        int controlCount = 0;
        return ParseElement(
            root,
            axaml,
            depth: 0,
            ref controlCount,
            parentTypeName: null,
            parentSourceStartOffset: -1,
            parentHasSafeGridLayout: false,
            resources: new AxamlPreviewResources(documentPath, projectRoot));
    }

    private static XDocument LoadDocument(string axaml)
    {
        if (axaml.Length > MaximumDocumentCharacters)
        {
            throw new InvalidDataException($"AXAML preview is limited to {MaximumDocumentCharacters} characters.");
        }

        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumDocumentCharacters,
            MaxCharactersFromEntities = 0,
        };
        using StringReader textReader = new(axaml);
        using XmlReader xmlReader = XmlReader.Create(textReader, settings);
        return XDocument.Load(xmlReader, LoadOptions.SetLineInfo);
    }

    private static IReadOnlyDictionary<string, string> GetNamespaceBindings(XElement element)
    {
        Dictionary<string, string> bindings = new(StringComparer.Ordinal);
        foreach (XElement ancestor in element.AncestorsAndSelf().Reverse())
        {
            foreach (XAttribute declaration in ancestor.Attributes().Where(static attribute => attribute.IsNamespaceDeclaration))
            {
                string prefix = declaration.Name.Namespace == XNamespace.Xmlns
                    ? declaration.Name.LocalName
                    : string.Empty;
                if (declaration.Value.Length == 0)
                {
                    bindings.Remove(prefix);
                }
                else
                {
                    bindings[prefix] = declaration.Value;
                }
            }
        }

        return bindings;
    }

    public AxamlPreviewParseResult ParseForPreview(string axaml, string? documentPath = null, string? projectRoot = null)
    {
        try
        {
            return new AxamlPreviewParseResult(Parse(axaml, documentPath, projectRoot), null);
        }
        catch (XmlException exception)
        {
            if (axaml.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase))
            {
                throw;
            }

            AxamlPreviewNode? recoveredRoot = RecoverValidElements(axaml, exception);
            return recoveredRoot is null
                ? new AxamlPreviewParseResult(null, exception.Message)
                : new AxamlPreviewParseResult(recoveredRoot, recoveredRoot.Diagnostic);
        }
    }

    public bool CanEditText(AxamlPreviewNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        string? propertyName = GetEditablePropertyName(node.TypeName);
        return propertyName is not null
            && node.Children.Count == 0
            && !node.HasInlineText
            && CanEditProperty(node, propertyName);
    }

    public bool CanEditProperty(AxamlPreviewNode node, string propertyName)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        return node.IsSupported
            && GetEditableProperties(node).Contains(propertyName, StringComparer.Ordinal)
            && node.SourceStartOffset >= 0
            && !node.AmbiguousRepeatButtonProperties.Contains(propertyName, StringComparer.Ordinal)
            && !(propertyName == "StrokeDashArray" && node.HasUnsafeStrokeDashArraySource)
            && !(propertyName == "StrokeDashOffset" && node.HasUnsafeStrokeDashOffsetSource)
            && !(propertyName == "BoxShadow" && node.HasUnsafeBoxShadowSource)
            && !(propertyName == "PasswordChar" && node.HasUnsafePasswordCharSource)
            && !(propertyName == "Background" && node.HasUnsafeGridBackgroundSource)
            && !(propertyName == "IsHitTestVisible" && node.HasUnsafeIsHitTestVisibleSource)
            && !(propertyName == "AutomationProperties.HelpText" && node.HasUnsafeAutomationHelpTextSource)
            && !(propertyName == "AutomationProperties.Name" && node.HasUnsafeAutomationNameSource)
            && !(propertyName == "AutomationProperties.LiveSetting" && node.HasUnsafeAutomationLiveSettingSource)
            && !(propertyName == "AutomationProperties.HeadingLevel" && node.HasUnsafeAutomationHeadingLevelSource)
            && !(propertyName == "AutomationProperties.AccessibilityView" && node.HasUnsafeAutomationAccessibilityViewSource)
            && !(propertyName == "AutomationProperties.ControlTypeOverride" && node.HasUnsafeAutomationControlTypeOverrideSource)
            && !(propertyName == "AutomationProperties.AutomationId" && node.HasUnsafeAutomationIdSource)
            && !(propertyName == "AutomationProperties.LabeledBy")
            && !(node.TypeName == "RepeatButton" && propertyName == "Content" && node.HasChildElements)
            && !(propertyName == "TextWrapping" && node.HasUnsafeTextWrappingSource)
            && !(propertyName == "TextTrimming" && node.HasUnsafeTextTrimmingSource)
            && !(propertyName == "TextDecorations" && node.HasUnsafeTextDecorationsSource)
            && !(propertyName == "TextAlignment" && node.HasUnsafeTextAlignmentSource)
            && !(propertyName == "MaxLines" && node.HasUnsafeMaxLinesSource)
            && !(propertyName == "LineSpacing" && node.HasUnsafeLineSpacingSource)
            && !(propertyName == "LetterSpacing" && node.HasUnsafeLetterSpacingSource)
            && !(propertyName == "FontStretch" && node.HasUnsafeFontStretchSource)
            && !(propertyName == "Orientation" && node.HasUnsafeOrientationSource)
            && (!node.Properties.TryGetValue(propertyName, out string? value)
                || !IsMarkupExtensionValue(node.TypeName, propertyName, value))
            && !(propertyName == GetEditablePropertyName(node.TypeName) && node.HasInlineText)
            && !node.PropertyElementNames.Contains($"{node.TypeName}.{propertyName}", StringComparer.Ordinal);
    }

    public IReadOnlyList<string> GetEditableProperties(AxamlPreviewNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!AxamlControlCatalog.TryGet(node.TypeName, out AxamlControlCapability capability))
        {
            return [];
        }

        return node.ParentTypeName switch
        {
            "Canvas" => [.. capability.EditableProperties, "Canvas.Left", "Canvas.Top", "Canvas.Right", "Canvas.Bottom"],
            "DockPanel" => [.. capability.EditableProperties, "DockPanel.Dock"],
            "Grid" when node.ParentHasSafeGridLayout =>
                [.. capability.EditableProperties, "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan"],
            _ => capability.EditableProperties,
        };
    }

    public string UpdateTextAttribute(string axaml, AxamlPreviewNode node, string value)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(value);
        if (!CanEditText(node))
        {
            throw new InvalidOperationException($"The '{node.TypeName}' preview element cannot be edited.");
        }

        string propertyName = GetEditablePropertyName(node.TypeName)!;
        return UpdateAttribute(axaml, node, propertyName, value);
    }

    public string UpdateAttribute(string axaml, AxamlPreviewNode node, string propertyName, string value)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(value);

        if (propertyName is "AutomationProperties.HelpText" or "AutomationProperties.Name" or "AutomationProperties.LiveSetting" or "AutomationProperties.HeadingLevel" or "AutomationProperties.AccessibilityView" or "AutomationProperties.ControlTypeOverride" or "AutomationProperties.AutomationId"
            && AxamlPropertyValueValidator.Validate(node.TypeName, propertyName, value) is { } validationError)
        {
            throw new InvalidOperationException($"The '{propertyName}' value is invalid: {validationError}");
        }

        if (propertyName is "Canvas.Left" or "Canvas.Top" or "Canvas.Right" or "Canvas.Bottom" && node.ParentTypeName == "Canvas")
        {
            return UpdateCanvasPosition(axaml, node, propertyName, value);
        }

        if (propertyName == "DockPanel.Dock" && node.ParentTypeName == "DockPanel")
        {
            return UpdateDockPanelDock(axaml, node, value);
        }

        if (propertyName is "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan"
            && node.ParentTypeName == "Grid")
        {
            return UpdateGridCell(axaml, node, propertyName, value);
        }

        return UpdateAttributeCore(axaml, node, propertyName, value, allowExistingBinding: false);
    }

    public string UpdateBinding(
        string axaml,
        AxamlPreviewNode node,
        string propertyName,
        string memberName,
        AxamlBindingMode bindingMode = AxamlBindingMode.Default,
        AxamlBindingUpdateSourceTrigger updateSourceTrigger = AxamlBindingUpdateSourceTrigger.Default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(memberName);
        if (!Enum.IsDefined(bindingMode))
        {
            throw new ArgumentOutOfRangeException(nameof(bindingMode));
        }

        if (!Enum.IsDefined(updateSourceTrigger))
        {
            throw new ArgumentOutOfRangeException(nameof(updateSourceTrigger));
        }

        if (!AxamlMvvmMemberName.IsValid(memberName))
        {
            throw new InvalidOperationException($"'{memberName}' is not a valid simple ViewModel member name.");
        }

        if (!AxamlControlCatalog.TryGet(node.TypeName, out AxamlControlCapability capability)
            || !capability.BindableProperties.Any(property => property.Name == propertyName)
            || !node.IsSupported
            || node.SourceStartOffset < 0
            || node.PropertyElementNames.Contains($"{node.TypeName}.{propertyName}", StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"The '{propertyName}' binding on '{node.TypeName}' cannot be edited safely.");
        }

        if (!string.Equals(node.BindingSourceSnapshot, axaml, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The AXAML source changed; select the preview element again.");
        }

        if (node.HasUnsafeBindingScope || node.AmbiguousBindingProperties.Contains(propertyName, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The binding source or property is ambiguous and cannot be edited safely.");
        }

        string kind = GetNewBindingKind(node);
        if (node.Properties.TryGetValue(propertyName, out string? existing) && existing.TrimStart().StartsWith('{'))
        {
            if (AxamlEditableBinding.ReadPath(existing, out _, out _, node.NamespaceBindings) is null)
            {
                throw new InvalidOperationException("The existing binding expression cannot be edited safely.");
            }

            string trimmed = existing.TrimStart();
            int kindEnd = 1;
            while (kindEnd < trimmed.Length && !char.IsWhiteSpace(trimmed[kindEnd]) && trimmed[kindEnd] != ',')
            {
                kindEnd++;
            }
            kind = trimmed[1..kindEnd];
        }

        List<string> options = [];
        if (bindingMode != AxamlBindingMode.Default)
        {
            options.Add($"Mode={bindingMode}");
        }
        if (updateSourceTrigger != AxamlBindingUpdateSourceTrigger.Default)
        {
            options.Add($"UpdateSourceTrigger={updateSourceTrigger}");
        }

        string optionSuffix = options.Count == 0 ? string.Empty : $", {string.Join(", ", options)}";
        return UpdateAttributeCore(
            axaml,
            node,
            propertyName,
            $"{{{kind} {memberName}{optionSuffix}}}",
            allowExistingBinding: true);
    }

    private static string GetNewBindingKind(AxamlPreviewNode node)
    {
        if (!node.NamespaceBindings.TryGetValue(string.Empty, out string? defaultNamespace)
            || string.Equals(defaultNamespace, s_avaloniaNamespace.NamespaceName, StringComparison.Ordinal))
        {
            return "Binding";
        }

        string? prefix = node.NamespaceBindings
            .Where(binding => binding.Key.Length > 0
                && string.Equals(binding.Value, s_avaloniaNamespace.NamespaceName, StringComparison.Ordinal))
            .Select(static binding => binding.Key)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .FirstOrDefault();
        if (prefix is null)
        {
            throw new InvalidOperationException(
                "A new binding cannot be created because the control has no in-scope Avalonia namespace prefix.");
        }

        return $"{prefix}:Binding";
    }

    private string UpdateAttributeCore(
        string axaml,
        AxamlPreviewNode node,
        string propertyName,
        string value,
        bool allowExistingBinding,
        bool allowQualifiedAttachedProperty = false,
        string? insertedAttributeName = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(value);
        if (!CanUpdateProperty(node, propertyName, allowExistingBinding, allowQualifiedAttachedProperty))
        {
            throw new InvalidOperationException($"The '{propertyName}' property on '{node.TypeName}' cannot be edited.");
        }

        int tagStart = node.SourceStartOffset;
        if (tagStart >= axaml.Length || axaml[tagStart] != '<')
        {
            throw new InvalidDataException("The AXAML source changed; select the preview element again.");
        }

        int tagEnd = FindStartTagEnd(axaml, tagStart);
        if (node.SourceStartTag is null
            || !axaml.AsSpan(tagStart, tagEnd - tagStart + 1).SequenceEqual(node.SourceStartTag.AsSpan()))
        {
            throw new InvalidDataException("The AXAML source changed; select the preview element again.");
        }

        if (node.TypeName == "RepeatButton"
            || propertyName == "TextAlignment" && node.TypeName is "TextBox" or "TextBlock"
            || propertyName is "TextTrimming" or "TextDecorations" or "MaxLines" or "LineSpacing" or "LetterSpacing" && node.TypeName == "TextBlock")
        {
            AxamlPreviewNode current = Parse(axaml);
            AxamlPreviewNode? FindNode(AxamlPreviewNode candidate) =>
                candidate.SourceStartOffset == tagStart
                    ? candidate
                    : candidate.Children.Select(FindNode).FirstOrDefault(static child => child is not null);
            AxamlPreviewNode? currentNode = FindNode(current);
            if (currentNode is null
                || currentNode.TypeName != node.TypeName
                || !CanUpdateProperty(currentNode, propertyName, allowExistingBinding, allowQualifiedAttachedProperty))
            {
                throw new InvalidDataException("The AXAML source changed; select the preview element again.");
            }
        }

        int elementNameStart = tagStart + 1;
        int elementNameEnd = elementNameStart;
        while (elementNameEnd < tagEnd
            && !char.IsWhiteSpace(axaml[elementNameEnd])
            && axaml[elementNameEnd] is not '/' and not '>')
        {
            elementNameEnd++;
        }

        string sourceTypeName = axaml[elementNameStart..elementNameEnd];
        int prefixSeparator = sourceTypeName.LastIndexOf(':');
        if (prefixSeparator >= 0)
        {
            sourceTypeName = sourceTypeName[(prefixSeparator + 1)..];
        }

        if (!string.Equals(sourceTypeName, node.TypeName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The AXAML source changed; select the preview element again.");
        }

        int attributeStart = FindAttributeValueStart(
            axaml,
            tagStart,
            tagEnd,
            propertyName,
            matchQualifiedName: allowQualifiedAttachedProperty,
            out int attributeNameStart,
            out int attributeEnd);
        if (value.Length == 0)
        {
            return attributeStart < 0
                ? axaml
                : string.Concat(axaml.AsSpan(0, attributeNameStart), axaml.AsSpan(attributeEnd));
        }

        string sourceValue = AxamlPropertyValueValidator.IsFormatProperty(node.TypeName, propertyName)
            && value.TrimStart().StartsWith('{')
            && !value.TrimStart().StartsWith("{}", StringComparison.Ordinal)
                ? $"{{}}{value}"
                : value;
        string escapedValue = EscapeAttributeValue(sourceValue);
        if (attributeStart >= 0)
        {
            char quote = axaml[attributeStart - 1];
            int valueQuoteEnd = axaml.IndexOf(quote, attributeStart);
            if (valueQuoteEnd < 0 || valueQuoteEnd > tagEnd)
            {
                throw new InvalidDataException("The AXAML text attribute is malformed.");
            }

            return string.Concat(axaml.AsSpan(0, attributeStart), escapedValue, axaml.AsSpan(valueQuoteEnd));
        }

        int insertionOffset = tagEnd;
        while (insertionOffset > tagStart && char.IsWhiteSpace(axaml[insertionOffset - 1]))
        {
            insertionOffset--;
        }

        if (insertionOffset > tagStart && axaml[insertionOffset - 1] == '/')
        {
            insertionOffset--;
        }

        string separator = insertionOffset > tagStart && char.IsWhiteSpace(axaml[insertionOffset - 1])
            ? string.Empty
            : " ";
        return string.Concat(
            axaml.AsSpan(0, insertionOffset),
            $"{separator}{insertedAttributeName ?? propertyName}=\"{escapedValue}\"",
            axaml.AsSpan(insertionOffset));
    }

    private bool CanUpdateProperty(
        AxamlPreviewNode node,
        string propertyName,
        bool allowExistingBinding,
        bool allowQualifiedAttachedProperty)
    {
        return CanEditProperty(node, propertyName)
            || node.IsSupported
                && node.SourceStartOffset >= 0
                && !node.PropertyElementNames.Contains($"{node.TypeName}.{propertyName}", StringComparer.Ordinal)
                && (allowExistingBinding
                    && AxamlControlCatalog.TryGet(node.TypeName, out AxamlControlCapability capability)
                    && capability.BindableProperties.Any(property => property.Name == propertyName)
                    || allowQualifiedAttachedProperty
                    && propertyName is "Grid.Row" or "Grid.Column" or "Canvas.Left" or "Canvas.Top" or "Canvas.Right" or "Canvas.Bottom" or "DockPanel.Dock");
    }

    public string InsertChildControl(
        string axaml,
        AxamlPreviewNode parent,
        string childTypeName,
        AxamlDockPanelPlacement? dockPanelPlacement = null)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(childTypeName);
        if (!parent.IsSupported
            || !AxamlControlCatalog.TryGet(parent.TypeName, out AxamlControlCapability parentCapability)
            || parentCapability.MaximumChildren == 0
            || parent.Children.Count >= parentCapability.MaximumChildren)
        {
            throw new InvalidOperationException($"The '{parent.TypeName}' control cannot contain another child.");
        }

        if (parent.TypeName is "ContextMenu" or "ToolTip")
        {
            AxamlPreviewNode currentParent = FindNodeAtSourceOffset(Parse(axaml), parent.SourceStartOffset)
                ?? throw new InvalidDataException("The selected container no longer exists in the AXAML source.");
            if (!currentParent.IsSupported
                || !currentParent.CanAppendChildren
                || currentParent.Children.Count != parent.Children.Count
                || currentParent.Children.Where((child, index) =>
                    child.TypeName != parent.Children[index].TypeName
                    || child.SourceStartOffset != parent.Children[index].SourceStartOffset).Any())
            {
                throw new InvalidOperationException(
                    "The container source changed or contains unsupported items; select it again before inserting.");
            }

            ValidateSourceTag(axaml, currentParent);
            foreach (AxamlPreviewNode child in parent.Children)
            {
                ValidateSourceTag(axaml, child);
            }
        }

        if (!AxamlControlCatalog.TryGet(childTypeName, out _))
        {
            throw new InvalidOperationException($"The '{childTypeName}' control is not in the supported designer catalog.");
        }

        if (!AllowsChildType(parentCapability, childTypeName))
        {
            throw new InvalidOperationException(
                $"The '{parent.TypeName}' control only accepts: {string.Join(", ", parentCapability.AllowedChildTypes)}.");
        }

        bool isGrid = string.Equals(parent.TypeName, "Grid", StringComparison.Ordinal);
        bool isCanvas = string.Equals(parent.TypeName, "Canvas", StringComparison.Ordinal);
        bool isDockPanel = string.Equals(parent.TypeName, "DockPanel", StringComparison.Ordinal);
        bool dockPanelFillsLastChild = isDockPanel
            && !string.Equals(
                parent.Properties.GetValueOrDefault("LastChildFill"),
                "False",
                StringComparison.OrdinalIgnoreCase);
        if (isDockPanel)
        {
            if (dockPanelPlacement is null)
            {
                throw new InvalidOperationException("Choose a DockPanel child placement before inserting a control.");
            }

            if (!Enum.IsDefined(dockPanelPlacement.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(dockPanelPlacement));
            }

            if (!parent.CanAppendChildren)
            {
                throw new InvalidOperationException(
                    "Correct invalid or unsupported DockPanel markup before adding controls; placement requires a simple panel with a literal LastChildFill value.");
            }

            if (dockPanelFillsLastChild
                && dockPanelPlacement == AxamlDockPanelPlacement.Client
                && parent.HasChildElements)
            {
                throw new InvalidOperationException(
                    "A DockPanel with LastChildFill enabled can have only one client child; add docked children before the client child.");
            }

            if (dockPanelFillsLastChild
                && dockPanelPlacement != AxamlDockPanelPlacement.Client
                && !parent.HasChildElements)
            {
                throw new InvalidOperationException(
                    "Add the DockPanel client child first; docked children are inserted before it.");
            }

            if (!dockPanelFillsLastChild && dockPanelPlacement == AxamlDockPanelPlacement.Client)
            {
                throw new InvalidOperationException(
                    "Client placement requires DockPanel LastChildFill to be enabled.");
            }
        }

        (int Row, int Column) gridCell = isGrid
            ? GetNextGridCell(parent)
            : (-1, -1);
        if (parent.HasInlineText)
        {
            throw new InvalidOperationException(
                "Correct invalid inline text before adding controls; panels require controls or supported property elements as children.");
        }

        if (parent.HasChildElements && !parent.CanAppendChildren && !parent.CanAddGridChild)
        {
            throw new InvalidOperationException(
                "Correct or simplify unsupported child/property markup before adding controls; existing content is preserved.");
        }

        if (parent.SourceStartOffset < 0 || parent.SourceStartTag is null)
        {
            throw new InvalidOperationException(
                "The selected container cannot be located safely; refresh the preview before adding controls.");
        }

        int tagStart = parent.SourceStartOffset;
        int tagEnd = FindStartTagEnd(axaml, tagStart);
        if (!axaml.AsSpan(tagStart, tagEnd - tagStart + 1).SequenceEqual(parent.SourceStartTag.AsSpan()))
        {
            throw new InvalidDataException("The AXAML source changed; select the container again.");
        }

        if (isGrid || parentCapability.AllowsSafeChildRemoval)
        {
            GetStructureChild(axaml, parent, child: null, allowDockPanelStructure: isDockPanel);
        }

        string qualifiedName = GetElementName(parent.SourceStartTag);
        int colon = qualifiedName.LastIndexOf(':');
        string prefix = colon < 0 ? string.Empty : qualifiedName[..(colon + 1)];
        string childQualifiedName = prefix + childTypeName;
        string placementAttributes = isGrid
            ? $" {prefix}Grid.Row=\"{gridCell.Row}\" {prefix}Grid.Column=\"{gridCell.Column}\""
            : isDockPanel && dockPanelPlacement != AxamlDockPanelPlacement.Client
                ? $" {prefix}DockPanel.Dock=\"{dockPanelPlacement}\""
                : isCanvas
                    ? $" {prefix}Canvas.Left=\"{parent.Children.Count * 24}\" {prefix}Canvas.Top=\"{parent.Children.Count * 24}\""
            : string.Empty;
        string childMarkup = $"<{childQualifiedName}{placementAttributes} />";
        string lineIndentation = GetLineIndentation(axaml, tagStart);
        string childIndentation = lineIndentation + "  ";
        string newline = axaml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        if (parent.HasChildElements)
        {
            if (isDockPanel && dockPanelFillsLastChild && dockPanelPlacement != AxamlDockPanelPlacement.Client)
            {
                AxamlPreviewNode fillChild = parent.Children.Last();
                int childStart = fillChild.SourceStartOffset;
                if (childStart < 0)
                {
                    throw new InvalidOperationException("The DockPanel client child cannot be located safely in the source.");
                }

                int childLineStart = axaml.LastIndexOf('\n', childStart - 1) + 1;
                bool childStartsOnOwnLine = axaml.AsSpan(childLineStart, childStart - childLineStart)
                    .Trim()
                    .IsEmpty;
                int dockedChildInsertionOffset = childStartsOnOwnLine ? childLineStart : childStart;
                string dockedChildInsertion = childStartsOnOwnLine
                    ? $"{childIndentation}{childMarkup}{newline}"
                    : $"{newline}{childIndentation}{childMarkup}{newline}{lineIndentation}";
                return string.Concat(
                    axaml.AsSpan(0, dockedChildInsertionOffset),
                    dockedChildInsertion,
                    axaml.AsSpan(dockedChildInsertionOffset));
            }

            int appendClosingTagStart = FindMatchingEndTag(axaml, tagEnd, qualifiedName);
            int closingLineStart = axaml.LastIndexOf('\n', appendClosingTagStart - 1) + 1;
            bool closingTagHasOwnLine = axaml.AsSpan(closingLineStart, appendClosingTagStart - closingLineStart)
                .Trim()
                .IsEmpty;
            int appendInsertionOffset = closingTagHasOwnLine ? closingLineStart : appendClosingTagStart;
            string insertion = closingTagHasOwnLine
                ? $"{childIndentation}{childMarkup}{newline}"
                : $"{newline}{childIndentation}{childMarkup}{newline}{lineIndentation}";
            return string.Concat(
                axaml.AsSpan(0, appendInsertionOffset),
                insertion,
                axaml.AsSpan(appendInsertionOffset));
        }

        int insertionOffset = tagEnd;
        while (insertionOffset > tagStart && char.IsWhiteSpace(axaml[insertionOffset - 1]))
        {
            insertionOffset--;
        }

        if (insertionOffset > tagStart && axaml[insertionOffset - 1] == '/')
        {
            int openingTagEnd = insertionOffset - 1;
            while (openingTagEnd > tagStart && char.IsWhiteSpace(axaml[openingTagEnd - 1]))
            {
                openingTagEnd--;
            }

            string openingTag = axaml[tagStart..openingTagEnd] + ">";
            string closingTag = $"</{qualifiedName}>";
            return string.Concat(
                axaml[..tagStart],
                openingTag,
                newline,
                childIndentation,
                childMarkup,
                newline,
                lineIndentation,
                closingTag,
                axaml[(tagEnd + 1)..]);
        }

        int closingTagStart = FindMatchingEndTag(axaml, tagEnd, qualifiedName);

        return string.Concat(
            axaml[..closingTagStart],
            newline,
            childIndentation,
            childMarkup,
            newline,
            lineIndentation,
            axaml[closingTagStart..]);
    }

    public string InsertContextMenu(string axaml, AxamlPreviewNode control)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(control);
        if (!CanHostContextMenu(control.TypeName) || !control.IsSupported)
        {
            throw new InvalidOperationException("Context menus can only be added to a supported control.");
        }

        ValidateSourceTag(axaml, control);
        AxamlPreviewNode currentControl = FindNodeAtSourceOffset(Parse(axaml), control.SourceStartOffset)
            ?? throw new InvalidDataException("The selected control no longer exists in the AXAML source.");
        string propertyElementName = $"{currentControl.TypeName}.ContextMenu";
        if (!CanHostContextMenu(currentControl.TypeName)
            || !currentControl.IsSupported
            || currentControl.Properties.ContainsKey("ContextMenu")
            || currentControl.PropertyElementNames.Contains(propertyElementName, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                "The selected control already has a ContextMenu or contains unsupported context-menu markup.");
        }

        string qualifiedName = GetElementName(currentControl.SourceStartTag!);
        int colon = qualifiedName.LastIndexOf(':');
        string prefix = colon < 0 ? string.Empty : qualifiedName[..(colon + 1)];
        return InsertPropertyElement(
            axaml,
            currentControl,
            "ContextMenu",
            [$"<{prefix}ContextMenu />"]);
    }

    public string InsertToolTip(string axaml, AxamlPreviewNode control)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(control);
        if (!CanHostToolTip(control.TypeName) || !control.IsSupported)
        {
            throw new InvalidOperationException("Tooltips can only be added to a supported control.");
        }

        ValidateSourceTag(axaml, control);
        AxamlPreviewNode currentControl = FindNodeAtSourceOffset(Parse(axaml), control.SourceStartOffset)
            ?? throw new InvalidDataException("The selected control no longer exists in the AXAML source.");
        string propertyElementName = $"{currentControl.TypeName}.ToolTip";
        if (!CanHostToolTip(currentControl.TypeName)
            || !currentControl.IsSupported
            || currentControl.Properties.ContainsKey("ToolTip")
            || currentControl.PropertyElementNames.Contains(propertyElementName, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                "The selected control already has a ToolTip or contains unsupported tooltip markup.");
        }

        string qualifiedName = GetElementName(currentControl.SourceStartTag!);
        int colon = qualifiedName.LastIndexOf(':');
        string prefix = colon < 0 ? string.Empty : qualifiedName[..(colon + 1)];
        return InsertPropertyElement(
            axaml,
            currentControl,
            "ToolTip",
            [
                $"<{prefix}ToolTip>",
                $"  <{prefix}TextBlock Text=\"Helpful text\" />",
                $"</{prefix}ToolTip>",
            ]);
    }

    private static string InsertPropertyElement(
        string axaml,
        AxamlPreviewNode control,
        string propertyName,
        string[] valueLines)
    {
        int tagStart = control.SourceStartOffset;
        int tagEnd = ValidateSourceTag(axaml, control);
        string qualifiedName = GetElementName(control.SourceStartTag!);
        string propertyElementName = $"{qualifiedName}.{propertyName}";
        string lineIndentation = GetLineIndentation(axaml, tagStart);
        string childIndentation = lineIndentation + "  ";
        string contextIndentation = childIndentation + "  ";
        string newline = axaml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string propertyElementMarkup =
            $"{childIndentation}<{propertyElementName}>{newline}"
            + $"{contextIndentation}{string.Join(newline + contextIndentation, valueLines)}{newline}"
            + $"{childIndentation}</{propertyElementName}>";

        int insertionOffset = tagEnd;
        while (insertionOffset > tagStart && char.IsWhiteSpace(axaml[insertionOffset - 1]))
        {
            insertionOffset--;
        }

        if (insertionOffset > tagStart && axaml[insertionOffset - 1] == '/')
        {
            int openingTagEnd = insertionOffset - 1;
            while (openingTagEnd > tagStart && char.IsWhiteSpace(axaml[openingTagEnd - 1]))
            {
                openingTagEnd--;
            }

            string openingTag = axaml[tagStart..openingTagEnd] + ">";
            return string.Concat(
                axaml[..tagStart],
                openingTag,
                newline,
                propertyElementMarkup,
                newline,
                lineIndentation,
                $"</{qualifiedName}>",
                axaml[(tagEnd + 1)..]);
        }

        int closingTagStart = FindMatchingEndTag(axaml, tagEnd, qualifiedName);
        int closingLineStart = axaml.LastIndexOf('\n', closingTagStart - 1) + 1;
        bool closingTagHasOwnLine = axaml.AsSpan(closingLineStart, closingTagStart - closingLineStart)
            .Trim()
            .IsEmpty;
        int appendInsertionOffset = closingTagHasOwnLine ? closingLineStart : closingTagStart;
        string insertion = closingTagHasOwnLine
            ? $"{propertyElementMarkup}{newline}"
            : $"{newline}{propertyElementMarkup}{newline}{lineIndentation}";
        return string.Concat(
            axaml.AsSpan(0, appendInsertionOffset),
            insertion,
            axaml.AsSpan(appendInsertionOffset));
    }

    private static string UpdateGridDefinitionsAttribute(
        string axaml,
        AxamlPreviewNode grid,
        string propertyName,
        string value)
    {
        int tagStart = grid.SourceStartOffset;
        int tagEnd = ValidateSourceTag(axaml, grid);
        int valueStart = FindAttributeValueStart(
            axaml,
            tagStart,
            tagEnd,
            propertyName,
            matchQualifiedName: false,
            out _,
            out _);
        if (valueStart < 0)
        {
            throw new InvalidOperationException("The Grid definition attribute could not be located safely.");
        }

        char quote = axaml[valueStart - 1];
        int valueEnd = axaml.IndexOf(quote, valueStart);
        if (valueEnd < 0 || valueEnd > tagEnd)
        {
            throw new InvalidDataException("The Grid definition attribute is malformed.");
        }

        return string.Concat(
            axaml.AsSpan(0, valueStart),
            EscapeAttributeValue(value).AsSpan(),
            axaml.AsSpan(valueEnd));
    }

    private static string UpdateGridDefinitionAttribute(
        string axaml,
        XElement definition,
        string propertyName,
        string value)
    {
        int tagStart = GetSourceStartOffset(definition, axaml);
        if (tagStart < 0)
        {
            throw new InvalidOperationException("The Grid definition element cannot be located safely.");
        }

        int tagEnd = FindStartTagEnd(axaml, tagStart);
        int valueStart = FindAttributeValueStart(
            axaml,
            tagStart,
            tagEnd,
            propertyName,
            matchQualifiedName: false,
            out int attributeNameStart,
            out _);
        if (valueStart >= 0)
        {
            char quote = axaml[valueStart - 1];
            int valueEnd = axaml.IndexOf(quote, valueStart);
            if (valueEnd < 0 || valueEnd > tagEnd)
            {
                throw new InvalidDataException("The Grid definition attribute is malformed.");
            }

            return string.Concat(
                axaml.AsSpan(0, valueStart),
                EscapeAttributeValue(value).AsSpan(),
                axaml.AsSpan(valueEnd));
        }

        if (attributeNameStart >= 0)
        {
            throw new InvalidDataException("The Grid definition attribute could not be located safely.");
        }

        int beforeClosing = tagEnd;
        while (beforeClosing > tagStart && char.IsWhiteSpace(axaml[beforeClosing - 1]))
        {
            beforeClosing--;
        }

        int insertionOffset = beforeClosing > tagStart && axaml[beforeClosing - 1] == '/'
            ? beforeClosing - 1
            : tagEnd;
        while (insertionOffset > tagStart && char.IsWhiteSpace(axaml[insertionOffset - 1]))
        {
            insertionOffset--;
        }

        string attribute = $" {propertyName}=\"{EscapeAttributeValue(value)}\"";
        return string.Concat(
            axaml.AsSpan(0, insertionOffset),
            attribute,
            axaml.AsSpan(insertionOffset));
    }

    private static string ReplaceTrimmedValue(string sourceValue, string replacement)
    {
        int start = 0;
        while (start < sourceValue.Length && char.IsWhiteSpace(sourceValue[start]))
        {
            start++;
        }

        int end = sourceValue.Length;
        while (end > start && char.IsWhiteSpace(sourceValue[end - 1]))
        {
            end--;
        }

        return string.Concat(sourceValue.AsSpan(0, start), replacement, sourceValue.AsSpan(end));
    }

    private static string InsertGridDefinitions(
        string axaml,
        XElement definitionsElement,
        string[] definitionMarkup)
    {
        int tagStart = GetSourceStartOffset(definitionsElement, axaml);
        if (tagStart < 0)
        {
            throw new InvalidOperationException("The Grid definition element cannot be located safely.");
        }

        int tagEnd = FindStartTagEnd(axaml, tagStart);
        string qualifiedName = GetElementName(axaml[tagStart..(tagEnd + 1)]);
        string lineIndentation = GetLineIndentation(axaml, tagStart);
        string childIndentation = lineIndentation + "  ";
        string newline = axaml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string children = string.Join(newline + childIndentation, definitionMarkup);

        int slash = tagEnd - 1;
        while (slash > tagStart && char.IsWhiteSpace(axaml[slash]))
        {
            slash--;
        }

        if (slash > tagStart && axaml[slash] == '/')
        {
            string openingTag = axaml[tagStart..slash] + ">";
            return string.Concat(
                axaml[..tagStart],
                openingTag,
                newline,
                childIndentation,
                children,
                newline,
                lineIndentation,
                $"</{qualifiedName}>",
                axaml[(tagEnd + 1)..]);
        }

        int closingTagStart = FindMatchingEndTag(axaml, tagEnd, qualifiedName);
        int closingLineStart = axaml.LastIndexOf('\n', closingTagStart - 1) + 1;
        bool closingTagHasOwnLine = axaml.AsSpan(closingLineStart, closingTagStart - closingLineStart)
            .Trim()
            .IsEmpty;
        int insertionOffset = closingTagHasOwnLine ? closingLineStart : closingTagStart;
        string insertion = closingTagHasOwnLine
            ? $"{childIndentation}{children}{newline}"
            : $"{newline}{childIndentation}{children}{newline}{lineIndentation}";
        return string.Concat(
            axaml.AsSpan(0, insertionOffset),
            insertion,
            axaml.AsSpan(insertionOffset));
    }

    internal string RemoveChildControl(string axaml, AxamlPreviewNode parent, AxamlPreviewNode child)
    {
        XElement sourceChild = GetStructureChild(
            axaml,
            parent,
            child,
            allowDockPanelStructure: parent.TypeName == "DockPanel");
        if (sourceChild.DescendantsAndSelf().Any(element =>
                element.Name.LocalName.Contains('.', StringComparison.Ordinal)
                || !IsSupportedElement(element, element.Name.LocalName))
            || sourceChild.DescendantNodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData))
        {
            throw new InvalidOperationException(
                "The control contains unsupported elements, property elements, comments or other protected content.");
        }

        (int start, int end) = GetElementRange(axaml, child);
        int lineStart = axaml.LastIndexOf('\n', start - 1) + 1;
        int lineEnd = axaml.IndexOf('\n', end);
        int suffixEnd = lineEnd < 0 ? axaml.Length : lineEnd;
        if (axaml.AsSpan(lineStart, start - lineStart).Trim().IsEmpty
            && axaml.AsSpan(end, suffixEnd - end).Trim().IsEmpty)
        {
            start = lineStart;
            end = lineEnd < 0 ? suffixEnd : lineEnd + 1;
        }

        return string.Concat(axaml.AsSpan(0, start), axaml.AsSpan(end));
    }

    internal (string Markup, int SelectedOffset) MoveChildControl(
        string axaml,
        AxamlPreviewNode parent,
        AxamlPreviewNode child,
        AxamlPreviewNode sibling,
        bool moveEarlier)
    {
        GetStructureChild(
            axaml,
            parent,
            child,
            sibling,
            allowDockPanelStructure: parent.TypeName == "DockPanel");
        if (parent.TypeName == "DockPanel"
            && IsDockPanelLastChildFill(parent)
            && (ReferenceEquals(parent.Children[^1], child)
                || ReferenceEquals(parent.Children[^1], sibling)))
        {
            throw new InvalidOperationException(
                "The last DockPanel child is the LastChildFill client and cannot be reordered.");
        }

        (int childStart, int childEnd) = GetElementRange(axaml, child);
        (int siblingStart, int siblingEnd) = GetElementRange(axaml, sibling);
        int firstStart = moveEarlier ? siblingStart : childStart;
        int firstEnd = moveEarlier ? siblingEnd : childEnd;
        int secondStart = moveEarlier ? childStart : siblingStart;
        int secondEnd = moveEarlier ? childEnd : siblingEnd;
        if (firstEnd > secondStart || !axaml.AsSpan(firstEnd, secondStart - firstEnd).Trim().IsEmpty)
        {
            throw new InvalidOperationException("The selected controls are not separated by simple whitespace.");
        }

        string updated = string.Concat(
            axaml[..firstStart],
            axaml[secondStart..secondEnd],
            axaml[firstEnd..secondStart],
            axaml[firstStart..firstEnd],
            axaml[secondEnd..]);
        int selectedOffset = moveEarlier
            ? firstStart
            : firstStart + (secondEnd - secondStart) + (secondStart - firstEnd);
        return (updated, selectedOffset);
    }

    internal bool CanMoveGridChild(
        AxamlPreviewNode parent,
        AxamlPreviewNode child,
        int rowChange,
        int columnChange)
    {
        if (!IsGridMove(rowChange, columnChange)
            || parent.TypeName != "Grid"
            || !parent.HasSafeGridLayout
            || !child.IsSupported
            || !parent.Children.Any(candidate => ReferenceEquals(candidate, child)))
        {
            return false;
        }

        int targetRow = GetGridIndex(child, "Grid.Row") + rowChange;
        int targetColumn = GetGridIndex(child, "Grid.Column") + columnChange;
        return CanPlaceGridChild(parent, child, targetRow, targetColumn);
    }

    internal bool CanAddGridDefinition(AxamlPreviewNode grid, bool addRow)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (grid.TypeName != "Grid" || !grid.IsSupported || !grid.HasSafeGridLayout)
        {
            return false;
        }

        long rowCount = Math.Max(1, grid.RowDefinitions.Count);
        long columnCount = Math.Max(1, grid.ColumnDefinitions.Count);
        if (addRow)
        {
            rowCount++;
        }
        else
        {
            columnCount++;
        }

        return rowCount * columnCount <= MaximumGridCells;
    }

    internal bool CanRemoveGridDefinition(AxamlPreviewNode grid, bool removeRow)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (grid.TypeName != "Grid" || !grid.IsSupported || !grid.HasSafeGridLayout)
        {
            return false;
        }

        IReadOnlyList<string> definitions = removeRow ? grid.RowDefinitions : grid.ColumnDefinitions;
        if (definitions.Count <= 1)
        {
            return false;
        }

        int lastTrack = definitions.Count - 1;
        string indexProperty = removeRow ? "Grid.Row" : "Grid.Column";
        string spanProperty = removeRow ? "Grid.RowSpan" : "Grid.ColumnSpan";
        return grid.Children.All(child =>
            (long)GetGridIndex(child, indexProperty) + GetGridSpan(child, spanProperty) <= lastTrack);
    }

    internal bool CanSetGridDefinitionSize(AxamlPreviewNode grid, bool isRow, int index, string value)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(value);
        IReadOnlyList<string> definitions = isRow ? grid.RowDefinitions : grid.ColumnDefinitions;
        return grid.TypeName == "Grid"
            && grid.IsSupported
            && grid.HasSafeGridLayout
            && index >= 0
            && index < definitions.Count
            && IsSafeGridLength(value);
    }

    internal string AddGridDefinition(string axaml, AxamlPreviewNode grid, bool addRow)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(grid);
        if (!CanAddGridDefinition(grid, addRow))
        {
            throw new InvalidOperationException(
                "Add a Grid row or column only when its static layout is safe and the cell limit will not be exceeded.");
        }

        XElement sourceGrid = GetStructureChild(axaml, grid, child: null);
        string propertyName = addRow ? "RowDefinitions" : "ColumnDefinitions";
        string propertyElementName = $"Grid.{propertyName}";
        string definitionName = addRow ? "RowDefinition" : "ColumnDefinition";
        string dimensionName = addRow ? "Height" : "Width";
        XAttribute? definitionsAttribute = sourceGrid.Attribute(propertyName);
        if (definitionsAttribute is not null)
        {
            string value = string.IsNullOrWhiteSpace(definitionsAttribute.Value)
                ? "*,Auto"
                : $"{definitionsAttribute.Value},Auto";
            return UpdateGridDefinitionsAttribute(axaml, grid, propertyName, value);
        }

        XElement? definitionsElement = sourceGrid.Elements()
            .SingleOrDefault(element => element.Name.LocalName == propertyElementName);
        string qualifiedGridName = GetElementName(grid.SourceStartTag!);
        int colon = qualifiedGridName.LastIndexOf(':');
        string prefix = colon < 0 ? string.Empty : qualifiedGridName[..(colon + 1)];
        string[] definitionMarkup = definitionsElement is not null
            && definitionsElement.Elements().Any()
                ? [$"<{prefix}{definitionName} {dimensionName}=\"Auto\" />"]
                : [
                    $"<{prefix}{definitionName} {dimensionName}=\"*\" />",
                    $"<{prefix}{definitionName} {dimensionName}=\"Auto\" />",
                ];

        return definitionsElement is null
            ? InsertPropertyElement(axaml, grid, propertyName, definitionMarkup)
            : InsertGridDefinitions(axaml, definitionsElement, definitionMarkup);
    }

    internal string RemoveGridDefinition(string axaml, AxamlPreviewNode grid, bool removeRow)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(grid);
        if (!CanRemoveGridDefinition(grid, removeRow))
        {
            throw new InvalidOperationException(
                "Remove a Grid track only when the explicit final track is unused by every child.");
        }

        XElement sourceGrid = GetStructureChild(axaml, grid, child: null);
        string propertyName = removeRow ? "RowDefinitions" : "ColumnDefinitions";
        string propertyElementName = $"Grid.{propertyName}";
        string definitionName = removeRow ? "RowDefinition" : "ColumnDefinition";
        IReadOnlyList<string> definitions = removeRow ? grid.RowDefinitions : grid.ColumnDefinitions;
        if (GetGridDefinitionCount(sourceGrid, propertyName, propertyElementName, definitionName) != definitions.Count)
        {
            throw new InvalidDataException("The Grid definitions changed; select the Grid again before editing.");
        }

        if (sourceGrid.Attribute(propertyName) is { } definitionsAttribute)
        {
            int lastComma = definitionsAttribute.Value.LastIndexOf(',');
            if (lastComma < 0)
            {
                throw new InvalidDataException("The Grid definition list changed; select the Grid again before editing.");
            }

            return UpdateGridDefinitionsAttribute(axaml, grid, propertyName, definitionsAttribute.Value[..lastComma]);
        }

        XElement? definitionsElement = sourceGrid.Elements()
            .SingleOrDefault(element => element.Name.LocalName == propertyElementName);
        XElement? lastDefinition = definitionsElement?.Elements().LastOrDefault();
        if (lastDefinition is null || lastDefinition.Name.LocalName != definitionName)
        {
            throw new InvalidDataException("The final Grid definition cannot be located safely.");
        }

        (int start, int end) = GetElementRange(axaml, lastDefinition);
        int removalStart = start;
        int lineStart = axaml.LastIndexOf('\n', start - 1) + 1;
        if (axaml.AsSpan(lineStart, start - lineStart).Trim().IsEmpty)
        {
            removalStart = lineStart;
        }

        int removalEnd = end;
        while (removalEnd < axaml.Length && axaml[removalEnd] is ' ' or '\t')
        {
            removalEnd++;
        }

        if (removalEnd < axaml.Length && axaml[removalEnd] == '\r')
        {
            removalEnd++;
        }

        if (removalEnd < axaml.Length && axaml[removalEnd] == '\n')
        {
            removalEnd++;
        }

        return string.Concat(axaml.AsSpan(0, removalStart), axaml.AsSpan(removalEnd));
    }

    internal string SetGridDefinitionSize(
        string axaml,
        AxamlPreviewNode grid,
        bool isRow,
        int index,
        string value)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(value);
        if (!CanSetGridDefinitionSize(grid, isRow, index, value))
        {
            throw new InvalidOperationException("The selected Grid track or GridLength value is not safe to edit.");
        }

        XElement sourceGrid = GetStructureChild(axaml, grid, child: null);
        string propertyName = isRow ? "RowDefinitions" : "ColumnDefinitions";
        string propertyElementName = $"Grid.{propertyName}";
        string definitionName = isRow ? "RowDefinition" : "ColumnDefinition";
        string dimensionName = isRow ? "Height" : "Width";
        IReadOnlyList<string> definitions = isRow ? grid.RowDefinitions : grid.ColumnDefinitions;
        if (GetGridDefinitionCount(sourceGrid, propertyName, propertyElementName, definitionName) != definitions.Count)
        {
            throw new InvalidDataException("The Grid definitions changed; select the Grid again before editing.");
        }

        string normalizedValue = value.Trim();
        if (sourceGrid.Attribute(propertyName) is { } definitionsAttribute)
        {
            string[] sourceValues = definitionsAttribute.Value.Split(',');
            if (!sourceValues.Select(static item => item.Trim()).SequenceEqual(definitions, StringComparer.Ordinal))
            {
                throw new InvalidDataException("The Grid definitions no longer match the preview.");
            }

            sourceValues[index] = ReplaceTrimmedValue(sourceValues[index], normalizedValue);
            return UpdateGridDefinitionsAttribute(axaml, grid, propertyName, string.Join(',', sourceValues));
        }

        XElement? definitionsElement = sourceGrid.Elements()
            .SingleOrDefault(element => element.Name.LocalName == propertyElementName);
        XElement[] sourceDefinitions = definitionsElement?.Elements().ToArray() ?? [];
        string[] propertyValues = sourceDefinitions
            .Select(definition => ((string?)definition.Attribute(dimensionName) ?? "*").Trim())
            .ToArray();
        if (!propertyValues.SequenceEqual(definitions, StringComparer.Ordinal)
            || index >= sourceDefinitions.Length
            || sourceDefinitions[index].Name.LocalName != definitionName)
        {
            throw new InvalidDataException("The Grid definitions no longer match the preview.");
        }

        return UpdateGridDefinitionAttribute(
            axaml,
            sourceDefinitions[index],
            dimensionName,
            normalizedValue);
    }

    private bool CanPlaceGridChild(
        AxamlPreviewNode parent,
        AxamlPreviewNode child,
        int targetRow,
        int targetColumn,
        int? targetRowSpan = null,
        int? targetColumnSpan = null)
    {
        if (parent.TypeName != "Grid"
            || !parent.HasSafeGridLayout
            || !child.IsSupported
            || !parent.Children.Any(candidate => ReferenceEquals(candidate, child))
            || targetRow < 0
            || targetColumn < 0)
        {
            return false;
        }

        int rowSpan = targetRowSpan ?? GetGridSpan(child, "Grid.RowSpan");
        int columnSpan = targetColumnSpan ?? GetGridSpan(child, "Grid.ColumnSpan");
        int rowCount = Math.Max(1, parent.RowDefinitions.Count);
        int columnCount = Math.Max(1, parent.ColumnDefinitions.Count);
        if (rowSpan < 1
            || columnSpan < 1
            || (long)targetRow + rowSpan > rowCount
            || (long)targetColumn + columnSpan > columnCount)
        {
            return false;
        }

        foreach (AxamlPreviewNode sibling in parent.Children)
        {
            if (ReferenceEquals(sibling, child))
            {
                continue;
            }

            int siblingRow = GetGridIndex(sibling, "Grid.Row");
            int siblingColumn = GetGridIndex(sibling, "Grid.Column");
            int siblingRowSpan = GetGridSpan(sibling, "Grid.RowSpan");
            int siblingColumnSpan = GetGridSpan(sibling, "Grid.ColumnSpan");
            if (targetRow < siblingRow + siblingRowSpan
                && siblingRow < targetRow + rowSpan
                && targetColumn < siblingColumn + siblingColumnSpan
                && siblingColumn < targetColumn + columnSpan)
            {
                return false;
            }
        }

        return true;
    }

    private string UpdateGridCell(
        string axaml,
        AxamlPreviewNode child,
        string propertyName,
        string value)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(value);
        if (AxamlPropertyValueValidator.Validate(child.TypeName, propertyName, value) is { } validationError)
        {
            throw new InvalidOperationException($"The '{propertyName}' value is invalid: {validationError}");
        }

        if (child.TypeName == "RepeatButton")
        {
            ValidateSourceTag(axaml, child);
        }

        AxamlPreviewNode root = Parse(axaml);
        AxamlPreviewNode currentChild = FindNodeAtSourceOffset(root, child.SourceStartOffset)
            ?? throw new InvalidDataException("The selected Grid child no longer exists in the AXAML source.");
        AxamlPreviewNode parent = FindNodeAtSourceOffset(root, currentChild.ParentSourceStartOffset)
            ?? throw new InvalidDataException("The selected Grid no longer exists in the AXAML source.");
        if (currentChild.ParentTypeName != "Grid"
            || !currentChild.ParentHasSafeGridLayout
            || parent.TypeName != "Grid"
            || !parent.HasSafeGridLayout)
        {
            throw new InvalidOperationException("Grid cell placement can only be edited within a safely resolved Grid.");
        }

        int targetRow = propertyName == "Grid.Row"
            ? int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture)
            : GetGridIndex(currentChild, "Grid.Row");
        int targetColumn = propertyName == "Grid.Column"
            ? int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture)
            : GetGridIndex(currentChild, "Grid.Column");
        int targetRowSpan = propertyName == "Grid.RowSpan"
            ? int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture)
            : GetGridSpan(currentChild, "Grid.RowSpan");
        int targetColumnSpan = propertyName == "Grid.ColumnSpan"
            ? int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture)
            : GetGridSpan(currentChild, "Grid.ColumnSpan");
        if (!CanPlaceGridChild(parent, currentChild, targetRow, targetColumn, targetRowSpan, targetColumnSpan))
        {
            throw new InvalidOperationException("The target Grid cell is out of range or occupied by another control.");
        }

        XElement sourceChild = GetStructureChild(axaml, parent, currentChild);
        string insertedAttributeName = propertyName;
        if (sourceChild.Name.Namespace == s_avaloniaNamespace
            && sourceChild.GetDefaultNamespace() != s_avaloniaNamespace)
        {
            string? prefix = sourceChild.GetPrefixOfNamespace(s_avaloniaNamespace);
            if (string.IsNullOrEmpty(prefix))
            {
                throw new InvalidOperationException("The Grid placement namespace cannot be resolved safely.");
            }

            insertedAttributeName = $"{prefix}:{propertyName}";
        }

        return UpdateAttributeCore(
            axaml,
            currentChild,
            propertyName,
            value,
            allowExistingBinding: false,
            allowQualifiedAttachedProperty: true,
            insertedAttributeName: insertedAttributeName);
    }

    internal string MoveGridChild(
        string axaml,
        AxamlPreviewNode parent,
        AxamlPreviewNode child,
        int rowChange,
        int columnChange)
    {
        XElement sourceChild = GetStructureChild(axaml, parent, child);
        if (!CanMoveGridChild(parent, child, rowChange, columnChange))
        {
            throw new InvalidOperationException(
                "The adjacent Grid cells must exist and be unoccupied by other controls.");
        }

        string propertyName = rowChange == 0 ? "Grid.Column" : "Grid.Row";
        int value = GetGridIndex(child, propertyName) + (rowChange == 0 ? columnChange : rowChange);
        string insertedAttributeName = propertyName;
        if (sourceChild.Name.Namespace == s_avaloniaNamespace
            && sourceChild.GetDefaultNamespace() != s_avaloniaNamespace)
        {
            string? prefix = sourceChild.GetPrefixOfNamespace(s_avaloniaNamespace);
            if (string.IsNullOrEmpty(prefix))
            {
                throw new InvalidOperationException("The Grid placement namespace cannot be resolved safely.");
            }

            insertedAttributeName = $"{prefix}:{propertyName}";
        }

        return UpdateAttributeCore(
            axaml,
            child,
            propertyName,
            value.ToString(CultureInfo.InvariantCulture),
            allowExistingBinding: false,
            allowQualifiedAttachedProperty: true,
            insertedAttributeName: insertedAttributeName);
    }

    private string UpdateCanvasPosition(
        string axaml,
        AxamlPreviewNode child,
        string propertyName,
        string value)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(value);
        if (AxamlPropertyValueValidator.Validate(child.TypeName, propertyName, value) is { } validationError)
        {
            throw new InvalidOperationException($"The '{propertyName}' value is invalid: {validationError}");
        }

        ValidateSourceTag(axaml, child);
        AxamlPreviewNode root = Parse(axaml);
        AxamlPreviewNode currentChild = FindNodeAtSourceOffset(root, child.SourceStartOffset)
            ?? throw new InvalidDataException("The selected Canvas child no longer exists in the AXAML source.");
        if (currentChild.ParentTypeName != "Canvas")
        {
            throw new InvalidOperationException("Canvas coordinates can only be edited on a direct Canvas child.");
        }

        AxamlPreviewNode parent = FindNodeAtSourceOffset(root, currentChild.ParentSourceStartOffset)
            ?? throw new InvalidDataException("The selected Canvas no longer exists in the AXAML source.");
        XElement sourceChild = GetStructureChild(axaml, parent, currentChild);
        string insertedAttributeName = propertyName;
        if (sourceChild.Name.Namespace == s_avaloniaNamespace
            && sourceChild.GetDefaultNamespace() != s_avaloniaNamespace)
        {
            string? prefix = sourceChild.GetPrefixOfNamespace(s_avaloniaNamespace);
            if (string.IsNullOrEmpty(prefix))
            {
                throw new InvalidOperationException("The Canvas placement namespace cannot be resolved safely.");
            }

            insertedAttributeName = $"{prefix}:{propertyName}";
        }

        return UpdateAttributeCore(
            axaml,
            currentChild,
            propertyName,
            value,
            allowExistingBinding: false,
            allowQualifiedAttachedProperty: true,
            insertedAttributeName: insertedAttributeName);
    }

    private string UpdateDockPanelDock(string axaml, AxamlPreviewNode child, string value)
    {
        ArgumentNullException.ThrowIfNull(axaml);
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(value);
        if (AxamlPropertyValueValidator.Validate(child.TypeName, "DockPanel.Dock", value) is { } validationError)
        {
            throw new InvalidOperationException($"The 'DockPanel.Dock' value is invalid: {validationError}");
        }

        if (child.TypeName == "RepeatButton")
        {
            ValidateSourceTag(axaml, child);
        }

        AxamlPreviewNode root = Parse(axaml);
        AxamlPreviewNode currentChild = FindNodeAtSourceOffset(root, child.SourceStartOffset)
            ?? throw new InvalidDataException("The selected DockPanel child no longer exists in the AXAML source.");
        if (currentChild.ParentTypeName != "DockPanel"
            || currentChild.PropertyElementNames.Contains("DockPanel.Dock", StringComparer.Ordinal)
            || currentChild.Properties.TryGetValue("DockPanel.Dock", out string? currentValue)
                && IsMarkupExtensionValue(currentChild.TypeName, "DockPanel.Dock", currentValue))
        {
            throw new InvalidOperationException("DockPanel placement can only be edited for a direct child with a literal value.");
        }

        AxamlPreviewNode parent = FindNodeAtSourceOffset(root, currentChild.ParentSourceStartOffset)
            ?? throw new InvalidDataException("The selected DockPanel no longer exists in the AXAML source.");
        XElement sourceRoot = LoadDocument(axaml).Root
            ?? throw new InvalidDataException("The AXAML document has no root element.");
        XElement sourceParent = sourceRoot.DescendantsAndSelf()
            .SingleOrDefault(element => GetSourceStartOffset(element, axaml) == parent.SourceStartOffset)
            ?? throw new InvalidDataException("The selected DockPanel no longer exists in the AXAML source.");
        XElement sourceChild = sourceParent.Elements()
            .SingleOrDefault(element => GetSourceStartOffset(element, axaml) == currentChild.SourceStartOffset)
            ?? throw new InvalidDataException("The selected child is no longer a direct DockPanel child.");
        if (sourceParent.Name.LocalName != "DockPanel"
            || sourceChild.Name.Namespace != sourceParent.Name.Namespace)
        {
            throw new InvalidOperationException("DockPanel placement can only be edited for a supported direct child.");
        }

        if (child.TypeName == "RepeatButton"
            && sourceChild.Elements().Any(static element =>
                element.Name.LocalName is "DockPanel.Dock" or "RepeatButton.DockPanel.Dock"))
        {
            throw new InvalidOperationException("DockPanel placement can only be edited for a direct child with a literal value.");
        }

        XAttribute[] placementAttributes = sourceChild.Attributes()
            .Where(static attribute => attribute.Name.LocalName == "DockPanel.Dock")
            .ToArray();
        if (placementAttributes.Length > 1
            || placementAttributes.Any(static attribute =>
                attribute.Name.Namespace != XNamespace.None
                && attribute.Name.Namespace != s_avaloniaNamespace))
        {
            throw new InvalidOperationException("The DockPanel placement namespace cannot be resolved safely.");
        }

        string insertedAttributeName = "DockPanel.Dock";
        if (sourceChild.Name.Namespace == s_avaloniaNamespace
            && sourceChild.GetDefaultNamespace() != s_avaloniaNamespace)
        {
            string? prefix = sourceChild.GetPrefixOfNamespace(s_avaloniaNamespace);
            if (string.IsNullOrEmpty(prefix))
            {
                throw new InvalidOperationException("The DockPanel placement namespace cannot be resolved safely.");
            }

            insertedAttributeName = $"{prefix}:DockPanel.Dock";
        }

        return UpdateAttributeCore(
            axaml,
            currentChild,
            "DockPanel.Dock",
            value,
            allowExistingBinding: false,
            allowQualifiedAttachedProperty: true,
            insertedAttributeName: insertedAttributeName);
    }

    private static bool IsGridMove(int rowChange, int columnChange) =>
        (rowChange is -1 or 1 && columnChange == 0)
        || (columnChange is -1 or 1 && rowChange == 0);

    private static XElement GetStructureChild(
        string axaml,
        AxamlPreviewNode parent,
        AxamlPreviewNode? child,
        AxamlPreviewNode? adjacentChild = null,
        bool allowDockPanelStructure = false)
    {
        bool isGrid = parent.TypeName == "Grid" && parent.HasSafeGridLayout;
        bool isDockPanel = parent.TypeName == "DockPanel"
            && allowDockPanelStructure
            && parent.CanAppendChildren
            && AxamlControlCatalog.TryGet(parent.TypeName, out AxamlControlCapability dockPanelCapability)
            && dockPanelCapability.AllowsAppendingChildren
            && dockPanelCapability.AllowsSafeChildRemoval;
        bool isAppendableContainer = parent.TypeName != "Grid"
            && (parent.TypeName != "DockPanel" || isDockPanel)
            && parent.CanAppendChildren
            && AxamlControlCatalog.TryGet(parent.TypeName, out AxamlControlCapability parentCapability)
            && parentCapability.AllowsAppendingChildren;
        bool isSingleChildContainer = adjacentChild is null
            && AxamlControlCatalog.TryGet(parent.TypeName, out AxamlControlCapability singleChildCapability)
            && singleChildCapability.AllowsSafeChildRemoval
            && (child is null
                ? parent.Children.Count == 0
                : parent.Children.Count == 1 && parent.CanRemoveSingleChild);
        if (!parent.IsSupported
            || (!isAppendableContainer && !isGrid && !isSingleChildContainer)
            || (isGrid && adjacentChild is not null))
        {
            throw new InvalidOperationException(
                "Structure editing requires a supported appendable container, safe Grid, or single-child container.");
        }

        ValidateSourceTag(axaml, parent);
        if (child is not null)
        {
            ValidateSourceTag(axaml, child);
        }

        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumDocumentCharacters,
            MaxCharactersFromEntities = 0,
        };
        using StringReader textReader = new(axaml);
        using XmlReader xmlReader = XmlReader.Create(textReader, settings);
        XDocument document = XDocument.Load(xmlReader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        XElement root = document.Root
            ?? throw new InvalidDataException("The AXAML document has no root element.");
        List<int> lineStarts = [0];
        for (int index = 0; index < axaml.Length; index++)
        {
            if (axaml[index] == '\n')
            {
                lineStarts.Add(index + 1);
            }
        }

        int OffsetOf(XElement element)
        {
            IXmlLineInfo lineInfo = element;
            if (!lineInfo.HasLineInfo() || lineInfo.LineNumber <= 0 || lineInfo.LineNumber > lineStarts.Count)
            {
                return -1;
            }

            int lineStart = lineStarts[lineInfo.LineNumber - 1];
            int reportedOffset = Math.Min(lineStart + lineInfo.LinePosition - 1, axaml.Length - 1);
            int tagStart = axaml.LastIndexOf('<', reportedOffset);
            return tagStart >= lineStart ? tagStart : -1;
        }

        XElement? sourceParent = root.DescendantsAndSelf()
            .FirstOrDefault(element => OffsetOf(element) == parent.SourceStartOffset);
        if (sourceParent is null)
        {
            throw new InvalidDataException("The selected container could not be located in the AXAML source.");
        }

        if (isDockPanel && !HasSafeDockPanelChildren(sourceParent))
        {
            throw new InvalidOperationException("The DockPanel contains unsupported or ambiguous child placements.");
        }

        if (isGrid
            && (!TryAnalyzeGridLayout(sourceParent, out _)
                || GetGridDefinitionCount(sourceParent, "RowDefinitions", "Grid.RowDefinitions", "RowDefinition")
                    != Math.Max(1, parent.RowDefinitions.Count)
                || GetGridDefinitionCount(sourceParent, "ColumnDefinitions", "Grid.ColumnDefinitions", "ColumnDefinition")
                    != Math.Max(1, parent.ColumnDefinitions.Count)))
        {
            throw new InvalidOperationException("The Grid source no longer has the preview's safe layout.");
        }

        if (sourceParent.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value)))
        {
            throw new InvalidOperationException(
                "The container contains comments, text or other markup that cannot be edited structurally.");
        }

        XElement[] sourceChildren = sourceParent.Elements()
            .Where(element => !isGrid || element.Name.LocalName is not ("Grid.RowDefinitions" or "Grid.ColumnDefinitions"))
            .ToArray();
        if (sourceChildren.Length != parent.Children.Count)
        {
            throw new InvalidOperationException("The preview does not represent the container's direct source children.");
        }

        XElement? sourceChild = null;
        int childIndex = -1;
        int adjacentIndex = -1;
        for (int index = 0; index < sourceChildren.Length; index++)
        {
            AxamlPreviewNode previewChild = parent.Children[index];
            XElement actualChild = sourceChildren[index];
            ValidateSourceTag(axaml, previewChild);
            if (OffsetOf(actualChild) != previewChild.SourceStartOffset
                || actualChild.Name.LocalName != previewChild.TypeName)
            {
                throw new InvalidOperationException("The preview does not represent the container's direct source children.");
            }

            if (ReferenceEquals(previewChild, child))
            {
                sourceChild = actualChild;
                childIndex = index;
            }

            if (ReferenceEquals(previewChild, adjacentChild))
            {
                adjacentIndex = index;
            }
        }

        if (adjacentChild is not null
            && (childIndex < 0 || adjacentIndex < 0 || Math.Abs(childIndex - adjacentIndex) != 1))
        {
            throw new InvalidOperationException("The selected controls are not adjacent panel children.");
        }

        return child is null
            ? sourceParent
            : sourceChild
                ?? throw new InvalidOperationException("The selected control is no longer a direct child of the panel.");
    }

    private static (int Start, int End) GetElementRange(string axaml, AxamlPreviewNode node)
    {
        int tagEnd = ValidateSourceTag(axaml, node);
        int beforeEnd = tagEnd - 1;
        while (beforeEnd > node.SourceStartOffset && char.IsWhiteSpace(axaml[beforeEnd]))
        {
            beforeEnd--;
        }

        if (axaml[beforeEnd] == '/')
        {
            return (node.SourceStartOffset, tagEnd + 1);
        }

        int closingStart = FindMatchingEndTag(axaml, tagEnd, GetElementName(node.SourceStartTag!));
        return (node.SourceStartOffset, FindStartTagEnd(axaml, closingStart) + 1);
    }

    private static (int Start, int End) GetElementRange(string axaml, XElement element)
    {
        int start = GetSourceStartOffset(element, axaml);
        if (start < 0 || start >= axaml.Length || axaml[start] != '<')
        {
            throw new InvalidOperationException("The Grid definition cannot be located safely.");
        }

        int tagEnd = FindStartTagEnd(axaml, start);
        string sourceName = GetElementName(axaml[start..(tagEnd + 1)]);
        if (!string.Equals(sourceName[(sourceName.LastIndexOf(':') + 1)..], element.Name.LocalName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The Grid definition source changed; select the Grid again.");
        }

        int beforeEnd = tagEnd - 1;
        while (beforeEnd > start && char.IsWhiteSpace(axaml[beforeEnd]))
        {
            beforeEnd--;
        }

        if (axaml[beforeEnd] == '/')
        {
            return (start, tagEnd + 1);
        }

        int closingStart = FindMatchingEndTag(axaml, tagEnd, sourceName);
        return (start, FindStartTagEnd(axaml, closingStart) + 1);
    }

    private static int ValidateSourceTag(string axaml, AxamlPreviewNode node)
    {
        int start = node.SourceStartOffset;
        if (start < 0 || start >= axaml.Length || axaml[start] != '<' || node.SourceStartTag is null)
        {
            throw new InvalidDataException("The AXAML source changed; select the preview element again.");
        }

        int end = FindStartTagEnd(axaml, start);
        if (!axaml.AsSpan(start, end - start + 1).SequenceEqual(node.SourceStartTag.AsSpan()))
        {
            throw new InvalidDataException("The AXAML source changed; select the preview element again.");
        }

        return end;
    }

        private static AxamlPreviewNode? RecoverValidElements(string source, XmlException parseException)
        {
            IReadOnlyList<string> inheritedNamespaces = GetRootNamespaceDeclarations(source);
            List<(int Start, int End, AxamlPreviewNode Node)> recovered = [];
            List<(int Start, int End, string Name, string Message)> rejected = [];
            for (int index = 0; index < source.Length; index++)
            {
                if (source.AsSpan(index).StartsWith("<!--", StringComparison.Ordinal))
                {
                    int commentEnd = source.IndexOf("-->", index + 4, StringComparison.Ordinal);
                    index = commentEnd < 0 ? source.Length : commentEnd + 2;
                    continue;
                }

                if (source.AsSpan(index).StartsWith("<![CDATA[", StringComparison.Ordinal))
                {
                    int cdataEnd = source.IndexOf("]]>", index + 9, StringComparison.Ordinal);
                    index = cdataEnd < 0 ? source.Length : cdataEnd + 2;
                    continue;
                }

                if (source.AsSpan(index).StartsWith("<?", StringComparison.Ordinal))
                {
                    int instructionEnd = source.IndexOf("?>", index + 2, StringComparison.Ordinal);
                    index = instructionEnd < 0 ? source.Length : instructionEnd + 1;
                    continue;
                }

                if (source[index] != '<' || !TryReadElementStart(source, index, out string? name, out int tagEnd, out bool selfClosing))
                {
                    continue;
                }

                int elementEnd = selfClosing ? tagEnd + 1 : FindElementEnd(source, tagEnd + 1, name);
                if (elementEnd <= tagEnd)
                {
                    continue;
                }

                string fragment = source[index..elementEnd];
                string wrappedFragment = $"<RecoveryRoot {string.Join(" ", inheritedNamespaces)}>{fragment}</RecoveryRoot>";
                try
                {
                    XDocument fragmentDocument = XDocument.Parse(wrappedFragment, LoadOptions.SetLineInfo);
                    XElement? element = fragmentDocument.Root?.Elements().SingleOrDefault();
                    if (element is null || element.Name.LocalName.Contains('.', StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int controlCount = 0;
                    AxamlPreviewNode node = DisableSourceEdits(
                        ParseElement(
                            element,
                            fragment,
                            depth: 0,
                            ref controlCount,
                            parentTypeName: null,
                            parentSourceStartOffset: -1,
                            parentHasSafeGridLayout: false,
                            resources: new AxamlPreviewResources(null, null)));
                    recovered.Add((index, elementEnd, node));
                }
                catch (XmlException exception)
                {
                    if (elementEnd > tagEnd)
                    {
                        rejected.Add((index, elementEnd, name, exception.Message));
                    }
                }

                index = tagEnd;
            }

            List<(int Start, int End, AxamlPreviewNode Node)> candidates = [.. recovered];
            foreach ((int start, int end, string name, string message) in rejected.Where(rejectedElement =>
                !recovered.Any(validElement =>
                    validElement.Start >= rejectedElement.Start && validElement.End <= rejectedElement.End)))
            {
                candidates.Add((start, end, new AxamlPreviewNode
                {
                    TypeName = "Invalid AXAML",
                    IsSupported = false,
                    Diagnostic = $"Could not preview <{name}>: {message}",
                }));
            }

            List<AxamlPreviewNode> roots = [];
            int coveredUntil = -1;
            foreach ((int start, int end, AxamlPreviewNode node) in candidates.OrderBy(static item => item.Start))
            {
                if (start < coveredUntil)
                {
                    continue;
                }

                roots.Add(node);
                coveredUntil = end;
            }

            if (roots.Count == 0)
            {
                return null;
            }

            string diagnostic =
                $"Partial preview: valid AXAML elements are shown and malformed elements are marked for correction. Editing is disabled until the document is well-formed. {parseException.Message}";
            return new AxamlPreviewNode
            {
                TypeName = "StackPanel",
                IsSupported = true,
                IsRecoveryRoot = true,
                Diagnostic = diagnostic,
                HasChildElements = true,
                Children = roots,
            };
        }

    private static AxamlPreviewNode DisableSourceEdits(AxamlPreviewNode node)
    {
        return new AxamlPreviewNode
        {
            TypeName = node.TypeName,
            Text = node.Text,
            ParentTypeName = node.ParentTypeName,
            ParentSourceStartOffset = -1,
            IsSupported = node.IsSupported,
            SourceStartOffset = -1,
            HasUnsafeBindingScope = true,
            AmbiguousRepeatButtonProperties = node.AmbiguousRepeatButtonProperties,
            HasTextPropertyElement = node.HasTextPropertyElement,
            HasUnsafeTextWrappingSource = node.HasUnsafeTextWrappingSource,
            HasUnsafeTextTrimmingSource = node.HasUnsafeTextTrimmingSource,
            HasUnsafeTextDecorationsSource = node.HasUnsafeTextDecorationsSource,
            HasUnsafeTextAlignmentSource = node.HasUnsafeTextAlignmentSource,
            HasUnsafeMaxLinesSource = node.HasUnsafeMaxLinesSource,
            HasUnsafeLineSpacingSource = node.HasUnsafeLineSpacingSource,
            HasUnsafeLetterSpacingSource = node.HasUnsafeLetterSpacingSource,
            HasUnsafeFontStretchSource = node.HasUnsafeFontStretchSource,
            HasUnsafeOrientationSource = node.HasUnsafeOrientationSource,
            HasUnsafePathDataSource = node.HasUnsafePathDataSource,
            HasUnsafeBoxShadowSource = node.HasUnsafeBoxShadowSource,
            HasUnsafePasswordCharSource = node.HasUnsafePasswordCharSource,
            HasUnsafeGridBackgroundSource = node.HasUnsafeGridBackgroundSource,
            HasUnsafeIsHitTestVisibleSource = node.HasUnsafeIsHitTestVisibleSource,
            HasUnsafeAutomationHelpTextSource = node.HasUnsafeAutomationHelpTextSource,
            HasUnsafeAutomationLiveSettingSource = node.HasUnsafeAutomationLiveSettingSource,
            HasUnsafeAutomationHeadingLevelSource = node.HasUnsafeAutomationHeadingLevelSource,
            HasUnsafeAutomationAccessibilityViewSource = node.HasUnsafeAutomationAccessibilityViewSource,
            HasUnsafeAutomationControlTypeOverrideSource = node.HasUnsafeAutomationControlTypeOverrideSource,
            HasUnsafeAutomationIdSource = node.HasUnsafeAutomationIdSource,
            HasUnsafeAutomationLabeledBySource = node.HasUnsafeAutomationLabeledBySource,
            HasInlineText = node.HasInlineText,
            HasChildElements = node.HasChildElements,
            CanAppendChildren = false,
            CanAddGridChild = false,
            PropertyElementNames = node.PropertyElementNames,
            Properties = node.Properties,
            PreviewProperties = node.PreviewProperties,
            PreviewZIndex = node.PreviewZIndex,
            PreviewTranslation = node.PreviewTranslation,
            BorderBoxShadow = node.BorderBoxShadow,
            Diagnostic = node.Diagnostic,
            Children = node.Children.Select(DisableSourceEdits).ToArray(),
            RowDefinitions = node.RowDefinitions,
            ColumnDefinitions = node.ColumnDefinitions,
        };
    }

        private static IReadOnlyList<string> GetRootNamespaceDeclarations(string source)
        {
            int rootStart = 0;
            int rootTagEnd = -1;
            bool foundRoot = false;
            while ((rootStart = source.IndexOf('<', rootStart)) >= 0)
            {
                if (TryReadElementStart(source, rootStart, out _, out rootTagEnd, out _))
                {
                    foundRoot = true;
                    break;
                }

                if (source.AsSpan(rootStart).StartsWith("<!--", StringComparison.Ordinal))
                {
                    int commentEnd = source.IndexOf("-->", rootStart + 4, StringComparison.Ordinal);
                    rootStart = commentEnd < 0 ? source.Length : commentEnd + 3;
                }
                else if (source.AsSpan(rootStart).StartsWith("<?", StringComparison.Ordinal))
                {
                    int instructionEnd = source.IndexOf("?>", rootStart + 2, StringComparison.Ordinal);
                    rootStart = instructionEnd < 0 ? source.Length : instructionEnd + 2;
                }
                else
                {
                    rootStart++;
                }
            }

            if (!foundRoot)
            {
                return [];
            }

            const string pattern = @"\s+xmlns(?::[A-Za-z_][\w.-]*)?\s*=\s*(?:""[^""]*""|'[^']*')";
            return Regex.Matches(source[rootStart..(rootTagEnd + 1)], pattern, RegexOptions.CultureInvariant)
                .Select(static match => match.Value.Trim())
                .ToArray();
        }

        private static bool TryReadElementStart(
            string source,
            int start,
            out string name,
            out int tagEnd,
            out bool selfClosing)
        {
            name = string.Empty;
            tagEnd = -1;
            selfClosing = false;
            if (start + 1 >= source.Length || source[start + 1] is '/' or '!' or '?')
            {
                return false;
            }

            int nameStart = start + 1;
            int cursor = nameStart;
            while (cursor < source.Length
                && !char.IsWhiteSpace(source[cursor])
                && source[cursor] is not '/' and not '>')
            {
                cursor++;
            }

            if (cursor == nameStart)
            {
                return false;
            }

            name = source[nameStart..cursor];
            char quote = '\0';
            for (; cursor < source.Length; cursor++)
            {
                char current = source[cursor];
                if (quote != '\0')
                {
                    if (current == quote)
                    {
                        quote = '\0';
                    }
                }
                else if (current is '"' or '\'')
                {
                    quote = current;
                }
                else if (current == '>')
                {
                    int previous = cursor - 1;
                    while (previous > start && char.IsWhiteSpace(source[previous]))
                    {
                        previous--;
                    }

                    tagEnd = cursor;
                    selfClosing = source[previous] == '/';
                    return true;
                }
            }

            return false;
        }

        private static int FindElementEnd(string source, int searchStart, string elementName)
        {
            int nesting = 1;
            for (int index = searchStart; index < source.Length; index++)
            {
                if (source[index] != '<')
                {
                    continue;
                }

                if (source.AsSpan(index).StartsWith("<!--", StringComparison.Ordinal))
                {
                    int commentEnd = source.IndexOf("-->", index + 4, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        return -1;
                    }

                    index = commentEnd + 2;
                    continue;
                }

                if (source.AsSpan(index).StartsWith("<![CDATA[", StringComparison.Ordinal))
                {
                    int cdataEnd = source.IndexOf("]]>", index + 9, StringComparison.Ordinal);
                    if (cdataEnd < 0)
                    {
                        return -1;
                    }

                    index = cdataEnd + 2;
                    continue;
                }

                if (source.AsSpan(index).StartsWith($"</{elementName}", StringComparison.Ordinal))
                {
                    int closingEnd = source.IndexOf('>', index + 2 + elementName.Length);
                    if (closingEnd < 0)
                    {
                        return -1;
                    }

                    if (--nesting == 0)
                    {
                        return closingEnd + 1;
                    }

                    index = closingEnd;
                    continue;
                }

                if (TryReadElementStart(source, index, out string? nestedName, out int nestedTagEnd, out bool selfClosing)
                    && string.Equals(nestedName, elementName, StringComparison.Ordinal)
                    && !selfClosing)
                {
                    nesting++;
                    index = nestedTagEnd;
                }
                else if (TryReadElementStart(source, index, out _, out int tagEnd, out _))
                {
                    index = tagEnd;
                }
            }

            return -1;
        }

    private static bool HasUnsafeBindingScope(XElement element)
    {
        XElement? root = element.Document?.Root;
        foreach (XElement scope in element.AncestorsAndSelf())
        {
            if (scope.Name.LocalName is "DataTemplate" or "TreeDataTemplate" or "HierarchicalDataTemplate" or "ItemsPanelTemplate" or "ControlTemplate"
                || scope.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal)
                || scope != root && scope.Attribute(s_xamlNamespace + "DataType") is not null
                || scope.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "DataContext" || attribute.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal))))
            {
                return true;
            }

            XElement[] contextElements = scope.Elements()
                .Where(static child => child.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal)
                    || child.Name.LocalName == "DataContext")
                .ToArray();
            if (contextElements.Length > 0
                && (scope != root || !HasMatchingRootDataContext(scope)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasMatchingRootDataContext(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        XElement[] contexts = root.Elements()
            .Where(static child => child.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal)
                || child.Name.LocalName == "DataContext")
            .ToArray();
        if (contexts.Length != 1
            || contexts[0].Name != root.Name.Namespace + $"{root.Name.LocalName}.DataContext"
            || root.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                && (attribute.Name.LocalName == "DataContext" || attribute.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal)))
            || contexts[0].Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration)
            || contexts[0].Nodes().OfType<XText>().Any(static text => !string.IsNullOrWhiteSpace(text.Value)))
        {
            return false;
        }

        XElement[] values = contexts[0].Elements().ToArray();
        string? dataType = (string?)root.Attribute(s_xamlNamespace + "DataType");
        int separator = dataType?.IndexOf(':') ?? -1;
        if (values.Length != 1 || separator <= 0 || separator == dataType!.Length - 1
            || dataType.IndexOf(':', separator + 1) >= 0)
        {
            return false;
        }

        string prefix;
        try
        {
            prefix = XmlConvert.VerifyNCName(dataType[..separator]);
        }
        catch (XmlException)
        {
            return false;
        }

        XElement value = values[0];
        XNamespace? typeNamespace = root.GetNamespaceOfPrefix(prefix);
        return typeNamespace is not null
            && typeNamespace.NamespaceName.StartsWith("using:", StringComparison.Ordinal)
            && typeNamespace.NamespaceName.Length > "using:".Length
            && value.Name.Namespace == typeNamespace
            && value.Name.LocalName == dataType[(separator + 1)..]
            && !value.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration)
            && !value.HasElements
            && !value.Nodes().OfType<XText>().Any(static text => !string.IsNullOrWhiteSpace(text.Value));
    }

    private static AxamlPreviewNode ParseElement(
        XElement element,
        string source,
        int depth,
        ref int controlCount,
        string? parentTypeName,
        int parentSourceStartOffset,
        bool parentHasSafeGridLayout,
        AxamlPreviewResources resources)
    {
        if (depth > MaximumTreeDepth)
        {
            throw new InvalidDataException($"AXAML preview supports at most {MaximumTreeDepth} nested controls.");
        }

        if (++controlCount > MaximumControls)
        {
            throw new InvalidDataException($"AXAML preview supports at most {MaximumControls} controls.");
        }

        string typeName = element.Name.LocalName;
        int sourceStartOffset = GetSourceStartOffset(element, source);
        bool canAppendChildren = AxamlControlCatalog.TryGet(typeName, out AxamlControlCapability capability)
            && capability.AllowsAppendingChildren
            && element.Elements().Count() < capability.MaximumChildren
            && (typeName != "DockPanel" || HasLiteralLastChildFill(element) && HasSafeDockPanelChildren(element))
            && !element.Nodes().OfType<XText>().Any(static value => !string.IsNullOrWhiteSpace(value.Value))
            && element.Elements().All(child =>
                !child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                && LooksLikeControl(child)
                && IsSupportedElement(child, child.Name.LocalName)
                && AllowsChildType(capability, child.Name.LocalName));
        bool hasSafeGridLayout = TryAnalyzeGridLayout(element, out bool hasFreeGridCell);
        bool canAddGridChild = hasSafeGridLayout && hasFreeGridCell;
        Dictionary<string, string> properties = element.Attributes()
            .Where(static attribute => !attribute.IsNamespaceDeclaration && attribute.Name.NamespaceName.Length == 0)
            .Where(static attribute => !attribute.Name.LocalName.StartsWith("x:", StringComparison.Ordinal))
            .ToDictionary(
                static attribute => attribute.Name.LocalName,
                static attribute => attribute.Value,
                StringComparer.Ordinal);
        foreach (XAttribute attribute in element.Attributes().Where(static attribute =>
            attribute.Name.Namespace == s_avaloniaNamespace
            && attribute.Name.LocalName is "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan" or "DockPanel.Dock" or "Canvas.Left" or "Canvas.Top" or "Canvas.Right" or "Canvas.Bottom"))
        {
            properties.TryAdd(attribute.Name.LocalName, attribute.Value);
        }

        List<AxamlPreviewNode> children = [];
        List<string> rowDefinitions = GetDefinitionValues(properties, "RowDefinitions");
        List<string> columnDefinitions = GetDefinitionValues(properties, "ColumnDefinitions");
        string? textPropertyName = GetEditablePropertyName(typeName);
        bool hasTextPropertyElement = false;
        List<string> propertyElementNames = [];

        foreach (XElement child in element.Elements())
        {
            string childName = child.Name.LocalName;
            if (childName.StartsWith($"{typeName}.", StringComparison.Ordinal))
            {
                propertyElementNames.Add(childName);
            }

            if (textPropertyName is not null && childName == $"{typeName}.{textPropertyName}")
            {
                hasTextPropertyElement = true;
            }
            else if (childName == $"{typeName}.RowDefinitions")
            {
                rowDefinitions.AddRange(child.Elements().Select(static definition =>
                    (string?)definition.Attribute("Height") ?? "*"));
            }
            else if (childName == $"{typeName}.ColumnDefinitions")
            {
                columnDefinitions.AddRange(child.Elements().Select(static definition =>
                    (string?)definition.Attribute("Width") ?? "*"));
            }
            else if (childName is var propertyName
                && (propertyName == $"{typeName}.Resources"
                    || propertyName == $"{typeName}.Styles"
                    || propertyName == $"{typeName}.DataContext"))
            {
                continue;
            }
            else if (typeName == "Path" && childName.EndsWith(".Data", StringComparison.Ordinal))
            {
                continue;
            }
            else if (typeName == "Canvas" && childName.EndsWith(".RenderTransform", StringComparison.Ordinal))
            {
                continue;
            }
            else if (childName.Contains('.', StringComparison.Ordinal))
            {
                foreach (XElement propertyChild in child.Elements())
                {
                    if (LooksLikeControl(propertyChild))
                    {
                        children.Add(ParseElement(
                            propertyChild,
                            source,
                            depth + 1,
                            ref controlCount,
                            typeName,
                            sourceStartOffset,
                            hasSafeGridLayout,
                            resources));
                    }
                }
            }
            else if (LooksLikeControl(child))
            {
                children.Add(ParseElement(
                    child,
                    source,
                    depth + 1,
                    ref controlCount,
                    typeName,
                    sourceStartOffset,
                    hasSafeGridLayout,
                    resources));
            }
        }

        if (IsContentRoot(typeName) && children.Count == 1)
        {
            return children[0];
        }

        bool canRemoveSingleChild = false;
        if (children.Count == 1
            && AxamlControlCatalog.TryGet(typeName, out AxamlControlCapability containerCapability)
            && containerCapability.AllowsSafeChildRemoval)
        {
            XElement[] directChildren = element.Elements().ToArray();
            if (directChildren.Length == 1)
            {
                XElement directChild = directChildren[0];
                canRemoveSingleChild = !directChild.Name.LocalName.Contains('.', StringComparison.Ordinal)
                    && !IsContentRoot(directChild.Name.LocalName)
                    && directChild.Name.Namespace == element.Name.Namespace
                    && IsSupportedElement(directChild, directChild.Name.LocalName)
                    && GetSourceStartOffset(directChild, source) == children[0].SourceStartOffset;
            }
        }

        Dictionary<string, string> previewProperties = resources.GetPreviewProperties(element, properties,
            out AxamlPreviewLinearGradient? buttonBackgroundGradient);
        string[] ambiguousRepeatButtonProperties = typeName == "RepeatButton" && capability is not null
            ? capability.EditableProperties.Where(property =>
                element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == property || attribute.Name.LocalName.EndsWith("." + property, StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != property))
                || element.Elements().Any(child => child.Name.LocalName.EndsWith("." + property, StringComparison.Ordinal)))
                .ToArray()
            : [];
        foreach (string property in ambiguousRepeatButtonProperties)
        {
            previewProperties.Remove(property);
        }
        bool unsafeBoxShadowSource = typeName == "Border"
            && element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                && (attribute.Name.LocalName == "BoxShadow"
                    || attribute.Name.LocalName.EndsWith(".BoxShadow", StringComparison.Ordinal))
                && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "BoxShadow"));
        bool unsafePasswordCharSource = typeName == "TextBox"
            && (element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "PasswordChar"
                        || attribute.Name.LocalName.EndsWith(".PasswordChar", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "PasswordChar"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".PasswordChar", StringComparison.Ordinal)));
        if (unsafePasswordCharSource)
        {
            previewProperties.Remove("PasswordChar");
        }
        bool unsafeGridBackgroundSource = typeName == "Grid"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "Background"
                        || attribute.Name.LocalName.EndsWith(".Background", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "Background"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".Background", StringComparison.Ordinal)));
        if (unsafeGridBackgroundSource)
        {
            previewProperties.Remove("Background");
        }
        bool unsafeIsHitTestVisibleSource = typeName == "Ellipse"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "IsHitTestVisible"
                        || attribute.Name.LocalName.EndsWith(".IsHitTestVisible", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "IsHitTestVisible"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".IsHitTestVisible", StringComparison.Ordinal)));
        if (unsafeIsHitTestVisibleSource)
        {
            previewProperties.Remove("IsHitTestVisible");
        }
        bool unsafeAutomationHelpTextSource = typeName == "TextBox"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.HelpText"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.HelpText", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.HelpText"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.HelpText"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.HelpText", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.HelpText");
        bool unsafeAutomationNameSource = typeName is "TextBox" or "ComboBox" or "Button"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.Name"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.Name", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.Name"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.Name"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.Name", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.Name");
        bool unsafeAutomationLiveSettingSource = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.LiveSetting"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.LiveSetting", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.LiveSetting"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.LiveSetting"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.LiveSetting", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.LiveSetting");
        bool unsafeAutomationHeadingLevelSource = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.HeadingLevel"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.HeadingLevel", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.HeadingLevel"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.HeadingLevel"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.HeadingLevel", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.HeadingLevel");
        bool unsafeAutomationAccessibilityViewSource = typeName == "Border"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.AccessibilityView"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.AccessibilityView", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.AccessibilityView"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.AccessibilityView"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.AccessibilityView", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.AccessibilityView");
        bool unsafeAutomationControlTypeOverrideSource = typeName is "Border" or "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.ControlTypeOverride"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.ControlTypeOverride", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.ControlTypeOverride"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.ControlTypeOverride"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.ControlTypeOverride", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.ControlTypeOverride");
        bool unsafeAutomationIdSource = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.AutomationId"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.AutomationId", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "AutomationProperties.AutomationId"))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.AutomationId"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.AutomationId", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.AutomationId");
        bool unsafeAutomationLabeledBySource = typeName == "TextBox"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "AutomationProperties.LabeledBy"
                        || attribute.Name.LocalName.EndsWith(".AutomationProperties.LabeledBy", StringComparison.Ordinal)))
                || element.Elements().Any(static child =>
                    child.Name.LocalName == "AutomationProperties.LabeledBy"
                    || child.Name.LocalName.EndsWith(".AutomationProperties.LabeledBy", StringComparison.Ordinal)));
        previewProperties.Remove("AutomationProperties.LabeledBy");
        bool unsafeTextWrapping = typeName is "TextBlock" or "TextBox"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "TextWrapping" || attribute.Name.LocalName.EndsWith(".TextWrapping", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "TextWrapping"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".TextWrapping", StringComparison.Ordinal)));
        if (unsafeTextWrapping)
        {
            previewProperties.Remove("TextWrapping");
        }
        bool unsafeTextTrimming = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "TextTrimming" || attribute.Name.LocalName.EndsWith(".TextTrimming", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "TextTrimming"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".TextTrimming", StringComparison.Ordinal)));
        if (unsafeTextTrimming)
        {
            previewProperties.Remove("TextTrimming");
        }
        bool unsafeTextDecorations = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "TextDecorations" || attribute.Name.LocalName.EndsWith(".TextDecorations", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "TextDecorations"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".TextDecorations", StringComparison.Ordinal)));
        if (unsafeTextDecorations)
        {
            previewProperties.Remove("TextDecorations");
        }
        bool unsafeTextAlignment = typeName is "TextBlock" or "TextBox"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "TextAlignment" || attribute.Name.LocalName.EndsWith(".TextAlignment", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "TextAlignment"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".TextAlignment", StringComparison.Ordinal)));
        if (unsafeTextAlignment)
        {
            previewProperties.Remove("TextAlignment");
        }
        bool unsafeMaxLines = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "MaxLines" || attribute.Name.LocalName.EndsWith(".MaxLines", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "MaxLines"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".MaxLines", StringComparison.Ordinal)));
        if (unsafeMaxLines)
        {
            previewProperties.Remove("MaxLines");
        }
        bool unsafeLineSpacing = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "LineSpacing" || attribute.Name.LocalName.EndsWith(".LineSpacing", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "LineSpacing"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".LineSpacing", StringComparison.Ordinal)));
        if (unsafeLineSpacing)
        {
            previewProperties.Remove("LineSpacing");
        }
        bool unsafeLetterSpacing = typeName == "TextBlock"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "LetterSpacing" || attribute.Name.LocalName.EndsWith(".LetterSpacing", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "LetterSpacing"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".LetterSpacing", StringComparison.Ordinal)));
        if (unsafeLetterSpacing)
        {
            previewProperties.Remove("LetterSpacing");
        }
        bool unsafeFontStretch = capability is not null
            && capability.EditableProperties.Contains("FontStretch", StringComparer.Ordinal)
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "FontStretch" || attribute.Name.LocalName.EndsWith(".FontStretch", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "FontStretch"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".FontStretch", StringComparison.Ordinal)));
        if (unsafeFontStretch)
        {
            previewProperties.Remove("FontStretch");
        }
        bool unsafeOrientation = typeName is "StackPanel" or "Slider" or "ProgressBar" or "WrapPanel"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "Orientation" || attribute.Name.LocalName.EndsWith(".Orientation", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "Orientation"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".Orientation", StringComparison.Ordinal)));
        if (unsafeOrientation)
        {
            previewProperties.Remove("Orientation");
        }
        bool unsafePathData = typeName == "Path"
            && (element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                    && (attribute.Name.LocalName == "Data" || attribute.Name.LocalName.EndsWith(".Data", StringComparison.Ordinal))
                    && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "Data"))
                || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".Data", StringComparison.Ordinal))
                || properties.TryGetValue("Data", out string? pathData)
                    && pathData.TrimStart().StartsWith('{'));
        string? text = GetDisplayText(typeName, properties, element);
        if (typeName == "RepeatButton" && (ambiguousRepeatButtonProperties.Contains("Content", StringComparer.Ordinal) || element.HasElements))
        {
            text = null;
        }
        else if (GetEditablePropertyName(typeName) is string displayProperty
            && properties.TryGetValue(displayProperty, out string? sourceText)
            && resources.TryResolve(element, sourceText, out string? resolvedText))
        {
            text = resolvedText;
        }
        bool hasRenderTransform = HasRenderTransformSource(element);
        bool hasCanvasTransform = typeName == "Canvas" && HasRenderTransformElement(element);
        AxamlPreviewTranslation? translation = hasCanvasTransform && TryGetCanvasTranslation(element, out AxamlPreviewTranslation? value)
            ? value
            : null;
        bool hasUnpreviewedTransform = hasRenderTransform && translation is null;
        return new AxamlPreviewNode
        {
            TypeName = typeName,
            StableName = (string?)element.Attribute(s_xamlNamespace + "Name") ?? (string?)element.Attribute("Name"),
            ParentTypeName = parentTypeName,
            ParentSourceStartOffset = parentSourceStartOffset,
            ParentHasSafeGridLayout = parentHasSafeGridLayout,
            Text = text,
            IsSupported = IsSupportedElement(element, typeName) && !hasUnpreviewedTransform,
            Diagnostic = hasUnpreviewedTransform
                ? $"{typeName} RenderTransform is unpreviewed and read-only."
                : null,
            SourceStartOffset = sourceStartOffset,
            SourceStartTag = sourceStartOffset >= 0
                ? source[sourceStartOffset..(FindStartTagEnd(source, sourceStartOffset) + 1)]
                : null,
            BindingSourceSnapshot = source,
            NamespaceBindings = GetNamespaceBindings(element),
            HasUnsafeBindingScope = HasUnsafeBindingScope(element),
            AmbiguousBindingProperties = capability is null
                ? []
                : capability.BindableProperties.Where(property =>
                    element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                        && (attribute.Name.LocalName == property.Name || attribute.Name.LocalName.EndsWith("." + property.Name, StringComparison.Ordinal))
                        && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != property.Name))
                    || element.Elements().Any(child => child.Name.LocalName.EndsWith("." + property.Name, StringComparison.Ordinal)))
                    .Select(static property => property.Name).ToArray(),
            AmbiguousRepeatButtonProperties = ambiguousRepeatButtonProperties,
            HasTextPropertyElement = hasTextPropertyElement,
            HasUnsafeTextWrappingSource = unsafeTextWrapping,
            HasUnsafeTextTrimmingSource = unsafeTextTrimming,
            HasUnsafeTextDecorationsSource = unsafeTextDecorations,
            HasUnsafeTextAlignmentSource = unsafeTextAlignment,
            HasUnsafeMaxLinesSource = unsafeMaxLines,
            HasUnsafeLineSpacingSource = unsafeLineSpacing,
            HasUnsafeLetterSpacingSource = unsafeLetterSpacing,
            HasUnsafeFontStretchSource = unsafeFontStretch,
            HasUnsafeOrientationSource = unsafeOrientation,
            HasUnsafePathDataSource = unsafePathData,
            HasUnsafeStrokeDashArraySource = element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                && (attribute.Name.LocalName == "StrokeDashArray"
                    || attribute.Name.LocalName.EndsWith(".StrokeDashArray", StringComparison.Ordinal))
                && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "StrokeDashArray")),
            HasUnsafeStrokeDashOffsetSource = element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                && (attribute.Name.LocalName == "StrokeDashOffset"
                    || attribute.Name.LocalName.EndsWith(".StrokeDashOffset", StringComparison.Ordinal))
                && (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName != "StrokeDashOffset")),
            HasUnsafeBoxShadowSource = unsafeBoxShadowSource,
            HasUnsafePasswordCharSource = unsafePasswordCharSource,
            HasUnsafeGridBackgroundSource = unsafeGridBackgroundSource,
            HasUnsafeIsHitTestVisibleSource = unsafeIsHitTestVisibleSource,
            HasUnsafeAutomationHelpTextSource = unsafeAutomationHelpTextSource,
            HasUnsafeAutomationNameSource = unsafeAutomationNameSource,
            HasUnsafeAutomationLiveSettingSource = unsafeAutomationLiveSettingSource,
            HasUnsafeAutomationHeadingLevelSource = unsafeAutomationHeadingLevelSource,
            HasUnsafeAutomationAccessibilityViewSource = unsafeAutomationAccessibilityViewSource,
            HasUnsafeAutomationControlTypeOverrideSource = unsafeAutomationControlTypeOverrideSource,
            HasUnsafeAutomationIdSource = unsafeAutomationIdSource,
            HasUnsafeAutomationLabeledBySource = unsafeAutomationLabeledBySource,
            HasInlineText = element.Nodes().OfType<XText>().Any(static value => !string.IsNullOrWhiteSpace(value.Value)),
            HasChildElements = element.HasElements,
            CanAppendChildren = canAppendChildren,
            CanAddGridChild = canAddGridChild,
            HasSafeGridLayout = hasSafeGridLayout,
            CanRemoveSingleChild = canRemoveSingleChild,
            PropertyElementNames = propertyElementNames,
            Properties = properties,
            PreviewProperties = previewProperties,
            PreviewZIndex = ParsePreviewZIndex(element),
            PreviewTranslation = translation,
            ButtonBackgroundGradient = buttonBackgroundGradient,
            BorderBackgroundGradient = typeName == "Border"
                && properties.TryGetValue("Background", out string? background)
                    ? resources.TryBorderGradient(element, background)
                    : null,
            BorderBoxShadow = typeName == "Border"
                && !unsafeBoxShadowSource
                && !propertyElementNames.Contains("Border.BoxShadow", StringComparer.Ordinal)
                && properties.TryGetValue("BoxShadow", out string? boxShadow)
                && AxamlPropertyValueValidator.TryParseBoxShadow(boxShadow, out AxamlPreviewBoxShadow? previewBoxShadow)
                    ? previewBoxShadow
                    : null,
            Children = children,
            RowDefinitions = rowDefinitions,
            ColumnDefinitions = columnDefinitions,
        };
    }

    private static int? ParsePreviewZIndex(XElement element)
    {
        XAttribute[] attributes = element.Attributes()
            .Where(static attribute => !attribute.IsNamespaceDeclaration
                && (attribute.Name.LocalName == "ZIndex"
                    || attribute.Name.LocalName.EndsWith(".ZIndex", StringComparison.Ordinal)))
            .ToArray();
        if (attributes.Length != 1
            || attributes[0].Name.LocalName != "ZIndex"
            || attributes[0].Name.Namespace != XNamespace.None && attributes[0].Name.Namespace != s_avaloniaNamespace
            || element.Elements().Any(static child => child.Name.LocalName.EndsWith(".ZIndex", StringComparison.Ordinal)))
        {
            return null;
        }

        string value = attributes[0].Value;
        return value.Length <= 12
            && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int result)
            && result is >= -100000 and <= 100000
                ? result
                : null;
    }

    private static string? GetEditablePropertyName(string typeName)
    {
        return typeName switch
        {
            "TextBlock" or "TextBox" => "Text",
            "Button" or "CheckBox" or "RadioButton" or "RepeatButton" or "Label" or "ToggleButton" or "ToggleSwitch" => "Content",
            "MenuItem" or "TabItem" or "TreeViewItem" => "Header",
            _ => null,
        };
    }

    private static bool IsMarkupExtensionValue(string controlType, string propertyName, string value)
    {
        string trimmed = value.TrimStart();
        return trimmed.StartsWith('{')
            && !(AxamlPropertyValueValidator.IsFormatProperty(controlType, propertyName)
                && trimmed.StartsWith("{}", StringComparison.Ordinal));
    }

    private static int GetSourceStartOffset(XElement element, string source)
    {
        if (element is not IXmlLineInfo lineInfo || !lineInfo.HasLineInfo())
        {
            return -1;
        }

        int line = 1;
        int lineStart = 0;
        for (int index = 0; index < source.Length && line < lineInfo.LineNumber; index++)
        {
            if (source[index] == '\n')
            {
                line++;
                lineStart = index + 1;
            }
        }

        if (line != lineInfo.LineNumber)
        {
            return -1;
        }

        int reportedOffset = lineStart + lineInfo.LinePosition - 1;
        int tagStart = source.LastIndexOf('<', Math.Min(reportedOffset, source.Length - 1));
        return tagStart >= lineStart ? tagStart : -1;
    }

    private static AxamlPreviewNode? FindNodeAtSourceOffset(AxamlPreviewNode node, int sourceStartOffset)
    {
        if (node.SourceStartOffset == sourceStartOffset)
        {
            return node;
        }

        foreach (AxamlPreviewNode child in node.Children)
        {
            if (FindNodeAtSourceOffset(child, sourceStartOffset) is { } match)
            {
                return match;
            }
        }

        return null;
    }

    private static int FindStartTagEnd(string source, int tagStart)
    {
        char quote = '\0';
        for (int index = tagStart + 1; index < source.Length; index++)
        {
            char current = source[index];
            if (quote != '\0')
            {
                if (current == quote)
                {
                    quote = '\0';
                }
            }
            else if (current is '"' or '\'')
            {
                quote = current;
            }
            else if (current == '>')
            {
                return index;
            }
        }

        throw new InvalidDataException("The AXAML start tag is incomplete.");
    }

    private static int FindMatchingEndTag(string source, int startTagEnd, string qualifiedName)
    {
        int depth = 1;
        int index = startTagEnd + 1;
        while (index < source.Length)
        {
            int tagStart = source.IndexOf('<', index);
            if (tagStart < 0)
            {
                break;
            }

            if (source.AsSpan(tagStart).StartsWith("<!--", StringComparison.Ordinal))
            {
                int commentEnd = source.IndexOf("-->", tagStart + 4, StringComparison.Ordinal);
                if (commentEnd < 0)
                {
                    break;
                }

                index = commentEnd + 3;
                continue;
            }

            if (source.AsSpan(tagStart).StartsWith("<![CDATA[", StringComparison.Ordinal))
            {
                int cdataEnd = source.IndexOf("]]>", tagStart + 9, StringComparison.Ordinal);
                if (cdataEnd < 0)
                {
                    break;
                }

                index = cdataEnd + 3;
                continue;
            }

            if (tagStart + 1 < source.Length && source[tagStart + 1] == '?')
            {
                int instructionEnd = source.IndexOf("?>", tagStart + 2, StringComparison.Ordinal);
                if (instructionEnd < 0)
                {
                    break;
                }

                index = instructionEnd + 2;
                continue;
            }

            if (tagStart + 1 < source.Length && source[tagStart + 1] == '!')
            {
                int declarationEnd = FindStartTagEnd(source, tagStart);
                index = declarationEnd + 1;
                continue;
            }

            int tagEnd = FindStartTagEnd(source, tagStart);
            bool isEndTag = tagStart + 1 < source.Length && source[tagStart + 1] == '/';
            int nameStart = tagStart + (isEndTag ? 2 : 1);
            int nameEnd = nameStart;
            while (nameEnd < tagEnd
                && !char.IsWhiteSpace(source[nameEnd])
                && source[nameEnd] is not '/' and not '>')
            {
                nameEnd++;
            }

            string name = source[nameStart..nameEnd];
            int beforeEnd = tagEnd - 1;
            while (beforeEnd > tagStart && char.IsWhiteSpace(source[beforeEnd]))
            {
                beforeEnd--;
            }

            bool isSelfClosing = !isEndTag && source[beforeEnd] == '/';
            if (string.Equals(name, qualifiedName, StringComparison.Ordinal))
            {
                if (isEndTag)
                {
                    if (--depth == 0)
                    {
                        return tagStart;
                    }
                }
                else if (!isSelfClosing)
                {
                    depth++;
                }
            }

            index = tagEnd + 1;
        }

        throw new InvalidDataException("The AXAML container has no matching closing tag.");
    }

    private static int FindAttributeValueStart(
        string source,
        int tagStart,
        int tagEnd,
        string propertyName,
        bool matchQualifiedName,
        out int attributeNameStart,
        out int attributeEnd)
    {
        attributeNameStart = -1;
        attributeEnd = -1;
        int index = tagStart + 1;
        while (index < tagEnd && !char.IsWhiteSpace(source[index]) && source[index] is not '/' and not '>')
        {
            index++;
        }

        while (index < tagEnd)
        {
            while (index < tagEnd && char.IsWhiteSpace(source[index]))
            {
                index++;
            }

            if (index >= tagEnd || source[index] == '/')
            {
                break;
            }

            int nameStart = index;
            while (index < tagEnd && !char.IsWhiteSpace(source[index]) && source[index] is not '=' and not '/' and not '>')
            {
                index++;
            }

            string attributeName = source[nameStart..index];
            while (index < tagEnd && char.IsWhiteSpace(source[index]))
            {
                index++;
            }

            if (index >= tagEnd || source[index] != '=')
            {
                continue;
            }

            index++;
            while (index < tagEnd && char.IsWhiteSpace(source[index]))
            {
                index++;
            }

            if (index >= tagEnd || source[index] is not ('"' or '\''))
            {
                continue;
            }

            char quote = source[index++];
            int valueStart = index;
            while (index < tagEnd && source[index] != quote)
            {
                index++;
            }

            int colon = attributeName.LastIndexOf(':');
            if (attributeName == propertyName
                || (matchQualifiedName
                    && colon >= 0
                    && !attributeName.StartsWith("xmlns:", StringComparison.Ordinal)
                    && attributeName.AsSpan(colon + 1).SequenceEqual(propertyName.AsSpan())))
            {
                attributeNameStart = nameStart;
                attributeEnd = index < tagEnd ? index + 1 : -1;
                return valueStart;
            }
            index++;
        }

        return -1;
    }

    private static string EscapeAttributeValue(string value)
    {
        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace("\r", "&#xD;", StringComparison.Ordinal)
            .Replace("\n", "&#xA;", StringComparison.Ordinal)
            .Replace("\t", "&#x9;", StringComparison.Ordinal);
    }

    private static bool LooksLikeControl(XElement element)
    {
        string name = element.Name.LocalName;
        return !name.Contains('.', StringComparison.Ordinal)
            && (AxamlControlCatalog.TryGet(name, out _) || name.Length > 0 && char.IsUpper(name[0]));
    }

    private static bool IsSupportedElement(XElement element, string typeName)
    {
        if ((element.Name.Namespace != XNamespace.None && element.Name.Namespace != s_avaloniaNamespace)
            || !AxamlControlCatalog.TryGet(typeName, out _))
        {
            return false;
        }

        if (!HasSupportedContextMenu(element, typeName))
        {
            return false;
        }

        if (!HasSupportedToolTip(element, typeName))
        {
            return false;
        }

        XElement[] childControls = element.Elements()
            .Where(static child => !child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                && LooksLikeControl(child))
            .ToArray();
        return typeName switch
        {
            "TabControl" => childControls.All(static child => child.Name.LocalName == "TabItem"),
            "TabItem" => childControls.Length <= 1,
            "TreeView" or "TreeViewItem" => IsSupportedTreeViewContent(element, typeName, childControls),
            "ComboBox" or "ItemsControl" or "ListBox" => IsSupportedStaticItemsContent(element, typeName, childControls),
            "ContextMenu" => IsSupportedContextMenuContent(element, childControls),
            "ToolTip" => IsSupportedToolTipContent(element, childControls),
            "Image" => element.Elements().All(
                    static child => child.Name.LocalName is "Image.ContextMenu" or "Image.ToolTip")
                && !element.Nodes().Any(static node =>
                    node is XComment or XProcessingInstruction or XCData
                    || node is XText text && !string.IsNullOrWhiteSpace(text.Value)),
            "Canvas" => IsSupportedCanvasContent(element, childControls),
            "Menu" or "MenuItem" => childControls.All(
                static child => child.Name.LocalName is "MenuItem" or "Separator"),
            _ => true,
        };
    }

    private static bool IsSupportedCanvasContent(XElement element, XElement[] childControls)
    {
        bool hasTransform = HasRenderTransformElement(element);
        if (hasTransform && !TryGetCanvasTranslation(element, out _)
            || childControls.Length + (hasTransform ? 1 : 0) != element.Elements().Count()
            || element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value)))
        {
            return false;
        }

        foreach (XElement child in childControls)
        {
            if (child.Name.Namespace != element.Name.Namespace
                || !IsSupportedElement(child, child.Name.LocalName))
            {
                return false;
            }

            if (child.Elements().Any(static element =>
                    element.Name.LocalName is "Canvas.Left" or "Canvas.Top" or "Canvas.Right" or "Canvas.Bottom"))
            {
                return false;
            }

            XAttribute[] positions = child.Attributes()
                .Where(static attribute => attribute.Name.LocalName is "Canvas.Left" or "Canvas.Top" or "Canvas.Right" or "Canvas.Bottom")
                .ToArray();
            if (positions.Any(static attribute =>
                    attribute.Name.Namespace != XNamespace.None
                    && attribute.Name.Namespace != s_avaloniaNamespace)
                || child.Name.Namespace == s_avaloniaNamespace
                    && child.GetDefaultNamespace() != s_avaloniaNamespace
                    && positions.Any(static attribute => attribute.Name.Namespace == XNamespace.None)
                || positions.GroupBy(static attribute => attribute.Name.LocalName, StringComparer.Ordinal)
                    .Any(static group => group.Count() > 1)
                || positions.Any(attribute =>
                    string.IsNullOrWhiteSpace(attribute.Value)
                    || AxamlPropertyValueValidator.Validate(
                        child.Name.LocalName,
                        attribute.Name.LocalName,
                        attribute.Value) is not null))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasRenderTransformElement(XElement element) =>
        element.Elements().Any(static child => child.Name.LocalName.EndsWith(".RenderTransform", StringComparison.Ordinal));

    private static bool HasRenderTransformSource(XElement element) =>
        element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
            && (attribute.Name.LocalName == "RenderTransform"
                || attribute.Name.LocalName.EndsWith(".RenderTransform", StringComparison.Ordinal)))
        || HasRenderTransformElement(element);

    private static bool TryGetCanvasTranslation(XElement element, out AxamlPreviewTranslation? translation)
    {
        translation = null;
        XElement[] properties = element.Elements()
            .Where(static child => child.Name.LocalName.EndsWith(".RenderTransform", StringComparison.Ordinal))
            .ToArray();
        if (properties.Length != 1
            || properties[0].Name != element.Name.Namespace + "Canvas.RenderTransform"
            || element.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration
                && (attribute.Name.LocalName == "RenderTransform"
                    || attribute.Name.LocalName.EndsWith(".RenderTransform", StringComparison.Ordinal))))
        {
            return false;
        }

        XElement property = properties[0];
        if (property.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration)
            || property.Nodes().Any(static node => node is XCData || node is not XElement
                && (node is not XText text || !string.IsNullOrWhiteSpace(text.Value))))
        {
            return false;
        }

        XElement[] transforms = property.Elements().ToArray();
        if (transforms.Length != 1 || transforms[0].Name != element.Name.Namespace + "TranslateTransform")
        {
            return false;
        }

        XElement transform = transforms[0];
        XAttribute[] attributes = transform.Attributes().Where(static attribute => !attribute.IsNamespaceDeclaration).ToArray();
        if (attributes.Length != 2
            || attributes.Any(static attribute => attribute.Name != XName.Get("X") && attribute.Name != XName.Get("Y"))
            || transform.Nodes().Any(static node => node is XCData || node is not XText text || !string.IsNullOrWhiteSpace(text.Value))
            || !double.TryParse((string?)transform.Attribute("X"), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            || !double.IsFinite(x)
            || !double.TryParse((string?)transform.Attribute("Y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
            || !double.IsFinite(y))
        {
            return false;
        }

        translation = new AxamlPreviewTranslation(x, y);
        return true;
    }

    private static bool IsSupportedStaticItemsContent(
        XElement element,
        string controlTypeName,
        XElement[] childControls)
    {
        return childControls.Length == element.Elements().Count()
            && !element.Attributes().Any(static attribute =>
                !attribute.IsNamespaceDeclaration
                && attribute.Name.LocalName is "DisplayMemberBinding"
                    or "ItemStringFormat"
                    or "ItemTemplate"
                    or "ItemTemplateSelector"
                    or "Items"
                    or "ItemsSource"
                    or "SelectedItem"
                    or "SelectedValue"
                    or "SelectedValueBinding"
                    or "SelectedValuePath")
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value))
            && childControls.All(child =>
                child.Name.Namespace == element.Name.Namespace
                && (child.Name.LocalName is "Label" or "TextBlock"
                    || controlTypeName == "ComboBox" && child.Name.LocalName == "ComboBoxItem"
                    || controlTypeName == "ListBox" && child.Name.LocalName == "ListBoxItem")
                && !child.DescendantNodes().Any(static node =>
                    node is XComment or XProcessingInstruction or XCData)
                && IsSupportedElement(child, child.Name.LocalName));
    }

    private static bool IsSupportedContextMenuContent(XElement element, XElement[] childControls)
    {
        return childControls.Length == element.Elements().Count()
            && childControls.All(child =>
                (child.Name.LocalName is "MenuItem" or "Separator")
                && child.Name.Namespace == element.Name.Namespace)
            && !element.Attributes().Any(static attribute =>
                !attribute.IsNamespaceDeclaration
                && attribute.Name.Namespace == XNamespace.None
                && IsMarkupExtensionValue("ContextMenu", attribute.Name.LocalName, attribute.Value))
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value));
    }

    private static bool IsSupportedTreeViewContent(
        XElement element,
        string typeName,
        XElement[] childControls)
    {
        XElement[] contentElements = element.Elements()
            .Where(child =>
                child.Name.LocalName != $"{typeName}.ContextMenu"
                && child.Name.LocalName != $"{typeName}.ToolTip")
            .ToArray();
        return childControls.Length == contentElements.Length
            && childControls.All(child =>
                child.Name.LocalName == "TreeViewItem"
                && child.Name.Namespace == element.Name.Namespace)
            && !element.Attributes().Any(static attribute =>
                attribute.Name.Namespace == XNamespace.None
                && (attribute.Name.LocalName is "ItemsSource" or "ItemTemplate" or "ItemTemplateSelector" or "SelectedItem"))
            && !contentElements.Any(static child => child.Name.LocalName.Contains('.', StringComparison.Ordinal))
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value));
    }

    private static bool CanHostContextMenu(string typeName)
    {
        return typeName != "ContextMenu"
            && AxamlControlCatalog.TryGet(typeName, out _);
    }

    private static bool CanHostToolTip(string typeName)
    {
        return typeName is not ("ContextMenu" or "ToolTip")
            && AxamlControlCatalog.TryGet(typeName, out _);
    }

    private static bool HasSupportedContextMenu(XElement element, string typeName)
    {
        if (element.Attributes().Any(static attribute =>
                !attribute.IsNamespaceDeclaration && attribute.Name.LocalName == "ContextMenu"))
        {
            return false;
        }

        XElement[] propertyElements = element.Elements()
            .Where(child => child.Name.LocalName == $"{typeName}.ContextMenu")
            .ToArray();
        if (propertyElements.Length == 0)
        {
            return true;
        }

        if (propertyElements.Length != 1 || propertyElements[0].Name.Namespace != element.Name.Namespace)
        {
            return false;
        }

        XElement propertyElement = propertyElements[0];
        if (propertyElement.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration)
            || propertyElement.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value)))
        {
            return false;
        }

        XElement[] contextMenus = propertyElement.Elements().ToArray();
        return contextMenus.Length == 1
            && contextMenus[0].Name.LocalName == "ContextMenu"
            && contextMenus[0].Name.Namespace == element.Name.Namespace
            && IsSupportedContextMenuTree(contextMenus[0]);
    }

    private static bool HasSupportedToolTip(XElement element, string typeName)
    {
        if (element.Attributes().Any(static attribute =>
                !attribute.IsNamespaceDeclaration && attribute.Name.LocalName == "ToolTip"))
        {
            return false;
        }

        XElement[] propertyElements = element.Elements()
            .Where(child => child.Name.LocalName == $"{typeName}.ToolTip")
            .ToArray();
        if (propertyElements.Length == 0)
        {
            return true;
        }

        if (!CanHostToolTip(typeName)
            || propertyElements.Length != 1
            || propertyElements[0].Name.Namespace != element.Name.Namespace)
        {
            return false;
        }

        XElement propertyElement = propertyElements[0];
        if (propertyElement.Attributes().Any(static attribute => !attribute.IsNamespaceDeclaration)
            || propertyElement.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value)))
        {
            return false;
        }

        XElement[] toolTips = propertyElement.Elements().ToArray();
        return toolTips.Length == 1
            && toolTips[0].Name.LocalName == "ToolTip"
            && toolTips[0].Name.Namespace == element.Name.Namespace
            && IsSupportedToolTipTree(toolTips[0]);
    }

    private static bool IsSupportedToolTipContent(XElement element, XElement[] childControls)
    {
        return childControls.Length == element.Elements().Count()
            && childControls.Length <= 1
            && childControls.All(child =>
                child.Name.Namespace == element.Name.Namespace
                && (child.Name.LocalName == "TextBlock"
                    ? IsSupportedToolTipText(child)
                    : child.Name.LocalName switch
                    {
                        "Border" => IsSupportedToolTipBorder(child),
                        "StackPanel" => IsSupportedToolTipStackPanel(child),
                        _ => false,
                    }))
            && !element.Attributes().Any(attribute =>
                !attribute.IsNamespaceDeclaration
                && (IsMarkupExtensionValue("ToolTip", attribute.Name.LocalName, attribute.Value)
                    || AxamlPropertyValueValidator.Validate(
                        "ToolTip",
                        attribute.Name.LocalName,
                        attribute.Value) is not null))
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value));
    }

    private static bool IsSupportedToolTipBorder(XElement element)
    {
        XElement[] childControls = element.Elements()
            .Where(static child => !child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                && LooksLikeControl(child))
            .ToArray();
        return IsSupportedElement(element, "Border")
            && childControls.Length == element.Elements().Count()
            && childControls.Length <= 1
            && childControls.All(child =>
                child.Name.Namespace == element.Name.Namespace
                && (child.Name.LocalName == "TextBlock"
                    ? IsSupportedToolTipText(child)
                    : child.Name.LocalName == "StackPanel" && IsSupportedToolTipStackPanel(child)))
            && !element.Attributes().Any(attribute =>
                !attribute.IsNamespaceDeclaration
                && (attribute.Name.Namespace != XNamespace.None
                    || IsMarkupExtensionValue("Border", attribute.Name.LocalName, attribute.Value)
                    || AxamlPropertyValueValidator.Validate(
                        "Border",
                        attribute.Name.LocalName,
                        attribute.Value) is not null))
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value));
    }

    private static bool IsSupportedToolTipStackPanel(XElement element)
    {
        XElement[] textBlocks = element.Elements()
            .Where(static child => !child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                && LooksLikeControl(child))
            .ToArray();
        return IsSupportedElement(element, "StackPanel")
            && textBlocks.Length == element.Elements().Count()
            && textBlocks.All(child =>
                child.Name.LocalName == "TextBlock"
                && child.Name.Namespace == element.Name.Namespace
                && IsSupportedToolTipText(child))
            && !element.Attributes().Any(attribute =>
                !attribute.IsNamespaceDeclaration
                && (attribute.Name.Namespace != XNamespace.None
                    || IsMarkupExtensionValue("StackPanel", attribute.Name.LocalName, attribute.Value)
                    || AxamlPropertyValueValidator.Validate(
                        "StackPanel",
                        attribute.Name.LocalName,
                        attribute.Value) is not null))
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value));
    }

    private static bool IsSupportedToolTipTree(XElement element)
    {
        return IsSupportedElement(element, "ToolTip")
            && IsSupportedToolTipContent(
                element,
                element.Elements()
                    .Where(static child => !child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                        && LooksLikeControl(child))
                    .ToArray());
    }

    private static bool IsSupportedToolTipText(XElement element)
    {
        return IsSupportedElement(element, "TextBlock")
            && !element.HasElements
            && !element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData)
            && !element.Attributes().Any(static attribute =>
                !attribute.IsNamespaceDeclaration
                && IsMarkupExtensionValue("TextBlock", attribute.Name.LocalName, attribute.Value));
    }

    private static bool IsSupportedContextMenuTree(XElement element)
    {
        if (!IsSupportedElement(element, element.Name.LocalName))
        {
            return false;
        }

        return element.Name.LocalName is "ContextMenu" or "MenuItem"
            ? element.Elements()
                .Where(child => child.Name.LocalName != $"{element.Name.LocalName}.ContextMenu")
                .All(IsSupportedContextMenuTree)
            : element.Name.LocalName == "Separator" && !element.HasElements;
    }

    private static bool AllowsChildType(AxamlControlCapability capability, string childTypeName)
    {
        return capability.AllowedChildTypes.Count == 0
            || capability.AllowedChildTypes.Contains(childTypeName, StringComparer.Ordinal);
    }

    private static bool TryAnalyzeGridLayout(XElement element, out bool hasFreeCell)
    {
        hasFreeCell = false;
        if (element.Name.LocalName != "Grid"
            || !IsSupportedElement(element, "Grid")
            || element.Nodes().Any(static node =>
                node is XComment or XProcessingInstruction or XCData
                || node is XText text && !string.IsNullOrWhiteSpace(text.Value))
            || HasNamespacedGridAttribute(element, "RowDefinitions", "ColumnDefinitions"))
        {
            return false;
        }

        if (!IsSafeGridDefinitionList((string?)element.Attribute("RowDefinitions"))
            || !IsSafeGridDefinitionList((string?)element.Attribute("ColumnDefinitions")))
        {
            return false;
        }

        HashSet<string> definitionProperties = new(StringComparer.Ordinal);
        foreach (XElement child in element.Elements())
        {
            string childName = child.Name.LocalName;
            if (childName is "Grid.RowDefinitions" or "Grid.ColumnDefinitions")
            {
                if (child.Name.Namespace != element.Name.Namespace
                    || !definitionProperties.Add(childName)
                    || child.Nodes().OfType<XText>().Any(static text => !string.IsNullOrWhiteSpace(text.Value))
                    || child.Elements().Any(definition =>
                        definition.Name.Namespace != element.Name.Namespace
                        || definition.Name.LocalName != (childName == "Grid.RowDefinitions" ? "RowDefinition" : "ColumnDefinition")
                        || definition.HasElements
                        || definition.Nodes().OfType<XText>().Any(static text => !string.IsNullOrWhiteSpace(text.Value))
                        || HasNamespacedGridAttribute(
                            definition,
                            childName == "Grid.RowDefinitions" ? "Height" : "Width")
                        || !IsSafeGridLength((string?)definition.Attribute(
                            childName == "Grid.RowDefinitions" ? "Height" : "Width") ?? "*")))
                {
                    return false;
                }

                continue;
            }

            if (childName.Contains('.', StringComparison.Ordinal)
                || !LooksLikeControl(child)
                || !IsSupportedElement(child, childName)
                || IsContentRoot(childName)
                || child.Name.Namespace != element.Name.Namespace
                || child.Elements().Any(static property =>
                    property.Name.LocalName is "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan"))
            {
                return false;
            }
        }

        if ((element.Attribute("RowDefinitions") is not null && definitionProperties.Contains("Grid.RowDefinitions"))
            || (element.Attribute("ColumnDefinitions") is not null && definitionProperties.Contains("Grid.ColumnDefinitions")))
        {
            return false;
        }

        int rowCount = GetGridDefinitionCount(
            element,
            "RowDefinitions",
            "Grid.RowDefinitions",
            "RowDefinition");
        int columnCount = GetGridDefinitionCount(
            element,
            "ColumnDefinitions",
            "Grid.ColumnDefinitions",
            "ColumnDefinition");
        long gridCellCount = (long)rowCount * columnCount;
        if (gridCellCount > MaximumGridCells)
        {
            return false;
        }

        HashSet<(int Row, int Column)> occupiedCells = [];
        foreach (XElement child in element.Elements().Where(static child =>
            !child.Name.LocalName.Contains('.', StringComparison.Ordinal)))
        {
            if (!TryGetGridInteger(child, "Grid.Row", defaultValue: 0, minimum: 0, out int row)
                || !TryGetGridInteger(child, "Grid.Column", defaultValue: 0, minimum: 0, out int column)
                || !TryGetGridInteger(child, "Grid.RowSpan", defaultValue: 1, minimum: 1, out int rowSpan)
                || !TryGetGridInteger(child, "Grid.ColumnSpan", defaultValue: 1, minimum: 1, out int columnSpan)
                || !TryOccupyGridCells(occupiedCells, row, column, rowSpan, columnSpan, rowCount, columnCount))
            {
                return false;
            }
        }

        hasFreeCell = (long)occupiedCells.Count < gridCellCount;
        return true;
    }

    private static bool HasNamespacedGridAttribute(XElement element, params string[] attributeNames)
    {
        return element.Attributes().Any(attribute =>
            attribute.Name.NamespaceName.Length > 0
            && attributeNames.Contains(attribute.Name.LocalName, StringComparer.Ordinal));
    }

    private static bool HasLiteralLastChildFill(XElement element)
    {
        if (HasNamespacedGridAttribute(element, "LastChildFill"))
        {
            return false;
        }

        XAttribute? attribute = element.Attribute("LastChildFill");
        return attribute is null
            || string.Equals(attribute.Value, "True", StringComparison.OrdinalIgnoreCase)
            || string.Equals(attribute.Value, "False", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSafeDockPanelChildren(XElement element)
    {
        foreach (XElement child in element.Elements())
        {
            if (child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                || child.Name.Namespace != element.Name.Namespace
                || !LooksLikeControl(child)
                || !IsSupportedElement(child, child.Name.LocalName)
                || child.Elements().Any(static propertyElement =>
                    propertyElement.Name.LocalName == "DockPanel.Dock"))
            {
                return false;
            }

            XAttribute[] placements = child.Attributes()
                .Where(static attribute => attribute.Name.LocalName == "DockPanel.Dock")
                .ToArray();
            if (placements.Length > 1
                || placements.Any(attribute =>
                    attribute.Name.Namespace != s_avaloniaNamespace
                    && !(attribute.Name.Namespace == XNamespace.None
                        && (child.Name.Namespace == XNamespace.None
                            || child.GetDefaultNamespace() == s_avaloniaNamespace)))
                || placements.Any(attribute =>
                    AxamlPropertyValueValidator.Validate(
                        child.Name.LocalName,
                        "DockPanel.Dock",
                        attribute.Value) is not null))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDockPanelLastChildFill(AxamlPreviewNode parent) =>
        !parent.Properties.TryGetValue("LastChildFill", out string? value)
        || !string.Equals(value, "False", StringComparison.OrdinalIgnoreCase);

    private static int GetGridDefinitionCount(
        XElement grid,
        string attributeName,
        string propertyElementName,
        string definitionElementName)
    {
        if (grid.Attribute(attributeName) is { } attribute)
        {
            return CountGridDefinitionList(attribute.Value);
        }

        return Math.Max(
            1,
            grid.Elements()
                .Where(child => child.Name.LocalName == propertyElementName)
                .SelectMany(static property => property.Elements())
                .Count(definition => definition.Name.LocalName == definitionElementName));
    }

    private static int CountGridDefinitionList(string value)
    {
        int count = 0;
        int entryStart = 0;
        for (int index = 0; index <= value.Length; index++)
        {
            if (index != value.Length && value[index] != ',')
            {
                continue;
            }

            if (value.AsSpan(entryStart, index - entryStart).Trim().IsEmpty)
            {
                throw new InvalidOperationException("Grid definition lists cannot contain empty entries.");
            }

            count++;
            entryStart = index + 1;
        }

        return Math.Max(1, count);
    }

    private static bool TryGetGridInteger(
        XElement element,
        string propertyName,
        int defaultValue,
        int minimum,
        out int result)
    {
        XAttribute[] attributes = element.Attributes()
            .Where(attribute => !attribute.IsNamespaceDeclaration && attribute.Name.LocalName == propertyName)
            .Take(2)
            .ToArray();
        if (attributes.Length == 0)
        {
            result = defaultValue;
            return true;
        }

        XAttribute attribute = attributes[0];
        if (attributes.Length != 1
            || (attribute.Name.Namespace != XNamespace.None && attribute.Name.Namespace != s_avaloniaNamespace)
            || (attribute.Name.Namespace == XNamespace.None
                && element.Name.Namespace == s_avaloniaNamespace
                && element.GetDefaultNamespace() != s_avaloniaNamespace))
        {
            result = default;
            return false;
        }

        return int.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out result)
            && result >= minimum;
    }

    private static bool TryOccupyGridCells(
        HashSet<(int Row, int Column)> occupiedCells,
        int row,
        int column,
        int rowSpan,
        int columnSpan,
        int rowCount,
        int columnCount)
    {
        if ((long)row + rowSpan > rowCount || (long)column + columnSpan > columnCount)
        {
            return false;
        }

        for (int currentRow = row; currentRow < row + rowSpan; currentRow++)
        {
            for (int currentColumn = column; currentColumn < column + columnSpan; currentColumn++)
            {
                if (!occupiedCells.Add((currentRow, currentColumn)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsSafeGridDefinitionList(string? definitions)
    {
        if (definitions is null)
        {
            return true;
        }

        string[] values = definitions.Split(',');
        return values.Length > 0 && values.All(IsSafeGridLength);
    }

    private static bool IsSafeGridLength(string value)
    {
        string trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('{'))
        {
            return false;
        }

        if (string.Equals(trimmed, "Auto", StringComparison.OrdinalIgnoreCase)
            || trimmed == "*")
        {
            return true;
        }

        bool isStarLength = trimmed.EndsWith('*');
        string numericPart = isStarLength ? trimmed[..^1].Trim() : trimmed;
        return double.TryParse(numericPart, NumberStyles.Float, CultureInfo.InvariantCulture, out double length)
            && double.IsFinite(length)
            && length >= 0;
    }

    private static string GetElementName(string startTag)
    {
        int nameStart = startTag.IndexOf('<') + 1;
        int nameEnd = nameStart;
        while (nameEnd < startTag.Length
            && !char.IsWhiteSpace(startTag[nameEnd])
            && startTag[nameEnd] is not '/' and not '>')
        {
            nameEnd++;
        }

        return startTag[nameStart..nameEnd];
    }

    private static string GetLineIndentation(string source, int offset)
    {
        int lineStart = source.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        int indentationEnd = lineStart;
        while (indentationEnd < offset && source[indentationEnd] is ' ' or '\t')
        {
            indentationEnd++;
        }

        return indentationEnd == offset ? source[lineStart..offset] : string.Empty;
    }

    private static bool IsContentRoot(string typeName)
    {
        return typeName is "Window" or "UserControl";
    }

    private static string? GetDisplayText(
        string typeName,
        IReadOnlyDictionary<string, string> properties,
        XElement element)
    {
        string? textProperty = typeName switch
        {
            "TextBlock" or "TextBox" => "Text",
            "Button" or "CheckBox" or "RadioButton" or "RepeatButton" or "Label" or "ToggleButton" or "ToggleSwitch" => "Content",
            "ComboBoxItem" or "ListBoxItem" => "Content",
            "Expander" or "GroupBox" or "MenuItem" or "TabItem" or "TreeViewItem" => "Header",
            _ => null,
        };
        if (textProperty is not null && properties.TryGetValue(textProperty, out string? text))
        {
            return FormatMarkupValue(text);
        }

        if (typeName is "TextBlock" or "Label" or "ComboBoxItem" or "ListBoxItem")
        {
            string? nodeText = element.Nodes()
                .OfType<XText>()
                .Select(static value => value.Value.Trim())
                .FirstOrDefault(static value => value.Length > 0);
            return nodeText is null ? null : FormatMarkupValue(nodeText);
        }

        return null;
    }

    private static string FormatMarkupValue(string value)
    {
        if (value.StartsWith("{Binding", StringComparison.Ordinal)
            || value.StartsWith("{StaticResource", StringComparison.Ordinal)
            || value.StartsWith("{DynamicResource", StringComparison.Ordinal))
        {
            return $"[{value.Trim('{', '}')}]";
        }

        return value;
    }

    private static List<string> GetDefinitionValues(
        IReadOnlyDictionary<string, string> properties,
        string propertyName)
    {
        if (!properties.TryGetValue(propertyName, out string? definitions)
            || string.IsNullOrWhiteSpace(definitions))
        {
            return [];
        }

        return definitions.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static (int Row, int Column) GetNextGridCell(AxamlPreviewNode grid)
    {
        if (!grid.CanAddGridChild || grid.HasInlineText)
        {
            throw new InvalidOperationException(
                "Grid insertion requires simple, supported direct children without property elements or inline text.");
        }

        int rowCount = grid.RowDefinitions.Count == 0 ? 1 : grid.RowDefinitions.Count;
        int columnCount = grid.ColumnDefinitions.Count == 0 ? 1 : grid.ColumnDefinitions.Count;
        HashSet<(int Row, int Column)> occupiedCells = [];
        foreach (AxamlPreviewNode child in grid.Children)
        {
            int row = GetGridIndex(child, "Grid.Row");
            int column = GetGridIndex(child, "Grid.Column");
            int rowSpan = GetGridSpan(child, "Grid.RowSpan");
            int columnSpan = GetGridSpan(child, "Grid.ColumnSpan");
            if (!TryOccupyGridCells(
                occupiedCells,
                row,
                column,
                rowSpan,
                columnSpan,
                rowCount,
                columnCount))
            {
                throw new InvalidOperationException(
                    "Grid insertion requires non-overlapping children with valid row, column, and span placements.");
            }
        }

        for (int row = 0; row < rowCount; row++)
        {
            for (int column = 0; column < columnCount; column++)
            {
                if (!occupiedCells.Contains((row, column)))
                {
                    return (row, column);
                }
            }
        }

        throw new InvalidOperationException("The selected Grid has no unoccupied cells.");
    }

    private static int GetGridIndex(AxamlPreviewNode node, string propertyName)
    {
        if (!node.Properties.TryGetValue(propertyName, out string? text))
        {
            return 0;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index >= 0)
        {
            return index;
        }

        throw new InvalidOperationException($"'{propertyName}' must be a non-negative integer for Grid insertion.");
    }

    private static int GetGridSpan(AxamlPreviewNode node, string propertyName)
    {
        if (!node.Properties.TryGetValue(propertyName, out string? text))
        {
            return 1;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int span) && span > 0)
        {
            return span;
        }

        throw new InvalidOperationException($"'{propertyName}' must be a positive integer for Grid insertion.");
    }
}
