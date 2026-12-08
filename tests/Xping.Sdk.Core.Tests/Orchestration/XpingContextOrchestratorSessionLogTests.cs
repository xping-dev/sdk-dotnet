/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Tests.Helpers;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Tests.Orchestration;

/// <summary>
/// The session summary every adapter prints when a session ends, logged by the orchestrator itself.
/// </summary>
public sealed class XpingContextOrchestratorSessionLogTests
{
    private sealed class Harness(IHost host) : XpingContextOrchestrator(host)
    {
        public void Record() =>
            RecordTestExecution(new TestExecutionBuilder()
                .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName("Tests.Calc.Adds").Build())
                .WithOutcome(TestOutcome.Passed)
                .Build());

        public Task<TestSession?> FinalizeAsync() => FinalizeSessionAsync();
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(string Category, string Message)> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Messages);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(string category, List<(string Category, string Message)> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                messages.Add((category, formatter(state, exception)));
        }
    }

    [Fact]
    public async Task FinalizingASession_LogsItsSummaryOnce()
    {
        using var provider = new CapturingLoggerProvider();
        var store = new RecordingStoreOpener { StorePath = "/repo/.xping" };
        using IHost host = ServiceHelper.BuildOrchestratorHost(
            store, configureServices: services => services.AddSingleton<ILoggerProvider>(provider));
        var orchestrator = new Harness(host);
        orchestrator.Record();

        await orchestrator.FinalizeAsync();
        await orchestrator.FinalizeAsync();
        await orchestrator.DisposeAsync();

        var summary = Assert.Single(
            provider.Messages, m => m.Message.StartsWith("Recorded 1 execution (1 passed) in ", StringComparison.Ordinal));
        Assert.EndsWith(". Session written to /repo/.xping.", summary.Message, StringComparison.Ordinal);
        Assert.Equal(typeof(Harness).FullName!.Replace('+', '.'), summary.Category);
    }

    [Fact]
    public async Task ASessionTheStoreRefusesIsReportedAsNotWritten()
    {
        using var provider = new CapturingLoggerProvider();
        var store = new RecordingStoreOpener { WriteResult = false };
        using IHost host = ServiceHelper.BuildOrchestratorHost(
            store, configureServices: services => services.AddSingleton<ILoggerProvider>(provider));
        var orchestrator = new Harness(host);
        orchestrator.Record();

        await orchestrator.FinalizeAsync();
        await orchestrator.DisposeAsync();

        Assert.Contains(provider.Messages, m => m.Message.EndsWith(
            ". Session not written: no usable local store. Set LogLevel to Debug to see why.", StringComparison.Ordinal));
    }
}
