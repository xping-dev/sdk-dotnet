/*
 * © 2027 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Services.Diagnostics;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Tests.Services.Diagnostics;

public sealed class XUnitFixtureFailureTests
{
    // xUnit v2 2.9.2 and v3 4.0.2 both name constructor failures. Only v3 wrapped the other steps.
    [Theory]
    [InlineData("Class fixture type 'Probe.BadConstructor' threw in its constructor", FailureSite.FixtureSetup, "BadConstructor..ctor")]
    [InlineData("Class fixture type 'Probe.BadArg' had one or more unresolved constructor arguments: Int32 n", FailureSite.FixtureSetup, "BadArg..ctor")]
    [InlineData("Class fixture type 'Probe.BadInit' threw in InitializeAsync\r\ninit sentinel", FailureSite.FixtureSetup, "BadInit.InitializeAsync")]
    [InlineData("Class fixture type 'Probe.BadDispose' threw in Dispose", FailureSite.FixtureTeardown, "BadDispose.Dispose")]
    [InlineData("Class fixture type 'Probe.BadAsyncDispose' threw in DisposeAsync\nasync dispose sentinel", FailureSite.FixtureTeardown, "BadAsyncDispose.DisposeAsync")]
    public void Read_UsesTheMemberNamedByTheWrapper(string message, FailureSite site, string member)
    {
        Assert.Equal((site, member), XUnitFixtureFailure.Read(message));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("init sentinel")]
    [InlineData("Class fixture type '' threw in its constructor")]
    [InlineData("Class fixture type 'unterminated")]
    public void Read_NoFixtureName_LeavesTheDecisionToTheAdapter(string? message)
    {
        Assert.Null(XUnitFixtureFailure.Read(message));
    }
}
