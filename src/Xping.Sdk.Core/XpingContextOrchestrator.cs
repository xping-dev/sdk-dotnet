/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Extensions;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Collector.Internals;
using Xping.Sdk.Core.Services.Diagnostics;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Core.Services.Variables;
using Xping.Sdk.Shared;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.Sdk.Core;

/// <summary>
/// Abstract base class that orchestrates the lifecycle of a test session: it records each test
/// execution of a test host and writes them as one Xping session to the local store when the run ends
/// (Spec 061 §4).
/// </summary>
/// <remarks>
/// Derived classes implement framework-specific behavior by overriding the virtual lifecycle hooks.
/// Nothing leaves the machine: the session goes to the local store, where the xping CLI reads it.
/// </remarks>
public abstract class XpingContextOrchestrator : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly ILogger<XpingContextOrchestrator> _logger;

    // Logs the session lifecycle under the adapter's own category, so a Logging filter written for
    // the adapter keeps applying to the lines it printed before Core took them over.
    private readonly ILogger _lifecycleLogger;

    // The host manages their lifetime: disposing the host disposes every registered service.
#pragma warning disable CA2213
    private readonly ITestExecutionCollector _collector;
#pragma warning restore CA2213

    private readonly ISessionStoreOpener? _storeOpener;
    private readonly bool _isHealthy;

    // Captured once, as the host starts: the variables describe the job, which a test cannot change.
    private readonly RunContext? _run;
    private readonly SessionEnvironment? _environment;

    private readonly object _storeLock = new();
    private ISessionStore? _store;

    // Set as soon as the options resolve, so every later failure is judged by the same answer.
    private bool _strictMode;

    private int _disposed;
    private int _finalized;

    // Fingerprint → the first test method that used it, to warn when two methods share one.
    private readonly ConcurrentDictionary<string, string> _seenFingerprints = new(StringComparer.Ordinal);

    /// <summary>Gets the identifier of the session this host writes.</summary>
    public Guid SessionId { get; }

    /// <summary>Gets the UTC timestamp when the session was initialized.</summary>
    public DateTime StartedAt { get; }

    /// <summary>
    /// Gets a value indicating whether the SDK initialized successfully with valid configuration and
    /// is enabled. When false, all operations are no-ops and tests run without tracking.
    /// </summary>
    protected bool IsCollecting => _isHealthy;

    /// <summary>
    /// Gets the service provider from the underlying host.
    /// Derived classes use this to resolve framework-specific services at composition time.
    /// </summary>
    protected IServiceProvider Services => _host.Services;

    /// <summary>
    /// Initializes a new instance of <see cref="XpingContextOrchestrator"/> from a configured <see cref="IHost"/>.
    /// </summary>
    /// <param name="host">The configured host whose services satisfy all orchestrator dependencies.</param>
    protected XpingContextOrchestrator(IHost host)
    {
        _host = host.RequireNotNull();

        SessionId = Guid.NewGuid();
        StartedAt = DateTime.UtcNow;

        IServiceProvider services = _host.Services;

        // Resolved first, so it is available for error reporting during the rest of initialization.
        _logger = services.GetRequiredService<ILogger<XpingContextOrchestrator>>();
        _lifecycleLogger = services.GetRequiredService<ILoggerFactory>().CreateLogger(GetType());

        try
        {
            // Read first, so a failure further down still knows whether strict mode was asked for.
            // Reading the value runs the registered validation: an OptionsValidationException here
            // means the caller supplied invalid configuration.
            XpingConfiguration configuration = services.GetRequiredService<IOptions<XpingConfiguration>>().Value;

            // The options carry strict mode set in code and XPING_STRICTMODE. They carry Xping:StrictMode
            // only when they were bound from IConfiguration, so the raw sources are consulted as well.
            _strictMode = configuration.StrictMode || IsStrictModeEnabled(services);

            _collector = services.GetRequiredService<ITestExecutionCollector>();

            if (!configuration.Enabled)
            {
                _isHealthy = false;
                _logger.LogWarning("SDK is disabled via configuration (Enabled=false). Tests run without Xping tracking.");
                return;
            }

            _storeOpener = services.GetRequiredService<ISessionStoreOpener>();

            IEnvironmentVariableProvider variables = services.GetRequiredService<IEnvironmentVariableProvider>();
            Func<string, string?> lookup = variables.GetVariable;
            CiProvider? provider = EnvironmentCapture.DetectProvider(lookup);
            _run = RunCapture.Capture(provider, lookup);
            _environment = EnvironmentCapture.Capture(provider, lookup, HostFacts.Current);

            _isHealthy = true;
            _logger.LogInformation("Initialized. SessionId: {SessionId}", SessionId);
        }
        catch (OptionsValidationException ex)
        {
            string message = $"Xping configuration invalid: {Sentences.Join(ex.Failures)}";

            // Validation fails on the very first read, before _strictMode could be set.
            if (IsStrictModeEnabled(services))
                throw new XpingConfigurationException(message, ex);

            _logger.LogError(
                "Configuration validation failed: {Errors} SDK disabled - tests run without Xping tracking.",
                Sentences.Join(ex.Failures));

            _isHealthy = false;
            _collector = new NoOpTestExecutionCollector();
        }
        catch (Exception ex)
        {
            // _strictMode already has the answer when the options resolved; the raw sources cover a
            // failure while resolving them.
            if (_strictMode || IsStrictModeEnabled(services))
                throw new XpingConfigurationException($"Failed to initialize Xping SDK: {Sentences.End(ex.Message)}", ex);

            _logger.LogError(
                "Failed to initialize Xping SDK: {Message} SDK disabled - tests run without Xping tracking.",
                Sentences.End(ex.Message));

            _isHealthy = false;
            _collector = new NoOpTestExecutionCollector();
        }
    }

    /// <summary>
    /// Returns whether strict mode is enabled: <c>XPING_STRICTMODE</c> when it is set, otherwise the
    /// <c>Xping:StrictMode</c> configuration key (e.g. from appsettings.json or the
    /// <c>Xping__StrictMode</c> environment variable).
    /// Read directly rather than from <c>IOptions&lt;XpingConfiguration&gt;</c>, which is unavailable when
    /// validation fails and does not bind <c>Xping:StrictMode</c> for a configuration supplied as an
    /// instance.
    /// </summary>
    private static bool IsStrictModeEnabled(IServiceProvider services)
    {
        // XPING_STRICTMODE decides when set, either way: XPING_* wins on every path.
        if (bool.TryParse(System.Environment.GetEnvironmentVariable("XPING_STRICTMODE"), out bool strictFromEnv))
            return strictFromEnv;

        // Reading IConfiguration does not trigger options validation, so this is safe even after an
        // OptionsValidationException.
        IConfiguration? configuration = services.GetService<IConfiguration>();
        return bool.TryParse(configuration?["Xping:StrictMode"], out bool strictFromConfig) && strictFromConfig;
    }

    /// <summary>
    /// Names the test binary this host runs, before its first test body runs. The first call opens the
    /// store from the binary's folder (Spec 061 §7); later calls change nothing.
    /// </summary>
    /// <param name="binary">The test binary.</param>
    /// <remarks>
    /// The store's location is resolved here, before any test runs, not when the session is written: it
    /// reads process state (the profile folder, the current directory), and a test suite that changes it
    /// would otherwise move where its own run is recorded.
    /// </remarks>
    internal void UseTestBinary(TestBinary binary)
    {
        binary.RequireNotNull();

        if (!IsCollecting || Volatile.Read(ref _store) != null)
            return;

        lock (_storeLock)
        {
            if (_store != null)
                return;

            ISessionStore store = _storeOpener!.Open(binary.Folder);
            _logger.LogDebug("Local store for {Assembly}: {StorePath}", binary.Assembly, store.StorePath ?? "(none)");
            Volatile.Write(ref _store, store);
        }
    }

    /// <summary>
    /// Records a completed test execution.
    /// </summary>
    /// <param name="execution">The test execution to record.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="execution"/> is <c>null</c>.</exception>
    protected internal void RecordTestExecution(TestExecution execution)
    {
        if (execution == null)
            throw new ArgumentNullException(nameof(execution));

        // Two test methods with one fingerprint share one history. Cases and retries of one method share
        // the fingerprint and the declaring name, so only a different method is warned about.
        if (execution.Identity.Fingerprint is { } fingerprint)
        {
            string method = execution.Identity.FullyQualifiedName;
            string first = _seenFingerprints.GetOrAdd(fingerprint, method);

            if (!string.Equals(first, method, StringComparison.Ordinal) &&
                _seenFingerprints.TryAdd(fingerprint + "\n" + method, method))
            {
                _logger.LogWarning(
                    "Duplicate test fingerprint '{Fingerprint}': first seen on '{FirstTest}', now on '{CurrentTest}'. " +
                    "Their results share one history. Give one of them a different [XpingFingerprint] value.",
                    fingerprint, first, method);
            }
        }

        _collector.RecordTest(execution);
        OnTestExecutionRecorded(execution);
    }

    /// <summary>
    /// Ends the session: writes every recorded execution as one session to the local store. Runs once;
    /// later calls return <see langword="null"/>.
    /// </summary>
    /// <param name="state">
    /// <see cref="TestSessionState.Complete"/> when the framework reported the end of the run;
    /// <see cref="TestSessionState.Partial"/> from a cancel or process-exit hook before that.
    /// </param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The session that was built, or <see langword="null"/> when there was nothing to write.</returns>
    /// <remarks>Never throws for a storage problem: a run never fails because its history could not be kept.</remarks>
    protected internal async Task<TestSession?> FinalizeSessionAsync(
        TestSessionState state = TestSessionState.Complete, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _finalized, 1) != 0 || !IsCollecting)
            return null;

        _lifecycleLogger.LogDebug("Finalizing session");
        await OnSessionFinalizingAsync(cancellationToken).ConfigureAwait(false);

        TestSession? session = WriteSession(state, DateTime.UtcNow);

        await OnSessionFinalizedAsync(session, cancellationToken).ConfigureAwait(false);
        return session;
    }

    private TestSession? WriteSession(TestSessionState state, DateTime endedAt)
    {
        try
        {
            IReadOnlyList<TestExecution> executions = _collector.Drain();
            if (executions.Count == 0)
            {
                _lifecycleLogger.LogInformation("Session finalized. No tests were recorded.");
                return null;
            }

            TestSessionBuilder builder = new TestSessionBuilder()
                .WithProducer(new SessionProducer(SessionProducer.SdkDotnet, XpingVersion.Current))
                .WithSessionId(SessionId)
                .WithStartedAt(StartedAt)
                .WithEndedAt(endedAt)
                .WithState(state)
                .WithRun(_run)
                .WithEnvironment(_environment)
                .AddExecutions(executions);

            TestSession session = builder.Build();

            foreach (IdentityNote note in builder.IdentityNotes)
            {
                _logger.LogDebug(
                    "Identity: {Reason} for {MethodKey} (run name {RunName}, e.g. {DisplayName})",
                    note.Reason, note.MethodKey, note.RunName, note.ExampleDisplayName);
            }

            ISessionStore store = StoreForWrite();
            bool written = store.Write(session);
            LogSummary(session, written ? store.StorePath : null);
            return session;
        }
        catch (Exception ex)
        {
            // Local history is a side channel of the run: it must never be the reason a run fails.
            _logger.LogWarning("Session not stored: {Message}", Sentences.End(ex.Message));
            _logger.LogDebug(ex, "Session not stored");
            return null;
        }
    }

    // An adapter names its binary before the first test; this covers one that could not.
    private ISessionStore StoreForWrite()
    {
        ISessionStore? store = Volatile.Read(ref _store);
        if (store != null)
            return store;

        lock (_storeLock)
            return _store ??= _storeOpener!.Open(startDirectory: null);
    }

    private void LogSummary(TestSession session, string? storePath)
    {
        string summary = SessionSummary(session.Executions, session.EndedAt - session.StartedAt);

        if (storePath != null)
        {
            _lifecycleLogger.LogInformation("Recorded {Summary}. Session written to {StorePath}.", summary, storePath);
        }
        else
        {
            _lifecycleLogger.LogWarning(
                "Recorded {Summary}. Session not written: no usable local store. Set LogLevel to Debug to see why.",
                summary);
        }
    }

    /// <summary>
    /// The one-line account of a run: <c>12 executions (10 passed, 1 failed, 1 skipped; 1 retry) in 3.2s</c>.
    /// </summary>
    internal static string SessionSummary(IReadOnlyList<TestExecution> executions, TimeSpan? wallClock)
    {
        IEnumerable<string> outcomes = executions
            .GroupBy(e => e.Outcome)
            .OrderBy(g => g.Key)
            .Select(g => string.Format(CultureInfo.InvariantCulture, "{0} {1}", g.Count(), OutcomeLabel(g.Key)));

        int retries = executions.Count(e => e.Attempt.Number > 1);
        string retryText = retries == 0
            ? string.Empty
            : string.Format(CultureInfo.InvariantCulture, "; {0} {1}", retries, retries == 1 ? "retry" : "retries");
        string label = executions.Count == 1 ? "execution" : "executions";
        string duration = wallClock is { } wall ? " in " + DurationFormatter.Format((long)wall.TotalMilliseconds) : string.Empty;

        return string.Format(
            CultureInfo.InvariantCulture, "{0} {1} ({2}{3}){4}",
            executions.Count, label, string.Join(", ", outcomes), retryText, duration);
    }

    private static string OutcomeLabel(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Passed => "passed",
        TestOutcome.Failed => "failed",
        TestOutcome.Skipped => "skipped",
        TestOutcome.Inconclusive => "inconclusive",
        TestOutcome.NotExecuted => "not executed",
        TestOutcome.Timeout => "timed out",
        _ => outcome.ToString(),
    };

    /// <summary>
    /// Ends a session: finalizes <paramref name="context"/> and always disposes it afterward. Backs
    /// <see cref="XpingContextSingleton{TContext}.EndSessionAsync"/>, which claims the installed context
    /// first and passes it here, so the context that is finalized is the one that is shut down.
    /// </summary>
    /// <param name="context">The claimed context, or <see langword="null"/> when there is none to end.</param>
    /// <returns>A task that completes when the context is shut down. Never faults.</returns>
    internal static Task EndSessionAsync(XpingContextOrchestrator? context)
    {
        if (context is null)
            return Task.CompletedTask;

        // Captured up front: the logger lives in the host that disposing the context tears down.
        return EndSessionAsync(
            () => context.FinalizeSessionAsync(TestSessionState.Complete, CancellationToken.None),
            () => context.DisposeAsync().AsTask(),
            context._logger,
            Console.Error);
    }

    /// <summary>
    /// The error handling of <see cref="EndSessionAsync(XpingContextOrchestrator?)"/>, apart from a live
    /// context, so that every path through it can be driven.
    /// </summary>
    /// <param name="finalize">Finalizes the session.</param>
    /// <param name="shutdown">Releases the host. Runs whatever <paramref name="finalize"/> did.</param>
    /// <param name="logger">Reports a finalize error, while the host is still alive.</param>
    /// <param name="shutdownErrors">Reports a shutdown error, once the logger has gone with the host.</param>
    /// <returns>A task that completes when both have run. Never faults.</returns>
    internal static async Task EndSessionAsync(
        Func<Task> finalize,
        Func<Task> shutdown,
        ILogger? logger,
        TextWriter shutdownErrors)
    {
        try
        {
            await finalize().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Error finalizing Xping session");
        }
        finally
        {
            try
            {
                await shutdown().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await shutdownErrors.WriteLineAsync($"[Xping] Error shutting down Xping: {ex}").ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Returns diagnostic statistics from the collector, such as the number of buffered executions.
    /// </summary>
    /// <returns>A <see cref="CollectorStats"/> snapshot of current collector metrics.</returns>
    public Task<CollectorStats> GetCollectorStatsAsync() => _collector.GetStatsAsync();

    /// <summary>
    /// Called before the session is written. Override to perform pre-finalization work.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    protected virtual Task OnSessionFinalizingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Called after the session has been written and its summary logged.
    /// </summary>
    /// <param name="session">The session that was built, or <see langword="null"/> when there was nothing to write.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    protected virtual Task OnSessionFinalizedAsync(TestSession? session, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>
    /// Called immediately after a test execution is recorded. Override to react to individual test results.
    /// </summary>
    /// <param name="execution">The test execution that was just recorded.</param>
    protected virtual void OnTestExecutionRecorded(TestExecution execution)
    {
    }

    /// <summary>
    /// Creates a pre-configured <see cref="IHostBuilder"/> with Xping services registered.
    /// Derived classes call this to get a base builder and optionally add framework-specific services
    /// before calling <see cref="IHostBuilder.Build"/>.
    /// </summary>
    /// <param name="configuration">
    /// Optional configuration to apply. When <c>null</c>, configuration is loaded from
    /// appsettings.json and environment variables.
    /// </param>
    /// <returns>A configured <see cref="IHostBuilder"/> ready to build.</returns>
    protected static IHostBuilder CreateHostBuilder(XpingConfiguration? configuration = null)
    {
        return Host.CreateDefaultBuilder()
            .ConfigureServices((_, services) =>
            {
                if (configuration != null)
                    services.AddXping(configuration);
                else
                    services.AddXping();
            });
    }

    /// <summary>
    /// Writes the session if nothing has yet, as <see cref="TestSessionState.Partial"/>: the framework never
    /// reported the end of the run. Then releases the host.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            if (Volatile.Read(ref _finalized) == 0)
                await FinalizeSessionAsync(TestSessionState.Partial).ConfigureAwait(false);
        }
        finally
        {
            if (_host is IAsyncDisposable asyncHost)
                await asyncHost.DisposeAsync().ConfigureAwait(false);
            else
                _host.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
