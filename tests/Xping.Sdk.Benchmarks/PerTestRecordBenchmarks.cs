/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Extensions;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// The SDK's cost per test, as the adapters pay it after each test: build the execution from what the
/// framework reported (<see cref="TestExecutions.Build"/>: the declaring name, the fingerprint
/// attribute, the case, the source from the PDB, the failure signature), then buffer it.
/// </summary>
/// <remarks>
/// Each iteration records <see cref="Invocations"/> tests and the buffer is drained after it, outside
/// the measurement, so it never grows past one iteration's worth.
/// </remarks>
[MemoryDiagnoser]
[InvocationCount(Invocations)]
public class PerTestRecordBenchmarks
{
    private const int Invocations = 50_000;

    private ServiceProvider _services = null!;
    private ITestExecutionCollector _collector = null!;
    private ObservedTest _passing = null!;
    private ObservedTest _failing = null!;
    private ObservedTest _theoryCase = null!;

    [GlobalSetup]
    public void Setup()
    {
        _services = new ServiceCollection()
            .Configure<XpingConfiguration>(_ => { })
            .AddXpingCollectors()
            .BuildServiceProvider();
        _collector = _services.GetRequiredService<ITestExecutionCollector>();

        _passing = CartTests.Observed(nameof(CartTests.TotalsIncludeTax)) with
        {
            Outcome = TestOutcome.Passed,
        };

        _failing = CartTests.Observed(nameof(CartTests.TotalsIncludeTax)) with
        {
            Outcome = TestOutcome.Failed,
            ExceptionType = BenchmarkData.ExceptionType,
            Message = "Assert.Equal() Failure: Values differ\nExpected: 42\nActual:   0",
            StackTrace = BenchmarkData.StackTrace,
            FailureSite = FailureSite.TestBody,
        };

        _theoryCase = CartTests.Observed(nameof(CartTests.Adds)) with
        {
            Outcome = TestOutcome.Passed,
            Arguments = [2, 3, 5],
            DisplayName = "Adds(a: 2, b: 3, expected: 5)",
        };
    }

    [IterationCleanup]
    public void Drain() => _ = _collector.Drain();

    [GlobalCleanup]
    public void Cleanup() => _services.Dispose();

    /// <summary>A passing test without parameters.</summary>
    [Benchmark(Baseline = true)]
    public void RecordPassingTest() => _collector.RecordTest(TestExecutions.Build(_passing));

    /// <summary>A failed assertion: exception type, message, a ten-frame stack trace and its signature.</summary>
    [Benchmark]
    public void RecordFailedTest() => _collector.RecordTest(TestExecutions.Build(_failing));

    /// <summary>One case of a parameterized test: the case ID is computed from three int arguments.</summary>
    [Benchmark]
    public void RecordTheoryCase() => _collector.RecordTest(TestExecutions.Build(_theoryCase));
}
