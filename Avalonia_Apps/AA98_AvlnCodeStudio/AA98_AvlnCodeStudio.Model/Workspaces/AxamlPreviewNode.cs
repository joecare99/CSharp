using System.Collections.Generic;

namespace AA98_AvlnCodeStudio.Model.Workspaces;

/// <summary>
/// A safe, UI-neutral representation of an AXAML control used for design preview.
/// </summary>
public sealed class AxamlPreviewNode
{
    public string TypeName { get; init; } = string.Empty;

    public string? StableName { get; init; }

    public string? ParentTypeName { get; init; }

    public int ParentSourceStartOffset { get; init; } = -1;

    public bool ParentHasSafeGridLayout { get; init; }

    public string? Text { get; init; }

    public bool IsSupported { get; init; }

    public bool IsRecoveryRoot { get; init; }

    public string? Diagnostic { get; init; }

    public int SourceStartOffset { get; init; } = -1;

    public string? SourceStartTag { get; init; }

    internal string? BindingSourceSnapshot { get; init; }

    public IReadOnlyDictionary<string, string> NamespaceBindings { get; init; } =
        new Dictionary<string, string>();

    public bool HasUnsafeBindingScope { get; init; }

    public IReadOnlyList<string> AmbiguousBindingProperties { get; init; } = [];

    public IReadOnlyList<string> AmbiguousRepeatButtonProperties { get; init; } = [];

    public bool HasTextPropertyElement { get; init; }

    public bool HasUnsafeTextWrappingSource { get; init; }

    public bool HasUnsafeTextTrimmingSource { get; init; }

    public bool HasUnsafeTextDecorationsSource { get; init; }

    public bool HasUnsafeTextAlignmentSource { get; init; }

    public bool HasUnsafeMaxLinesSource { get; init; }

    public bool HasUnsafeLineSpacingSource { get; init; }

    public bool HasUnsafeLetterSpacingSource { get; init; }

    public bool HasUnsafeFontStretchSource { get; init; }

    public bool HasUnsafeOrientationSource { get; init; }

    public bool HasUnsafePathDataSource { get; init; }

    public bool HasUnsafeStrokeDashArraySource { get; init; }

    public bool HasUnsafeStrokeDashOffsetSource { get; init; }

    public bool HasUnsafeBoxShadowSource { get; init; }

    public bool HasUnsafePasswordCharSource { get; init; }

    public bool HasUnsafeGridBackgroundSource { get; init; }

    public bool HasUnsafeIsHitTestVisibleSource { get; init; }

    public bool HasUnsafeAutomationHelpTextSource { get; init; }

    public bool HasUnsafeAutomationNameSource { get; init; }

    public bool HasUnsafeAutomationLiveSettingSource { get; init; }

    public bool HasUnsafeAutomationHeadingLevelSource { get; init; }

    public bool HasUnsafeAutomationAccessibilityViewSource { get; init; }

    public bool HasUnsafeAutomationControlTypeOverrideSource { get; init; }

    public bool HasUnsafeAutomationIdSource { get; init; }

    public bool HasUnsafeAutomationLabeledBySource { get; init; }

    /// <summary>The legacy WrapPanel-specific view of the orientation source flag.</summary>
    public bool HasUnsafeWrapPanelOrientationSource
    {
        get => TypeName == "WrapPanel" && HasUnsafeOrientationSource;
        init => HasUnsafeOrientationSource = value;
    }

    public bool HasInlineText { get; init; }

    public bool HasChildElements { get; init; }

    public bool CanAppendChildren { get; init; }

    public bool CanAddGridChild { get; init; }

    public bool HasSafeGridLayout { get; init; }

    public bool CanRemoveSingleChild { get; init; }

    public IReadOnlyList<string> PropertyElementNames { get; init; } = [];

    public IReadOnlyDictionary<string, string> Properties { get; init; } =
        new Dictionary<string, string>();

    /// <summary>Inert preview values; source editing always uses Properties.</summary>
    public IReadOnlyDictionary<string, string>? PreviewProperties { get; init; }

    public IReadOnlyDictionary<string, string> RenderProperties => PreviewProperties ?? Properties;

    /// <summary>A safe literal stacking value; null means the default stacking order.</summary>
    public int? PreviewZIndex { get; init; }

    /// <summary>A literal Canvas translation, never an evaluated AXAML transform.</summary>
    public AxamlPreviewTranslation? PreviewTranslation { get; init; }

    /// <summary>A bounded, literal gradient for a Border background, never executable XAML.</summary>
    public AxamlPreviewLinearGradient? BorderBackgroundGradient { get; init; }

    /// <summary>A validated literal Border shadow; never evaluated as AXAML.</summary>
    public AxamlPreviewBoxShadow? BorderBoxShadow { get; init; }

    /// <summary>A bounded application-style gradient for a Button background.</summary>
    public AxamlPreviewLinearGradient? ButtonBackgroundGradient { get; init; }

    public IReadOnlyList<AxamlPreviewNode> Children { get; init; } = [];

    public IReadOnlyList<string> RowDefinitions { get; init; } = [];

    public IReadOnlyList<string> ColumnDefinitions { get; init; } = [];
}

public sealed record AxamlPreviewTranslation(double X, double Y);

public sealed record AxamlPreviewGradientStop(double Offset, string Color);

public sealed record AxamlPreviewLinearGradient(
    double StartX, double StartY, double EndX, double EndY,
    IReadOnlyList<AxamlPreviewGradientStop> Stops);

public sealed record AxamlPreviewBoxShadow(string Literal);
