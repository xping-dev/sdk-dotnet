/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Tests.Helpers;

namespace Xping.Sdk.Core.Tests.Orchestration;

/// <summary>
/// How <see cref="XpingContextOrchestrator"/> reads <c>XPING_STRICTMODE</c> when its options never
/// resolve. Kept apart from <see cref="XpingContextOrchestratorTests"/> because the orchestrator reads
/// the process environment itself, so these tests set the real variable.
/// </summary>
[Collection("Sequential")]
public sealed class XpingContextOrchestratorStrictModeEnvironmentTests : IDisposable
{
    private const string VariableName = "XPING_STRICTMODE";

    private readonly string? _ambientValue = Environment.GetEnvironmentVariable(VariableName);

    public void Dispose() => Environment.SetEnvironmentVariable(VariableName, _ambientValue);

    private sealed class TestOrchestrator(IHost host) : XpingContextOrchestrator(host)
    {
        public bool Collecting => IsCollecting;
    }

    [Fact]
    public async Task XpingStrictModeFalseWinsOverTheXpingSectionWhenTheOptionsFailToResolve()
    {
        Environment.SetEnvironmentVariable(VariableName, "false");
        var host = ServiceHelper.BuildRegisteredOrchestratorHost(
            new XpingConfiguration(),
            new RecordingStoreOpener(),
            appConfiguration: new Dictionary<string, string?> { ["Xping:StrictMode"] = "true" },
            configureServices: services => services.Configure<XpingConfiguration>(
                _ => throw new InvalidOperationException("options broke")));

        var orchestrator = new TestOrchestrator(host);

        Assert.False(orchestrator.Collecting);
        await orchestrator.DisposeAsync();
    }
}
