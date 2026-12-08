/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Extensions;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Core.Services.Variables;
using Xping.Session.Models;

namespace Xping.Sdk.Core.Tests.Helpers;

/// <summary>
/// Shared factory helpers for building DI containers and host instances in tests.
/// </summary>
internal static class ServiceHelper
{
    /// <summary>
    /// Builds an <see cref="ITestExecutionCollector"/> from DI.
    /// </summary>
    public static ITestExecutionCollector BuildCollector(Action<XpingConfiguration>? configure = null)
    {
        var services = new ServiceCollection();
        services.Configure<XpingConfiguration>(o =>
        {
            o.Enabled = true;
            configure?.Invoke(o);
        });
        services.AddXpingCollectors();
        return services.BuildServiceProvider().GetRequiredService<ITestExecutionCollector>();
    }

    /// <summary>
    /// Builds an <see cref="IHost"/> wired like the real one, with the store and the environment
    /// replaced: sessions go to <paramref name="store"/>, and only <paramref name="variables"/> are seen.
    /// </summary>
    public static IHost BuildOrchestratorHost(
        RecordingStoreOpener store,
        Action<XpingConfiguration>? configure = null,
        FakeEnvironmentVariableProvider? variables = null,
        IDictionary<string, string?>? appConfiguration = null,
        bool validate = false,
        Action<IServiceCollection>? configureServices = null)
    {
        return new HostBuilder()
            .ConfigureAppConfiguration((_, configBuilder) =>
            {
                if (appConfiguration != null)
                    configBuilder.AddInMemoryCollection(appConfiguration);
            })
            .ConfigureServices(services =>
            {
                services.Configure<XpingConfiguration>(o =>
                {
                    o.Enabled = true;
                    configure?.Invoke(o);
                });

                // The real pipeline's validator, so an OptionsValidationException fires on .Value access.
                if (validate)
                    services.AddSingleton<IValidateOptions<XpingConfiguration>, XpingConfigurationValidator>();

                services.AddXpingCollectors();
                services.AddXpingInfrastructure();
                services.AddSingleton<ISessionStoreOpener>(store);
                services.AddSingleton<IEnvironmentVariableProvider>(variables ?? new FakeEnvironmentVariableProvider());
                configureServices?.Invoke(services);
            })
            .Build();
    }

    /// <summary>
    /// Builds a host whose configuration fails validation (an undefined log level), so the orchestrator
    /// meets an <see cref="Microsoft.Extensions.Options.OptionsValidationException"/>.
    /// </summary>
    public static IHost BuildInvalidConfigHost(
        RecordingStoreOpener? store = null,
        IDictionary<string, string?>? appConfiguration = null,
        bool strictMode = false,
        Action<IServiceCollection>? configureServices = null) =>
        BuildOrchestratorHost(
            store ?? new RecordingStoreOpener(),
            o =>
            {
                o.LogLevel = (Microsoft.Extensions.Logging.LogLevel)42;
                o.StrictMode = strictMode;
            },
            appConfiguration: appConfiguration,
            validate: true,
            configureServices: configureServices);

    /// <summary>
    /// Builds an <see cref="IHost"/> through the real <c>AddXping(XpingConfiguration)</c> registration,
    /// with the store and the environment replaced. Unlike <see cref="BuildOrchestratorHost"/>, the
    /// options here are exactly what a suite calling <c>XpingContext.Initialize(config)</c> gets,
    /// <c>XPING_*</c> overrides included.
    /// </summary>
    public static IHost BuildRegisteredOrchestratorHost(
        XpingConfiguration configuration,
        RecordingStoreOpener store,
        IDictionary<string, string?>? appConfiguration = null,
        Action<IServiceCollection>? configureServices = null)
    {
        return new HostBuilder()
            .ConfigureAppConfiguration((_, configBuilder) =>
            {
                if (appConfiguration != null)
                    configBuilder.AddInMemoryCollection(appConfiguration);
            })
            .ConfigureServices(services =>
            {
                services.AddXping(configuration);
                services.AddSingleton<ISessionStoreOpener>(store);
                services.AddSingleton<IEnvironmentVariableProvider>(new FakeEnvironmentVariableProvider());
                configureServices?.Invoke(services);
            })
            .Build();
    }
}

/// <summary>
/// Opens an in-memory store that keeps every session written to it, and remembers where each open
/// started from.
/// </summary>
internal sealed class RecordingStoreOpener : ISessionStoreOpener, ISessionStore
{
    public List<string?> Opens { get; } = [];

    public List<TestSession> Sessions { get; } = [];

    /// <summary>Gets or sets what <see cref="Write"/> answers; <see langword="null"/> throws instead.</summary>
    public bool? WriteResult { get; set; } = true;

    public string? StorePath { get; set; } = "/scratch/.xping";

    public ISessionStore Open(string? startDirectory)
    {
        Opens.Add(startDirectory);
        return this;
    }

    public bool Write(TestSession session)
    {
        if (WriteResult is not { } result)
            throw new IOException("Disk full.");

        Sessions.Add(session);
        return result;
    }
}
