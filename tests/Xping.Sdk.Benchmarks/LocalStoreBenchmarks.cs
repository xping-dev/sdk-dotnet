/*
 * © 2026 Xping.io. All Rights Reserved.
 * This file is part of the Xping SDK.
 *
 * License: [MIT]
 */

using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Store;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// Benchmarks for the local session store.
/// </summary>
/// <remarks>
/// <para>
/// The store's cost is paid once per test run, during finalization, after the last test has
/// finished. Nothing here runs on the per-test hot path: executions are buffered as they are
/// recorded and the session is built from them once, at the end.
/// </para>
/// <para>
/// The method names and the payload (2,000 executions, every 20th failed, durations of 10 to 509 ms,
/// distinct names <c>Namespace.Class.Test_{i}</c> in <c>Namespace.Tests</c>) are those of the
/// benchmark before Spec 061, so the two can be compared run for run.
/// </para>
/// </remarks>
[MemoryDiagnoser]
public class LocalStoreBenchmarks
{
    private string _root = string.Empty;
    private LocalSessionStore _store = null!;
    private List<TestExecution> _executions2000 = null!;
    private TestSession _session2000 = null!;
    private TestSession _session200 = null!;

    [GlobalSetup]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "xping-bench", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        _store = LocalSessionStore.Open(NullLogger.Instance, startDirectory: null, storePath: _root);

        _executions2000 = Enumerable.Range(0, 2000).Select(BuildExecution).ToList();

        _session2000 = BuildSession(2000);
        _session200 = BuildSession(200);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static TestExecution BuildExecution(int i) =>
        new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithAssembly("Namespace.Tests")
                .WithFullyQualifiedName($"Namespace.Class.Test_{i}")
                .WithDisplayName($"Test_{i}")
                .Build())
            .WithTarget("net8.0")
            .WithOutcome(i % 20 == 0 ? TestOutcome.Failed : TestOutcome.Passed)
            .WithStartedAt(BenchmarkData.StartedAt)
            .WithDuration(TimeSpan.FromMilliseconds(10 + (i % 500)))
            .Build();

    private static TestSession BuildSession(int count) =>
        BenchmarkData.Session(Enumerable.Range(0, count).Select(BuildExecution).ToList(), DateTime.UtcNow);

    /// <summary>
    /// Assembling the session from drained executions: the only work that touches per-execution
    /// data, performed once per run.
    /// </summary>
    [Benchmark]
    public int BuildSession_2000() =>
        BenchmarkData.Session(_executions2000, BenchmarkData.StartedAt).Executions.Count;

    /// <summary>Full write path for a 2,000-test run: serialize, gzip, write, rotate.</summary>
    [Benchmark]
    public bool WriteRun_2000Tests() => _store.Write(_session2000);

    /// <summary>Full write path for a more typical 200-test suite.</summary>
    [Benchmark]
    public bool WriteRun_200Tests() => _store.Write(_session200);
}
