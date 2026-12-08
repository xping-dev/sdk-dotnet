/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Sdk.MSTest.Tests;

using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Xping.Sdk.Core.Services.Retry;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Session.Models.Executions;

/// <summary>
/// Runs <see cref="XpingTestBase"/>'s own execution builder, as <c>[TestCleanup]</c> does, without
/// installing a session.
/// </summary>
internal static class TestBaseHarness
{
    /// <summary>Builds the execution the adapter would record for <paramref name="context"/>.</summary>
    /// <param name="context">The test's context.</param>
    /// <param name="testClass">The test class instance's type, which the adapter takes from <c>GetType()</c>.</param>
    /// <param name="binary">The test binary; the test class's assembly by default.</param>
    public static TestExecution Create(TestContext context, Type testClass, TestBinary? binary = null)
    {
        object services = Activator.CreateInstance(
            typeof(XpingBaseServices),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: [new Mock<IRetryDetector<TestContext>>().Object],
            culture: null)!;

        MethodInfo create = typeof(XpingTestBase).GetMethod(
            "CreateTestExecution", BindingFlags.NonPublic | BindingFlags.Static)!;

        return (TestExecution)create.Invoke(
            null,
            [
                services,
                context,
                testClass,
                binary ?? TestBinary.Of(testClass.Assembly),
                DateTime.UtcNow,
                TimeSpan.FromMilliseconds(1),
            ])!;
    }
}

/// <summary>
/// A <see cref="TestContext"/> carrying what the adapter reads: the test's name, its class, its outcome
/// and, for a data row, its arguments.
/// </summary>
internal sealed class HarnessTestContext(string testName, string? fullClassName) : TestContext
{
    // MSTest 3.8 made this abstract; the doubles have no console to display on.
    public override void DisplayMessage(MessageLevel messageLevel, string message) { }

#pragma warning disable CS8609 // Nullability of reference types in return type doesn't match overridden member
    public override System.Collections.IDictionary Properties { get; } = new Dictionary<string, object?>();
#pragma warning restore CS8609

    public override string TestName => testName;

    public override string? FullyQualifiedTestClassName => fullClassName;

    public UnitTestOutcome Outcome { get; init; } = UnitTestOutcome.Passed;

    public override UnitTestOutcome CurrentTestOutcome => Outcome;

    // TestData and TestException have protected setters: MSTest sets them, and so does a double.
    public object?[]? Data
    {
        get => TestData;
        init => TestData = value;
    }

    public Exception? Exception
    {
        get => TestException;
        init => TestException = value;
    }

    public override void AddResultFile(string fileName) { }

    public override void WriteLine(string? message) { }

    public override void WriteLine(string format, params object?[]? args) { }

    public override void Write(string? message) { }

    public override void Write(string format, params object?[]? args) { }
}
