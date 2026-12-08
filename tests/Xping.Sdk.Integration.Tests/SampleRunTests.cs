/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Integration.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Xping.Sdk.Integration.Tests.Infrastructure;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xunit;

/// <summary>
/// Runs the samples the way a project does, on vstest and on Microsoft.Testing.Platform, and reads the
/// session each run wrote as the CLI does (Spec 061 §9).
/// </summary>
[Collection(SampleRunner.Collection)]
public sealed class SampleRunTests : IDisposable
{
    private readonly SampleRunner _runner = new();

    public void Dispose() => _runner.Dispose();

    // A pass, a thrown exception, and a test its framework stops for overrunning a 500 ms budget.
    [Theory]
    [InlineData("SampleApp.NUnit", TestRunner.MtpDotnetTest, "PassingTestIsTracked")]
    [InlineData("SampleApp.NUnit", TestRunner.MtpExecutable, "PassingTestIsTracked")]
    [InlineData("SampleApp.MSTest", TestRunner.MtpDotnetTest, "Add_TwoNumbers_ReturnsSum")]
    [InlineData("SampleApp.MSTest", TestRunner.MtpExecutable, "Add_TwoNumbers_ReturnsSum")]
    [InlineData("SampleApp.XUnitV3", TestRunner.MtpDotnetTest, "PassingTestIsTracked")]
    [InlineData("SampleApp.XUnitV3", TestRunner.MtpExecutable, "PassingTestIsTracked")]
    public async Task OnTheTestingPlatformEveryTestIsWrittenToTheStore(string sample, TestRunner runner, string passing)
    {
        const string Throwing = "ThrowingTestIsTracked";
        const string TimingOut = "TimeoutTest_UnresponsiveDependency_AwaitsForever";
        string[] tests = [passing, Throwing, TimingOut];

        // FullyQualifiedName rather than Name: MSTest matches Name against the display name, which
        // [TestMethod("…")] replaces.
        string filter = string.Join("|", tests.Select(test => $"FullyQualifiedName~.{test}"));

        (int exitCode, string output) = await _runner
            .RunAsync(sample, runner, filter, SampleRunner.Defaults)
            .ConfigureAwait(true);

        // Microsoft.Testing.Platform's exit code for "at least one test failed": the run's own
        // failures, and nothing from Xping.
        exitCode.Should().Be(2, "Output:\n{0}", output);

        TestSession session = _runner.ReadStoredSession();
        session.Producer.Name.Should().Be(SessionProducer.SdkDotnet);
        session.State.Should().Be(TestSessionState.Complete, "the run ended normally. Output:\n{0}", output);

        Dictionary<string, TestExecution> executions = session.Executions.ToDictionary(SampleRunner.MethodName);
        executions.Keys.Should().BeEquivalentTo(tests, "Output:\n{0}", output);

        executions[passing].Outcome.Should().Be(TestOutcome.Passed);

        TestExecution failed = executions[Throwing];
        failed.Outcome.Should().Be(TestOutcome.Failed);
        failed.Failure!.ExceptionType.Should().Be(typeof(InvalidOperationException).FullName);
        failed.Failure.Message.Should().Contain("This is a test exception for tracking purposes.");
        failed.Failure.StackTrace.Should().Contain(Throwing);

        TestExecution timedOut = executions[TimingOut];
        timedOut.Outcome.Should().Be(TestOutcome.Timeout);
        timedOut.Duration.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(450));

        // Every execution names the binary it ran from: the sample's assembly, and the folder's target.
        session.Executions.Should().OnlyContain(e => e.Identity.Assembly == sample && e.Target != null);
    }

    // With no [AssemblyCleanup] nothing reports the end of the run, so the safety net writes what was
    // recorded as a partial session. On vstest the host may be killed 100 ms after the run (#126);
    // a local write fits in that window, and Microsoft.Testing.Platform lets the handler finish.
    [Theory]
    [InlineData(TestRunner.VsTest)]
    [InlineData(TestRunner.MtpDotnetTest)]
    [InlineData(TestRunner.MtpExecutable)]
    public async Task MSTestWithoutAssemblyCleanup_SafetyNetWritesAPartialSession(TestRunner runner)
    {
        (int exitCode, string output) = await _runner
            .RunAsync("SampleApp.MSTest", runner, "FullyQualifiedName~.Add_TwoNumbers_ReturnsSum", SampleRunner.Defaults, "XpingSkipAssemblyCleanup=true")
            .ConfigureAwait(true);

        exitCode.Should().Be(0, "Output:\n{0}", output);

        TestSession session = _runner.ReadStoredSession();
        session.State.Should().Be(TestSessionState.Partial, "only the safety net ended it. Output:\n{0}", output);
        session.Executions.Select(SampleRunner.MethodName).Should().Equal(["Add_TwoNumbers_ReturnsSum"], "Output:\n{0}", output);
    }

    // The three-row theory of each sample: every row is its own case. NUnit, MSTest and xUnit v2 hand
    // over the real arguments (Spec 002 §5.2). xUnit v3 runs InlineData rows as one delay-enumerated
    // case on both runners, and its sink never sees the row's arguments, so the case comes from the
    // display name and says so (Spec 061 §4).
    [Theory]
    [InlineData("SampleApp.NUnit", TestRunner.VsTest, "ParameterizedTestIsTracked", CaseIdSource.Producer)]
    [InlineData("SampleApp.NUnit", TestRunner.MtpExecutable, "ParameterizedTestIsTracked", CaseIdSource.Producer)]
    [InlineData("SampleApp.MSTest", TestRunner.VsTest, "Add_MultipleInputs_ReturnsExpectedSum", CaseIdSource.Producer)]
    [InlineData("SampleApp.MSTest", TestRunner.MtpExecutable, "Add_MultipleInputs_ReturnsExpectedSum", CaseIdSource.Producer)]
    [InlineData("SampleApp.XUnit", TestRunner.VsTest, "ParameterizedTestIsTracked", CaseIdSource.Producer)]
    [InlineData("SampleApp.XUnitV3", TestRunner.VsTest, "ParameterizedTestIsTracked", CaseIdSource.DisplayName)]
    [InlineData("SampleApp.XUnitV3", TestRunner.MtpExecutable, "ParameterizedTestIsTracked", CaseIdSource.DisplayName)]
    public async Task EachRowOfAParameterizedTestIsItsOwnCase(string sample, TestRunner runner, string theory, CaseIdSource source)
    {
        (int exitCode, string output) = await _runner
            .RunAsync(sample, runner, $"FullyQualifiedName~.{theory}", SampleRunner.Defaults)
            .ConfigureAwait(true);

        exitCode.Should().Be(0, "Output:\n{0}", output);

        IReadOnlyList<TestExecution> cases = _runner.ReadStoredSession().Executions;

        cases.Should().HaveCount(3, "Output:\n{0}", output);
        cases.Should().OnlyContain(e => e.Identity.CaseId != null && e.Identity.CaseIdSource == source);
        cases.Select(e => e.Identity.Key).Should().OnlyHaveUniqueItems();
    }
}
