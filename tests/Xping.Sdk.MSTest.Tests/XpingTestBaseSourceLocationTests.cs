/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Sdk.MSTest.Tests;

using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Diagnostics;
using Xping.Session.Models.Executions;
using Xunit;
using Assert = Xunit.Assert;

/// <summary>
/// Covers where an MSTest execution is said to be declared.
/// </summary>
/// <remarks>
/// MSTest's <see cref="TestContext"/> exposes no source information at all, so the location comes
/// entirely from the assembly's debug symbols, keyed by the <see cref="MethodInfo"/> the adapter
/// already resolves for the fingerprint and the timeout budget, and made relative to the repository root. These tests drive the real
/// <c>CreateTestExecution</c> so the wiring is covered, not just the lookup.
/// </remarks>
public sealed class XpingTestBaseSourceLocationTests
{
    private const string ThisFile = "XpingTestBaseSourceLocationTests.cs";

    [Fact]
    public void ARecordedExecutionCarriesTheDeclarationSiteOfItsTestMethod()
    {
        TestIdentity identity = Identify(
            typeof(SampleTestClass), nameof(SampleTestClass.SampleTestMethod));

        Assert.NotNull(identity.Source);
        Assert.EndsWith(ThisFile, identity.Source.File, StringComparison.Ordinal);
        Assert.False(Path.IsPathRooted(identity.Source.File));
        Assert.Equal(LocationOf<SampleTestClass>(nameof(SampleTestClass.SampleTestMethod)).Line,
            identity.Source?.Line);
    }

    /// <summary>
    /// An async test is the shape that would otherwise be lost: its body lives in a compiler-built
    /// state machine, and the method the author wrote keeps only hidden sequence points.
    /// </summary>
    [Fact]
    public void AnAsyncTestMethodIsLocatedAtItsOwnBody()
    {
        TestIdentity identity = Identify(
            typeof(SampleTestClass), nameof(SampleTestClass.AsyncTestMethod));

        Assert.NotNull(identity.Source?.Line);
        Assert.Equal(LocationOf<SampleTestClass>(nameof(SampleTestClass.AsyncTestMethod)).Line,
            identity.Source?.Line);
    }

    /// <summary>
    /// A test method inherited from a base fixture is located where it is written, not where it is
    /// used — the same <c>ReflectedType</c>/<c>DeclaringType</c> split the assembly name has to
    /// navigate, resolved the other way round because a PDB records where code was compiled.
    /// </summary>
    [Fact]
    public void AnInheritedTestMethodIsLocatedInTheBaseFixtureThatDeclaresIt()
    {
        TestIdentity identity = Identify(
            typeof(DerivedTestClass), nameof(BaseTestClass.InheritedTestMethod));

        Assert.Equal(LocationOf<BaseTestClass>(nameof(BaseTestClass.InheritedTestMethod)).Line,
            identity.Source?.Line);
    }

    /// <summary>
    /// A method the adapter cannot resolve leaves nothing to look up. The execution must still be
    /// recorded — a missing location is not a reason to lose the run.
    /// </summary>
    [Fact]
    public void AnUnresolvableTestMethodRecordsTheExecutionWithoutALocation()
    {
        TestIdentity identity = Identify(typeof(SampleTestClass), "NoSuchMethod");

        Assert.Null(identity.Source);
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static (string? File, int? Line) LocationOf<T>(string method) =>
        SourceLocationLookup.Of(typeof(T).GetMethod(method)!, TestBinary.Of(typeof(T).Assembly).RepositoryRoot);

    /// <summary>
    /// Runs the adapter's own execution builder and returns the identity it recorded.
    /// </summary>
    private static TestIdentity Identify(Type testClass, string testName) =>
        TestBaseHarness.Create(new HarnessTestContext(testName, testClass.FullName), testClass).Identity;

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
        public async Task AsyncTestMethod()
        {
            await Task.Yield();
        }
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
