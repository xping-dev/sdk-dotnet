/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Runtime.CompilerServices;

namespace SampleApp.MSTest;

/// <summary>
/// Re-runs a failing test method up to <see cref="MaxRetries"/> times, reporting only the last
/// attempt's result to the test platform.
/// </summary>
/// <remarks>
/// <para>
/// The community pattern MSTest retry helpers follow: derive from <see cref="TestMethodAttribute"/>
/// and call <c>base.ExecuteAsync</c> again for each attempt.
/// </para>
/// <para>
/// Each <c>base.ExecuteAsync</c> call builds a fresh test class instance and runs the full <c>[TestInitialize]</c> → method → <c>[TestCleanup]</c>
/// lifecycle. That is what lets Xping observe every attempt: <c>XpingTestBase</c> records one
/// execution per attempt, numbered in order, so an attempt that failed before a later one passed is
/// still visible in the session even though the build stays green.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RetryAttribute : TestMethodAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RetryAttribute"/> class.
    /// </summary>
    /// <param name="maxRetries">The maximum number of attempts, including the first one.</param>
    /// <param name="callerFilePath">Filled in by the compiler: the test's file, which MSTest 4 reports as its source.</param>
    /// <param name="callerLineNumber">Filled in by the compiler: the test's line.</param>
#pragma warning disable CA1019 // The caller info is MSTest's to read through the base class, not this attribute's to expose.
    public RetryAttribute(
        int maxRetries,
        [CallerFilePath] string callerFilePath = "",
        [CallerLineNumber] int callerLineNumber = -1)
        : base(callerFilePath, callerLineNumber) => MaxRetries = maxRetries;
#pragma warning restore CA1019

    /// <summary>
    /// Gets the maximum number of attempts, including the first one.
    /// </summary>
    public int MaxRetries { get; }

    /// <inheritdoc/>
    public override async Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
    {
        TestResult[] results = await base.ExecuteAsync(testMethod).ConfigureAwait(false);

        for (int attempt = 1; attempt < MaxRetries && HasFailed(results); attempt++)
        {
            results = await base.ExecuteAsync(testMethod).ConfigureAwait(false);
        }

        return results;
    }

    private static bool HasFailed(TestResult[] results) =>
        results.Any(result => result.Outcome == UnitTestOutcome.Failed);
}
