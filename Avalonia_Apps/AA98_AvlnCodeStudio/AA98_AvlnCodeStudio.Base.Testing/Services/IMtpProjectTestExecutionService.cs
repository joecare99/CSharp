using System.Threading;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.Base.Testing.Models;

namespace AA98_AvlnCodeStudio.Base.Testing.Services;

/// <summary>
/// Executes every test in an explicitly selected MTP server-mode application.
/// </summary>
public interface IMtpProjectTestExecutionService
{
    /// <summary>
    /// Discovers and runs every test action in the selected MTP application, requiring a final result
    /// for each discovered action before returning an aggregate.
    /// </summary>
    /// <param name="assemblyPath">The built MTP application assembly.</param>
    /// <param name="projectDirectory">The test project's directory.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The aggregate of the completed project run.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// Discovery returns no action nodes, or the completed run omits final results.
    /// </exception>
    Task<TestRunSummary> RunProjectAsync(
        string assemblyPath,
        string projectDirectory,
        CancellationToken cancellationToken = default);
}
