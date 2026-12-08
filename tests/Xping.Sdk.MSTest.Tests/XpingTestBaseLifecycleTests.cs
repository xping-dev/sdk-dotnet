/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.IO.Compression;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using Assert = Xunit.Assert;

namespace Xping.Sdk.MSTest.Tests;

/// <summary>
/// Drives <see cref="XpingTestBase"/> through <c>[TestInitialize]</c> and <c>[TestCleanup]</c> as MSTest
/// would, and reads back the execution the session stores.
/// </summary>
[Collection(XpingContextCollection.Name)]
public sealed class XpingTestBaseLifecycleTests : IAsyncLifetime
{
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() => XpingContext.ShutdownAsync().AsTask();

    public async Task DisposeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    /// <summary>
    /// What MSTest hands cleanup for a test [Timeout] abandoned: the outcome still InProgress (#289).
    /// </summary>
    [Fact]
    public async Task ATestAbandonedByItsTimeoutIsStoredAsATimeoutWithItsBudget()
    {
        TestExecution execution = await RunAsync(UnitTestOutcome.InProgress).ConfigureAwait(true);

        Assert.Equal(TestOutcome.Timeout, execution.Outcome);
        Assert.Equal(TimeoutBudget.Declared(TimeSpan.FromMilliseconds(500)), execution.TimeoutBudget);
    }

    [Fact]
    public async Task APassingTestIsStoredAsPassed()
    {
        TestExecution execution = await RunAsync(UnitTestOutcome.Passed).ConfigureAwait(true);

        Assert.Equal(TestOutcome.Passed, execution.Outcome);
        Assert.Equal(AttemptOrigin.Initial, execution.Attempt.Origin);
        Assert.Null(execution.Failure);
    }

    /// <summary>
    /// The identity a stored execution carries: the declaring name, nested types joined with
    /// <c>+</c>; the assembly and target from the test binary's path; the source from its PDB.
    /// </summary>
    [Fact]
    public async Task AStoredExecutionIsIdentifiedFromItsMethodAndItsBinary()
    {
        TestExecution execution = await RunAsync(UnitTestOutcome.Passed).ConfigureAwait(true);

        Assert.Equal(
            typeof(TimedTestClass).FullName + "." + nameof(TimedTestClass.TimesOut),
            execution.Identity.FullyQualifiedName);
        Assert.Null(execution.Identity.ConcreteClass);
        Assert.Equal(typeof(TimedTestClass).Assembly.GetName().Name, execution.Identity.Assembly);
        Assert.Equal(
            Path.GetFileName(Path.GetDirectoryName(typeof(TimedTestClass).Assembly.Location)),
            execution.Target);
        Assert.EndsWith("XpingTestBaseLifecycleTests.cs", execution.Identity.Source?.File, StringComparison.Ordinal);
        Assert.Null(execution.Identity.CaseId);
    }

    /// <summary>
    /// A start that failed holds until the session ends, so every later test runs untracked rather
    /// than failing on services that never started.
    /// </summary>
    [Fact]
    public async Task ATestAfterTheSdkFailedToStartRunsUntracked()
    {
        // An undefined log level is invalid, and strict mode turns an invalid configuration into a failed start.
        XpingContext.Initialize(new XpingConfiguration
        {
            LocalStorePath = _scratchStore,
            StrictMode = true,
            LogLevel = (LogLevel)42,
        });
        Assert.Throws<XpingConfigurationException>(() => XpingContext.StartBaseServices());
        var test = new TimedTestClass
        {
            TestContext = new LifecycleTestContext(
                nameof(TimedTestClass.TimesOut), typeof(TimedTestClass).FullName!, UnitTestOutcome.Passed),
        };

        Exception? exception = Record.Exception(() =>
        {
            test.XpingTestInitialize();
            test.XpingTestCleanup();
        });
        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        Assert.Null(exception);
        Assert.False(Directory.Exists(_scratchStore));
    }

    private async Task<TestExecution> RunAsync(UnitTestOutcome reported)
    {
        XpingContext.Initialize(new XpingConfiguration { LocalStorePath = _scratchStore });

        var test = new TimedTestClass
        {
            TestContext = new LifecycleTestContext(
                nameof(TimedTestClass.TimesOut), typeof(TimedTestClass).FullName!, reported),
        };
        test.XpingTestInitialize();
        test.XpingTestCleanup();

        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        string file = Assert.Single(Directory.GetFiles(_scratchStore, "*.json.gz", SearchOption.AllDirectories));
        using var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return Assert.Single(SessionDocument.Read(await reader.ReadToEndAsync().ConfigureAwait(true)).Session.Executions);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "MicrosoftCodeAnalysisCorrectness",
        "MSTEST0003:Test method signature is invalid",
        Justification = "Test helper class driven by hand, not run by the MSTest runner")]
    private sealed class TimedTestClass : XpingTestBase
    {
        [TestMethod]
        [Timeout(500)]
        public void TimesOut()
        {
        }
    }

    private sealed class LifecycleTestContext(string testName, string fullClassName, UnitTestOutcome outcome) : TestContext
    {
        // MSTest 3.8 made this abstract; the doubles have no console to display on.
        public override void DisplayMessage(MessageLevel messageLevel, string message) { }

#pragma warning disable CS8609 // Nullability of reference types in return type doesn't match overridden member
        public override System.Collections.IDictionary Properties { get; } = new Dictionary<string, object?>();
#pragma warning restore CS8609

        public override string TestName => testName;

        public override string? FullyQualifiedTestClassName => fullClassName;

        public override UnitTestOutcome CurrentTestOutcome => outcome;

        public override void AddResultFile(string fileName) { }

        public override void WriteLine(string? message) { }

        public override void WriteLine(string format, params object?[]? args) { }

        public override void Write(string? message) { }

        public override void Write(string format, params object?[]? args) { }
    }
}
