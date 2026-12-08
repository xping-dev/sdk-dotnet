/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Tests.Services.Sessions;

public sealed class TestExecutionsTests
{
    // An attribute matched by name, as the SDK's [XpingFingerprint] or anyone's own copy of it.
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class TestFingerprintAttribute(string value) : Attribute
    {
        public string Value { get; } = value;
    }

    // Fixtures read by reflection only, never run. Instance methods, as a test framework's are: an
    // inherited one must keep its declaring type.
#pragma warning disable CA1812, CA1822
    internal class Calculator
    {
        public void Adds()
        {
        }

        public void Divides(int dividend, int divisor) => _ = dividend / divisor;

        [TestFingerprint("pinned-id")]
        public void Pinned()
        {
        }

        internal sealed class Nested<T>
        {
            public void Works()
            {
            }
        }
    }

    internal sealed class DerivedCalculator : Calculator;
#pragma warning restore CA1812, CA1822

    private static readonly TestBinary Binary =
        new("Fallback", Path.Combine(Path.GetTempPath(), "Shop.Tests", "bin", "Release", "net8.0", "Shop.Tests.dll"));

    private static MethodInfo Method(Type type, string name) => type.GetMethod(name)!;

    private static ObservedTest Observed(MethodInfo method, string? runClass = null) => new()
    {
        Binary = Binary,
        RunClass = runClass ?? method.DeclaringType!.FullName!,
        MethodName = method.Name,
        Method = method,
        Outcome = TestOutcome.Passed,
        Duration = TimeSpan.FromMilliseconds(3),
    };

