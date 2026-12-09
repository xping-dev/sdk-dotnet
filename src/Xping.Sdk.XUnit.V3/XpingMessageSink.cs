/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Globalization;
using Xping.Sdk.Core.Services.Diagnostics;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Shared;
using Xping.Sdk.XUnit.V3.Retry;
using Xping.Session.Models.Executions;
using Xunit.Sdk;
using Xunit.v3;

namespace Xping.Sdk.XUnit.V3;

/// <summary>
/// Message sink that turns the xUnit v3 messages of one run into Xping test executions, and ends the
/// session when the test assembly finishes.
/// </summary>
/// <remarks>
/// <para>
/// xUnit v3 messages are flat records that name their test case by id, so the test cases the run was
/// handed are what the method, its attributes and its declared timeout are read from.
/// </para>
/// <para>
/// Messages reach the sink on xUnit's reporting thread, some time after the test produced them, so
/// every time recorded comes from the message itself rather than from the clock when it arrives.
/// </para>
/// </remarks>
internal sealed class XpingMessageSink : IMessageSink
{
    private readonly IMessageSink _innerSink;
    private readonly IRetryDetector<IXunitTestCase> _retryDetector;
    private readonly TestBinary _binary;
    private readonly Action<TestExecution> _record;
    private readonly Func<Task> _endSession;

    private readonly Dictionary<string, IXunitTestCase> _testCases = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TestExecutionData> _testData = new(StringComparer.Ordinal);

    // The attempt a retry library last announced, by test case display name; see RecordRetryAttempt.
    // Read rather than taken: a theory case that was not pre-enumerated reports every row of the
    // attempt after one announcement.
    private readonly ConcurrentDictionary<string, int> _retryAttempts = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="XpingMessageSink"/> class for a run of the
    /// SDK's own session.
    /// </summary>
    internal XpingMessageSink(
        IMessageSink innerSink,
        IReadOnlyCollection<IXunitTestCase> testCases,
        IRetryDetector<IXunitTestCase> retryDetector,
        TestBinary binary)
        : this(
            innerSink,
            testCases,
            retryDetector,
            binary,
            XpingContext.RecordTest,
            XpingContext.FinalizeAndShutdownAsync)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XpingMessageSink"/> class.
    /// </summary>
    /// <param name="innerSink">The runner's sink every message is forwarded to.</param>
    /// <param name="testCases">The test cases of the run.</param>
    /// <param name="retryDetector">Reads retry attributes.</param>
    /// <param name="binary">The test binary the run's tests come from.</param>
    /// <param name="record">Records a finished execution.</param>
    /// <param name="endSession">Ends the session.</param>
    internal XpingMessageSink(
        IMessageSink innerSink,
        IReadOnlyCollection<IXunitTestCase> testCases,
        IRetryDetector<IXunitTestCase> retryDetector,
        TestBinary binary,
        Action<TestExecution> record,
        Func<Task> endSession)
    {
        _innerSink = innerSink.RequireNotNull();
        _retryDetector = retryDetector.RequireNotNull();
        _binary = binary.RequireNotNull();
        _record = record.RequireNotNull();
        _endSession = endSession.RequireNotNull();

        foreach (IXunitTestCase testCase in testCases.RequireNotNull())
            _testCases[testCase.UniqueID] = testCase;
    }

    /// <inheritdoc/>
    public bool OnMessage(IMessageSinkMessage message)
    {
        try
        {
            Observe(message);
        }
        catch
        {
            // Recording must never interfere with the run.
        }

        return _innerSink.OnMessage(message);
    }

    private void Observe(IMessageSinkMessage message)
    {
        switch (message)
        {
            case ITestStarting testStarting:
                HandleTestStarting(testStarting);
                break;

            case ITestPassed testPassed:
                HandleTestFinished(testPassed, TestOutcome.Passed, failure: null);
                break;

            case ITestFailed testFailed:
                HandleTestFinished(testFailed, outcome: null, failure: testFailed);
                break;

            case ITestSkipped testSkipped:
                HandleTestFinished(testSkipped, TestOutcome.Skipped, failure: null);
                break;

            case ITestNotRun testNotRun:
                // An explicit test the run left out. Nothing ran, so there is nothing to record.
                _testData.TryRemove(testNotRun.TestUniqueID, out _);
                break;

            case IDiagnosticMessage diagnostic:
                RecordRetryAttempt(diagnostic.Message);
                break;

            case ITestAssemblyFinished:
                // Handled before it is forwarded. Once the runner sees the assembly finish it wraps up
                // the run, and the process exits with the session half written. Task.Run keeps the
                // async work off the runner's message thread, so no continuation can deadlock on it.
                Task.Run(_endSession).GetAwaiter().GetResult();
                break;
        }
    }

