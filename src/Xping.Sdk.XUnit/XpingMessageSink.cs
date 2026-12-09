/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Xping.Sdk.Core.Services.Diagnostics;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Shared;
using Xping.Sdk.XUnit.Retry;
using Xping.Session.Models.Executions;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Xping.Sdk.XUnit;

/// <summary>
/// Message sink that intercepts xUnit test execution messages and records them to Xping.
/// Tracks test start/end times and outcomes in a thread-safe manner.
/// </summary>
public sealed class XpingMessageSink : IMessageSink
{
    private readonly IMessageSink _innerSink;
    private readonly IRetryDetector<ITest> _retryDetector;
    private readonly TestBinary _binary;
    private readonly Action<TestExecution> _record;
    private readonly Func<Task> _endSession;

    private readonly ConcurrentDictionary<string, TestExecutionData> _testData = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="XpingMessageSink"/> class for a run of the
    /// SDK's own session.
    /// </summary>
    internal XpingMessageSink(IMessageSink innerSink, IRetryDetector<ITest> retryDetector, TestBinary binary)
        : this(innerSink, retryDetector, binary, XpingContext.RecordTest, XpingContext.FinalizeAndShutdownAsync)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XpingMessageSink"/> class.
    /// </summary>
    /// <param name="innerSink">The runner's sink every message is forwarded to.</param>
    /// <param name="retryDetector">Reads retry attributes.</param>
    /// <param name="binary">The test binary the run's tests come from.</param>
    /// <param name="record">Records a finished execution.</param>
    /// <param name="endSession">Ends the session.</param>
    internal XpingMessageSink(
        IMessageSink innerSink,
        IRetryDetector<ITest> retryDetector,
        TestBinary binary,
        Action<TestExecution> record,
        Func<Task> endSession)
    {
        _innerSink = innerSink.RequireNotNull();
        _retryDetector = retryDetector.RequireNotNull();
        _binary = binary.RequireNotNull();
        _record = record.RequireNotNull();
        _endSession = endSession.RequireNotNull();
    }

    /// <summary>
    /// Handles incoming messages from xUnit test execution.
    /// </summary>
    /// <param name="message">The message to process.</param>
    /// <returns>True if the message was processed successfully.</returns>
    bool IMessageSink.OnMessage(IMessageSinkMessage message)
    {
        // Attempts of a test case Xping drives itself are recorded from inside the retry loop, where
        // every attempt is still visible. What reaches this sink is only what the retry library chose
        // to report — one attempt, carrying the cumulative duration of all of them — so it is forwarded
        // to the runner without being recorded a second time.
        if (message is ITestMessage testMessage && testMessage.Test.TestCase is IXpingManagedTestCase)
        {
            return _innerSink.OnMessage(message);
        }

        switch (message)
        {
            case ITestStarting testStarting:
                HandleTestStarting(testStarting);
                break;

            case ITestPassed testPassed:
                HandleTestPassed(testPassed);
                break;

            case ITestFailed testFailed:
                HandleTestFailed(testFailed);
                break;

            case ITestSkipped testSkipped:
                HandleTestSkipped(testSkipped);
                break;

            case ITestAssemblyFinished:
                // Handled before it is forwarded. Once the runner sees the assembly finish it wraps up
                // the run, and under `dotnet test` the test host exits with the session half written.
                HandleTestAssemblyFinished();
                break;
        }

        return _innerSink.OnMessage(message);
    }

    private void HandleTestStarting(ITestStarting testStarting)
    {
        _testData.TryAdd(GetTestKey(testStarting.Test), new TestExecutionData
        {
            Test = testStarting.Test,
            StartTime = DateTime.UtcNow,
            StartTimestamp = Stopwatch.GetTimestamp(),
        });
    }

    private void HandleTestPassed(ITestPassed testPassed)
    {
        if (!_testData.TryRemove(GetTestKey(testPassed.Test), out TestExecutionData? data))
            return;

        RecordTestExecution(
            test: data.Test,
            outcome: TestOutcome.Passed,
            startTime: data.StartTime,
            duration: CalculateDuration(testPassed.ExecutionTime),
            exceptionType: null,
            errorMessage: null,
            stackTrace: null);
    }

