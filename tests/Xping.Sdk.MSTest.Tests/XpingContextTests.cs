/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Sdk.MSTest.Tests;

using System;
using System.IO.Compression;
using System.Threading.Tasks;
using Xunit;

/// <summary>
/// Tests for XpingContext lifecycle management.
/// </summary>
[Collection(XpingContextCollection.Name)]
public sealed class XpingContextTests : IAsyncLifetime
{
    // A store of its own, thrown away with the fixture. Without it the context under test resolves
    // the repository's .xping/ - the same one the run recording this suite writes to - and every
    // synthetic execution recorded below would land in the real history.
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        // Ensure clean state before each test
        return XpingContext.ShutdownAsync().AsTask();
    }

    public async Task DisposeAsync()
    {
        // Clean up after each test
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
        DeleteScratchStore();
    }

    [Fact]
    public void Initialize_FirstCall_SetsIsInitializedTrue()
    {
        XpingContext.Initialize(ScratchConfiguration());

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public void Initialize_SecondCall_IsIdempotent()
    {
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.Initialize(); // second call is a no-op

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public void IsInitialized_BeforeInitialize_ReturnsFalse()
    {
        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public void RecordTest_AfterInitialize_DoesNotThrow()
    {
        XpingContext.Initialize(ScratchConfiguration());
        var execution = CreateTestExecution();

        var exception = Record.Exception(() => XpingContext.RecordTest(execution));

        Assert.Null(exception);
    }

    [Fact]
    public async Task ShutdownAsync_AfterInitialize_ResetsContext()
    {
        XpingContext.Initialize(ScratchConfiguration());
        Assert.True(XpingContext.IsInitialized);

        await XpingContext.ShutdownAsync().ConfigureAwait(true);

        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public async Task ShutdownAsync_MultipleCallsSafe()
    {
        XpingContext.Initialize(ScratchConfiguration());

        await XpingContext.ShutdownAsync().ConfigureAwait(true);
        var exception = await Record.ExceptionAsync(async () => await XpingContext.ShutdownAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task ShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(async () => await XpingContext.ShutdownAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(async () => await XpingContext.FinalizeAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAsync_AfterInitialize_DoesNotThrow()
    {
        XpingContext.Initialize(ScratchConfiguration());

        var exception = await Record.ExceptionAsync(async () => await XpingContext.FinalizeAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_AfterInitialize_ResetsContext()
    {
        XpingContext.Initialize(ScratchConfiguration());
        Assert.True(XpingContext.IsInitialized);

        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        Assert.False(XpingContext.IsInitialized);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(async () => await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_WritesACompleteSessionWithTheRecordedExecutions()
    {
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.RecordTest(CreateTestExecution());

        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        TestSession session = ReadTheOnlySession();
        Assert.Equal(TestSessionState.Complete, session.State);
        Assert.Equal(SessionProducer.SdkDotnet, session.Producer.Name);
        Assert.Equal("Shop.Tests.CartTests.Totals", Assert.Single(session.Executions).Identity.FullyQualifiedName);
    }

    [Fact]
    public void FinalizeOnProcessExit_WithMaterializedSession_WritesItAsPartialAndResetsContext()
    {
        // The safety net for a session MSTest never handed to [AssemblyCleanup]: nothing reported
        // the end of the run, so the session it writes is partial, and afterwards the context is gone.
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.RecordTest(CreateTestExecution());
        Assert.True(XpingContext.IsInitialized);

        XpingContext.FinalizeOnProcessExit();

        Assert.False(XpingContext.IsInitialized);
        TestSession session = ReadTheOnlySession();
        Assert.Equal(TestSessionState.Partial, session.State);
        Assert.Single(session.Executions);
    }

    [Fact]
    public void FinalizeOnProcessExit_AfterInitializeAlone_ShutsDownWithoutWritingAnything()
    {
        // Initialize() builds the host itself, so its cost is not charged to the first test's
        // [Timeout] budget (#289). The safety net therefore has a session to end even before any
        // test is recorded; with nothing recorded, there is nothing to write.
        XpingContext.Initialize(ScratchConfiguration());

        XpingContext.FinalizeOnProcessExit();

        Assert.False(XpingContext.IsInitialized);
        Assert.False(Directory.Exists(_scratchStore) && Directory.EnumerateFiles(_scratchStore, "*.json.gz", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void FinalizeOnProcessExit_BeforeInitialize_DoesNotThrow()
    {
        var exception = Record.Exception(XpingContext.FinalizeOnProcessExit);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeOnProcessExit_AfterFinalizeAndShutdown_WritesNothingMore()
    {
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.RecordTest(CreateTestExecution());
        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        XpingContext.FinalizeOnProcessExit();

        Assert.Equal(TestSessionState.Complete, ReadTheOnlySession().State);
    }

    /// <summary>
    /// Initialize() builds the host but must not throw from [AssemblyInitialize] when that fails: the
    /// failure is cached and surfaces where XpingTestBase resolves its services, which already fails
    /// the run in strict mode.
    /// </summary>
    [Fact]
    public void Initialize_HostBuildFails_DoesNotThrowAndStartBaseServicesThrows()
    {
        // An undefined log level is invalid, and strict mode turns an invalid configuration into an error.
        var invalid = new XpingConfiguration
        {
            LocalStorePath = _scratchStore,
            StrictMode = true,
            LogLevel = (LogLevel)42,
        };

        var exception = Record.Exception(() => XpingContext.Initialize(invalid));

        Assert.Null(exception);
        Assert.True(XpingContext.IsInitialized);
        Assert.Throws<XpingConfigurationException>(() => XpingContext.StartBaseServices());
    }

    private XpingConfiguration ScratchConfiguration() => new() { LocalStorePath = _scratchStore };

    private TestSession ReadTheOnlySession()
    {
        string file = Assert.Single(Directory.GetFiles(_scratchStore, "*.json.gz", SearchOption.AllDirectories));
        using var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return SessionDocument.Read(reader.ReadToEnd()).Session;
    }

    private void DeleteScratchStore()
    {
        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    private static TestExecution CreateTestExecution() =>
        new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithFullyQualifiedName("Shop.Tests.CartTests.Totals")
                .WithAssembly("Shop.Tests")
                .Build())
            .WithOutcome(TestOutcome.Passed)
            .WithDuration(TimeSpan.FromMilliseconds(100))
            .WithStartedAt(DateTime.UtcNow.AddMilliseconds(-100))
            .Build();
}