    private void HandleTestStarting(ITestStarting testStarting)
    {
        if (!_testCases.TryGetValue(testStarting.TestCaseUniqueID, out IXunitTestCase? testCase))
            return;

        _testData.TryAdd(testStarting.TestUniqueID, new TestExecutionData
        {
            TestCase = testCase,
            DisplayName = testStarting.TestDisplayName,
            StartTime = testStarting.StartTime.UtcDateTime,
            Arguments = RunningTestArguments(testStarting.TestUniqueID),
        });
    }

    private void HandleTestFinished(ITestResultMessage result, TestOutcome? outcome, ITestFailed? failure)
    {
        if (!_testData.TryRemove(result.TestUniqueID, out TestExecutionData? data))
            return;

        DateTime endTime = result.FinishTime.UtcDateTime;

        string? exceptionType = null;
        string? errorMessage = null;
        string? stackTrace = null;

        if (failure != null)
        {
            exceptionType = failure.ExceptionTypes.FirstOrDefault();
            errorMessage = string.Join(Environment.NewLine, failure.Messages);
            stackTrace = string.Join(Environment.NewLine, failure.StackTraces);
            outcome = ClassifyFailure(failure.Cause, budgetDeclared: data.TestCase.Timeout > 0);
        }

        // xUnit reports no execution time for a test it skipped without running.
        TimeSpan duration = outcome == TestOutcome.Skipped
            ? Clamp(endTime - data.StartTime)
            : CalculateDuration(result.ExecutionTime);

        _record(CreateTestExecution(data, outcome!.Value, duration, exceptionType, errorMessage, stackTrace));
    }

    /// <summary>
    /// Notes the attempt a retry library announced for a test case.
    /// </summary>
    /// <remarks>
    /// xRetry runs each attempt behind a bus of its own that discards every attempt but the one it
    /// reports, so the attempts it retried never reach this sink. Before each attempt it announces
    /// <c>Running test "{name}" attempt ({n}/{max})</c> on the run's own bus, which this sink does see,
    /// and the result it then reports is that of the last attempt announced. A message in any other
    /// form is ignored, which leaves the attempt at 1, as it is for a library with no announcement.
    /// </remarks>
    private void RecordRetryAttempt(string? message)
    {
        if (TryParseRetryAttempt(message, out string? testCaseDisplayName, out int attempt))
            _retryAttempts[testCaseDisplayName!] = attempt;
    }

    private const string RetryAttemptPrefix = "Running test \"";
    private const string RetryAttemptMarker = "\" attempt (";

    /// <summary>
    /// Reads a retry library's announcement of an attempt.
    /// </summary>
    /// <param name="message">A diagnostic message.</param>
    /// <param name="testCaseDisplayName">The display name of the test case the attempt belongs to.</param>
    /// <param name="attempt">The 1-based attempt number.</param>
    /// <returns><see langword="true"/> when the message announces an attempt.</returns>
    internal static bool TryParseRetryAttempt(string? message, out string? testCaseDisplayName, out int attempt)
    {
        testCaseDisplayName = null;
        attempt = 0;

        if (message == null || !message.StartsWith(RetryAttemptPrefix, StringComparison.Ordinal))
            return false;

        int marker = message.LastIndexOf(RetryAttemptMarker, StringComparison.Ordinal);
        if (marker < RetryAttemptPrefix.Length)
            return false;

        int numberStart = marker + RetryAttemptMarker.Length;
        int slash = message.IndexOf('/', numberStart);
        if (slash <= numberStart ||
            !int.TryParse(message.Substring(numberStart, slash - numberStart), NumberStyles.None, CultureInfo.InvariantCulture, out attempt) ||
            attempt < 1)
        {
            return false;
        }

        testCaseDisplayName = message.Substring(RetryAttemptPrefix.Length, marker - RetryAttemptPrefix.Length);
        return true;
    }

