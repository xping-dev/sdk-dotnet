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
/// Benchmarks for end-to-end integration scenarios combining multiple SDK components.
/// Tests realistic workflows: build the execution, record it, drain the buffer.
/// </summary>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class IntegrationBenchmarks
{
    private ITestExecutionCollector? _collector;

    [GlobalSetup]
    public void Setup()
    {
        _collector = new TestExecutionCollector(Options.Create(new XpingConfiguration()));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _collector?.Dispose();
    }

    private static TestExecution Test(string className, int i, TestOutcome outcome, int durationMs) =>
        BenchmarkData.Execution(BenchmarkData.Identity(className, $"Test_{i}", 10 + i), outcome, durationMs);

    /// <summary>
    /// Baseline: Single test end-to-end (record + drain).
    /// Target: Should be minimal overhead beyond component benchmarks.
    /// </summary>
    [Benchmark]
    public void SingleTestEndToEnd()
    {
        _collector!.RecordTest(Test("SingleTests", 0, TestOutcome.Passed, 100));

        _ = _collector!.Drain();
    }

    /// <summary>
    /// Typical scenario: 10 passing tests in sequence.
    /// Validates: Batch collection efficiency, memory reuse.
    /// </summary>
    [Benchmark]
    public void TenPassingTests()
    {
        for (int i = 0; i < 10; i++)
        {
            _collector!.RecordTest(Test("PassingTests", i, TestOutcome.Passed, 50));
        }

        _ = _collector!.Drain();
    }

    /// <summary>
    /// Realistic mixed scenario: 20 tests with varied outcomes.
    /// Validates: Handling different test states, failure details.
    /// </summary>
    [Benchmark]
    public void MixedOutcomeTests()
    {
        var outcomes = new[] { TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Skipped };

        for (int i = 0; i < 20; i++)
        {
            _collector!.RecordTest(Test("MixedTests", i, outcomes[i % 3], 10 + (i * 25)));
        }

        _ = _collector!.Drain();
    }

    /// <summary>
    /// Failure scenario: Tests with full error details (message + stack trace).
    /// Validates: Failure signature cost, large payloads.
    /// </summary>
    [Benchmark]
    public void FailedTestsWithStackTraces()
    {
        for (int i = 0; i < 10; i++)
        {
            _collector!.RecordTest(Test("FailingTests", i, TestOutcome.Failed, 75));
        }

        _ = _collector!.Drain();
    }

    /// <summary>
    /// Stress scenario: 100 tests in rapid succession.
    /// Validates: Sustained throughput, no memory leaks.
    /// </summary>
    [Benchmark]
    public void RapidTestExecution()
    {
        for (int i = 0; i < 100; i++)
        {
            var outcome = i % 10 == 0 ? TestOutcome.Failed : TestOutcome.Passed;
            _collector!.RecordTest(Test("RapidTests", i, outcome, 5 + i));
        }

        _ = _collector!.Drain();
    }
}
