/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using BenchmarkDotNet.Attributes;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// The overhead of an adapter's <c>XpingContext</c> per test: the execution is built the way the
/// adapters build it (<see cref="TestExecutions.Build"/>) and recorded through the adapter's own
/// context. Each framework's class supplies its context.
/// </summary>
/// <remarks>
/// The context keeps what it records until the session is finalized, at global cleanup, so its buffer
/// grows over a run as it does over a test run.
/// </remarks>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public abstract class RealAdapterBenchmarks
{
    private readonly ObservedTest _passing = CartTests.Observed(nameof(CartTests.TotalsIncludeTax)) with
    {
        Outcome = TestOutcome.Passed,
    };

    private readonly ObservedTest _failing = CartTests.Observed(nameof(CartTests.TotalsIncludeTax)) with
    {
        Outcome = TestOutcome.Failed,
        ExceptionType = "System.InvalidOperationException",
        Message = "Test failed for demonstration",
        StackTrace = BenchmarkData.StackTrace,
        FailureSite = FailureSite.TestBody,
    };

    private readonly ObservedTest _skipped = CartTests.Observed(nameof(CartTests.TotalsIncludeTax)) with
    {
        Outcome = TestOutcome.Skipped,
        Duration = TimeSpan.Zero,
    };

    private readonly ObservedTest[] _cases =
    [
        CartTests.Observed(nameof(CartTests.Adds)) with { Arguments = [1, 2, 3], Outcome = TestOutcome.Passed },
        CartTests.Observed(nameof(CartTests.Adds)) with { Arguments = [5, 10, 15], Outcome = TestOutcome.Passed },
        CartTests.Observed(nameof(CartTests.Adds)) with { Arguments = [100, 200, 300], Outcome = TestOutcome.Passed },
    ];

    // A store of its own, so the synthetic sessions never reach the developer's real history.
    private readonly string _storePath =
        Path.Combine(Path.GetTempPath(), "xping-bench-adapter", Guid.NewGuid().ToString("N"));

    /// <summary>Shuts down any earlier context and starts the adapter's context on the given configuration.</summary>
    protected abstract void Initialize(XpingConfiguration configuration);

    /// <summary>Records an execution through the adapter's context.</summary>
    protected abstract void Record(TestExecution execution);

    /// <summary>Writes the session and shuts the adapter's context down.</summary>
    protected abstract Task EndAsync();

    [GlobalSetup]
    public void GlobalSetup() => Initialize(new XpingConfiguration { LocalStorePath = _storePath });

    [GlobalCleanup]
    public async Task GlobalCleanup()
    {
        await EndAsync().ConfigureAwait(false);

        try
        {
            if (Directory.Exists(_storePath))
                Directory.Delete(_storePath, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>A passing test without parameters: the baseline overhead of the adapter.</summary>
    [Benchmark]
    public void MinimalTestRecording() => Record(TestExecutions.Build(_passing));

    /// <summary>Ten passing tests.</summary>
    [Benchmark]
    public void BatchRecording_10Tests()
    {
        for (int i = 0; i < 10; i++)
            Record(TestExecutions.Build(_passing));
    }

    /// <summary>Three cases of a parameterized test, each with its case ID from the arguments.</summary>
    [Benchmark]
    public void ParameterizedTestRecording()
    {
        foreach (ObservedTest testCase in _cases)
            Record(TestExecutions.Build(testCase));
    }

    /// <summary>A failed test with its exception details.</summary>
    [Benchmark]
    public void FailedTestRecording_WithException() => Record(TestExecutions.Build(_failing));

    /// <summary>A skipped test.</summary>
    [Benchmark]
    public void SkippedTestRecording() => Record(TestExecutions.Build(_skipped));
}
