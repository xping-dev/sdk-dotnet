/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Collector.Internals;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// Stress and load testing benchmarks for sustained high-volume scenarios.
/// Tests system behavior under continuous load, memory stability, and resource management.
/// </summary>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class StressTestBenchmarks
{
    private static readonly IOptions<XpingConfiguration> Configuration = Options.Create(new XpingConfiguration());

    // Records <count> tests, every <failEvery>th failed (0: none), draining every <drainEvery>.
    private static void Record(ITestExecutionCollector collector, string prefix, int count, int failEvery, int drainEvery = 0)
    {
        for (int i = 0; i < count; i++)
        {
            collector.RecordTest(BenchmarkData.Test(i, failEvery, prefix));

            if (drainEvery > 0 && i % drainEvery == drainEvery - 1)
                _ = collector.Drain();
        }

        _ = collector.Drain();
    }

    /// <summary>
    /// Sustained load: 1,000 tests continuously, every 10th failed.
    /// Validates: No degradation over time, memory stability, consistent performance.
    /// </summary>
    [Benchmark]
    public void SustainedLoad_1000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        Record(collector, "Sustained", 1000, failEvery: 10, drainEvery: 100);
    }

    /// <summary>
    /// High-volume load: 5,000 tests, every 20th failed.
    /// Validates: Scalability to large test suites, memory efficiency at scale.
    /// </summary>
    [Benchmark]
    public void HighVolumeLoad_5000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        Record(collector, "HighVolume", 5000, failEvery: 20, drainEvery: 500);
    }

    /// <summary>
    /// Burst load: Rapid fire 2,000 tests with minimal delay.
    /// Validates: Peak throughput handling, buffer management under pressure.
    /// </summary>
    [Benchmark]
    public void BurstLoad_2000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        Record(collector, "Burst", 2000, failEvery: 0);
    }

    /// <summary>
    /// Mixed workload: fast tests, slow parameterized cases and failures.
    /// Validates: Real-world scenario handling, no bottlenecks with diverse test patterns.
    /// </summary>
    [Benchmark]
    public void MixedWorkload_1500Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);

        for (int i = 0; i < 1500; i++)
        {
            bool isTheoryCase = i % 5 == 0;
            TestOutcome outcome = i % 15 == 0 ? TestOutcome.Failed : TestOutcome.Passed;

            TestIdentity identity = isTheoryCase
                ? BenchmarkData.Identity("PricingTests", "Discounts", 64, [i, i * 2, "EUR"])
                : BenchmarkData.Identity("SimpleTests" + (i / 25), $"Test_{i}", 10 + i % 25);

            collector.RecordTest(BenchmarkData.Execution(identity, outcome, isTheoryCase ? 100 + (i % 400) : 5 + (i % 45)));

            if (i % 150 == 149)
                _ = collector.Drain();
        }

        _ = collector.Drain();
    }

    /// <summary>
    /// Memory stability: Repeated cycles to detect memory leaks.
    /// Validates: No memory accumulation, proper disposal, GC behavior.
    /// </summary>
    [Benchmark]
    public void MemoryStability_10Cycles_100TestsEach()
    {
        for (int cycle = 0; cycle < 10; cycle++)
        {
            using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
            Record(collector, $"Cycle{cycle}", 100, failEvery: 0);
        }
    }

    /// <summary>
    /// Continuous pressure: Back-to-back test recording without pauses.
    /// Validates: Sustained throughput, no performance degradation over time.
    /// </summary>
    [Benchmark]
    public void ContinuousPressure_3000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        Record(collector, "Continuous", 3000, failEvery: 0);
    }
}
