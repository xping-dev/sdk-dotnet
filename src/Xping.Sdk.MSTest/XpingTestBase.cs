/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Services.Diagnostics;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.MSTest.Retry;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.MSTest;

/// <summary>
/// Base class for MSTest tests that provides automatic test execution tracking.
/// Inherit from this class to enable automatic tracking of all test methods.
/// </summary>
/// <remarks>
/// <para>
/// This base class only tracks tests that actually execute. Tests marked with
/// the [Ignore] attribute are skipped by MSTest before execution begins and
/// will not be tracked by Xping.
/// </para>
/// </remarks>
public abstract class XpingTestBase
{
    private DateTime _startTime;
    private long _startTimestamp;

    // Lifecycle members of a test class, resolved once per type. Cleanup runs for every test, and
    // walking the same class's hierarchy on each of them would put reflection in the path of the
    // whole suite.
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, FailureSite>>
        _lifecycleMembers = new();

    // Resolved once on first XpingTestInitialize() call and reused for every cleanup on this instance.
    // The DI singletons are the same each time, so a single resolution per instance is enough.
    // Null while the SDK could not start: the test then runs untracked.
    private XpingBaseServices? _services;

    /// <summary>
    /// Gets or sets the test context which provides information about and functionality for the current test run.
    /// </summary>
    public TestContext? TestContext { get; set; }

    /// <summary>
    /// Called before each test method executes. Starts timing the test.
    /// </summary>
    [TestInitialize]
    public void XpingTestInitialize()
    {
        // Initializes the context too, when the test project has no [AssemblyInitialize] that does it.
        try
        {
            _services ??= XpingContext.StartBaseServices(message => TestContext?.WriteLine(message));
        }
        catch (XpingConfigurationException ex)
        {
            // Re-throwing from TestInitialize only fails the current test; MSTest still
            // attempts every subsequent test. FailFast aborts the process immediately, which
            // is the correct behavior for strict mode where observability must be guaranteed.
            Environment.FailFast($"[Xping] Strict mode configuration error: {ex.Message}", ex);
        }

        if (_services is not null)
        {
            try
            {
                // Before the body runs, so the store is found before a test can change the process
                // state it is found from.
                XpingContext.SetTestBinary(Binary);
            }
            catch
            {
                // Swallow exceptions to avoid interfering with test execution
            }
        }

        _startTime = DateTime.UtcNow;
        _startTimestamp = Stopwatch.GetTimestamp();
    }

    // The test class is this instance's own type. MSTest reports no path for the test assembly, so the
    // binary is the assembly's own (§2: its code base on .NET Framework, else its location).
    private TestBinary Binary => TestBinary.Of(GetType().Assembly);

    /// <summary>
    /// Cleans up after each test and records the test execution.
    /// </summary>
    [TestCleanup]
    public void XpingTestCleanup()
    {
        if (TestContext == null || _services is null)
            return;

        var elapsedTicks = Stopwatch.GetTimestamp() - _startTimestamp;
        var duration = TimeSpan.FromTicks(elapsedTicks * TimeSpan.TicksPerSecond / Stopwatch.Frequency);

        try
        {
            XpingContext.RecordTest(CreateTestExecution(_services, TestContext, GetType(), Binary, _startTime, duration));
        }
        catch
        {
            // Swallow exceptions to avoid interfering with test execution
        }
    }

