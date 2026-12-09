/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Moq;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Diagnostics;
using Xping.Session.Models.Executions;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Xping.Sdk.XUnit.Tests;

/// <summary>
/// What the sink records for one xUnit test: the assembly and target from the test binary, the
/// declaring name, and where the test is declared.
/// </summary>
public sealed class XpingMessageSinkRecordTests
{
    private const string ThisFile = "tests/Xping.Sdk.XUnit.Tests/XpingMessageSinkRecordTests.cs";

    private static readonly TestBinary ThisBinary = TestBinary.Of(typeof(XpingMessageSinkRecordTests).Assembly);

    // Issue #109: the assembly is the simple name, never xUnit's version-qualified display name.
    [Fact]
    public void TheAssemblyAndTargetComeFromTheTestBinaryNotTheAssemblyDisplayName()
    {
        var binary = new TestBinary(
            "Fallback", Path.Combine(Path.GetTempPath(), "SampleApp.XUnit", "bin", "Debug", "net8.0", "SampleApp.XUnit.dll"));

        TestExecution execution = Record(Test(source: null), binary);

        Assert.Equal("SampleApp.XUnit", execution.Identity.Assembly);
        Assert.Equal("net8.0", execution.Target);
    }

    [Fact]
    public void TheNameIsTheDeclaringMethodsAndTheRunClassIsKeptWhenItDiffers()
    {
        TestExecution execution = Record(Test(source: null, runClass: "Some.Derived.Class"), ThisBinary);

        Assert.Equal(typeof(XpingMessageSinkRecordTests).FullName + "." + nameof(Probe), execution.Identity.FullyQualifiedName);
        Assert.Equal("Some.Derived.Class", execution.Identity.ConcreteClass);
    }

    /// <summary>
    /// When the runner supplied source information, it is preferred: it is the framework's own answer
    /// and costs nothing to read. It is made relative to the repository root.
    /// </summary>
    [Fact]
    public void TheRunnersOwnSourceInformationIsUsedWhenItSuppliedAny()
    {
        string supplied = Path.Combine(ThisBinary.RepositoryRoot!, "tests", "CartTests.cs");

        TestExecution execution = Record(Test(source: (supplied, 42)), ThisBinary);

        Assert.Equal("tests/CartTests.cs", execution.Identity.Source!.File);
        Assert.Equal(42, execution.Identity.Source.Line);
    }

    /// <summary>
    /// A path the runner gives goes through the importers' rule (Spec 061 §3): one that is not under
    /// the repository root, a deterministic build's included, is not a source the CLI could find.
    /// </summary>
    [Fact]
    public void ARunnerPathOutsideTheRepositoryGivesNoSource()
    {
        TestExecution execution = Record(Test(source: ("/_/tests/CartTests.cs", 42)), ThisBinary);

        Assert.Null(execution.Identity.Source);
    }

    /// <summary>
    /// A runner that did not enable source discovery leaves <c>SourceInformation</c> null; the PDB
    /// gives the declaration instead.
    /// </summary>
    [Fact]
    public void NoSourceInformationFallsBackToTheAssemblysDebugSymbols()
    {
        TestExecution execution = Record(Test(source: null), ThisBinary);

        Assert.Equal(ThisFile, execution.Identity.Source!.File);
        Assert.Equal(SourceLocationLookup.Of(ProbeMethod(), ThisBinary.RepositoryRoot).Line, execution.Identity.Source.Line);
    }

    /// <summary>
    /// Source information present but empty is the same as absent: xUnit reports it that way for a
    /// test case it could not locate.
    /// </summary>
    [Fact]
    public void EmptySourceInformationFallsBackRatherThanReportingABlankPath()
    {
        TestExecution execution = Record(Test(source: (string.Empty, null)), ThisBinary);

        Assert.Equal(ThisFile, execution.Identity.Source!.File);
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static TestExecution Record(ITest test, TestBinary binary)
    {
        var sink = new XpingMessageSink(
            Mock.Of<IMessageSink>(), Mock.Of<IRetryDetector<ITest>>(), binary, _ => { }, () => Task.CompletedTask);

        return sink.CreateTestExecution(
            test, TestOutcome.Passed, DateTime.UtcNow, TimeSpan.FromMilliseconds(1),
            exceptionType: null, errorMessage: null, stackTrace: null, attemptNumber: null);
    }

    /// <summary>
    /// A test whose method is <see cref="Probe"/> in this assembly, so the PDB route has real debug
    /// symbols to find, run on <paramref name="runClass"/>.
    /// </summary>
    private static ITest Test((string File, int? Line)? source, string? runClass = null)
    {
        var testClass = new Mock<ITestClass>();
        testClass.SetupGet(c => c.Class).Returns(runClass is null
            ? Reflector.Wrap(typeof(XpingMessageSinkRecordTests))
            : Mock.Of<ITypeInfo>(t => t.Name == runClass));

        var testMethod = new Mock<ITestMethod>();
        testMethod.SetupGet(m => m.Method).Returns(Reflector.Wrap(ProbeMethod()));
        testMethod.SetupGet(m => m.TestClass).Returns(testClass.Object);

        var testCase = new Mock<ITestCase>();
        testCase.SetupGet(c => c.TestMethod).Returns(testMethod.Object);
        testCase.SetupGet(c => c.DisplayName).Returns(nameof(Probe));
        if (source is { } given)
        {
            var information = new Mock<ISourceInformation>();
            information.SetupGet(s => s.FileName).Returns(given.File);
            information.SetupGet(s => s.LineNumber).Returns(given.Line);
            testCase.SetupGet(c => c.SourceInformation).Returns(information.Object);
        }

        var test = new Mock<ITest>();
        test.SetupGet(t => t.TestCase).Returns(testCase.Object);
        test.SetupGet(t => t.DisplayName).Returns(nameof(Probe));
        return test.Object;
    }

    private static MethodInfo ProbeMethod() =>
        typeof(XpingMessageSinkRecordTests).GetMethod(nameof(Probe), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void Probe()
    {
    }
}
