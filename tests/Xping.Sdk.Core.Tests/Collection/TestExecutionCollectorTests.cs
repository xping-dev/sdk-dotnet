/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Tests.Helpers;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Tests.Collection;

public sealed class TestExecutionCollectorTests
{
    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    private static ITestExecutionCollector BuildCollector(Action<XpingConfiguration>? configure = null)
        => ServiceHelper.BuildCollector(configure);

    private static TestExecution BuildExecution(string testName = "Tests.SomeTest")
        => new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName(testName).Build())
            .WithOutcome(TestOutcome.Passed)
            .Build();

    // ---------------------------------------------------------------------------
    // RecordTest
    // ---------------------------------------------------------------------------

    [Fact]
    public void RecordTest_ShouldEnqueueExecution_WhenEnabled()
    {
        // Arrange
        using var collector = BuildCollector();
        var execution = BuildExecution();

        // Act
        collector.RecordTest(execution);
        var drained = collector.Drain();

        // Assert
        Assert.Same(execution, Assert.Single(drained));
    }

    [Fact]
    public void RecordTest_ShouldNotEnqueue_WhenSdkDisabled()
    {
        // Arrange
        using var collector = BuildCollector(o => o.Enabled = false);
        var execution = BuildExecution();

        // Act
        collector.RecordTest(execution);
        var drained = collector.Drain();

        // Assert
        Assert.Empty(drained);
    }

    [Fact]
    public void RecordTest_ShouldThrowArgumentNullException_ForNullExecution()
    {
        // Arrange
        using var collector = BuildCollector();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => collector.RecordTest(null!));
    }

    [Fact]
    public void RecordTest_ShouldThrowObjectDisposedException_AfterDispose()
    {
        // Arrange
        var collector = BuildCollector();
        collector.Dispose();

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(() => collector.RecordTest(BuildExecution()));
    }

    [Fact]
    public void RecordTest_ShouldBufferEveryExecution()
    {
        // Arrange
        using var collector = BuildCollector();

        // Act
        for (int i = 0; i < 5; i++)
            collector.RecordTest(BuildExecution($"Test{i}"));

        // Assert
        Assert.Equal(5, collector.Drain().Count);
    }

    // ---------------------------------------------------------------------------
    // Drain
    // ---------------------------------------------------------------------------

    [Fact]
    public void Drain_ShouldReturnEmpty_WhenBufferIsEmpty()
    {
        // Arrange
        using var collector = BuildCollector();

        // Act
        var drained = collector.Drain();

        // Assert
        Assert.Empty(drained);
    }

    [Fact]
    public void Drain_ShouldReturnEmpty_AfterDispose()
    {
        // Arrange
        var collector = BuildCollector();
        collector.RecordTest(BuildExecution());
        collector.Dispose();

        // Act
        var drained = collector.Drain();

        // Assert
        Assert.Empty(drained);
    }

    [Fact]
    public void Drain_ShouldReturnEveryExecutionInTheOrderRecorded()
    {
        // Arrange
        using var collector = BuildCollector();

        for (int i = 0; i < 1500; i++)
            collector.RecordTest(BuildExecution($"Tests.Test{i}"));

        // Act
        var drained = collector.Drain();

        // Assert
        Assert.Equal(
            Enumerable.Range(0, 1500).Select(i => $"Tests.Test{i}"),
            drained.Select(e => e.Identity.FullyQualifiedName));
    }

    [Fact]
    public void Drain_ShouldRemoveItemsFromBuffer()
    {
        // Arrange
        using var collector = BuildCollector();
        collector.RecordTest(BuildExecution("First"));
        collector.RecordTest(BuildExecution("Second"));

        // Act
        collector.Drain();
        var secondDrain = collector.Drain();

        // Assert
        Assert.Empty(secondDrain);
    }

    // ---------------------------------------------------------------------------
    // GetStatsAsync
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task GetStatsAsync_ShouldReflectRecordedCount()
    {
        // Arrange
        using var collector = BuildCollector();

        for (int i = 0; i < 4; i++)
            collector.RecordTest(BuildExecution($"Test{i}"));

        // Act
        var stats = await collector.GetStatsAsync();

        // Assert
        Assert.Equal(4, stats.TotalRecorded);
        Assert.Equal(4, stats.BufferCount);
    }

    [Fact]
    public async Task GetStatsAsync_ShouldReflectDecreasedBufferCount_AfterDrain()
    {
        // Arrange
        using var collector = BuildCollector();

        for (int i = 0; i < 3; i++)
            collector.RecordTest(BuildExecution($"Test{i}"));

        collector.Drain();

        // Act
        var stats = await collector.GetStatsAsync();

        // Assert
        Assert.Equal(3, stats.TotalRecorded);
        Assert.Equal(0, stats.BufferCount);
    }
}