    internal static TestExecution CreateTestExecution(
        XpingBaseServices services,
        TestContext context,
        Type testClass,
        TestBinary binary,
        DateTime startTime,
        TimeSpan duration)
    {
        TestOutcome outcome = MapOutcome(context.CurrentTestOutcome);
        MethodInfo? testMethod = FindTestMethod(testClass, context);
        string? stackTrace = GetStackTrace(context);

        var observed = new ObservedTest
        {
            Binary = binary,
            RunClass = context.FullyQualifiedTestClassName is { Length: > 0 } runClass ? runClass : testClass.FullName ?? testClass.Name,
            MethodName = testMethod?.Name ?? MethodNameOf(context.TestName),
            Method = testMethod,
            Arguments = ExtractDataRowParameters(context),
            DisplayName = context.TestDisplayName ?? context.TestName,
            Outcome = outcome,
            StartedAt = startTime,
            Duration = duration,
            TimeoutBudget = ResolveTimeoutBudget(testMethod),
            ExceptionType = GetExceptionType(context),
            Message = GetErrorMessage(context),
            StackTrace = stackTrace,
            FailureSite = ResolveFailureSite(outcome, testClass, stackTrace).Site,
        };

        // The MSTest detector numbers attempts by counting the executions already recorded for this
        // test and case, which is why it needs the identity first.
        RetryMetadata? retry = services.RetryDetector is IMSTestRetryDetector retryDetector
            ? retryDetector.DetectRetryMetadata(context, outcome, TestExecutions.Identity(observed).Key)
            : services.RetryDetector.DetectRetryMetadata(context, outcome);

        return TestExecutions.Build(observed with { Retry = retry });
    }

    /// <summary>
    /// Determines where in the test lifecycle a failing execution failed.
    /// </summary>
    /// <param name="outcome">The outcome Xping resolved.</param>
    /// <param name="testClass">The resolved test class, or <see langword="null"/> when it could not be found.</param>
    /// <param name="stackTrace">The failing exception's stack trace, before any capture setting is applied.</param>
    /// <returns>The site and the member that failed, or two nulls when the test did not fail.</returns>
    /// <remarks>
    /// <para>
    /// MSTest exposes no site. <see cref="TestContext.CurrentTestOutcome"/> is <c>Failed</c> whether the
    /// body or a <c>[TestInitialize]</c> threw, and <see cref="TestContext.TestException"/> holds the
    /// exception the user's code raised with no wrapper and no message prefix around it. The stack
    /// trace is the only thing that differs between the two, so the class's own lifecycle methods are
    /// what it is matched against.
    /// </para>
    /// <para>
    /// Several sites are unreachable through this hook and are mapped anyway, since the cost is a
    /// dictionary entry and the alternative is a silent misclassification if MSTest changes: a
    /// <c>[TestCleanup]</c> that throws aborts the cleanup chain before this base class runs, and a
    /// failing <c>[ClassInitialize]</c> aborts the class before <c>[TestInitialize]</c> — in both cases
    /// no execution is recorded at all. See <see href="https://docs.xping.io/sdk/troubleshooting/known-limitations.html">Known limitations</see>.
    /// </para>
    /// </remarks>
    internal static (FailureSite? Site, string? Member) ResolveFailureSite(
        TestOutcome outcome, Type? testClass, string? stackTrace)
    {
        if (!outcome.IsFailure())
        {
            return (null, null);
        }

        // A test the runner stopped was interrupted wherever it happened to be. The frame on top says
        // where the clock ran out, not what is broken.
        if (outcome == TestOutcome.Timeout)
        {
            return (null, null);
        }

        if (testClass == null)
        {
            return (null, null);
        }

        IReadOnlyDictionary<string, FailureSite> members =
            _lifecycleMembers.GetOrAdd(testClass, MapLifecycleMembers);

        string? frame = StackFrameLookup.FirstMatch(stackTrace, new List<string>(members.Keys));
        if (frame == null)
        {
            return (null, null);
        }

        FailureSite site = members[frame];

        // The record already names the test; repeating it as the failing member would add a column
        // that never says anything new.
        return (site, site == FailureSite.TestBody ? null : StackFrameLookup.Shorten(frame));
    }

