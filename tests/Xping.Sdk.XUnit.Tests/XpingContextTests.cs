/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Moq;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xunit.Abstractions;

namespace Xping.Sdk.XUnit.Tests;

/// <summary>
/// Tests for <see cref="XpingContext"/> lifecycle management.
/// </summary>
[Collection("XpingContext")]
public sealed class XpingContextTests : IAsyncLifetime
{
    // A store of its own, thrown away with the fixture. Without it the context under test resolves
    // the repository's .xping/ - the same one the run recording this suite writes to - and every
    // synthetic execution recorded below would land in the real history.
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() => XpingContext.ShutdownAsync().AsTask();

    public async Task DisposeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
        DeleteScratchStore();
    }

    // ---------------------------------------------------------------------------
    // IsInitialized
    // ---------------------------------------------------------------------------

    [Fact]
    public void IsInitialized_BeforeInitialize_ReturnsFalse()
    {
        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public void IsInitialized_AfterInitialize_ReturnsTrue()
    {
        XpingContext.Initialize(ScratchConfiguration());

        Assert.True(XpingContext.IsInitialized);
    }

    // ---------------------------------------------------------------------------
    // Initialize
    // ---------------------------------------------------------------------------

    [Fact]
    public void Initialize_FirstCall_SetsIsInitializedTrue()
    {
        XpingContext.Initialize();

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public void Initialize_SecondCall_IsIdempotent()
    {
        XpingContext.Initialize();
        XpingContext.Initialize(); // second call is a no-op

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public void Initialize_WithCustomConfiguration_SetsIsInitializedTrue()
    {
        var config = ScratchConfiguration();

        XpingContext.Initialize(config);

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public void Initialize_WithConfiguration_SecondCall_IsIdempotent()
    {
        var config = ScratchConfiguration();

        XpingContext.Initialize(config);
        XpingContext.Initialize(config); // second call is a no-op

        Assert.True(XpingContext.IsInitialized);
    }

    // ---------------------------------------------------------------------------
    // StartExecutorServices
    // ---------------------------------------------------------------------------

    [Fact]
    public void StartExecutorServices_AfterInitialize_ReturnsNonNull()
    {
        XpingContext.Initialize(ScratchConfiguration());

        var services = XpingContext.StartExecutorServices();

        Assert.NotNull(services);
    }

    // ---------------------------------------------------------------------------
    // RecordTest
    // ---------------------------------------------------------------------------

    [Fact]
    public void RecordTest_AfterInitialize_DoesNotThrow()
    {
        XpingContext.Initialize(ScratchConfiguration());
        var execution = CreateTestExecution();

        var exception = Record.Exception(() => XpingContext.RecordTest(execution));

        Assert.Null(exception);
    }

    // ---------------------------------------------------------------------------
    // FinalizeAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task FinalizeAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(() => XpingContext.FinalizeAsync());

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAsync_AfterInitialize_DoesNotThrow()
    {
        XpingContext.Initialize(ScratchConfiguration());

        var exception = await Record.ExceptionAsync(() => XpingContext.FinalizeAsync());

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAsync_WhenHostNotYetBuilt_ReturnsCompletedTask()
    {
        // Initialize registers the Lazy but doesn't build the host.
        // FinalizeAsync short-circuits when !IsValueCreated.
        XpingContext.Initialize(ScratchConfiguration());

        var exception = await Record.ExceptionAsync(() => XpingContext.FinalizeAsync());

        Assert.Null(exception);
    }

    // ---------------------------------------------------------------------------
    // ShutdownAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ShutdownAsync_AfterInitialize_ResetsIsInitialized()
    {
        XpingContext.Initialize(ScratchConfiguration());
        Assert.True(XpingContext.IsInitialized);

        await XpingContext.ShutdownAsync();

        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public async Task ShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(() => XpingContext.ShutdownAsync().AsTask());

        Assert.Null(exception);
    }

    [Fact]
    public async Task ShutdownAsync_MultipleCallsSafe()
    {
        XpingContext.Initialize(ScratchConfiguration());

        await XpingContext.ShutdownAsync();
        var exception = await Record.ExceptionAsync(() => XpingContext.ShutdownAsync().AsTask());

        Assert.Null(exception);
    }

    [Fact]
    public async Task ShutdownAsync_AllowsReinitialize()
    {
        XpingContext.Initialize(ScratchConfiguration());
        await XpingContext.ShutdownAsync();

        // Should be able to initialize again after shutdown
        XpingContext.Initialize(ScratchConfiguration());

        Assert.True(XpingContext.IsInitialized);
    }

    // ---------------------------------------------------------------------------
    // FinalizeAndShutdownAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task FinalizeAndShutdownAsync_WritesTheSessionAndShutsDown()
    {
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.RecordTest(CreateTestExecution());

        await XpingContext.FinalizeAndShutdownAsync();

        Assert.False(XpingContext.IsInitialized);
        Assert.NotEmpty(Directory.EnumerateFiles(_scratchStore, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(XpingContext.FinalizeAndShutdownAsync);

        Assert.Null(exception);
    }

    [Fact]
    public void AssemblyFinished_EndsSessionBeforeRunnerIsTold()
    {
        // Once the runner sees the assembly finish it wraps up the run, and under `dotnet test` the
        // test host exits with the session half written. The session has to be over by then.
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.StartExecutorServices(); // builds the host, as the framework does for an executor

        bool? initializedWhenForwarded = null;
        var innerSink = new Mock<IMessageSink>();
        innerSink
            .Setup(s => s.OnMessage(It.IsAny<ITestAssemblyFinished>()))
            .Callback(() => initializedWhenForwarded = XpingContext.IsInitialized)
            .Returns(true);

        IMessageSink sink = new XpingMessageSink(
            innerSink.Object,
            Mock.Of<IRetryDetector<ITest>>(),
            TestBinary.Of(typeof(XpingContextTests).Assembly));

        sink.OnMessage(Mock.Of<ITestAssemblyFinished>());

        Assert.False(initializedWhenForwarded);
    }

    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    // A store of its own. The parameterless Initialize() reads the ambient configuration, so it is
    // only used here where the host is never built.
    private XpingConfiguration ScratchConfiguration() => new() { LocalStorePath = _scratchStore };

    private void DeleteScratchStore()
    {
        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    private static TestExecution CreateTestExecution()
    {
        return new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName("Tests.Calc.TestMethod").Build())
            .WithOutcome(TestOutcome.Passed)
            .WithDuration(TimeSpan.FromMilliseconds(100))
            .WithStartedAt(DateTime.UtcNow.AddMilliseconds(-100))
            .Build();
    }
}
