/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.XUnit.Retry;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Xping.Sdk.XUnit;

/// <summary>
/// Custom xUnit test framework executor that wraps test execution with Xping tracking.
/// Intercepts test execution messages and records them via XpingMessageSink.
/// </summary>
internal sealed class XpingTestFrameworkExecutor(
    AssemblyName assemblyName,
    ISourceInformationProvider sourceInformationProvider,
    IMessageSink diagnosticMessageSink,
    IRetryDetector<ITest> retryDetector) : XunitTestFrameworkExecutor(
        assemblyName,
        sourceInformationProvider,
        diagnosticMessageSink)
{
    /// <summary>
    /// Runs test cases with Xping tracking enabled.
    /// </summary>
    /// <param name="testCases">The test cases to run.</param>
    /// <param name="executionMessageSink">The execution message sink.</param>
    /// <param name="executionOptions">The execution options.</param>
    protected override void RunTestCases(
        IEnumerable<IXunitTestCase> testCases,
        IMessageSink executionMessageSink,
        ITestFrameworkExecutionOptions executionOptions)
    {
        // xUnit reports the assembly's original path (its local code base), never a shadow copy.
        TestBinary binary = TestBinary.Of(
            ((IReflectionAssemblyInfo)AssemblyInfo).Assembly, AssemblyInfo.AssemblyPath);
        XpingContext.SetTestBinary(binary);

        var trackingSink = new XpingMessageSink(executionMessageSink, retryDetector, binary);

        // Retry libraries discard the messages of the attempts they retry, so those attempts are
        // invisible to any message sink. Wrapping such a test case lets Xping observe its retry loop
        // from the inside; every other test case is passed through untouched.
        // Materialized so that a re-enumeration downstream cannot hand out a second set of wrappers,
        // each with its own attempt counter, for the same test cases.
        List<IXunitTestCase> trackedTestCases = [.. testCases
            .Select(testCase => (IXunitTestCase?)XpingRetryTestCase.TryWrap(testCase, trackingSink) ?? testCase)];

        base.RunTestCases(trackedTestCases, trackingSink, executionOptions);
    }
}
