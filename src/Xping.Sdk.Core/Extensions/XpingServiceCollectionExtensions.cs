/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Formatting.Display;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Exceptions;
using Xping.Sdk.Core.Extensions.Internals;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Collector.Internals;
using Xping.Sdk.Core.Services.Diagnostics;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Core.Services.Variables;
using Xping.Sdk.Shared;
using Xping.Session.Store;

namespace Xping.Sdk.Core.Extensions;

/// <summary>
/// Provides extension methods for adding Xping SDK services to the dependency injection container.
/// </summary>
public static class XpingServiceCollectionExtensions
{
    private const string ConfigurationSectionName = "Xping";
    private const string EnvironmentVariablePrefix = "XPING_";

    /// <summary>
    /// Adds Xping SDK with automatic configuration loading from multiple sources.
    /// Loads from appsettings.json, appsettings.{Environment}.json, and environment variables.
    /// </summary>
    /// <remarks>
    /// Priority order (highest to lowest): <c>XPING_*</c> environment variables (<c>XPING_ENABLED</c>,
    /// <c>XPING_LOGLEVEL</c>, <c>XPING_STRICTMODE</c>, <c>XPING_LOCAL_STORE</c>), <c>Xping__*</c>
    /// environment variables, appsettings.{Environment}.json, appsettings.json, then the defaults.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="basePath">Optional base path for configuration files. Defaults to the current directory.</param>
    /// <param name="environmentName">
    /// Optional environment name (Development, Production, etc.). Auto-detected from
    /// ASPNETCORE_ENVIRONMENT or DOTNET_ENVIRONMENT if not specified.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddXping(
        this IServiceCollection services,
        string? basePath = null,
        string? environmentName = null)
    {
        var configuration = BuildXpingConfiguration(basePath, environmentName);
        return services.AddXping(configuration);
    }

    /// <summary>
    /// Adds Xping SDK with configuration binding from an existing IConfiguration.
    /// XPING_* environment variables are applied on top of whatever the configuration holds, so they
    /// win over its "Xping" section, including Xping__* variables bound into it.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration instance containing the "Xping" section.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddXping(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // The log level must be known at registration time. IOptions<> is not yet resolvable here, so
        // bind a throwaway instance through the same pipeline the options system will use.
        XpingConfiguration? probe = BindProbe(configuration.RequireNotNull());

        return services
            .AddXpingInfrastructure(probe?.LogLevel ?? LogLevel.Information)
            .AddXpingConfigurationFromConfiguration(configuration)
            .AddXpingCollectors()
            .AddXpingSessionStore();
    }

    /// <summary>
    /// Adds Xping SDK with fluent builder configuration.
    /// </summary>
    /// <remarks>
    /// The <c>XPING_*</c> environment variables are applied on top of whatever the builder set, so
    /// a value configured in code can still be overridden by the pipeline that runs the suite.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configureBuilder">Configures the builder.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddXping(
        this IServiceCollection services,
        Action<XpingConfigurationBuilder> configureBuilder)
    {
        var builder = new XpingConfigurationBuilder();
        configureBuilder
            .RequireNotNull()
            .Invoke(builder);

        return services.AddXpingFromInstance(builder.Configuration, "Invalid Xping configuration");
    }

    /// <summary>
    /// Adds Xping SDK with a pre-built configuration instance.
    /// </summary>
    /// <remarks>
    /// The <c>XPING_*</c> environment variables are applied on top of the supplied instance, so a
    /// value configured in code can still be overridden by the pipeline that runs the suite. The
    /// instance itself is not modified.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddXping(
        this IServiceCollection services,
        XpingConfiguration configuration)
    {
        if (configuration == null)
            throw new ArgumentNullException(nameof(configuration));

        return services.AddXpingFromInstance(configuration, "Xping configuration invalid");
    }

    private static IServiceCollection AddXpingFromInstance(
        this IServiceCollection services, XpingConfiguration configuration, string errorPrefix)
    {
        // Validated against the effective values, with the XPING_* variables applied.
        XpingConfiguration effective = WithEnvironmentOverrides(configuration);

        // Throws only when the caller's own instance is invalid too - a programming error, and theirs to
        // fix. A value an environment variable put there reaches the registered options validation
        // instead, which XpingContextOrchestrator catches and degrades on, so a typo in a pipeline's
        // YAML doesn't take the whole run down.
        IReadOnlyList<string> errors = effective.Validate();
        if (errors.Count > 0 && configuration.Validate().Count > 0)
        {
            string message = $"{errorPrefix}: {Sentences.Join(errors)}";

            if (effective.StrictMode)
                throw new XpingConfigurationException(message);

            throw new InvalidOperationException(message);
        }

        return services
            .AddXpingInfrastructure(effective.LogLevel)
            .AddXpingConfigurationFromInstance(configuration)
            .AddXpingCollectors()
            .AddXpingSessionStore();
    }

    /// <summary>
    /// Adds logging: a console sink at the configured level, and nothing else.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="minimumLevel">The lowest level written to the console.</param>
    /// <returns>The service collection for chaining.</returns>
    internal static IServiceCollection AddXpingInfrastructure(
        this IServiceCollection services, LogLevel minimumLevel = LogLevel.Information)
    {
        services.AddLogging(builder =>
        {
            builder.ClearProviders();

            // An undefined level fails validation, which degrades the SDK to no-op. Filtering on it
            // would hide the error that says so.
            LogLevel level = XpingConfiguration.IsDefinedLogLevel(minimumLevel) ? minimumLevel : LogLevel.Information;

            if (level != LogLevel.None)
                AddConsoleSink(builder);

            // The one filter for SDK output. The rules replace rather than add to what is there:
            // Host.CreateDefaultBuilder has already bound the test project's "Logging" section, which
            // configures the user's app, not the SDK, and AddSerilog adds a Trace rule for its own
            // provider. Either would win over MinLevel, so this must be registered after both.
            services.Configure<LoggerFilterOptions>(options =>
            {
                options.Rules.Clear();
                options.MinLevel = level;
                options.Rules.Add(new LoggerFilterRule(null, "Microsoft", LogLevel.Warning, null));
            });
        });

        return services;
    }

    // Serilog writes everything it is given; LoggerFilterOptions decides what that is.
    private static void AddConsoleSink(ILoggingBuilder builder)
    {
        var loggerConfig = new LoggerConfiguration()
            .MinimumLevel.Verbose();
#if DEBUG
        loggerConfig.WriteTo.Sink(new RawConsoleSink(
            new MessageTemplateTextFormatter(
                "[Xping {Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}",
                CultureInfo.InvariantCulture)));
#else
        loggerConfig.WriteTo.Sink(new RawConsoleSink(new XpingConsoleFormatter()));
#endif

        builder.AddSerilog(loggerConfig.CreateLogger(), dispose: true);
    }

    /// <summary>
    /// Adds Xping configuration from IConfiguration with validation.
    /// Binds from the "Xping" section and applies XPING_* environment variable overrides.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration containing the "Xping" section.</param>
    /// <returns>The service collection for chaining.</returns>
    internal static IServiceCollection AddXpingConfigurationFromConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        IConfigurationSection section = configuration
            .RequireNotNull()
            .GetSection(key: ConfigurationSectionName);
        services.Configure<XpingConfiguration>(options => section.Bind(options));

        // XPING_* environment variables override everything bound above.
        services.PostConfigure<XpingConfiguration>(options =>
        {
            BindEnvironmentVariablesWithPrefix(options, EnvironmentVariablePrefix);
            NormalizeBlankSettings(options);
        });

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<XpingConfiguration>, XpingConfigurationValidator>());

        return services;
    }

    /// <summary>
    /// Adds Xping configuration from a pre-built instance, then applies the <c>XPING_*</c>
    /// environment variables on top.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The pre-built configuration instance.</param>
    /// <returns>The service collection for chaining.</returns>
    internal static IServiceCollection AddXpingConfigurationFromInstance(
        this IServiceCollection services,
        XpingConfiguration configuration)
    {
        services.Configure<XpingConfiguration>(options => CopyConfiguration(configuration, options));

        // The XPING_* variables are the highest-precedence source on every configuration path, not
        // only the IConfiguration one.
        services.PostConfigure<XpingConfiguration>(options =>
        {
            BindEnvironmentVariablesWithPrefix(options, EnvironmentVariablePrefix);
            NormalizeBlankSettings(options);
        });

        // The PostConfigure above can put a value in the instance its caller never wrote
        // (XPING_LOGLEVEL=Loud is ignored, but a future setting may not be), so it is validated here
        // as on the IConfiguration path.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<XpingConfiguration>, XpingConfigurationValidator>());

        return services;
    }

    /// <summary>
    /// Adds test execution collection: the collector and the variables the session reads.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    internal static IServiceCollection AddXpingCollectors(this IServiceCollection services)
    {
        services.TryAddSingleton<ITestExecutionCollector, TestExecutionCollector>();
        services.TryAddSingleton<IEnvironmentVariableProvider, SystemEnvironmentVariableProvider>();
        return services;
    }

    /// <summary>
    /// Adds the local session store the session is written to (Spec 061 §7).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// Writing only. Analysis belongs to the xping CLI, which reads the same store: keeping it out of
    /// the test host means no analysis cost during a test run.
    /// </remarks>
    internal static IServiceCollection AddXpingSessionStore(this IServiceCollection services)
    {
        services.TryAddSingleton<ISessionStoreOpener, LocalSessionStoreOpener>();
        return services;
    }

    /// <summary>
    /// Builds an IConfiguration with proper source priority for Xping.
    /// XPING_* variables are not part of it: they are applied afterwards via PostConfigure, which is
    /// what makes them win.
    /// </summary>
    private static IConfiguration BuildXpingConfiguration(string? basePath, string? environmentName)
    {
        var env = environmentName
                  ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                  ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                  ?? "Production";

        return new ConfigurationBuilder()
            .SetBasePath(basePath ?? Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile($"appsettings.{env}.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables() // No prefix - use Xping__PropertyName format
            .Build();
    }

    /// <summary>
    /// Binds the settings registration needs (the log level) before
    /// <c>IOptions&lt;XpingConfiguration&gt;</c> is available, through the same two steps the options
    /// pipeline uses. Returns <see langword="null"/> for a section that cannot be bound.
    /// </summary>
    private static XpingConfiguration? BindProbe(IConfiguration configuration)
    {
        try
        {
            var probe = new XpingConfiguration();
            configuration.GetSection(ConfigurationSectionName).Bind(probe);
            BindEnvironmentVariablesWithPrefix(probe, EnvironmentVariablePrefix);
            NormalizeBlankSettings(probe);
            return probe;
        }
        catch (InvalidOperationException)
        {
            // Malformed section (e.g. a non-parsable enum or boolean value).
            return null;
        }
    }

    /// <summary>
    /// Binds the <c>XPING_*</c> environment variables, which have the highest priority. An unreadable
    /// value is ignored and the setting keeps what it had.
    /// </summary>
    private static void BindEnvironmentVariablesWithPrefix(XpingConfiguration config, string prefix)
    {
        if (GetEnv("ENABLED") is { } enabled && bool.TryParse(enabled, out var e))
            config.Enabled = e;

        if (GetEnv("LOGLEVEL") is { } logLevelValue
            && Enum.TryParse(logLevelValue, ignoreCase: true, out LogLevel parsedLogLevel)
            && XpingConfiguration.IsDefinedLogLevel(parsedLogLevel))
            config.LogLevel = parsedLogLevel;

        if (GetEnv("STRICTMODE") is { } strictMode && bool.TryParse(strictMode, out var sm))
            config.StrictMode = sm;

        // The variable the CLI reads too, so one export moves both sides.
        if (Environment.GetEnvironmentVariable(LocalSessionStore.StoreVariable) is { } localStore
            && !string.IsNullOrWhiteSpace(localStore))
            config.LocalStorePath = localStore.Trim();

        return;

        // A variable set to nothing means "not set", never "set to the empty string": a pipeline
        // template that always exports a variable would otherwise clear what appsettings or code set.
        string? GetEnv(string name) =>
            Environment.GetEnvironmentVariable(prefix + name) is { } value
            && !string.IsNullOrWhiteSpace(value)
                ? value.Trim()
                : null;
    }

    /// <summary>
    /// Treats a store path left blank as unset, whatever source supplied it, as the CLI reads
    /// <see cref="LocalSessionStore.StoreVariable"/>.
    /// </summary>
    private static void NormalizeBlankSettings(XpingConfiguration config) =>
        config.LocalStorePath = string.IsNullOrWhiteSpace(config.LocalStorePath) ? null : config.LocalStorePath!.Trim();

    /// <summary>
    /// Returns a copy of <paramref name="configuration"/> with the <c>XPING_*</c> environment
    /// variables applied on top, matching what the options system will hand out at resolve time.
    /// The caller's instance is copied rather than mutated: they may still be holding it.
    /// </summary>
    private static XpingConfiguration WithEnvironmentOverrides(XpingConfiguration configuration)
    {
        XpingConfiguration effective = new();
        CopyConfiguration(configuration, effective);
        BindEnvironmentVariablesWithPrefix(effective, EnvironmentVariablePrefix);
        NormalizeBlankSettings(effective);

        return effective;
    }

    private static void CopyConfiguration(XpingConfiguration source, XpingConfiguration target)
    {
        target.Enabled = source.Enabled;
        target.LogLevel = source.LogLevel;
        target.StrictMode = source.StrictMode;
        target.LocalStorePath = source.LocalStorePath;
    }
}
