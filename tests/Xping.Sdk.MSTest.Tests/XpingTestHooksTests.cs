/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Configuration;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using Xunit;
using Assert = Xunit.Assert;

namespace Xping.Sdk.MSTest.Tests;

/// <summary>
/// The global hooks record a test with no base class, from the <see cref="TestContext"/> MSTest hands
/// a <c>[GlobalTestInitialize]</c> and <c>[GlobalTestCleanup]</c> method.
/// </summary>
[Collection(XpingContextCollection.Name)]
public sealed class XpingTestHooksTests : IAsyncLifetime
{
    private readonly string _scratchStore = Path.Combine(
        Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
        XpingContext.Initialize(new XpingConfiguration { LocalStorePath = _scratchStore });
    }

    public async Task DisposeAsync()
    {
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
        if (Directory.Exists(_scratchStore))
            Directory.Delete(_scratchStore, recursive: true);
    }

    [Fact]
    public async Task ATestWithoutABaseClassIsRecordedUnderItsDeclaringName()
    {
        var context = new HarnessTestContext(nameof(PlainTests.Adds), typeof(PlainTests).FullName);

        XpingTestHooks.TestStarting(context);
        XpingTestHooks.TestFinished(context);
        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        TestExecution execution = Assert.Single(ReadTheOnlySession().Executions);
        Assert.Equal(typeof(PlainTests).FullName + "." + nameof(PlainTests.Adds), execution.Identity.FullyQualifiedName);
        Assert.Equal(typeof(PlainTests).Assembly.GetName().Name, execution.Identity.Assembly);
        Assert.Equal(TestOutcome.Passed, execution.Outcome);
    }

    [Fact]
    public async Task ADataRowKeepsItsArgumentsAsTheProducersCase()
    {
        var context = new HarnessTestContext(nameof(PlainTests.Divides), typeof(PlainTests).FullName) { Data = [6, 3] };

        XpingTestHooks.TestStarting(context);
        XpingTestHooks.TestFinished(context);
        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        TestIdentity identity = Assert.Single(ReadTheOnlySession().Executions).Identity;
        Assert.Equal(CaseIdSource.Producer, identity.CaseIdSource);
    }

    // The base class records it already; the hooks leave it alone so it is not recorded twice.
    [Fact]
    public async Task AClassThatInheritsTheBaseClassIsLeftToIt()
    {
        var context = new HarnessTestContext(nameof(BasedTests.Works), typeof(BasedTests).FullName);

        XpingTestHooks.TestStarting(context);
        XpingTestHooks.TestFinished(context);
        await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(true);

        Assert.False(Directory.Exists(_scratchStore) && Directory.EnumerateFiles(_scratchStore, "*.json.gz", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void FinishingATestThatNeverStartedRecordsNothing()
    {
        var context = new HarnessTestContext(nameof(PlainTests.Adds), typeof(PlainTests).FullName);

        Exception? thrown = Record.Exception(() => XpingTestHooks.TestFinished(context));

        Assert.Null(thrown);
    }

    private TestSession ReadTheOnlySession()
    {
        string file = Assert.Single(Directory.GetFiles(_scratchStore, "*.json.gz", SearchOption.AllDirectories));
        using var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return SessionDocument.Read(reader.ReadToEnd()).Session;
    }

    // Fixtures resolved by reflection only, never run by MSTest: private, so not valid test classes.
#pragma warning disable CA1812, CA1822, MSTEST0003
    private sealed class PlainTests
    {
        [TestMethod]
        public void Adds()
        {
        }

        [TestMethod]
        [DataRow(6, 3)]
        public void Divides(int dividend, int divisor) => _ = dividend / divisor;
    }

    private sealed class BasedTests : XpingTestBase
    {
        [TestMethod]
        public void Works()
        {
        }
    }
#pragma warning restore CA1812, CA1822, MSTEST0003
}
