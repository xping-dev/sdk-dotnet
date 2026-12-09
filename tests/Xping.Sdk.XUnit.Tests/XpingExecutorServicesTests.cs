/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Configuration;

namespace Xping.Sdk.XUnit.Tests;

/// <summary>
/// Tests for <see cref="XpingExecutorServices"/> resolved via <see cref="XpingContext.StartExecutorServices(Action{string}?)"/>.
/// </summary>
[Collection("XpingContext")]
public sealed class XpingExecutorServicesTests : IAsyncLifetime
{
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() => XpingContext.ShutdownAsync().AsTask();

    public async Task DisposeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(false);

        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    // ---------------------------------------------------------------------------
    // Property non-null checks
    // ---------------------------------------------------------------------------

    [Fact]
    public void RetryDetector_ShouldNotBeNull()
    {
        XpingContext.Initialize(ScratchConfiguration());
        var services = XpingContext.StartExecutorServices()!;

        Assert.NotNull(services.RetryDetector);
    }

    // ---------------------------------------------------------------------------
    // Singleton consistency
    // ---------------------------------------------------------------------------

    [Fact]
    public void StartExecutorServices_CalledTwice_ReturnsSameServiceInstances()
    {
        XpingContext.Initialize(ScratchConfiguration());

        var s1 = XpingContext.StartExecutorServices()!;
        var s2 = XpingContext.StartExecutorServices()!;

        // Singleton-scoped within the host.
        Assert.Same(s1.RetryDetector, s2.RetryDetector);
    }

    // A store of its own, so a session written on shutdown never lands in the repository's .xping.
    private XpingConfiguration ScratchConfiguration() => new() { LocalStorePath = _scratchStore };
}
