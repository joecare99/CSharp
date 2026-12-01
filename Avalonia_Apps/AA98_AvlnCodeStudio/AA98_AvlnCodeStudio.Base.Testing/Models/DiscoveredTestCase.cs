namespace AA98_AvlnCodeStudio.Base.Testing.Models;

/// <summary>
/// A test case reported by a test runner. Its identity belongs to the provider namespace.
/// </summary>
public sealed record DiscoveredTestCase(
    string Id,
    string ExecutorUri,
    string Source,
    string FullyQualifiedName,
    string DisplayName,
    string? CodeFilePath,
    int? LineNumber)
{
    /// <summary>
    /// Gets the provider that owns this case identity.
    /// </summary>
    public TestCaseProvider Provider { get; init; }
}
