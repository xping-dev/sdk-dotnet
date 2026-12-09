/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Configuration;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using xRetry;

namespace Xping.Sdk.NUnit.Tests;

using System;
using System.IO.Compression;
using System.Threading.Tasks;
using Xunit;

/// <summary>
/// Tests for XpingContext lifecycle management in the NUnit adapter.
/// </summary>
[Collection("XpingContext")]
public sealed class XpingContextTests : IAsyncLifetime
{
    // A store of its own, thrown away with the fixture. Without it the context under test resolves
    // the repository's .xping/ - the same one the run recording this suite writes to - and every
    // synthetic execution recorded below would land in the real history.
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        return XpingContext.ShutdownAsync().AsTask();
    }

    public async Task DisposeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
        DeleteScratchStore();
    }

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
        XpingContext.Initialize();

        Assert.True(XpingContext.IsInitialized);
    }

    [Fact]
    public void IsInitialized_BeforeInitialize_ReturnsFalse()
    {
        Assert.False(XpingContext.IsInitialized);
    }

    /// <remarks>
    /// <c>[RetryFact]</c> rather than <c>[Fact]</c>: this test shares a documented race with the NUnit
    /// <c>[SetUpFixture]</c> in this assembly, which can null the static context between
    /// <c>Initialize()</c> and the call under test. The race is real and deliberately left in place —
    /// see docs/internals/nunit-tests-shared-context-race.md. Retrying keeps it from failing the build while Xping still
    /// records the hidden attempt, which is what surfaces it as a RetryMasked finding instead of as a
    /// red run nobody can act on.
    /// </remarks>
    [RetryFact(3)]
    public void IsInitialized_AfterInitialize_ReturnsTrue()
    {
        XpingContext.Initialize(ScratchConfiguration());

        Assert.True(XpingContext.IsInitialized);
    }

    /// <remarks>
    /// <c>[RetryFact]</c> rather than <c>[Fact]</c>: this test shares a documented race with the NUnit
    /// <c>[SetUpFixture]</c> in this assembly, which can null the static context between
    /// <c>Initialize()</c> and the call under test. The race is real and deliberately left in place —
    /// see docs/internals/nunit-tests-shared-context-race.md. Retrying keeps it from failing the build while Xping still
    /// records the hidden attempt, which is what surfaces it as a RetryMasked finding instead of as a
    /// red run nobody can act on.
    /// </remarks>
    [RetryFact(3)]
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
        var exception = await Record.ExceptionAsync(async () =>
            await XpingContext.ShutdownAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task ShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(async () =>
            await XpingContext.ShutdownAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(async () =>
            await XpingContext.FinalizeAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAsync_AfterInitialize_DoesNotThrow()
    {
        XpingContext.Initialize(ScratchConfiguration());

        var exception = await Record.ExceptionAsync(async () =>
            await XpingContext.FinalizeAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_BeforeInitialize_DoesNotThrow()
    {
        var exception = await Record.ExceptionAsync(XpingContext.FinalizeAndShutdownAsync).ConfigureAwait(true);

        Assert.Null(exception);
    }

    [Fact]
    public async Task FinalizeAndShutdownAsync_WritesTheRecordedExecutionsAndShutsDown()
    {
        XpingContext.Initialize(ScratchConfiguration());
        XpingContext.RecordTest(CreateTestExecution());

        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        Assert.False(XpingContext.IsInitialized);
        string file = Assert.Single(Directory.GetFiles(_scratchStore, "*.json.gz", SearchOption.AllDirectories));
        using var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        TestSession session = SessionDocument.Read(await reader.ReadToEndAsync().ConfigureAwait(true)).Session;
        Assert.Equal(SessionProducer.SdkDotnet, session.Producer.Name);
        Assert.Equal(TestSessionState.Complete, session.State);
        Assert.Equal("Shop.Tests.CartTests.Totals", Assert.Single(session.Executions).Identity.FullyQualifiedName);
    }

    // A store of the test's own: the parameterless Initialize() reads the ambient configuration, so it
    // is only used where the host is never built.
    private XpingConfiguration ScratchConfiguration() => new() { LocalStorePath = _scratchStore };

    private void DeleteScratchStore()
    {
        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    private static TestExecution CreateTestExecution()
    {
        return new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithFullyQualifiedName("Shop.Tests.CartTests.Totals")
                .WithAssembly("Shop.Tests")
                .Build())
            .WithOutcome(TestOutcome.Passed)
            .WithDuration(TimeSpan.FromMilliseconds(100))
            .WithStartedAt(DateTime.UtcNow.AddMilliseconds(-100))
            .Build();
    }
}
