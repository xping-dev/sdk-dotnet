/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Services.Sessions;

namespace Xping.Sdk.MSTest;

/// <summary>
/// Records every test in the assembly without a base class: call these from your own
/// <c>[GlobalTestInitialize]</c> and <c>[GlobalTestCleanup]</c> methods (MSTest 3.10 and later).
/// </summary>
/// <example>
/// <code>
/// [TestClass]
/// public static class XpingHooks
/// {
///     [GlobalTestInitialize]
///     public static void Start(TestContext context) => XpingTestHooks.TestStarting(context);
///
///     [GlobalTestCleanup]
///     public static void Finish(TestContext context) => XpingTestHooks.TestFinished(context);
/// }
/// </code>
/// </example>
/// <remarks>
/// A class that inherits <see cref="XpingTestBase"/> is recorded by the base class, and these hooks
/// leave it alone, so a test is never recorded twice.
/// </remarks>
public static class XpingTestHooks
{
    // Each test gets its own TestContext, so it carries the test's start time. A weak table, so a
    // test that never reaches cleanup leaves nothing behind.
    private static readonly ConditionalWeakTable<TestContext, Started> StartedTests = new();

    // Test classes by MSTest's name for them (nested types joined with '+', as Type.GetType takes them).
    private static readonly ConcurrentDictionary<string, Type?> Classes = new(StringComparer.Ordinal);

    /// <summary>Starts timing a test. Call it from a <c>[GlobalTestInitialize]</c> method.</summary>
    /// <param name="context">The test's context, as MSTest passes it.</param>
    public static void TestStarting(TestContext context)
    {
        if (context is null)
            throw new ArgumentNullException(nameof(context));

        XpingBaseServices? services;
        try
        {
            services = XpingContext.StartBaseServices(context.WriteLine);
        }
        catch (XpingConfigurationException ex)
        {
            // Throwing here fails only this test, and MSTest goes on with the rest; strict mode wants
            // the run stopped, as XpingTestBase does.
            Environment.FailFast($"[Xping] Strict mode configuration error: {ex.Message}", ex);
            return;
        }

        Type? testClass = ClassOf(context);
        if (services is null || testClass is null || typeof(XpingTestBase).IsAssignableFrom(testClass))
            return;

        try
        {
            // Before the body runs, so the store is found before a test can change the process state
            // it is found from.
            XpingContext.SetTestBinary(TestBinary.Of(testClass.Assembly));
        }
        catch
        {
            // Swallow exceptions to avoid interfering with test execution
        }

        // MSTest makes a context per test; removed first in case a runner ever hands one out twice.
        StartedTests.Remove(context);
        StartedTests.Add(context, new Started(services, testClass, DateTime.UtcNow, Stopwatch.GetTimestamp()));
    }

    /// <summary>Records the test that just ran. Call it from a <c>[GlobalTestCleanup]</c> method.</summary>
    /// <param name="context">The test's context, as MSTest passes it.</param>
    public static void TestFinished(TestContext context)
    {
        if (context is null)
            throw new ArgumentNullException(nameof(context));

        if (!StartedTests.TryGetValue(context, out Started? started))
            return;

        StartedTests.Remove(context);
        long elapsed = Stopwatch.GetTimestamp() - started.Timestamp;
        var duration = TimeSpan.FromTicks(elapsed * TimeSpan.TicksPerSecond / Stopwatch.Frequency);

        try
        {
            XpingContext.RecordTest(XpingTestBase.CreateTestExecution(
                started.Services, context, started.TestClass, TestBinary.Of(started.TestClass.Assembly), started.StartTime, duration));
        }
        catch
        {
            // Swallow exceptions to avoid interfering with test execution
        }
    }

    // MSTest names the class but not its assembly. The test assembly is loaded by the time a test of it
    // runs, so the loaded assemblies are searched once per class.
    private static Type? ClassOf(TestContext context) =>
        context.FullyQualifiedTestClassName is { Length: > 0 } name
            ? Classes.GetOrAdd(name, static n => AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(n, throwOnError: false))
                .FirstOrDefault(type => type is not null))
            : null;

    private sealed class Started(XpingBaseServices services, Type testClass, DateTime startTime, long timestamp)
    {
        public XpingBaseServices Services { get; } = services;

        public Type TestClass { get; } = testClass;

        public DateTime StartTime { get; } = startTime;

        public long Timestamp { get; } = timestamp;
    }
}
