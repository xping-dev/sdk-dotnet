/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Extensions;
using Xping.Sdk.Core.Tests.Helpers;

namespace Xping.Sdk.Core.Tests.Orchestration;

/// <summary>
/// Tests that mutate the XPING_STRICTMODE environment variable.  They are placed in the
/// "Sequential" xUnit collection (<see cref="SequentialCollection"/>) so that they never run
/// concurrently with other test classes that construct an orchestrator and could observe a
/// stale env-var value.
/// </summary>
[Collection("Sequential")]
public sealed class XpingContextOrchestratorEnvVarTests
{
    private const string InvalidLogLevel =
        "LogLevel has an undefined value (42). " +
        "Valid values are Trace, Debug, Information, Warning, Error, Critical, and None.";

    private sealed class TestOrchestrator(IHost host) : XpingContextOrchestrator(host);

    [Fact]
    public void Constructor_WithInvalidConfig_AndStrictModeViaEnvVar_ThrowsXpingConfigurationException()
    {
        using var _ = WithEnv(("XPING_STRICTMODE", "true"));
        var host = ServiceHelper.BuildInvalidConfigHost();

        Assert.Throws<XpingConfigurationException>(() => new TestOrchestrator(host));
    }

    [Fact]
    public async Task Constructor_WithInvalidConfig_AndStrictModeDisabled_DoesNotThrow()
    {
        using var _ = WithEnv(("XPING_STRICTMODE", null));
        var host = ServiceHelper.BuildInvalidConfigHost();

        var orchestrator = new TestOrchestrator(host);

        await orchestrator.DisposeAsync();
    }

    [Fact]
    public void AStrictModeConfigurationErrorJoinsTheErrorsAsSentences()
    {
        using var _ = WithEnv(("XPING_STRICTMODE", "true"));
        var host = ServiceHelper.BuildInvalidConfigHost();

        var ex = Assert.Throws<XpingConfigurationException>(() => new TestOrchestrator(host));
        Assert.Equal("Xping configuration invalid: " + InvalidLogLevel, ex.Message);
    }

    [Fact]
    public void AddXping_WithStrictModeViaEnvVar_SetsStrictModeOnOptions()
    {
        using var _ = WithEnv(("XPING_STRICTMODE", "true"));
        var services = new ServiceCollection();
        services.AddXping(new XpingConfiguration());
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.True(provider.GetRequiredService<IOptions<XpingConfiguration>>().Value.StrictMode);
    }

    [Fact]
    public async Task AConfigurationErrorIsLoggedWithEachErrorAsOneSentence()
    {
        // The docs quote this line word for word.
        using var _ = WithEnv(("XPING_STRICTMODE", null));
        using var logs = new CapturingLoggerProvider();

        using IHost host = ServiceHelper.BuildInvalidConfigHost(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        var orchestrator = new TestOrchestrator(host);
        await orchestrator.DisposeAsync();

        Assert.Contains(
            "Configuration validation failed: " + InvalidLogLevel + " SDK disabled - tests run without Xping tracking.",
            logs.Messages);
    }

    [Fact]
    public async Task TheDisabledMessageNamesTheSettingThatTurnedTheSdkOff()
    {
        using var _ = WithEnv(("XPING_ENABLED", null));
        using var logs = new CapturingLoggerProvider();

        using IHost host = ServiceHelper.BuildRegisteredOrchestratorHost(
            new XpingConfiguration { Enabled = false },
            new RecordingStoreOpener(),
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        var orchestrator = new TestOrchestrator(host);
        await orchestrator.DisposeAsync();

        Assert.Contains(
            "SDK is disabled via configuration (Enabled=false). Tests run without Xping tracking.",
            logs.Messages);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(List<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (messages)
                messages.Add(formatter(state, exception));
        }
    }

    // Sets each variable for the test and puts the process environment back afterwards.
    private static Restorer WithEnv(params (string Name, string? Value)[] variables)
    {
        var originals = variables.Select(v => (v.Name, System.Environment.GetEnvironmentVariable(v.Name))).ToList();
        foreach ((string name, string? value) in variables)
            System.Environment.SetEnvironmentVariable(name, value);
        return new Restorer(originals);
    }

    private sealed class Restorer(List<(string Name, string? Value)> originals) : IDisposable
    {
        public void Dispose()
        {
            foreach ((string name, string? value) in originals)
                System.Environment.SetEnvironmentVariable(name, value);
        }
    }
}