    private static IReadOnlyDictionary<string, FailureSite> MapLifecycleMembers(Type testClass)
    {
        var members = new Dictionary<string, FailureSite>(StringComparer.Ordinal);

        try
        {
            const BindingFlags flags =
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

            // Walked rather than flattened: MSTest inherits a base class's [TestInitialize], and
            // FlattenHierarchy skips private members, so a non-public one would be missed.
            for (Type? type = testClass; type != null && type != typeof(object); type = type.BaseType)
            {
                foreach (MethodInfo method in type.GetMethods(flags))
                {
                    FailureSite? site = SiteOf(method);
                    if (site == null)
                    {
                        continue;
                    }

                    // A method overridden in a derived class appears twice; the derived one is seen
                    // first and is the one that runs.
                    string key = StackFrameLookup.Member(type.FullName, method.Name);
                    if (!members.ContainsKey(key))
                    {
                        members[key] = site.Value;
                    }
                }
            }
        }
        catch (Exception)
        {
            // A class whose members cannot be reflected leaves the site unresolved rather than
            // failing the test.
            return new Dictionary<string, FailureSite>(0);
        }

        return members;
    }

    private static FailureSite? SiteOf(MethodInfo method)
    {
        if (method.IsDefined(typeof(TestInitializeAttribute), inherit: true))
            return FailureSite.TestSetup;

        if (method.IsDefined(typeof(TestCleanupAttribute), inherit: true))
            return FailureSite.TestTeardown;

        if (method.IsDefined(typeof(ClassInitializeAttribute), inherit: true))
            return FailureSite.FixtureSetup;

        if (method.IsDefined(typeof(ClassCleanupAttribute), inherit: true))
            return FailureSite.FixtureTeardown;

        if (method.IsDefined(typeof(AssemblyInitializeAttribute), inherit: true))
            return FailureSite.AssemblySetup;

        if (method.IsDefined(typeof(AssemblyCleanupAttribute), inherit: true))
            return FailureSite.AssemblyTeardown;

        // Test methods are mapped too, so a body failure is recognised as such rather than falling
        // through to Unknown alongside the failures nothing could classify. [DataTestMethod] derives
        // from [TestMethod], so one check covers both.
        if (method.IsDefined(typeof(TestMethodAttribute), inherit: true))
            return FailureSite.TestBody;

        return null;
    }

    /// <summary>
    /// Maps the outcome MSTest reports to <c>[TestCleanup]</c> to the outcome to record.
    /// </summary>
    /// <param name="outcome">The test's <see cref="TestContext.CurrentTestOutcome"/>.</param>
    /// <returns>The outcome to record.</returns>
    /// <remarks>
    /// <para>
    /// MSTest never reports <see cref="UnitTestOutcome.Timeout"/> to cleanup, and it does not cancel
    /// <see cref="TestContext.CancellationTokenSource"/> before cleanup runs either (checked on 3.8 and
    /// 3.11). When <c>[Timeout]</c> stops a test, MSTest abandons the body and runs cleanup with the
    /// outcome still <see cref="UnitTestOutcome.InProgress"/>. That holds whether the body is sync or
    /// async. Every test that finished on its own reports <c>Passed</c> or <c>Failed</c>, so
    /// <c>InProgress</c> means the test was stopped.
    /// </para>
    /// <para>
    /// A cooperative timeout (<c>CooperativeCancellation = true</c>) can't be detected here. A test
    /// that observes its token reaches cleanup as <c>Failed</c>, with nothing to tell it apart from
    /// a real failure. One that ignores its token runs to completion, and MSTest passes it.
    /// </para>
    /// </remarks>
    private static TestOutcome MapOutcome(UnitTestOutcome outcome)
    {
        return outcome switch
        {
            UnitTestOutcome.Passed => TestOutcome.Passed,
            UnitTestOutcome.Failed => TestOutcome.Failed,
            UnitTestOutcome.Inconclusive => TestOutcome.Inconclusive,

            UnitTestOutcome.InProgress => TestOutcome.Timeout,

            // Kept for completeness: MSTest does not surface this value to cleanup.
            UnitTestOutcome.Timeout => TestOutcome.Timeout,
            UnitTestOutcome.Aborted => TestOutcome.Failed,
            _ => TestOutcome.NotExecuted
        };
    }