    private void HandleTestFailed(ITestFailed testFailed)
    {
        if (!_testData.TryRemove(GetTestKey(testFailed.Test), out TestExecutionData? data))
            return;

        long endTimestamp = Stopwatch.GetTimestamp();

        // xUnit gives an array of exception types, outermost first.
        string? exceptionType = testFailed.ExceptionTypes?.FirstOrDefault();
        string errorMessage = string.Join(Environment.NewLine, testFailed.Messages);

        // The declared budget gates the classification, so it is resolved before the outcome.
        TestOutcome outcome = ClassifyFailure(
            testFailed.ExceptionTypes, errorMessage, budgetDeclared: ResolveTimeoutBudget(data.Test.TestCase) != null);

        RecordTestExecution(
            test: data.Test,
            outcome: outcome,
            startTime: data.StartTime,
            duration: ResolveFailureDuration(outcome, testFailed.ExecutionTime, data.StartTimestamp, endTimestamp),
            exceptionType: exceptionType,
            errorMessage: errorMessage,
            stackTrace: string.Join(Environment.NewLine, testFailed.StackTraces));
    }

    private void HandleTestSkipped(ITestSkipped testSkipped)
    {
        if (!_testData.TryRemove(GetTestKey(testSkipped.Test), out TestExecutionData? data))
            return;

        RecordTestExecution(
            test: data.Test,
            outcome: TestOutcome.Skipped,
            startTime: data.StartTime,
            duration: CalculateDuration(data.StartTimestamp, Stopwatch.GetTimestamp()),
            exceptionType: null,
            errorMessage: null,
            stackTrace: null);
    }

