/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.MSTest.Retry;
using Xping.Sdk.Shared;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.MSTest;

/// <summary>
/// Global context for managing Xping SDK lifecycle in MSTest test assemblies.
/// Provides initialization, test recording, and cleanup functionality.
/// </summary>
public sealed class XpingContext : XpingContextOrchestrator
{
    private static readonly XpingContextSingleton<XpingContext> Context = new(configuration =>
        new XpingContext(CreateHostBuilder(configuration)
            .ConfigureServices(services => services.AddSingleton<IRetryDetector<TestContext>, MSTestRetryDetector>())
            .Build()));

    private static int _processExitHandlerRegistered;
    private readonly ILogger<XpingContext> _logger;

    /// <summary>
    /// Gets a value indicating whether <see cref="Initialize()"/> has been called and the context
    /// has not yet been shut down. Returns <see langword="true"/> even when building the DI host failed.
    /// </summary>
    public static bool IsInitialized => Context.IsInitialized;

    private XpingContext(IHost host) : base(host)
    {
        _logger = host.Services.GetRequiredService<ILogger<XpingContext>>();
    }

    /// <summary>
    /// Initializes the Xping context with the default configuration, which loads from appsettings.json
    /// and environment variables, or with the configuration an earlier session in this process was
    /// initialized with.
    /// </summary>
    public static void Initialize()
    {
        EnsureProcessExitSafetyNetRegistered();
        Context.Initialize(null);
        BuildHost();
    }

    /// <summary>
    /// Initializes the Xping context with custom configuration.
    /// </summary>
    /// <param name="configuration">The configuration to use.</param>
    public static void Initialize(XpingConfiguration configuration)
    {
        EnsureProcessExitSafetyNetRegistered();
        Context.Initialize(configuration.RequireNotNull());
        BuildHost();
    }

    // Builds the host here rather than in the first test's [TestInitialize]. MSTest's [Timeout] clock
    // includes [TestInitialize], and XpingTestBase times a test from the end of it, so the build cost
    // would otherwise be missing from a timed-out first test and eat into its budget. A failure is not
    // lost: the Lazy caches the exception, and XpingTestBase hits it again when it resolves its
    // services, where strict mode already fails the run.
    private static void BuildHost()
    {
        try
        {
            _ = Context.Instance;
        }
        catch
        {
            // Rethrown from the cached Lazy on first use; see above.
        }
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
    /// Starts the SDK, building the host unless <see cref="Initialize()"/> already has, and resolves the
    /// services <see cref="XpingTestBase"/> needs to record test executions. Initializes the context when
    /// no one has.
    /// </summary>
    /// <param name="report">Also told why the SDK could not start.</param>
    /// <returns>
    /// The services, or <see langword="null"/> when the SDK could not start: tests then run untracked until
    /// the session ends.
    /// </returns>
    /// <exception cref="XpingConfigurationException">Strict mode, and the SDK could not start.</exception>
    internal static XpingBaseServices? StartBaseServices(Action<string>? report = null)
    {
        // Called before every test. A failure is kept until the session ends rather than retried, and
        // reported, for each of them.
        return Context.Start(context => context.ResolveBaseServices(), report, retryNextRun: false);
    }

    /// <summary>
    /// Writes the Xping session to the local store with every test execution recorded so far.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FinalizeAsync() => Context.FinalizeAsync();

    /// <summary>
    /// Writes the Xping session and shuts down the context. Call it from <c>[AssemblyCleanup]</c>. Always
    /// releases the underlying host, and never throws.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FinalizeAndShutdownAsync() => Context.EndSessionAsync();

    /// <summary>
    /// Registers a process-exit safety net, once per process, that writes a session nothing finalized.
    /// MSTest runs <c>[AssemblyCleanup]</c> only when the test assembly declares one, and a hook that
    /// throws never reaches the finalize call; either way the run's executions would be lost. No-op when a
    /// session already finalized normally, since <see cref="FinalizeAndShutdownAsync"/> uninstalls the
    /// context before the process exits.
    /// </summary>
    /// <remarks>
    /// The session is written as <c>partial</c>: nothing reported the end of the run. On vstest,
    /// <c>dotnet test</c> terminates the test host 100 ms after the run completes (issue #126), which a
    /// local file write fits in.
    /// </remarks>
    private static void EnsureProcessExitSafetyNetRegistered()
    {
        if (Interlocked.CompareExchange(ref _processExitHandlerRegistered, 1, 0) != 0)
            return;

        AppDomain.CurrentDomain.ProcessExit += (_, _) => FinalizeOnProcessExit();
    }

    // Internal so the adapter's tests can drive the safety net.
    internal static void FinalizeOnProcessExit()
    {
        XpingContext? context = Context.Built;
        if (context is null)
            return;

        context._logger.LogWarning(
            "[Xping] Process exiting with session {SessionId} still active: no [AssemblyCleanup] " +
            "finalized Xping. MSTest only runs assembly hooks declared in the test assembly itself, so " +
            "declare one that calls XpingContext.FinalizeAndShutdownAsync(), and check that yours does " +
            "not throw before that call. Writing the session as partial.",
            context.SessionId);

        // An exception out of a ProcessExit handler crashes the host with a stack dump.
        try
        {
            context.FinalizeSessionAsync(TestSessionState.Partial).GetAwaiter().GetResult();
            Context.ShutdownAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Xping] Error finalizing Xping session during process-exit safety net: {ex}");
        }
    }

    /// <summary>
    /// Disposes the singleton context instance, releasing its host,
    /// then resets the context and forgets the configuration an earlier
    /// <see cref="Initialize(XpingConfiguration)"/> supplied, so <see cref="Initialize()"/> starts from scratch.
    /// Finalization is idempotent, so this is safe to call even when
    /// <see cref="FinalizeAsync"/> was already invoked.
    /// </summary>
    public static ValueTask ShutdownAsync() => Context.ShutdownAsync();

    internal XpingBaseServices ResolveBaseServices()
    {
        return new XpingBaseServices(Services.GetRequiredService<IRetryDetector<TestContext>>());
    }
}