    [Fact]
    public void TheTargetAndTheAssemblyComeFromTheBinaryPath()
    {
        TestExecution execution = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds))));

        Assert.Equal("net8.0", execution.Target);
        Assert.Equal("Shop.Tests", execution.Identity.Assembly);
    }

    [Fact]
    public void WithoutAPathTheAssemblyIsTheSimpleNameAndThereIsNoTarget()
    {
        TestExecution execution = TestExecutions.Build(
            Observed(Method(typeof(Calculator), nameof(Calculator.Adds))) with { Binary = new TestBinary("Shop.Tests", null) });

        Assert.Null(execution.Target);
        Assert.Equal("Shop.Tests", execution.Identity.Assembly);
    }

    [Fact]
    public void TheNameIsTheDeclaringMethodsAndTheRunClassIsTheConcreteClass()
    {
        MethodInfo inherited = typeof(DerivedCalculator).GetMethod(nameof(Calculator.Adds))!;

        TestIdentity identity = TestExecutions.Build(
            Observed(inherited, runClass: "Xping.Sdk.Core.Tests.Services.Sessions.TestExecutionsTests+DerivedCalculator")).Identity;

        Assert.Equal("Xping.Sdk.Core.Tests.Services.Sessions.TestExecutionsTests+Calculator.Adds", identity.FullyQualifiedName);
        Assert.Equal("Xping.Sdk.Core.Tests.Services.Sessions.TestExecutionsTests+DerivedCalculator", identity.ConcreteClass);
    }

    [Fact]
    public void ARunClassThatIsTheDeclaringClassIsNotRepeated()
    {
        TestIdentity identity = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds)))).Identity;

        Assert.Null(identity.ConcreteClass);
    }

    [Fact]
    public void ANestedGenericClassIsNamedWithPlusAndItsArity()
    {
        MethodInfo method = typeof(Calculator.Nested<>).GetMethod(nameof(Calculator.Nested<int>.Works))!;

        TestIdentity identity = TestExecutions.Build(Observed(method, runClass: "Run.Class")).Identity;

        Assert.Equal(
            "Xping.Sdk.Core.Tests.Services.Sessions.TestExecutionsTests+Calculator+Nested`1.Works",
            identity.FullyQualifiedName);
    }

    [Fact]
    public void AParameterizedTestGetsACaseIdFromTheProducer()
    {
        TestIdentity identity = TestExecutions.Build(
            Observed(Method(typeof(Calculator), nameof(Calculator.Divides))) with { Arguments = [6, 3] }).Identity;

        Assert.NotNull(identity.CaseId);
        Assert.Equal(CaseIdSource.Producer, identity.CaseIdSource);
    }

    [Fact]
    public void TwoCasesOfOneMethodGetDifferentKeys()
    {
        ObservedTest test = Observed(Method(typeof(Calculator), nameof(Calculator.Divides)));

        Assert.NotEqual(
            TestExecutions.Identity(test with { Arguments = [6, 3] }).Key,
            TestExecutions.Identity(test with { Arguments = [6, 2] }).Key);
    }

    [Fact]
    public void ACaseFromTheDisplayNameIsLabelledAsSuch()
    {
        TestIdentity identity = TestExecutions.Build(
            Observed(Method(typeof(Calculator), nameof(Calculator.Divides))) with
            {
                DisplayName = "Calculator.Divides(dividend: 6, divisor: 3)",
                CaseFromDisplayName = true,
            }).Identity;

        Assert.NotNull(identity.CaseId);
        Assert.Equal(CaseIdSource.DisplayName, identity.CaseIdSource);
    }

    [Fact]
    public void RealArgumentsWinOverTheDisplayName()
    {
        TestIdentity identity = TestExecutions.Build(
            Observed(Method(typeof(Calculator), nameof(Calculator.Divides))) with
            {
                Arguments = [6, 3],
                DisplayName = "Calculator.Divides(dividend: 6, divisor: 3)",
                CaseFromDisplayName = true,
            }).Identity;

        Assert.Equal(CaseIdSource.Producer, identity.CaseIdSource);
    }

    [Fact]
    public void WithoutTheFlagTheDisplayNameGivesNoCase()
    {
        TestIdentity identity = TestExecutions.Build(
            Observed(Method(typeof(Calculator), nameof(Calculator.Divides))) with
            {
                DisplayName = "Calculator.Divides(dividend: 6, divisor: 3)",
            }).Identity;

        Assert.Null(identity.CaseId);
    }

    [Fact]
    public void ATestWithoutArgumentsHasNoCase()
    {
        TestIdentity identity = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds)))).Identity;

        Assert.Null(identity.CaseId);
        Assert.Null(identity.CaseIdSource);
    }

    [Fact]
    public void AFingerprintAttributeIsMatchedByName()
    {
        TestIdentity identity = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Pinned)))).Identity;

        Assert.Equal("pinned-id", identity.Fingerprint);
    }

    [Fact]
    public void WithoutAMethodTheNameIsTheRunClassAndTheMethodName()
    {
        TestIdentity identity = TestExecutions.Build(new ObservedTest
        {
            Binary = Binary,
            RunClass = "Shop.Tests.CartTests",
            MethodName = "Totals",
            Outcome = TestOutcome.Passed,
        }).Identity;

        Assert.Equal("Shop.Tests.CartTests.Totals", identity.FullyQualifiedName);
    }

    [Fact]
    public void AFrameworkRetryIsRecordedAsALaterAttempt()
    {
        TestExecution execution = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds))) with
        {
            Retry = new RetryMetadata { AttemptNumber = 2, RetryAttributeName = "RetryFact" },
        });

        Assert.Equal(2, execution.Attempt.Number);
        Assert.Equal(AttemptOrigin.FrameworkRetry, execution.Attempt.Origin);
        Assert.Equal("RetryFact", execution.Attempt.RetryAttribute);
    }

    [Fact]
    public void AFirstAttemptIsTheInitialOne()
    {
        TestExecution execution = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds))) with
        {
            Retry = new RetryMetadata { AttemptNumber = 1, RetryAttributeName = "RetryFact" },
        });

        Assert.Equal(1, execution.Attempt.Number);
        Assert.Equal(AttemptOrigin.Initial, execution.Attempt.Origin);
        Assert.Null(execution.Attempt.RetryAttribute);
    }

    [Fact]
    public void AFailureKeepsItsExceptionAndSite()
    {
        TestExecution execution = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Divides))) with
        {
            Outcome = TestOutcome.Failed,
            ExceptionType = "System.DivideByZeroException",
            Message = "Attempted to divide by zero.",
            StackTrace = "   at Shop.Calculator.Divides(Int32 dividend, Int32 divisor)",
            FailureSite = FailureSite.TestBody,
        });

        Assert.NotNull(execution.Failure);
        Assert.Equal("System.DivideByZeroException", execution.Failure.ExceptionType);
        Assert.Equal("Attempted to divide by zero.", execution.Failure.Message);
        Assert.Equal(FailureSite.TestBody, execution.Failure.Site);
    }

    [Fact]
    public void APassingTestRecordsNoFailureWhateverTheAdapterSaw()
    {
        TestExecution execution = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds))) with
        {
            ExceptionType = "System.Exception",
            Message = "left over",
        });

        Assert.Null(execution.Failure);
    }

    [Fact]
    public void ADeclaredTimeoutIsKept()
    {
        TestExecution execution = TestExecutions.Build(Observed(Method(typeof(Calculator), nameof(Calculator.Adds))) with
        {
            TimeoutBudget = TimeoutBudget.Declared(TimeSpan.FromSeconds(5)),
        });

        Assert.Equal(TimeoutBudget.Declared(TimeSpan.FromSeconds(5)), execution.TimeoutBudget);
    }
}
