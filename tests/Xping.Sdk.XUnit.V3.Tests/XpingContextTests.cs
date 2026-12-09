/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Configuration;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.XUnit.V3.Tests;

/// <summary>
/// Tests for <see cref="XpingContext"/> lifecycle management.
/// </summary>
[Collection(XpingContextCollection.Name)]
public sealed class XpingContextTests : IAsyncLifetime
{
    // A store of its own, thrown away with the fixture, so nothing recorded here lands in the
    // repository's .xping/.
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public ValueTask InitializeAsync() => XpingContext.ShutdownAsync();

    public async ValueTask DisposeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(true);

        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    [Fact]
    public void IsInitialized_BeforeInitialize_ReturnsFalse()
    {
        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public void Initialize_SecondCall_IsIdempotent()
    {
        XpingContext.Initialize(LocalConfiguration());
        XpingContext.Initialize();

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        await XpingContext.FinalizeAndShutdownAsync();

        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_WritesTheSessionToTheStoreAndEndsTheContext()
    {
        XpingContext.Initialize(LocalConfiguration());
        XpingContext.RecordTest(CreateTestExecution());

        await XpingContext.FinalizeAndShutdownAsync();

        Assert.False(XpingContext.IsInitialized);
        Assert.NotEmpty(Directory.EnumerateFiles(_scratchStore, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task FinalizeAsync_BeforeTheHostIsBuilt_DoesNothing()
    {
        XpingContext.Initialize(LocalConfiguration());

        await XpingContext.FinalizeAsync();

        Assert.False(Directory.Exists(_scratchStore));
    }

    [Fact]
    public async Task FinalizeAsync_LeavesTheContextForShutdownToEnd()
    {
        XpingContext.Initialize(LocalConfiguration());
        XpingContext.RecordTest(CreateTestExecution());

        await XpingContext.FinalizeAsync();

        Assert.True(XpingContext.IsInitialized);
    }

    /// <summary>
    /// A test recorded twice is a retry. The summary counts it once, which only finalizing a session
    /// with a retry in it reaches.
    /// </summary>
    [Fact]
    public async Task FinalizeAndShutdownAsync_ASessionWithARetry_EndsWithoutAnError()
    {
        XpingContext.Initialize(LocalConfiguration());
        XpingContext.RecordTest(CreateTestExecution());
        XpingContext.RecordTest(CreateTestExecution());

        await XpingContext.FinalizeAndShutdownAsync();
        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public async Task ShutdownAsync_AfterTheHostWasBuilt_EndsTheContext()
    {
        XpingContext.Initialize(LocalConfiguration());
        XpingContext.StartExecutorServices();

        await XpingContext.ShutdownAsync();

        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public void Initialize_WithAConfigurationWhileInitialized_KeepsTheFirst()
    {
        XpingContext.Initialize(LocalConfiguration());
        XpingContext.Initialize(new XpingConfiguration { Enabled = false });

        Assert.NotNull(XpingContext.StartExecutorServices());
    }

    private XpingConfiguration LocalConfiguration() => new() { LocalStorePath = _scratchStore };

    private static TestExecution CreateTestExecution() => new TestExecutionBuilder()
        .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName("Tests.Calc.TestMethod").Build())
        .WithOutcome(TestOutcome.Passed)
        .WithDuration(TimeSpan.FromMilliseconds(100))
        .WithStartedAt(DateTime.UtcNow.AddMilliseconds(-100))
        .Build();
}
