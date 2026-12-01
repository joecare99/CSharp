namespace AA98_AvlnCodeStudio.Base.Testing.Models;

/// <summary>
/// Identifies the provider namespace for a discovered test case identity.
/// </summary>
public enum TestCaseProvider
{
    /// <summary>
    /// A case reported by a VSTest adapter.
    /// </summary>
    VSTest,

    /// <summary>
    /// A case reported by Microsoft.Testing.Platform server mode.
    /// </summary>
    MicrosoftTestingPlatformServerMode,
}
