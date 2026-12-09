/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Sdk.MSTest.Tests;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Models.Executions;
using Xunit;
using Assert = Xunit.Assert;

/// <summary>
/// Covers the identity an MSTest execution is recorded under (Spec 061 §4).
/// </summary>
/// <remarks>
/// Issue #109 recorded the first namespace segment as the assembly. The assembly now comes from the
/// test binary's path, never from a name.
/// </remarks>
public sealed class XpingTestBaseIdentityTests
{
    [Fact]
    public void TheNameIsTheDeclaringMethodsWithNestedTypesJoinedByPlus()
    {
        TestExecution execution = TestBaseHarness.Create(
            new HarnessTestContext(nameof(SampleTestClass.SampleTestMethod), typeof(SampleTestClass).FullName),
            typeof(SampleTestClass));

        Assert.Equal(
            typeof(SampleTestClass).FullName + "." + nameof(SampleTestClass.SampleTestMethod),
            execution.Identity.FullyQualifiedName);
        Assert.Contains("+SampleTestClass.", execution.Identity.FullyQualifiedName, StringComparison.Ordinal);
        Assert.Null(execution.Identity.ConcreteClass);
    }

    [Fact]
    public void TheAssemblyAndTargetComeFromTheTestBinarysPath()
    {
        string path = Path.Combine(Path.GetTempPath(), "Shop.Tests", "bin", "Debug", "net8.0", "Shop.Tests.dll");

        TestExecution execution = TestBaseHarness.Create(
            new HarnessTestContext(nameof(SampleTestClass.SampleTestMethod), typeof(SampleTestClass).FullName),
            typeof(SampleTestClass),
            new TestBinary("Xping.Sdk.MSTest.Tests", path));

        Assert.Equal("Shop.Tests", execution.Identity.Assembly);
        Assert.Equal("net8.0", execution.Target);
    }

    [Fact]
    public void ByDefaultTheAssemblyIsTheTestClasssOwnNotItsNamespaceRoot()
    {
        string expected = typeof(SampleTestClass).Assembly.GetName().Name!;
        Assert.NotEqual(typeof(SampleTestClass).FullName!.Split('.')[0], expected);

        TestExecution execution = TestBaseHarness.Create(
            new HarnessTestContext(nameof(SampleTestClass.SampleTestMethod), typeof(SampleTestClass).FullName),
            typeof(SampleTestClass));

        Assert.Equal(expected, execution.Identity.Assembly);
    }

    /// <summary>
    /// A test method inherited from a base fixture is named where it is declared, and the class it
    /// ran on is kept as the concrete class (Spec 002 §4.4).
    /// </summary>
    [Fact]
    public void AnInheritedTestMethodIsNamedOnItsBaseAndKeepsTheClassItRanOn()
    {
        TestExecution execution = TestBaseHarness.Create(
            new HarnessTestContext(nameof(BaseTestClass.InheritedTestMethod), typeof(DerivedTestClass).FullName),
            typeof(DerivedTestClass));

        Assert.Equal(
            typeof(BaseTestClass).FullName + "." + nameof(BaseTestClass.InheritedTestMethod),
            execution.Identity.FullyQualifiedName);
        Assert.Equal(typeof(DerivedTestClass).FullName, execution.Identity.ConcreteClass);
        Assert.Equal(typeof(DerivedTestClass).Assembly.GetName().Name, execution.Identity.Assembly);
    }

    /// <summary>
    /// A method lookup that misses must not lose the run: the execution is named from what MSTest
    /// reported, and the assembly still comes from the binary.
    /// </summary>
    [Fact]
    public void AnUnresolvableTestMethodIsNamedFromWhatMSTestReported()
    {
        TestExecution execution = TestBaseHarness.Create(
            new HarnessTestContext("NoSuchMethodOnThisClass", typeof(SampleTestClass).FullName),
            typeof(SampleTestClass));

        Assert.Equal(typeof(SampleTestClass).FullName + ".NoSuchMethodOnThisClass", execution.Identity.FullyQualifiedName);
        Assert.Equal(typeof(SampleTestClass).Assembly.GetName().Name, execution.Identity.Assembly);
    }

    [Fact]
    public void ADataRowGetsACaseIdFromTheProducer()
    {
        var context = new HarnessTestContext(nameof(SampleTestClass.DataTestMethod), typeof(SampleTestClass).FullName)
        {
            Data = [6, 3],
        };

        TestExecution execution = TestBaseHarness.Create(context, typeof(SampleTestClass));

        Assert.NotNull(execution.Identity.CaseId);
        Assert.Equal(CaseIdSource.Producer, execution.Identity.CaseIdSource);
    }

    [Fact]
    public void TwoDataRowsOfOneMethodGetDifferentKeys()
    {
        TestExecution first = TestBaseHarness.Create(
            new HarnessTestContext(nameof(SampleTestClass.DataTestMethod), typeof(SampleTestClass).FullName) { Data = [6, 3] },
            typeof(SampleTestClass));
        TestExecution second = TestBaseHarness.Create(
            new HarnessTestContext(nameof(SampleTestClass.DataTestMethod), typeof(SampleTestClass).FullName) { Data = [6, 2] },
            typeof(SampleTestClass));

        Assert.Equal(first.Identity.FullyQualifiedName, second.Identity.FullyQualifiedName);
        Assert.NotEqual(first.Identity.Key, second.Identity.Key);
    }

    [Fact]
    public void ATestWithoutDataHasNoCase()
    {
        TestExecution execution = TestBaseHarness.Create(
            new HarnessTestContext(nameof(SampleTestClass.SampleTestMethod), typeof(SampleTestClass).FullName),
            typeof(SampleTestClass));

        Assert.Null(execution.Identity.CaseId);
        Assert.Null(execution.Identity.CaseIdSource);
    }

    [Fact]
    public void AFailedTestKeepsItsException()
    {
        var context = new HarnessTestContext(nameof(SampleTestClass.SampleTestMethod), typeof(SampleTestClass).FullName)
        {
            Outcome = UnitTestOutcome.Failed,
            Exception = new InvalidOperationException("boom"),
        };

        TestExecution execution = TestBaseHarness.Create(context, typeof(SampleTestClass));

        Assert.Equal(TestOutcome.Failed, execution.Outcome);
        Assert.Equal("System.InvalidOperationException", execution.Failure?.ExceptionType);
        Assert.Equal("boom", execution.Failure?.Message);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1812:Avoid uninstantiated internal classes",
        Justification = "Class is resolved and inspected via reflection, not instantiated directly")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "MicrosoftCodeAnalysisCorrectness",
        "MSTEST0003:Test method signature is invalid",
        Justification = "Test helper class used via reflection, not run by the MSTest runner")]
    private sealed class SampleTestClass
    {
        [TestMethod]
        public void SampleTestMethod()
        {
        }

        [TestMethod]
        [DataRow(6, 3)]
        public void DataTestMethod(int dividend, int divisor) => _ = dividend / divisor;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1812:Avoid uninstantiated internal classes",
        Justification = "Class is resolved and inspected via reflection, not instantiated directly")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "MicrosoftCodeAnalysisCorrectness",
        "MSTEST0003:Test method signature is invalid",
        Justification = "Test helper class used via reflection, not run by the MSTest runner")]
    private class BaseTestClass
    {
        [TestMethod]
        public void InheritedTestMethod()
        {
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1812:Avoid uninstantiated internal classes",
        Justification = "Class is resolved and inspected via reflection, not instantiated directly")]
    private sealed class DerivedTestClass : BaseTestClass
    {
    }
}
