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
/// Concurrency stress testing benchmarks for multi-threaded scenarios.
/// Tests thread-safety and contention when parallel test workers record at once.
/// </summary>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class ConcurrencyBenchmarks
{
    private static readonly IOptions<XpingConfiguration> Configuration = Options.Create(new XpingConfiguration());

    // A test of worker <thread>, every <failEvery>th failed (0: none).
    private static TestExecution Test(string prefix, int thread, int i, int failEvery = 0) =>
        BenchmarkData.Execution(
            BenchmarkData.Identity($"{prefix}Thread{thread}Tests", $"Test_{i}", 10 + i),
            failEvery > 0 && i % failEvery == 0 ? TestOutcome.Failed : TestOutcome.Passed,
            durationMs: 5 + (i % 75));

    private static async Task RecordInParallel(
        ITestExecutionCollector collector, int threads, int testsEach, string prefix, int failEvery = 0, int drainEvery = 0)
    {
        Task[] tasks = Enumerable.Range(0, threads).Select(async thread =>
        {
            for (int i = 0; i < testsEach; i++)
            {
                collector.RecordTest(Test(prefix, thread, i, failEvery));

                if (drainEvery > 0 && i % drainEvery == drainEvery - 1)
                    _ = collector.Drain();
            }

            await Task.Yield();
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>
    /// Low parallelism: 4 threads recording simultaneously.
    /// Validates: Basic thread-safety, minimal contention.
    /// </summary>
    [Benchmark]
    public async Task LowParallelism_4Threads_100TestsEach()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        await RecordInParallel(collector, 4, 100, "Low").ConfigureAwait(false);
        _ = collector.Drain();
    }

    /// <summary>
    /// Medium parallelism: 8 threads recording simultaneously, every 10th test failed.
    /// Validates: Moderate concurrency handling, failure details built under contention.
    /// </summary>
    [Benchmark]
    public async Task MediumParallelism_8Threads_100TestsEach()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        await RecordInParallel(collector, 8, 100, "Medium", failEvery: 10).ConfigureAwait(false);
        _ = collector.Drain();
    }

    /// <summary>
    /// High parallelism: 16 threads recording simultaneously.
    /// Validates: High concurrency thread-safety, contention under pressure.
    /// </summary>
    [Benchmark]
    public async Task HighParallelism_16Threads_100TestsEach()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        await RecordInParallel(collector, 16, 100, "High").ConfigureAwait(false);
        _ = collector.Drain();
    }

    /// <summary>
    /// Extreme parallelism: 32 threads recording simultaneously.
    /// Validates: Extreme concurrency limits, system behavior under maximum pressure.
    /// </summary>
    [Benchmark]
    public async Task ExtremeParallelism_32Threads_50TestsEach()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        await RecordInParallel(collector, 32, 50, "Extreme").ConfigureAwait(false);
        _ = collector.Drain();
    }

    /// <summary>
    /// Contended drain: Multiple threads draining while others record.
    /// Validates: Drain operation thread-safety, no race conditions.
    /// </summary>
    [Benchmark]
    public async Task ContendedDrain_8Threads_DrainAfterEach10Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        await RecordInParallel(collector, 8, 50, "Drain", drainEvery: 10).ConfigureAwait(false);
        _ = collector.Drain();
    }

    /// <summary>
    /// Mixed operations: Threads recording tests while others are draining.
    /// Validates: Read/write concurrency, no blocking on drain operations.
    /// </summary>
    [Benchmark]
    public async Task MixedOperations_RecordAndDrain_12Threads()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);

        // 8 threads recording, 4 threads periodically draining
        Task[] recordTasks = Enumerable.Range(0, 8).Select(async thread =>
        {
            for (int i = 0; i < 100; i++)
            {
                collector.RecordTest(Test("Mixed", thread, i));
                await Task.Yield();
            }
        }).ToArray();

        Task[] drainTasks = Enumerable.Range(0, 4).Select(async drainer =>
        {
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(5).ConfigureAwait(false); // Stagger drains
                _ = collector.Drain();
            }
        }).ToArray();

        await Task.WhenAll(recordTasks.Concat(drainTasks)).ConfigureAwait(false);
        _ = collector.Drain();
    }

    /// <summary>
    /// Rapid short bursts: Many threads with very short test sequences.
    /// Validates: Overhead of thread coordination, minimal contention impact.
    /// </summary>
    [Benchmark]
    public async Task RapidShortBursts_20Threads_20TestsEach()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        await RecordInParallel(collector, 20, 20, "Burst").ConfigureAwait(false);
        _ = collector.Drain();
    }
}
