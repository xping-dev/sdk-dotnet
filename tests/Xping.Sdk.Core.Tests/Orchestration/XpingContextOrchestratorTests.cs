/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Core.Tests.Helpers;
using Xping.Sdk.Shared;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;

namespace Xping.Sdk.Core.Tests.Orchestration;

public sealed class XpingContextOrchestratorTests
{
    private sealed class TestOrchestrator(IHost host) : XpingContextOrchestrator(host)
    {
        private int _sessionFinalizingCount;
        private int _sessionFinalizedCount;

        public int SessionFinalizingCount => _sessionFinalizingCount;
        public int SessionFinalizedCount => _sessionFinalizedCount;
        public TestSession? LastFinalizedSession { get; private set; }
        public List<TestExecution> OnRecordedExecutions { get; } = [];
        public bool CollectingStatus => IsCollecting;

        public Task<TestSession?> FinalizeAsync(TestSessionState state = TestSessionState.Complete)
            => FinalizeSessionAsync(state);

        public void RecordExecution(TestExecution e) => RecordTestExecution(e);

        protected override Task OnSessionFinalizingAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _sessionFinalizingCount);
            return base.OnSessionFinalizingAsync(cancellationToken);
        }

        protected override Task OnSessionFinalizedAsync(TestSession? session, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _sessionFinalizedCount);
            LastFinalizedSession = session;
            return base.OnSessionFinalizedAsync(session, cancellationToken);
        }

        protected override void OnTestExecutionRecorded(TestExecution execution)
            => OnRecordedExecutions.Add(execution);
    }

    private static (TestOrchestrator Orchestrator, RecordingStoreOpener Store) CreateOrchestrator(
        Action<XpingConfiguration>? configure = null, FakeEnvironmentVariableProvider? variables = null)
    {
        var store = new RecordingStoreOpener();
        return (new TestOrchestrator(ServiceHelper.BuildOrchestratorHost(store, configure, variables)), store);
    }

    private static TestExecution BuildExecution(
        string name = "Tests.Calc.Adds", TestOutcome outcome = TestOutcome.Passed, int attempt = 1) =>
        new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithFullyQualifiedName(name)
                .WithAssembly("Tests")
                .Build())
            .WithOutcome(outcome)
            .WithAttempt(attempt, attempt == 1 ? AttemptOrigin.Initial : AttemptOrigin.FrameworkRetry)
            .WithDuration(TimeSpan.FromMilliseconds(5))
            .Build();

    private static TestBinary Binary(string folder) =>
        new("Tests", Path.Combine(folder, "bin", "Debug", "net8.0", "Tests.dll"));

    // ---------------------------------------------------------------------------
    // The session written
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task FinalizingWritesOneSessionWithEveryRecordedExecution()
    {
        var (orchestrator, store) = CreateOrchestrator();
        for (int i = 0; i < 2500; i++)
            orchestrator.RecordExecution(BuildExecution($"Tests.Calc.Test{i}"));

        await orchestrator.FinalizeAsync();

        TestSession session = Assert.Single(store.Sessions);
        Assert.Equal(2500, session.Executions.Count);
        Assert.Equal(orchestrator.SessionId, session.SessionId);
        Assert.Equal(orchestrator.StartedAt, session.StartedAt);
        Assert.NotNull(session.EndedAt);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task TheSessionReadsBackAsVersionOneWithEveryExecution()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution("Tests.Calc.Adds"));
        orchestrator.RecordExecution(BuildExecution("Tests.Calc.Subtracts", TestOutcome.Failed));
        orchestrator.RecordExecution(BuildExecution("Tests.Calc.Divides", TestOutcome.Skipped));

        await orchestrator.FinalizeAsync();

        SessionReadResult read = SessionDocument.Read(SessionDocument.Write(Assert.Single(store.Sessions)));
        Assert.Equal("1.0", read.Version);
        Assert.True(read.IsLossless);
        Assert.Equal(
            ["Tests.Calc.Adds", "Tests.Calc.Subtracts", "Tests.Calc.Divides"],
            read.Session.Executions.Select(e => e.Identity.FullyQualifiedName));

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task TheSessionNamesTheDotnetSdkAsItsProducer()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync();

        SessionProducer producer = Assert.Single(store.Sessions).Producer;
        Assert.Equal(SessionProducer.SdkDotnet, producer.Name);
        Assert.Equal(XpingVersion.Current, producer.Version);

        await orchestrator.DisposeAsync();
    }

    [Theory]
    [InlineData(TestSessionState.Complete)]
    [InlineData(TestSessionState.Partial)]
    public async Task TheSessionStateIsTheOneTheSessionEndedWith(TestSessionState state)
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync(state);

        Assert.Equal(state, Assert.Single(store.Sessions).State);
        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task OnGitHubActionsTheRunAndTheEnvironmentKeyComeFromItsVariables()
    {
        // samples/providers/github/push-hosted.env in the xping repository, on a second attempt.
        var variables = new FakeEnvironmentVariableProvider
        {
            ["GITHUB_ACTIONS"] = "true",
            ["GITHUB_SERVER_URL"] = "https://github.com",
            ["GITHUB_REPOSITORY"] = "acme/widgets",
            ["GITHUB_EVENT_NAME"] = "push",
            ["GITHUB_REF"] = "refs/heads/main",
            ["GITHUB_REF_NAME"] = "main",
            ["GITHUB_REF_TYPE"] = "branch",
            ["GITHUB_SHA"] = "3e2d1c0b9a8f7e6d5c4b3a291807f6e5d4c3b2a1",
            ["GITHUB_RUN_ID"] = "9876543710",
            ["GITHUB_RUN_ATTEMPT"] = "2",
            ["GITHUB_JOB"] = "test",
            ["GITHUB_WORKFLOW"] = "CI",
            ["GITHUB_WORKFLOW_REF"] = "acme/widgets/.github/workflows/ci.yml@refs/heads/main",
            ["RUNNER_OS"] = "Linux",
            ["RUNNER_ARCH"] = "X64",
            ["RUNNER_ENVIRONMENT"] = "github-hosted",
            ["RUNNER_NAME"] = "GitHub Actions 31",
            ["ImageOS"] = "ubuntu24",
        };
        var (orchestrator, store) = CreateOrchestrator(variables: variables);
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync();

        TestSession session = Assert.Single(store.Sessions);
        Assert.Equal(CiProvider.GitHub, session.Run!.Provider);
        Assert.Equal("9876543710", session.Run.RunId);
        Assert.Equal(2, session.Run.RunAttempt);
        Assert.Equal("linux-x64/image:ubuntu24/job:ci.yml:test", session.Environment!.Key);
        Assert.Equal(EnvironmentKeySource.Auto, session.Environment.KeySource);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task OutsideCiTheSessionHasNoRunAndTheHostsEnvironment()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync();

        TestSession session = Assert.Single(store.Sessions);
        Assert.Null(session.Run);
        Assert.Equal(EnvironmentCapture.Capture(null, _ => null, HostFacts.Current).Key, session.Environment!.Key);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task ARunWithNoTestsWritesNoSession()
    {
        var (orchestrator, store) = CreateOrchestrator();

        Assert.Null(await orchestrator.FinalizeAsync());

        Assert.Empty(store.Sessions);
        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task AStoreThatThrowsDoesNotFailTheRun()
    {
        var (orchestrator, store) = CreateOrchestrator();
        store.WriteResult = null;
        orchestrator.RecordExecution(BuildExecution());

        Assert.Null(await orchestrator.FinalizeAsync());

        Assert.Equal(1, orchestrator.SessionFinalizedCount);
        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // The store
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task TheStoreIsOpenedOnceFromTheFirstTestBinarysFolder()
    {
        var (orchestrator, store) = CreateOrchestrator();
        string root = Path.Combine(Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

        orchestrator.UseTestBinary(Binary(root));
        orchestrator.UseTestBinary(Binary(Path.Combine(root, "other")));
        orchestrator.RecordExecution(BuildExecution());
        await orchestrator.FinalizeAsync();

        Assert.Equal([Path.Combine(root, "bin", "Debug", "net8.0")], store.Opens);
        Assert.Single(store.Sessions);
        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task WithoutATestBinaryTheStoreIsOpenedFromNoFolderWhenTheSessionIsWritten()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync();

        Assert.Equal([null], store.Opens);
        Assert.Single(store.Sessions);
        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task ADisabledSdkNeverOpensTheStore()
    {
        var (orchestrator, store) = CreateOrchestrator(o => o.Enabled = false);

        orchestrator.UseTestBinary(Binary(Path.GetTempPath()));
        orchestrator.RecordExecution(BuildExecution());
        await orchestrator.FinalizeAsync();

        Assert.Empty(store.Opens);
        Assert.Empty(store.Sessions);
        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // Construction
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task SessionId_ShouldBeUniquePerInstance()
    {
        var (o1, _) = CreateOrchestrator();
        var (o2, _) = CreateOrchestrator();

        Assert.NotEqual(o1.SessionId, o2.SessionId);

        await o1.DisposeAsync();
        await o2.DisposeAsync();
    }

    [Fact]
    public async Task StartedAt_ShouldBeSetDuringConstruction()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var (orchestrator, _) = CreateOrchestrator();
        var after = DateTime.UtcNow.AddSeconds(1);

        Assert.InRange(orchestrator.StartedAt, before, after);

        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // RecordTestExecution
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task RecordTestExecution_ShouldCallOnTestExecutionRecorded()
    {
        var (orchestrator, _) = CreateOrchestrator();
        var execution = BuildExecution("Tests.Hook");

        orchestrator.RecordExecution(execution);

        Assert.Same(execution, Assert.Single(orchestrator.OnRecordedExecutions));

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task RecordTestExecution_ShouldThrowArgumentNullException_ForNull()
    {
        var (orchestrator, _) = CreateOrchestrator();

        Assert.Throws<ArgumentNullException>(() => orchestrator.RecordExecution(null!));

        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // FinalizeSessionAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task FinalizeSessionAsync_ShouldCallOnSessionFinalizingAndFinalized()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync();

        Assert.Equal(1, orchestrator.SessionFinalizingCount);
        Assert.Equal(1, orchestrator.SessionFinalizedCount);
        Assert.Same(Assert.Single(store.Sessions), orchestrator.LastFinalizedSession);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task FinalizeSessionAsync_ShouldBeIdempotent_CalledTwice()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.FinalizeAsync();
        Assert.Null(await orchestrator.FinalizeAsync());

        Assert.Equal(1, orchestrator.SessionFinalizingCount);
        Assert.Equal(1, orchestrator.SessionFinalizedCount);
        Assert.Single(store.Sessions);

        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // DisposeAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task DisposingAnUnfinalizedSessionWritesItAsPartial()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());

        await orchestrator.DisposeAsync();

        Assert.Equal(TestSessionState.Partial, Assert.Single(store.Sessions).State);
    }

    [Fact]
    public async Task DisposingAFinalizedSessionWritesNothingMore()
    {
        var (orchestrator, store) = CreateOrchestrator();
        orchestrator.RecordExecution(BuildExecution());
        await orchestrator.FinalizeAsync();

        await orchestrator.DisposeAsync();

        Assert.Equal(TestSessionState.Complete, Assert.Single(store.Sessions).State);
    }

    [Fact]
    public async Task DisposeAsync_ShouldBeIdempotent()
    {
        var (orchestrator, _) = CreateOrchestrator();

        await orchestrator.DisposeAsync();
        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // GetCollectorStatsAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task GetCollectorStatsAsync_ShouldReflectRecordedExecutions()
    {
        var (orchestrator, _) = CreateOrchestrator();

        for (int i = 0; i < 3; i++)
            orchestrator.RecordExecution(BuildExecution($"Tests.Calc.Test{i}"));

        var stats = await orchestrator.GetCollectorStatsAsync();
        Assert.Equal(3, stats.TotalRecorded);

        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // The summary line
    // ---------------------------------------------------------------------------

    [Fact]
    public void TheSummaryCountsOutcomesAndRetries()
    {
        TestExecution[] executions =
        [
            BuildExecution("Tests.A"),
            BuildExecution("Tests.B"),
            BuildExecution("Tests.C", TestOutcome.Failed),
            BuildExecution("Tests.C", TestOutcome.Passed, attempt: 2),
            BuildExecution("Tests.D", TestOutcome.Skipped),
        ];

        Assert.Equal(
            "5 executions (3 passed, 1 failed, 1 skipped; 1 retry) in 3.2s",
            XpingContextOrchestrator.SessionSummary(executions, TimeSpan.FromMilliseconds(3200)));
    }

    [Fact]
    public void TheSummaryOfOneExecutionIsSingular()
    {
        Assert.Equal(
            "1 execution (1 passed)",
            XpingContextOrchestrator.SessionSummary([BuildExecution()], wallClock: null));
    }

    // ---------------------------------------------------------------------------
    // Silent failure (invalid configuration)
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task Constructor_WithInvalidConfig_DoesNotCollect()
    {
        var store = new RecordingStoreOpener();
        var orchestrator = new TestOrchestrator(ServiceHelper.BuildInvalidConfigHost(store));

        Assert.False(orchestrator.CollectingStatus);

        orchestrator.RecordExecution(BuildExecution());
        Assert.Equal(0, (await orchestrator.GetCollectorStatsAsync()).TotalRecorded);
        Assert.Null(await orchestrator.FinalizeAsync());
        Assert.Empty(store.Sessions);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task Constructor_WithEnabledFalse_DoesNotCollect()
    {
        var (orchestrator, _) = CreateOrchestrator(o => o.Enabled = false);

        Assert.False(orchestrator.CollectingStatus);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_WhenNotCollecting_DoesNotThrow()
    {
        var orchestrator = new TestOrchestrator(ServiceHelper.BuildInvalidConfigHost());

        await orchestrator.DisposeAsync();
    }

    // ---------------------------------------------------------------------------
    // Strict mode — IConfiguration and code paths. The XPING_STRICTMODE paths are in
    // XpingContextOrchestratorEnvVarTests, which runs in the "Sequential" collection.
    // ---------------------------------------------------------------------------

    [Fact]
    public void Constructor_WithInvalidConfig_AndStrictModeViaIConfiguration_ThrowsXpingConfigurationException()
    {
        var host = ServiceHelper.BuildInvalidConfigHost(
            appConfiguration: new Dictionary<string, string?> { ["Xping:StrictMode"] = "true" });

        Assert.Throws<XpingConfigurationException>(() => new TestOrchestrator(host));
    }

    [Fact]
    public void Constructor_WithStrictModeInCode_AndFailureAfterOptionsResolve_ThrowsXpingConfigurationException()
    {
        // Strict mode set only in code, and a failure after the options are already valid. The raw
        // sources (env var, IConfiguration) say nothing, so only the options can tell the constructor.
        var host = ServiceHelper.BuildRegisteredOrchestratorHost(
            new XpingConfiguration { StrictMode = true },
            new RecordingStoreOpener(),
            configureServices: BreakTheStoreOpener);

        Assert.Throws<XpingConfigurationException>(() => new TestOrchestrator(host));
    }

    [Fact]
    public async Task Constructor_WithoutStrictMode_AndFailureAfterOptionsResolve_DegradesInsteadOfThrowing()
    {
        var host = ServiceHelper.BuildRegisteredOrchestratorHost(
            new XpingConfiguration(),
            new RecordingStoreOpener(),
            configureServices: BreakTheStoreOpener);

        var orchestrator = new TestOrchestrator(host);

        Assert.False(orchestrator.CollectingStatus);
        await orchestrator.DisposeAsync();
    }

    [Fact]
    public void Constructor_WithStrictModeViaIConfiguration_AndFailureWhileResolvingOptions_ThrowsXpingConfigurationException()
    {
        // The options never resolve, so only the raw sources can say strict mode was asked for.
        var host = ServiceHelper.BuildRegisteredOrchestratorHost(
            new XpingConfiguration(),
            new RecordingStoreOpener(),
            appConfiguration: new Dictionary<string, string?> { ["Xping:StrictMode"] = "true" },
            configureServices: services => services.Configure<XpingConfiguration>(
                _ => throw new InvalidOperationException("options broke")));

        Assert.Throws<XpingConfigurationException>(() => new TestOrchestrator(host));
    }

    private static void BreakTheStoreOpener(IServiceCollection services) =>
        services.AddSingleton<ISessionStoreOpener>(_ => throw new InvalidOperationException("opener broke"));
}
