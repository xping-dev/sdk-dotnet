/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Services.Sessions;
using Xunit.Sdk;
using Xunit.v3;

namespace Xping.Sdk.XUnit.V3;

/// <summary>
/// xUnit v3 executor that runs test cases with Xping recording their results.
/// </summary>
internal sealed class XpingTestFrameworkExecutor(
    IXunitTestAssembly testAssembly,
    XpingExecutorServices services) : XunitTestFrameworkExecutor(testAssembly)
{
    /// <inheritdoc/>
    public override ValueTask RunTestCases(
        IReadOnlyCollection<IXunitTestCase> testCases,
        IMessageSink executionMessageSink,
        ITestFrameworkExecutionOptions executionOptions,
        CancellationToken cancellationToken)
    {
        TestBinary binary = TestBinary.Of(TestAssembly.Assembly, TestAssembly.AssemblyPath);
        XpingContext.SetTestBinary(binary);

        // Delivers each test's messages on its own flow, where TestContext names the running test and
        // its real arguments; xUnit's default reporter thread has neither (Spec 061 §4).
        // The key xunit.v3.runner.common's SetSynchronousMessageReporting writes; that package is the
        // runner's, not an extension's, so it is set by name.
        executionOptions.SetValue<bool?>("xunit.execution.SynchronousMessageReporting", true);

        var trackingSink = new XpingMessageSink(executionMessageSink, testCases, services.RetryDetector, binary);

        return base.RunTestCases(testCases, trackingSink, executionOptions, cancellationToken);
    }
}