    /// <summary>
    /// Reads the timeout the test declared through <c>[Timeout]</c>.
    /// </summary>
    /// <param name="testMethod">The resolved test method, or <see langword="null"/> when it could not be found.</param>
    /// <returns>The declared budget, or <see langword="null"/> when the test declared none.</returns>
    private static TimeoutBudget? ResolveTimeoutBudget(MethodInfo? testMethod)
    {
        // inherit: true — [Timeout] on a base-class test method applies to the inherited test.
        var attribute = testMethod?.GetCustomAttribute<TimeoutAttribute>(inherit: true);
        if (attribute == null)
            return null;

        int milliseconds = attribute.Timeout;

        // int.MaxValue (MSTest 3's TestTimeout.Infinite) declares that the test may run without limit,
        // which is not the same as declaring nothing. Recorded as such so a reader can tell them apart.
        if (milliseconds == int.MaxValue || milliseconds <= 0)
            return TimeoutBudget.Infinite;

        return TimeoutBudget.Declared(TimeSpan.FromMilliseconds(milliseconds));
    }

    // Strips a parameterized suffix: "MethodName (arg1, arg2)" → "MethodName".
    private static string MethodNameOf(string? testName)
    {
        string name = testName ?? string.Empty;
        int paren = name.IndexOf('(');
        return paren > 0 ? name.Substring(0, paren).Trim() : name;
    }

    private static string? GetExceptionType(TestContext context) =>
        GetTestException(context)?.GetType().FullName;

    private static string? GetErrorMessage(TestContext context) =>
        GetTestException(context)?.Message;

    private static string? GetStackTrace(TestContext context) =>
        GetTestException(context)?.StackTrace;

    /// <summary>
    /// Returns the exception that failed the current test, or <see langword="null"/> when the test did
    /// not fail with one.
    /// </summary>
    /// <remarks>
    /// MSTest exposes the failure through <see cref="TestContext.TestException"/>, which it sets before
    /// <c>[TestCleanup]</c> runs. It is never populated from <c>TestContext.Properties</c>, which holds
    /// only the test name, the run directories, and any <c>[TestProperty]</c> or <c>DataRow</c> values.
    /// Outcomes with no exception behind them — a timeout, an aborted run — leave it null.
    /// </remarks>
    private static Exception? GetTestException(TestContext context)
    {
        if (context.CurrentTestOutcome == UnitTestOutcome.Passed)
            return null;

        Exception? exception = context.TestException;

        // Reflection-invoked test methods surface their failure wrapped; the wrapper's own message and
        // stack trace describe the invocation, not the test, so report what the test actually threw.
        return exception is TargetInvocationException { InnerException: not null } wrapper
            ? wrapper.InnerException
            : exception;
    }

    /// <summary>
    /// Extracts DataRow parameters from the MSTest TestContext.
    /// </summary>
    /// <remarks>
    /// MSTest exposes DataRow parameters through TestContext.TestData (introduced in MSTest 3.7).
    /// For non-parameterized tests, TestData is a null.
    /// </remarks>
    private static object?[]? ExtractDataRowParameters(TestContext context)
    {
        try
        {
            // TestContext.TestData contains the parameters for DataRow-based tests (MSTest 3.7+)
            var testData = context.TestData;
            return testData is { Length: > 0 } ? testData : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Locates the BCL <see cref="MethodInfo"/> for the currently running MSTest method on an
    /// already-resolved type, stripping parameterized suffixes from the test name.
    /// </summary>
    private static MethodInfo? FindTestMethod(Type type, TestContext context)
    {
        try
        {
            var methodName = MethodNameOf(context.TestName);

            return type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == methodName);
        }
        catch
        {
            return null;
        }
    }
}