    private TestExecution CreateTestExecution(
        TestExecutionData data,
        TestOutcome outcome,
        TimeSpan duration,
        string? exceptionType,
        string? errorMessage,
        string? stackTrace)
    {
        IXunitTestCase testCase = data.TestCase;

        int? announcedAttempt = _retryAttempts.TryGetValue(testCase.TestCaseDisplayName, out int attempt) ? attempt : null;
        RetryMetadata? retry = announcedAttempt is int known && _retryDetector is IXUnitRetryDetector detector
            ? detector.DetectRetryMetadata(testCase, outcome, known)
            : _retryDetector.DetectRetryMetadata(testCase, outcome);

        return TestExecutions.Build(new ObservedTest
        {
            Binary = _binary,
            RunClass = testCase.TestClassName,
            MethodName = testCase.TestMethodName,
            Method = testCase.TestMethod.Method,
            Arguments = data.Arguments ?? ResolveArguments(testCase),
            CaseFromDisplayName = testCase.TestMethod.Parameters.Count > 0 && (data.Arguments ?? ResolveArguments(testCase)) is null,
            DisplayName = data.DisplayName,
            ReportedSourceFile = testCase.SourceFilePath,
            ReportedSourceLine = testCase.SourceLineNumber,
            Outcome = outcome,
            StartedAt = data.StartTime,
            Duration = duration,
            TimeoutBudget = testCase.Timeout > 0 ? TimeoutBudget.Declared(TimeSpan.FromMilliseconds(testCase.Timeout)) : null,
            Retry = retry,
            ExceptionType = exceptionType,
            Message = errorMessage,
            StackTrace = stackTrace,
            FailureSite = ResolveFailureSite(
                outcome, testCase.TestClassName, testCase.TestMethodName, exceptionType, errorMessage, stackTrace).Site,
        });
    }

    /// <summary>
    /// The arguments a test ran with, when xUnit has them.
    /// </summary>
    /// <param name="testCase">The test case the test belongs to.</param>
    /// <returns>
    /// The arguments, or <see langword="null"/> for a test method without parameters and for a theory
    /// row xUnit did not pre-enumerate (its own console runner by default, or data it cannot
    /// serialize). vstest and Microsoft.Testing.Platform pre-enumerate, so a row they run has them.
    /// </returns>
    internal static IReadOnlyList<object?>? ResolveArguments(IXunitTestCase testCase) =>
        testCase.TestMethod.Parameters.Count > 0 && testCase.TestMethod.TestMethodArguments is { Length: > 0 } arguments
            ? arguments
            : null;

    /// <summary>
    /// Decides whether a failed test failed or was stopped for running too long.
    /// </summary>
    /// <param name="cause">The cause xUnit gave the failure.</param>
    /// <param name="budgetDeclared">Whether the test declared a timeout.</param>
    /// <returns><see cref="TestOutcome.Timeout"/> for an overrun, otherwise <see cref="TestOutcome.Failed"/>.</returns>
    /// <remarks>
    /// xUnit marks a failure as a timeout when its exception is a timeout exception, which a test can
    /// throw itself. A test that declared no timeout cannot have overrun one, whatever it threw.
    /// </remarks>
    internal static TestOutcome ClassifyFailure(FailureCause cause, bool budgetDeclared) =>
        cause == FailureCause.Timeout && budgetDeclared ? TestOutcome.Timeout : TestOutcome.Failed;

    /// <summary>The exception xUnit v3 wraps a failing fixture constructor in.</summary>
    private const string TestPipelineExceptionType = "Xunit.Sdk.TestPipelineException";

    /// <summary>The part of that exception's message naming the fixture, common to every scope.</summary>
    private const string FixtureMarker = "fixture type '";

    /// <summary>
    /// The framework frame xUnit disposes a test class through. Written by the runner rather than by
    /// the test, so unlike a message it cannot be produced by the code under test.
    /// </summary>
    private const string DisposeTestClassFrame = "Xunit.v3.TestRunner.DisposeTestClassInstance";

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
    /// xUnit v3 wraps a fixture whose constructor throws, of any scope — assembly, collection or
    /// class — in <c>TestPipelineException</c>, and names the fixture's type in its message. The
    /// fixture's own exception follows it, with its own trace.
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

        if (string.Equals(exceptionType, TestPipelineExceptionType, StringComparison.Ordinal))
        {
            (string Type, string Step)? fixture = ReadFixtureFailure(errorMessage);
            if (fixture is (string type, string step))
                return FixtureFailureSite(type, step);
        }

        var frames = new List<string>(StackFrameLookup.Frames(stackTrace));
        if (frames.Count == 0)
            return (null, null);

        bool disposing = frames.Contains(DisposeTestClassFrame);

