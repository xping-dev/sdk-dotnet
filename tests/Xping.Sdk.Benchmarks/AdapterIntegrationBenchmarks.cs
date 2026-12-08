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
/// Benchmarks for adapter-specific integration patterns.
/// Simulates the executions the NUnit, xUnit and MSTest adapters record.
/// </summary>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class AdapterIntegrationBenchmarks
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

    /// <summary>
    /// NUnit pattern: tests declared on an abstract fixture and run on a derived one.
    /// Validates: the concrete class in the identity key.
    /// </summary>
    [Benchmark]
    public void NUnitPatternWithInheritedFixture()
    {
        for (int i = 0; i < 20; i++)
        {
            TestIdentity identity = new TestIdentityBuilder()
                .WithFullyQualifiedName($"NUnit.Tests.RepositoryContract.TestMethod{i}")
                .WithConcreteClass(i % 2 == 0 ? "NUnit.Tests.SqlRepositoryTests" : "NUnit.Tests.InMemoryRepositoryTests")
                .WithAssembly(BenchmarkData.Assembly)
                .WithSource("tests/Bench.Tests/RepositoryContract.cs", 20 + i)
                .Build();

            var outcome = i % 5 == 0 ? TestOutcome.Failed : TestOutcome.Passed;
            _collector!.RecordTest(BenchmarkData.Execution(identity, outcome, 50 + (i * 7)));
        }

        _ = _collector!.Drain();
    }

    /// <summary>
    /// xUnit pattern: Theory tests with data-driven parameters.
    /// Validates: the case ID computed from the real arguments.
    /// </summary>
    [Benchmark]
    public void XUnitTheoryPattern()
    {
        // 3 theory tests, each with 5 parameter sets
        for (int testIdx = 0; testIdx < 3; testIdx++)
        {
            for (int paramSet = 0; paramSet < 5; paramSet++)
            {
                TestIdentity identity = BenchmarkData.Identity(
                    "TheoryClass", $"TheoryMethod{testIdx}", 30 + testIdx * 10, [paramSet, $"param{paramSet}", paramSet * 1.5]);

                var outcome = (testIdx + paramSet) % 7 == 0 ? TestOutcome.Failed : TestOutcome.Passed;
                _collector!.RecordTest(BenchmarkData.Execution(identity, outcome, 20 + paramSet * 15));
            }
        }

        _ = _collector!.Drain();
    }

    /// <summary>
    /// MSTest pattern: tests with a declared [Timeout] and a source location.
    /// Validates: the timeout budget the adapter records.
    /// </summary>
    [Benchmark]
    public void MSTestPatternWithTimeout()
    {
        for (int i = 0; i < 15; i++)
        {
            TestExecution execution = new TestExecutionBuilder()
                .WithIdentity(BenchmarkData.Identity("UnitTestClass", $"TestMethod{i}", 42 + i))
                .WithTarget(BenchmarkData.Target)
                .WithOutcome(i % 6 == 0 ? TestOutcome.Timeout : TestOutcome.Passed)
                .WithStartedAt(BenchmarkData.StartedAt)
                .WithDuration(TimeSpan.FromMilliseconds(30 + i * 8))
                .WithTimeoutBudget(TimeoutBudget.Declared(TimeSpan.FromMilliseconds(500)))
                .Build();

            _collector!.RecordTest(execution);
        }

        _ = _collector!.Drain();
    }

    /// <summary>
    /// Parallel adapter scenario: Multiple test adapters running concurrently.
    /// Validates: Thread-safety, concurrent collection handling.
    /// </summary>
    [Benchmark]
    public async Task ParallelAdapterExecution()
    {
        var tasks = new List<Task>();

        // Simulate 3 adapters running in parallel
        for (int adapterId = 0; adapterId < 3; adapterId++)
        {
            int capturedId = adapterId;
            tasks.Add(Task.Run(async () =>
            {
                for (int i = 0; i < 10; i++)
                {
                    _collector!.RecordTest(BenchmarkData.Execution(
                        BenchmarkData.Identity($"Adapter{capturedId}Tests", $"Test_{i}", 10 + i), TestOutcome.Passed, 10 + i * 4));
                }

                await Task.Delay(10).ConfigureAwait(false);
            }));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        _ = _collector!.Drain();
    }

    /// <summary>
    /// Retry scenario: tests a framework retry attribute ran again.
    /// Validates: the attempt the adapter records for a retry.
    /// </summary>
    [Benchmark]
    public void TestsWithRetryMetadata()
    {
        for (int i = 0; i < 10; i++)
        {
            bool isFlaky = i % 3 == 0;
            int attempt = isFlaky ? (i % 3) + 1 : 1;
            var outcome = isFlaky && i % 2 != 0 ? TestOutcome.Failed : TestOutcome.Passed;

            var builder = new TestExecutionBuilder()
                .WithIdentity(BenchmarkData.Identity("RetryTests", $"Test_{i}", 10 + i))
                .WithTarget(BenchmarkData.Target)
                .WithOutcome(outcome)
                .WithStartedAt(BenchmarkData.StartedAt)
                .WithDuration(TimeSpan.FromMilliseconds(50 + i * 10));

            if (attempt > 1)
                builder.WithAttempt(attempt, AttemptOrigin.FrameworkRetry, "RetryFact");

            if (outcome == TestOutcome.Failed)
                builder.WithException(BenchmarkData.ExceptionType, "Flaky failure", BenchmarkData.StackTrace);

            _collector!.RecordTest(builder.Build());
        }

        _ = _collector!.Drain();
    }
}
