/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// Executions shaped like the ones the adapters record: a declaring name, the assembly and target from
/// the test binary, a repository-relative source, and for a failure a real exception type, message and
/// multi-frame stack trace (the failure signature is computed from them on build, as it is in a run).
/// </summary>
internal static class BenchmarkData
{
    /// <summary>The test assembly every benchmark execution belongs to.</summary>
    public const string Assembly = "Bench.Tests";

    /// <summary>The target framework the test binary was built for.</summary>
    public const string Target = "net8.0";

    /// <summary>The exception type of a failed assertion.</summary>
    public const string ExceptionType = "Xunit.Sdk.EqualException";

    /// <summary>A ten-frame stack trace as a failed assertion reports it.</summary>
    public const string StackTrace =
        "   at Xunit.Assert.Equal[T](T expected, T actual, IEqualityComparer`1 comparer)\n" +
        "   at Xunit.Assert.Equal[T](T expected, T actual)\n" +
        "   at Shop.Tests.Checkout.CartTests.TotalsIncludeTax() in /home/runner/work/shop/shop/tests/Shop.Tests/Checkout/CartTests.cs:line 42\n" +
        "   at Shop.Checkout.Cart.Total(TaxPolicy policy) in /home/runner/work/shop/shop/src/Shop/Checkout/Cart.cs:line 118\n" +
        "   at Shop.Checkout.TaxPolicy.Apply(Decimal amount, Region region) in /home/runner/work/shop/shop/src/Shop/Checkout/TaxPolicy.cs:line 57\n" +
        "   at Shop.Checkout.TaxTable.RateFor(Region region) in /home/runner/work/shop/shop/src/Shop/Checkout/TaxTable.cs:line 31\n" +
        "   at System.Collections.Generic.Dictionary`2.FindValue(TKey key)\n" +
        "   at System.RuntimeMethodHandle.InvokeMethod(Object target, Void** arguments, Signature sig, Boolean isConstructor)\n" +
        "   at System.Reflection.MethodBaseInvoker.InvokeWithNoArgs(Object obj, BindingFlags invokeAttr)\n" +
        "   at Xunit.Sdk.TestInvoker`1.CallTestMethod(Object testClassInstance)";

    // XpingVersion is internal to the SDK's packages; the version string's length is what matters here.
    private const string ProducerVersion = "2.0.0-alpha.1";

    /// <summary>When the benchmark run "started": fixed, so every execution has the same shape.</summary>
    public static readonly DateTime StartedAt = new(2026, 1, 15, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>The environment outside CI: the key comes from the host, as the SDK's does.</summary>
    public static readonly SessionEnvironment Environment = EnvironmentCapture.Build(null, null, HostFacts.Current);

    /// <summary>
    /// The identity of test <paramref name="method"/> in <paramref name="className"/>, declared at
    /// <paramref name="line"/> of the class's file, with the case of <paramref name="arguments"/>.
    /// </summary>
    public static TestIdentity Identity(
        string className, string method, int line, IReadOnlyList<object?>? arguments = null) =>
        new TestIdentityBuilder()
            .WithFullyQualifiedName("Bench.Tests." + className + "." + method)
            .WithCaseArguments(arguments)
            .WithAssembly(Assembly)
            .WithSource("tests/Bench.Tests/" + className + ".cs", line)
            .Build();

    /// <summary>An execution of <paramref name="identity"/> with <paramref name="outcome"/>.</summary>
    public static TestExecution Execution(TestIdentity identity, TestOutcome outcome, int durationMs, string? message = null)
    {
        TestExecutionBuilder builder = new TestExecutionBuilder()
            .WithIdentity(identity)
            .WithTarget(Target)
            .WithOutcome(outcome)
            .WithStartedAt(StartedAt)
            .WithDuration(TimeSpan.FromMilliseconds(durationMs));

        if (outcome.IsFailure())
        {
            builder
                .WithException(ExceptionType, message ?? "Assert.Equal() Failure: Values differ\nExpected: 42\nActual:   0", StackTrace)
                .WithFailureSite(FailureSite.TestBody);
        }

        return builder.Build();
    }

    /// <summary>
    /// The <paramref name="i"/>th test of a suite: classes of 25 tests, every <paramref name="failEvery"/>th failed.
    /// </summary>
    public static TestExecution Test(int i, int failEvery = 20, string className = "Class") =>
        Execution(
            Identity(className + (i / 25), "Test_" + i, 10 + (i % 25) * 8),
            failEvery > 0 && i % failEvery == 0 ? TestOutcome.Failed : TestOutcome.Passed,
            10 + (i % 500));

    /// <summary>A complete session of <paramref name="executions"/>, written by this SDK.</summary>
    public static TestSession Session(IEnumerable<TestExecution> executions, DateTime startedAt) =>
        new TestSessionBuilder()
            .WithProducer(new SessionProducer(SessionProducer.SdkDotnet, ProducerVersion))
            .WithSessionId(Guid.NewGuid())
            .WithStartedAt(startedAt)
            .WithEndedAt(startedAt.AddSeconds(38))
            .WithState(TestSessionState.Complete)
            .WithEnvironment(Environment)
            .AddExecutions(executions)
            .Build();
}
