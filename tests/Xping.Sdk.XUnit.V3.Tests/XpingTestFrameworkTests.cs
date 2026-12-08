/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.XUnit.V3.Probe;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xunit.Sdk;

namespace Xping.Sdk.XUnit.V3.Tests;

/// <summary>
/// Runs the probe assembly through a real xUnit v3 pipeline with <see cref="XpingTestFramework"/>, and
/// checks what the session it stored says about each test.
/// </summary>
[Collection(XpingContextCollection.Name)]
public sealed class XpingTestFrameworkTests(WholeProbeRun probe) : IClassFixture<WholeProbeRun>
{
    private readonly ProbeRun _run = probe.Run;

    [Theory]
    [InlineData("OutcomeTests.Passes", TestOutcome.Passed)]
    [InlineData("OutcomeTests.FailsAnAssertion", TestOutcome.Failed)]
    [InlineData("OutcomeTests.Throws", TestOutcome.Failed)]
    [InlineData("OutcomeTests.TimesOut", TestOutcome.Timeout)]
    [InlineData("OutcomeTests.SkippedStatically", TestOutcome.Skipped)]
    [InlineData("OutcomeTests.SkippedWhileRunning", TestOutcome.Skipped)]
    [InlineData("ClassFixtureTests.NeedsTheFixture", TestOutcome.Failed)]
    [InlineData("CollectionFixtureTests.NeedsTheCollection", TestOutcome.Failed)]
    public void EveryTestThatRanIsRecordedWithItsOutcome(string test, TestOutcome outcome)
    {
        Assert.Equal(outcome, _run.Execution(test).Outcome);
    }

    [Fact]
    public void AnExplicitTestTheRunLeftOutIsNotRecorded()
    {
        Assert.DoesNotContain(_run.Executions.Keys, name => name.Contains("RunsOnlyWhenAskedFor", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSessionIsACompleteSessionOfTheDotnetSdk()
    {
        Assert.Equal(TestSessionState.Complete, _run.Session.State);
        Assert.Equal(SessionProducer.SdkDotnet, _run.Session.Producer.Name);
        Assert.False(string.IsNullOrEmpty(_run.Session.Producer.Version));
    }

    [Fact]
    public void EveryTestIsNamedByItsDeclaringMethodInTheProbeAssembly()
    {
        TestExecution passes = _run.Execution("OutcomeTests.Passes");

        Assert.Equal(typeof(OutcomeTests).FullName + ".Passes", passes.Identity.FullyQualifiedName);
        Assert.Equal(typeof(OutcomeTests).Assembly.GetName().Name, passes.Identity.Assembly);
        Assert.NotNull(passes.Target);
    }

    [Fact]
    public void AFailureKeepsItsExceptionMessageAndTrace()
    {
        Failure failure = _run.Execution("OutcomeTests.Throws").Failure!;

        Assert.Equal(typeof(InvalidOperationException).FullName, failure.ExceptionType);
        Assert.Equal("thrown by the test body", failure.Message);
        Assert.Contains("OutcomeTests.Throws()", failure.StackTrace, StringComparison.Ordinal);
    }

    /// <summary>
    /// This run does not pre-enumerate theories, as xUnit's own console runner does not, and a case
    /// that was not pre-enumerated carries no arguments. Were the rows not told apart by the arguments
    /// in their display names, both would share one identity and their history would merge. The case
    /// is labelled as the display name's, never the producer's.
    /// </summary>
    [Fact]
    public void TheoryRowsAreRecordedSeparatelyByTheirDisplayName()
    {
        TestIdentity first = _run.Execution("OutcomeTests.Theory(value: 1)").Identity;
        TestIdentity second = _run.Execution("OutcomeTests.Theory(value: 2)").Identity;

        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(first.FullyQualifiedName, second.FullyQualifiedName);
        Assert.Equal(CaseIdSource.DisplayName, first.CaseIdSource);
    }

    [Fact]
    public void APinnedFingerprintIsUsed()
    {
        Assert.Equal("pinned-fingerprint", _run.Execution("OutcomeTests.HasAPinnedFingerprint").Identity.Fingerprint);
    }

    [Fact]
    public void TheSourceLocationXunitRecordedIsKeptRelativeToTheRepository()
    {
        SourceLocation source = _run.Execution("OutcomeTests.Passes").Identity.Source!;

        Assert.Equal("tests/Xping.Sdk.XUnit.V3.Probe/ProbeTests.cs", source.File);
        Assert.True(source.Line > 0);
    }

    [Fact]
    public void ATimeoutKeepsItsDeclaredBudgetAndHowLongItRan()
    {
        TestExecution timedOut = _run.Execution("OutcomeTests.TimesOut");

        Assert.Equal(TimeoutBudget.Declared(TimeSpan.FromMilliseconds(100)), timedOut.TimeoutBudget);
        Assert.True(timedOut.Duration >= TimeSpan.FromMilliseconds(90));
    }

    [Theory]
    [InlineData("OutcomeTests.Throws", FailureSite.TestBody)]
    [InlineData("OutcomeTests.TimesOut", null)]
    [InlineData("ClassFixtureTests.NeedsTheFixture", FailureSite.FixtureSetup)]
    [InlineData("CollectionFixtureTests.NeedsTheCollection", FailureSite.FixtureSetup)]
    [InlineData("ConstructorThrows.Test", FailureSite.TestSetup)]
    [InlineData("InitializeAsyncThrows.Test", FailureSite.TestSetup)]
    [InlineData("DisposeThrows.Test", FailureSite.TestTeardown)]
    public void TheFailureSiteSaysWhereInTheLifecycleTheTestFailed(string test, FailureSite? site)
    {
        Assert.Equal(site, _run.Execution(test).Failure!.Site);
    }

    /// <summary>
    /// xRetry reports only the attempt it ends on. The attempt number comes from its announcement of
    /// each attempt, so a test that passed on its second is a pass on retry rather than a plain pass.
    /// </summary>
    [Fact]
    public void ARetriedTestIsRecordedAsTheAttemptItEndedOn()
    {
        TestExecution retried = _run.Execution("RetryTests.PassesOnItsSecondAttempt");

        Assert.Equal(TestOutcome.Passed, retried.Outcome);
        Assert.Equal(2, retried.Attempt.Number);
        Assert.Equal(AttemptOrigin.FrameworkRetry, retried.Attempt.Origin);
        Assert.Equal("RetryFact", retried.Attempt.RetryAttribute);
    }

    [Fact]
    public async Task TheTestsStillRunUntrackedWhenTheSdkFailsToStart()
    {
        using ProbeRun run = await ProbeRun.RunAsync(
            createFramework: () => new XpingTestFramework(
                configFileName: null, _ => throw new InvalidOperationException("host failed to start")),
            expectSession: false);

        Assert.Contains(run.Messages.OfType<ITestStarting>(), m => m.TestDisplayName.EndsWith("OutcomeTests.Passes", StringComparison.Ordinal));
        Assert.NotEmpty(run.Messages.OfType<ITestPassed>());
        Assert.Empty(run.Messages.OfType<IErrorMessage>());
        Assert.Equal(0, run.SessionCount);
    }
}
