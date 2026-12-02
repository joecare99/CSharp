using AA98_AvlnCodeStudio.Base.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;

namespace AA98_AvlnCodeStudio.Base.Testing.DependencyInjection;

/// <summary>
/// Provides registration helpers for testing services.
/// </summary>
public static class TestingServiceCollectionExtensions
{
    /// <summary>
    /// Adds the default provider-neutral testing services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection instance.</returns>
    public static IServiceCollection AddCodeStudioTesting(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddCodeStudioTesting<NullTestExecutionService>();
    }

    /// <summary>
    /// Adds a specific testing service implementation.
    /// </summary>
    /// <typeparam name="TTestExecutionService">The testing service implementation type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection instance.</returns>
    public static IServiceCollection AddCodeStudioTesting<TTestExecutionService>(this IServiceCollection services)
        where TTestExecutionService : class, ITestExecutionService
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ITestExecutionService, TTestExecutionService>();
        services.AddSingleton<DotNetTestDiscoveryService>();
        services.AddSingleton<ITestDiscoveryService>(provider => provider.GetRequiredService<DotNetTestDiscoveryService>());
        services.AddSingleton<ITestCaseExecutionService>(provider => provider.GetRequiredService<DotNetTestDiscoveryService>());
        return services;
    }

    /// <summary>
    /// Explicitly opts discovery and MTP project or selected-case execution into Microsoft.Testing.Platform server mode.
    /// This does not change the default whole-project test execution service.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection instance.</returns>
    public static IServiceCollection AddCodeStudioMtpServerModeTesting(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.RemoveAll<ITestDiscoveryService>();
        services.RemoveAll<ITestCaseExecutionService>();
        services.RemoveAll<ITestCaseDebugExecutionService>();
        services.AddSingleton<MtpServerModeTestService>();
        services.AddSingleton<ITestDiscoveryService>(provider => provider.GetRequiredService<MtpServerModeTestService>());
        services.AddSingleton<ITestCaseExecutionService>(provider => provider.GetRequiredService<MtpServerModeTestService>());
        services.AddSingleton<IMtpProjectTestExecutionService>(provider => provider.GetRequiredService<MtpServerModeTestService>());
        return services;
    }
}
