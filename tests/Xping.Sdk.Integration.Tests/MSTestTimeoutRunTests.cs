/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Integration.Tests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Xping.Sdk.Integration.Tests.Infrastructure;
using Xping.Session.Models.Executions;
using Xunit;

/// <summary>
/// Runs the MSTest sample's <c>[Timeout]</c> tests on vstest and checks how the stored session records
/// them. What MSTest hands <c>[TestCleanup]</c> for a timed-out test (InProgress for an abandoned test,
/// Failed or Passed for a cooperative one, never a cancelled token) can't be mocked faithfully (#289).
/// <see cref="SampleRunTests"/> covers the plain timeout on Microsoft.Testing.Platform.
/// </summary>
[Collection(SampleRunner.Collection)]
public sealed class MSTestTimeoutRunTests : IDisposable
{
    private readonly SampleRunner _runner = new();

    public void Dispose() => _runner.Dispose();

    [Fact]
    public async Task EachKindOfTimeoutIsRecordedAsMSTestReportsIt()
    {
        (int exitCode, string output) = await _runner
            .RunAsync("SampleApp.MSTest", TestRunner.VsTest, "TestCategory=Timeout", SampleRunner.Defaults)
            .ConfigureAwait(true);

        exitCode.Should().NotBe(0, "MSTest fails a timed-out test. Output:\n{0}", output);

        Dictionary<string, TestExecution> executions = _runner.ReadStoredExecutions();

        executions.Keys.Should().BeEquivalentTo(
            [
                "TimeoutTest_UnresponsiveDependency_BlocksForever",
                "TimeoutTest_UnresponsiveDependency_AwaitsForever",
                "CooperativeTimeoutTest_ObservesToken",
                "CooperativeTimeoutTest_IgnoresToken",
            ],
            "Output:\n{0}", output);

        foreach (string name in new[] { "TimeoutTest_UnresponsiveDependency_BlocksForever", "TimeoutTest_UnresponsiveDependency_AwaitsForever" })
        {
            TestExecution execution = executions[name];
            execution.Outcome.Should().Be(TestOutcome.Timeout, name);
            execution.TimeoutBudget.Should().Be(TimeoutBudget.Declared(TimeSpan.FromMilliseconds(500)), name);

            // MSTest's clock also covers [TestInitialize] up to where the SDK starts timing, so the
            // duration sits just under the budget. The margin absorbs that and a slow agent.
            execution.Duration.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(400), name);
        }

        // MSTest 4 reports a cooperative timeout whose test observed the cancelled token as a timeout.
        // One that ignores the token still reaches cleanup looking like a pass (known limitation).
        executions["CooperativeTimeoutTest_ObservesToken"].Outcome.Should().Be(TestOutcome.Timeout);
        executions["CooperativeTimeoutTest_IgnoresToken"].Outcome.Should().Be(TestOutcome.Passed);
    }
}
