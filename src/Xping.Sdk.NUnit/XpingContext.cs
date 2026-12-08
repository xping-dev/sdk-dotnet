/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework.Interfaces;
using Xping.Sdk.Core;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.NUnit.Retry;
using Xping.Sdk.Shared;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.NUnit;

/// <summary>
/// Global context for managing Xping SDK lifecycle in NUnit test assemblies.
/// Provides initialization, test recording, and cleanup functionality.
/// </summary>
public sealed class XpingContext : XpingContextOrchestrator
{
    private static readonly XpingContextSingleton<XpingContext> Context = new(configuration =>
        new XpingContext(CreateHostBuilder(configuration)
            .ConfigureServices(services => services.AddSingleton<IRetryDetector<ITest>, NUnitRetryDetector>())
            .Build()));

    /// <summary>
    /// Gets a value indicating whether <see cref="Initialize()"/> has been called and the context
    /// has not yet been shut down. Returns <see langword="true"/> as soon as <see cref="Initialize()"/>
    /// sets the internal lazy wrapper, even before the DI host is fully built on first use.
    /// </summary>
    public static bool IsInitialized => Context.IsInitialized;

    private XpingContext(IHost host) : base(host)
    {
    }

    /// <summary>
    /// Initializes the Xping context with the default configuration, which loads from appsettings.json
    /// and environment variables, or with the configuration an earlier session in this process was
    /// initialized with.
    /// </summary>
    public static void Initialize()
    {
        Context.Initialize(null);
    }

    /// <summary>
    /// Initializes the Xping context with custom configuration.
    /// </summary>
    /// <param name="configuration">The configuration to use.</param>
    public static void Initialize(XpingConfiguration configuration)
    {
        Context.Initialize(configuration.RequireNotNull());
    }

    /// <summary>
    /// Records a test execution to the collector.
    /// </summary>
    /// <param name="execution">The test execution to record.</param>
    public static void RecordTest(TestExecution execution) => Context.RecordTest(execution);

    /// <summary>
    /// Names the test binary before its first test runs: the store is opened from its folder.
    /// </summary>
    /// <param name="binary">The test binary.</param>
    internal static void SetTestBinary(TestBinary binary) => Context.UseTestBinary(binary);

    /// <summary>
    /// Starts the SDK, building the host on first use, and resolves the services
    /// <see cref="XpingTrackAttribute"/> needs to record test executions. Initializes the context when no
    /// one has.
    /// </summary>
    /// <returns>
    /// The services, or <see langword="null"/> when the SDK could not start: tests then run untracked until
    /// the session ends.
    /// </returns>
    /// <exception cref="XpingConfigurationException">Strict mode, and the SDK could not start.</exception>
    internal static XpingAttributeServices? StartAttributeServices()
    {
        // Called before every test. A failure is kept until the session ends rather than retried, and
        // reported, for each of them. No runner channel beyond stderr: the NUnit adapter shows stderr.
        return Context.Start(context => context.ResolveAttributeServices(), report: null, retryNextRun: false);
    }

    /// <summary>
    /// Writes the Xping session to the local store with every test execution recorded so far.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FinalizeAsync() => Context.FinalizeAsync();

    /// <summary>
    /// Writes the Xping session and shuts down the context. Call it from the
    /// <c>[OneTimeTearDown]</c> of a <c>[SetUpFixture]</c> in your test assembly's root namespace. Always
    /// releases the underlying host afterward, and never throws.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FinalizeAndShutdownAsync() => Context.EndSessionAsync();

    /// <summary>
    /// Disposes the singleton context instance, releasing its host,
    /// then resets the context and forgets the configuration an earlier
    /// <see cref="Initialize(XpingConfiguration)"/> supplied, so <see cref="Initialize()"/> starts from scratch.
    /// Finalization is idempotent, so this is safe to call even when
    /// <see cref="FinalizeAsync"/> was already invoked.
    /// </summary>
    public static ValueTask ShutdownAsync() => Context.ShutdownAsync();

    internal XpingAttributeServices ResolveAttributeServices()
    {
        return new XpingAttributeServices(Services.GetRequiredService<IRetryDetector<ITest>>());
    }
}