    private void HandleTestAssemblyFinished()
    {
        // The assembly finishing is the end of the session: nothing reaches the framework's Dispose
        // (see XpingContext.FinalizeAndShutdownAsync). It never throws. Task.Run keeps the async work
        // off the runner's message thread, so no continuation can deadlock trying to resume on it.
        Task.Run(_endSession).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Records a single attempt of a test case whose retry loop Xping observes from the inside.
    /// </summary>
    /// <remarks>
    /// Called by <see cref="XpingAttemptMessageBus"/> once per attempt, including the attempts the retry
    /// library discards. The attempt number is supplied by the caller rather than inferred.
    /// </remarks>
    internal void RecordAttempt(
        ITest test,
        TestOutcome outcome,
        DateTime startTime,
        TimeSpan duration,
        string? exceptionType,
        string? errorMessage,
        string? stackTrace,
        int attemptNumber)
    {
        RecordTestExecution(test, outcome, startTime, duration, exceptionType, errorMessage, stackTrace, attemptNumber);
    }

    private void RecordTestExecution(
        ITest test,
        TestOutcome outcome,
        DateTime startTime,
        TimeSpan duration,
        string? exceptionType,
        string? errorMessage,
        string? stackTrace,
        int? attemptNumber = null)
    {
        try
        {
            _record(CreateTestExecution(
                test, outcome, startTime, duration, exceptionType, errorMessage, stackTrace, attemptNumber));
        }
        catch
        {
        }
    }

    internal TestExecution CreateTestExecution(
        ITest test,
        TestOutcome outcome,
        DateTime startTime,
        TimeSpan duration,
        string? exceptionType,
        string? errorMessage,
        string? stackTrace,
        int? attemptNumber)
    {
        ITestCase testCase = test.TestCase;
        ITestMethod testMethod = testCase.TestMethod;
        ITestClass testClass = testMethod.TestClass;

        // A caller that drove the retry loop knows which attempt this is; without one, the detector
        // falls back to whatever the retry library left behind on the test case.
        RetryMetadata? retry = attemptNumber is int attempt && _retryDetector is IXUnitRetryDetector detector
            ? detector.DetectRetryMetadata(test, outcome, attempt)
            : _retryDetector.DetectRetryMetadata(test, outcome);

        ISourceInformation? source = testCase.SourceInformation;
        MethodInfo? method = ResolveMethodInfo(testMethod.Method);

        return TestExecutions.Build(new ObservedTest
        {
            Binary = _binary,
            RunClass = testClass.Class.Name,
            MethodName = testMethod.Method.Name,
            Method = method,
            Arguments = ResolveArguments(testCase.TestMethodArguments),
            CaseFromDisplayName = method?.GetParameters().Length > 0 && ResolveArguments(testCase.TestMethodArguments) is null,
            DisplayName = test.DisplayName,
            ReportedSourceFile = source?.FileName,
            ReportedSourceLine = source?.LineNumber,
            Outcome = outcome,
            StartedAt = startTime,
            Duration = duration,
            TimeoutBudget = ResolveTimeoutBudget(testCase),
            Retry = retry,
            ExceptionType = exceptionType,
            Message = errorMessage,
            StackTrace = stackTrace,
            FailureSite = ResolveFailureSite(
                outcome, testClass.Class.Name, testMethod.Method.Name, exceptionType, errorMessage, stackTrace).Site,
        });
    }

    /// <summary>The exception xUnit wraps a failing class fixture constructor in.</summary>
    private const string TestClassExceptionType = "Xunit.Sdk.TestClassException";

    /// <summary>The part of that exception's message naming the fixture, common to both scopes.</summary>
    private const string FixtureConstructorMarker = "fixture type '";

    /// <summary>
    /// The framework frame xUnit disposes a test class through. Written by the runner rather than by
    /// the test, so unlike a message it cannot be produced by the code under test.
    /// </summary>
    private const string DisposeTestClassFrame = "ReflectionAbstractionExtensions.DisposeTestClass";

    private const string ConstructorSuffix = "..ctor";

    /// <summary>
    /// Determines where in the test lifecycle a failing execution failed.
    /// </summary>
    /// <param name="outcome">The outcome Xping resolved.</param>
    /// <param name="testClassName">The full name of the class the test belongs to.</param>
    /// <param name="testMethodName">The name of the test method.</param>
    /// <param name="exceptionType">The first exception type xUnit recorded.</param>
    /// <param name="errorMessage">The combined failure message.</param>
    /// <param name="stackTrace">The combined stack trace, before any capture setting is applied.</param>
    /// <returns>The site and the member that failed, or two nulls when the test did not fail.</returns>
    /// <remarks>
    /// <para>
    /// Of the three frameworks, only xUnit marks anything: a class fixture whose constructor throws is
    /// wrapped in <c>TestClassException</c> and reported against every test in the class, with the
    /// fixture's type named in the message. A <b>collection</b> fixture is not wrapped — it arrives as
    /// the bare exception — so the two are recognised by different evidence despite being the same
    /// event to a reader.
    /// </para>
    /// <para>
    /// Everything else comes from the trace, and the test class's own frames are what anchor it. A
    /// constructor frame belonging to some other type only means a fixture when the test class appears
    /// nowhere in the trace: a test body that does <c>new Thing()</c> and watches it throw produces a
    /// foreign constructor frame too, and calling that a broken fixture would blame shared setup for a
    /// defect inside one test.
    /// </para>
    /// </remarks>
    internal static (FailureSite? Site, string? Member) ResolveFailureSite(
        TestOutcome outcome,
        string? testClassName,
        string? testMethodName,
        string? exceptionType,
        string? errorMessage,
        string? stackTrace)
    {
        if (!outcome.IsFailure())
            return (null, null);

        // A test the framework abandoned was interrupted wherever it happened to be; the frames say
        // where the clock ran out rather than what is broken.
        if (outcome == TestOutcome.Timeout)
            return (null, null);

        if (string.Equals(exceptionType, TestClassExceptionType, StringComparison.Ordinal))
        {
            string? fixtureType = ReadFixtureType(errorMessage);
            if (fixtureType != null)
                return (FailureSite.FixtureSetup, StackFrameLookup.Shorten(fixtureType + ConstructorSuffix));
        }

        var frames = new List<string>(StackFrameLookup.Frames(stackTrace));
        if (frames.Count == 0)
            return (null, null);

        bool disposing = frames.Contains(DisposeTestClassFrame);

        foreach (string frame in frames)
        {
            if (!string.Equals(StackFrameLookup.DeclaringType(frame), testClassName, StringComparison.Ordinal))
                continue;

            // The runner's own disposal frame settles teardown regardless of what the member is
            // called, which matters because it may be Dispose, DisposeAsync, or an explicit
            // interface implementation.
            if (disposing)
                return (FailureSite.TestTeardown, StackFrameLookup.Shorten(frame));

            if (frame.EndsWith(ConstructorSuffix, StringComparison.Ordinal))
                return (FailureSite.TestSetup, StackFrameLookup.Shorten(frame));

            string member = frame.Substring(frame.LastIndexOf('.') + 1);

            if (string.Equals(member, testMethodName, StringComparison.Ordinal))
                return (FailureSite.TestBody, null);

            // IAsyncLifetime is xUnit's per-test setup and teardown for work that cannot happen in a
            // constructor.
            if (string.Equals(member, "InitializeAsync", StringComparison.Ordinal))
                return (FailureSite.TestSetup, StackFrameLookup.Shorten(frame));

            if (string.Equals(member, "DisposeAsync", StringComparison.Ordinal) ||
                string.Equals(member, "Dispose", StringComparison.Ordinal))
                return (FailureSite.TestTeardown, StackFrameLookup.Shorten(frame));
        }

        // No frame belongs to the test class at all, so nothing in it ran. A constructor frame here
        // is a fixture the test never got past — this is how a collection fixture arrives, since
        // xUnit does not wrap that one.
        foreach (string frame in frames)
        {
            if (frame.EndsWith(ConstructorSuffix, StringComparison.Ordinal))
                return (FailureSite.FixtureSetup, StackFrameLookup.Shorten(frame));
        }

        return (null, null);
    }

    /// <summary>
    /// Reads the fixture's type name out of the message xUnit wraps a failing fixture constructor in.
    /// </summary>
    private static string? ReadFixtureType(string? errorMessage)
    {
        if (errorMessage == null)
            return null;

        int marker = errorMessage.IndexOf(FixtureConstructorMarker, StringComparison.Ordinal);
        if (marker < 0)
            return null;

        int start = marker + FixtureConstructorMarker.Length;
        int end = errorMessage.IndexOf('\'', start);

        return end > start ? errorMessage.Substring(start, end - start) : null;
    }

    /// <summary>The exception xUnit throws when a test overruns its declared timeout.</summary>
    private const string TimeoutExceptionType = "Xunit.Sdk.TestTimeoutException";

    /// <summary>The message that exception carries, minus the duration.</summary>
    private const string TimeoutMessagePrefix = "Test execution timed out after ";

    /// <summary>
    /// Decides whether a failed test failed or was stopped for running too long.
    /// </summary>
    /// <param name="exceptionTypes">The exception types xUnit recorded.</param>
    /// <param name="errorMessage">The combined failure message.</param>
    /// <param name="budgetDeclared">Whether the test declared a timeout budget.</param>
    /// <returns><see cref="TestOutcome.Timeout"/> for a genuine overrun, otherwise <see cref="TestOutcome.Failed"/>.</returns>
    /// <remarks>
    /// <para>
    /// All three conditions are required, and each excludes a case the other two let through.
    /// </para>
    /// <para>
    /// <b>The exception type</b> is xUnit's marker for the event, but it is not proof of one:
    /// <c>Xunit.Sdk.TestTimeoutException</c> is public and takes a duration, so a test can throw it
    /// itself and produce byte-identical evidence. <b>The declared budget</b> is what settles that —
    /// a test that declared no timeout cannot have exceeded one, whatever it throws. This mirrors the
    /// same conjunction the NUnit adapter uses for the same reason.
    /// </para>
    /// <para>
    /// <b>The message</b> excludes a case a declared budget does not: xUnit applies a timeout only to
    /// async tests, and fails a synchronous one immediately with "Tests marked with Timeout are only
    /// supported for async tests". That test *does* declare a budget, so only the message tells it
    /// apart. It is a misconfigured test rather than a hanging one, and calling it a timeout would
    /// point the reader at a deadlock that does not exist.
    /// </para>
    /// </remarks>
    private static TestOutcome ClassifyFailure(string[]? exceptionTypes, string? errorMessage, bool budgetDeclared)
    {
        if (!budgetDeclared || exceptionTypes == null || errorMessage == null)
            return TestOutcome.Failed;

        bool timedOut =
            Array.Exists(exceptionTypes, t => string.Equals(t, TimeoutExceptionType, StringComparison.Ordinal)) &&
            errorMessage.IndexOf(TimeoutMessagePrefix, StringComparison.Ordinal) >= 0;

        return timedOut ? TestOutcome.Timeout : TestOutcome.Failed;
    }

    /// <summary>
    /// Reads the timeout the test declared through <c>[Fact(Timeout = …)]</c>.
    /// </summary>
    /// <param name="testCase">The case that ran.</param>
    /// <returns>The declared budget, or <see langword="null"/> when the test declared none.</returns>
    private static TimeoutBudget? ResolveTimeoutBudget(ITestCase? testCase)
    {
        // xUnit stores the timeout on the case rather than in an attribute we would have to reflect
        // over, and reports "no timeout" as zero rather than as an absent value.
        if (testCase is not IXunitTestCase xunitTestCase || xunitTestCase.Timeout <= 0)
            return null;

        return TimeoutBudget.Declared(TimeSpan.FromMilliseconds(xunitTestCase.Timeout));
    }

    /// <summary>
    /// Chooses how long a failed test ran, given how the failure was classified.
    /// </summary>
    /// <param name="outcome">The outcome resolved for this execution.</param>
    /// <param name="reportedExecutionTime">The execution time xUnit reported, in seconds.</param>
    /// <param name="startTimestamp">The stopwatch timestamp taken when the test started.</param>
    /// <param name="endTimestamp">The stopwatch timestamp taken when the result arrived.</param>
    /// <returns>The duration to record.</returns>
    /// <remarks>
    /// xUnit reports an execution time of zero for a test it abandoned, because it never observed
    /// that test finish. Measuring from the start notification instead is what keeps the recorded
    /// duration comparable with the declared timeout budget — and that comparison is the whole reason
    /// a timeout is worth telling apart from a failure. The skipped path measures the same way.
    /// Ordinary failures keep xUnit's own figure, which excludes fixture setup and is the more
    /// accurate reading whenever it is available.
    /// </remarks>
    internal static TimeSpan ResolveFailureDuration(
        TestOutcome outcome, decimal reportedExecutionTime, long startTimestamp, long endTimestamp) =>
        outcome == TestOutcome.Timeout
            ? CalculateDuration(startTimestamp, endTimestamp)
            : CalculateDuration(reportedExecutionTime);

    internal static TimeSpan CalculateDuration(long startTimestamp, long endTimestamp)
    {
        long elapsedTicks = endTimestamp - startTimestamp;
        return TimeSpan.FromTicks(elapsedTicks * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
    }

    internal static TimeSpan CalculateDuration(decimal executionTime)
    {
        // xUnit ExecutionTime is in seconds (decimal); convert to TimeSpan via ticks for precision
        long ticks = (long)(executionTime * TimeSpan.TicksPerSecond);
        return TimeSpan.FromTicks(ticks);
    }

    /// <summary>
    /// The arguments a test ran with, when xUnit has them.
    /// </summary>
    /// <param name="arguments">The arguments the test case carries.</param>
    /// <returns>
    /// The arguments, or <see langword="null"/> for a test without parameters and for a theory row xUnit
    /// did not pre-enumerate (data it cannot serialize, or pre-enumeration turned off): its rows run
    /// inside one case that carries none.
    /// </returns>
    internal static IReadOnlyList<object?>? ResolveArguments(object[]? arguments) =>
        arguments is { Length: > 0 } ? arguments : null;

    private static string GetTestKey(ITest test)
    {
        return test.TestCase.UniqueID ?? test.DisplayName;
    }

    /// <summary>
    /// The runtime method behind xUnit's <see cref="IMethodInfo"/>. For an inherited test it is the
    /// base class's method, which is what the declaring name, the fingerprint and the source come from.
    /// </summary>
    internal static MethodInfo? ResolveMethodInfo(IMethodInfo method)
    {
        if (method is IReflectionMethodInfo reflection)
            return reflection.MethodInfo;

        try
        {
            return method.ToRuntimeMethod();
        }
        catch
        {
            return null;
        }
    }

    private sealed class TestExecutionData
    {
        public ITest Test { get; set; } = null!;
        public DateTime StartTime { get; set; }
        public long StartTimestamp { get; set; }
    }
}