        foreach (string frame in frames)
        {
            if (!BelongsTo(frame, testClassName))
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
        // is a fixture the test never got past.
        foreach (string frame in frames)
        {
            if (frame.EndsWith(ConstructorSuffix, StringComparison.Ordinal))
                return (FailureSite.FixtureSetup, StackFrameLookup.Shorten(frame));
        }

        return (null, null);
    }

    /// <summary>
    /// Whether a frame is a member of the test class, an explicit interface implementation included.
    /// </summary>
    /// <remarks>
    /// An explicit implementation is written <c>Shop.CartTests.System.IDisposable.Dispose</c>, which
    /// reads as a member of a type named <c>Shop.CartTests.System.IDisposable</c>. A nested type is
    /// written with <c>+</c>, so a declaring type that continues the class name after a dot is one.
    /// </remarks>
    private static bool BelongsTo(string frame, string? testClassName)
    {
        string? declaringType = StackFrameLookup.DeclaringType(frame);

        return testClassName != null && declaringType != null &&
               (string.Equals(declaringType, testClassName, StringComparison.Ordinal) ||
                (declaringType.StartsWith(testClassName, StringComparison.Ordinal) &&
                 declaringType.Length > testClassName.Length &&
                 declaringType[testClassName.Length] == '.'));
    }

    /// <summary>
    /// Reads the fixture's type name, and what follows it, out of the message xUnit wraps a failing
    /// fixture in: <c>Class fixture type 'Shop.Db' threw in InitializeAsync</c>.
    /// </summary>
    private static (string Type, string Step)? ReadFixtureFailure(string? errorMessage)
    {
        if (errorMessage == null)
            return null;

        int marker = errorMessage.IndexOf(FixtureMarker, StringComparison.Ordinal);
        if (marker < 0)
            return null;

        int start = marker + FixtureMarker.Length;
        int end = errorMessage.IndexOf('\'', start);
        if (end <= start)
            return null;

        int lineEnd = errorMessage.IndexOf('\n', end);
        string step = lineEnd < 0 ? errorMessage.Substring(end + 1) : errorMessage.Substring(end + 1, lineEnd - end - 1);

        return (errorMessage.Substring(start, end - start), step.Trim());
    }

    /// <summary>
    /// Names the fixture member xUnit's message says failed.
    /// </summary>
    /// <remarks>
    /// xUnit v3 4.0.2 writes "threw in its constructor", "threw in InitializeAsync", "threw in Dispose",
    /// "threw in DisposeAsync", "had one or more unresolved constructor arguments" and "may only define a
    /// single public constructor". The last two are about the constructor too, and so is any wording a
    /// later version adds: the constructor is where a fixture most often fails.
    /// </remarks>
    private static (FailureSite? Site, string? Member) FixtureFailureSite(string type, string step)
    {
        foreach (string member in new[] { "InitializeAsync", "DisposeAsync", "Dispose" })
        {
            if (!string.Equals(step, "threw in " + member, StringComparison.Ordinal))
                continue;

            FailureSite site = member == "InitializeAsync" ? FailureSite.FixtureSetup : FailureSite.FixtureTeardown;
            return (site, StackFrameLookup.Shorten(type + "." + member));
        }

        return (FailureSite.FixtureSetup, StackFrameLookup.Shorten(type + ConstructorSuffix));
    }

    internal static TimeSpan CalculateDuration(decimal executionTime) =>
        TimeSpan.FromTicks((long)(executionTime * TimeSpan.TicksPerSecond));

    private static TimeSpan Clamp(TimeSpan duration) => duration < TimeSpan.Zero ? TimeSpan.Zero : duration;

    private sealed class TestExecutionData
    {
        public IXunitTestCase TestCase { get; set; } = null!;
        public string DisplayName { get; set; } = string.Empty;
        public DateTime StartTime { get; set; }
        public object?[]? Arguments { get; set; }
    }

    /// <summary>
    /// The arguments of the test xUnit is starting, read from its <see cref="Xunit.TestContext"/>. Every row
    /// has them there, pre-enumerated or not, but only on the test's own flow: the executor turns on
    /// synchronous message reporting so <c>ITestStarting</c> arrives on it.
    /// </summary>
    private static object?[]? RunningTestArguments(string testUniqueId) =>
        Xunit.TestContext.Current.Test is IXunitTest { TestMethodArguments: { Length: > 0 } arguments } test
            && string.Equals(test.UniqueID, testUniqueId, StringComparison.Ordinal)
            ? arguments
            : null;
}
