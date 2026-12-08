/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Collector.Internals;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// Memory pressure and leak detection benchmarks.
/// Tests memory allocation patterns, GC behavior, and long-term stability.
/// </summary>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class MemoryPressureBenchmarks
{
    private static readonly IOptions<XpingConfiguration> Configuration = Options.Create(new XpingConfiguration());

    // Records <count> passing tests, draining every <drainEvery> (0: only at the end).
    private static void RecordPassing(ITestExecutionCollector collector, string prefix, int count, int drainEvery)
    {
        for (int i = 0; i < count; i++)
        {
            collector.RecordTest(BenchmarkData.Test(i, failEvery: 0, prefix));

            if (drainEvery > 0 && i % drainEvery == drainEvery - 1)
                _ = collector.Drain();
        }

        _ = collector.Drain();
    }

    /// <summary>
    /// Large batch: 10,000 tests in a single session.
    /// Validates: Memory efficiency at scale, no excessive allocations.
    /// </summary>
    [Benchmark]
    public void LargeBatch_10000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        RecordPassing(collector, "Large", 10000, drainEvery: 1000);
    }

    /// <summary>
    /// Very large batch: 25,000 tests to stress memory management.
    /// Validates: Scalability to very large test suites, memory growth patterns.
    /// </summary>
    [Benchmark]
    public void VeryLargeBatch_25000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        RecordPassing(collector, "XLarge", 25000, drainEvery: 1000);
    }

    /// <summary>
    /// Complex objects: long names, inherited tests, parameterized cases and long failures.
    /// Validates: Memory handling of complex test data, string allocations.
    /// </summary>
    [Benchmark]
    public void ComplexObjects_1000TestsWithLargeData()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);

        for (int i = 0; i < 1000; i++)
        {
            TestOutcome outcome = i % 5 == 0 ? TestOutcome.Failed : TestOutcome.Passed;

            TestIdentity identity = new TestIdentityBuilder()
                .WithFullyQualifiedName($"Memory.Complex.LongNamespace.SubNamespace.ComplexTestClass_{i % 10}.ComplexTestMethod_{i}")
                .WithConcreteClass($"Memory.Complex.LongNamespace.SubNamespace.DerivedComplexTestClass_{i % 10}")
                .WithCaseArguments([i, $"argument-{i}", i % 2 == 0, 3.25m])
                .WithDisplayName($"Complex Test with Long Display Name {i}")
                .WithAssembly(BenchmarkData.Assembly)
                .WithSource($"tests/Bench.Tests/LongNamespace/SubNamespace/ComplexTestClass_{i % 10}.cs", 100 + i)
                .Build();

            collector.RecordTest(BenchmarkData.Execution(
                identity,
                outcome,
                50 + (i % 250),
                $"Complex failure scenario with detailed error message for test {i}. This includes multiple lines of error context and diagnostic information."));

            if (i % 100 == 99)
                _ = collector.Drain();
        }

        _ = collector.Drain();
    }

    /// <summary>
    /// Repeated cycles: Many create/dispose cycles to detect memory leaks.
    /// Validates: Proper cleanup, no memory accumulation over time.
    /// </summary>
    [Benchmark]
    public void RepeatedCycles_50Cycles_200TestsEach()
    {
        for (int cycle = 0; cycle < 50; cycle++)
        {
            using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
            RecordPassing(collector, $"Cycle{cycle}", 200, drainEvery: 0);
        }
    }

    /// <summary>
    /// Allocation stress: Rapid object creation to stress GC.
    /// Validates: GC efficiency, allocation rate handling.
    /// </summary>
    [Benchmark]
    public void AllocationStress_5000RapidTests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);
        RecordPassing(collector, "Allocation", 5000, drainEvery: 0);
    }

    /// <summary>
    /// String-heavy workload: Tests with extensive string data.
    /// Validates: Large string handling, LOH allocations.
    /// </summary>
    [Benchmark]
    public void StringHeavyWorkload_2000Tests()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);

        for (int i = 0; i < 2000; i++)
        {
            var longString = new string('X', 1000); // 1KB string
            TestOutcome outcome = i % 10 == 0 ? TestOutcome.Failed : TestOutcome.Passed;

            TestIdentity identity = BenchmarkData.Identity("StringTests", $"Test{i}_{longString.Substring(0, 50)}", 10 + i);
            RecordStringHeavy(collector, identity, outcome, 10 + (i % 140), longString, i);

            if (i % 200 == 199)
                _ = collector.Drain();
        }

        _ = collector.Drain();
    }

    private static void RecordStringHeavy(
        ITestExecutionCollector collector, TestIdentity identity, TestOutcome outcome, int durationMs, string longString, int i)
    {
        var builder = new TestExecutionBuilder()
            .WithIdentity(identity)
            .WithTarget(BenchmarkData.Target)
            .WithOutcome(outcome)
            .WithStartedAt(BenchmarkData.StartedAt)
            .WithDuration(TimeSpan.FromMilliseconds(durationMs));

        if (outcome == TestOutcome.Failed)
        {
            builder
                .WithException(
                    "System.InvalidOperationException",
                    $"Error: {longString}",
                    $"   at Bench.Tests.StringTests.Test{i}() in /home/runner/work/shop/shop/tests/Bench.Tests/StringTests.cs:line {i}\n{BenchmarkData.StackTrace}")
                .WithFailureSite(FailureSite.TestBody);
        }

        collector.RecordTest(builder.Build());
    }

    /// <summary>
    /// Concurrent memory pressure: Multiple threads with heavy allocations.
    /// Validates: Concurrent GC handling, memory pressure under parallelism.
    /// </summary>
    [Benchmark]
    public async Task ConcurrentMemoryPressure_8Threads_500TestsEach()
    {
        using ITestExecutionCollector collector = new TestExecutionCollector(Configuration);

        Task[] tasks = Enumerable.Range(0, 8).Select(async thread =>
        {
            for (int i = 0; i < 500; i++)
            {
                collector.RecordTest(BenchmarkData.Test(i, failEvery: 20, $"Thread{thread}Tests"));
            }

            await Task.Yield();
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        _ = collector.Drain();
    }
}
