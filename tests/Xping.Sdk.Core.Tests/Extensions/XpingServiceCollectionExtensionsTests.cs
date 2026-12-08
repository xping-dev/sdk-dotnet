/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Extensions;
using Xping.Sdk.Core.Services.Collector;
using Xping.Sdk.Core.Services.Sessions;
using Xping.Sdk.Core.Services.Variables;
using Xping.Session.Store;

namespace Xping.Sdk.Core.Tests.Extensions;

// Sets process-wide XPING_* variables, so it shares the collection with every other test that
// reads or writes them. Left in its own collection, xUnit would run it in parallel with those and
// each would see the other's variables.
[Collection("Sequential")]
public sealed class XpingServiceCollectionExtensionsTests : IDisposable
{
    private readonly List<KeyValuePair<string, string?>> _ambientVariables = [];

    /// <summary>
    /// Removes every ambient <c>XPING_*</c> variable for the duration of one test, restoring them
    /// in <see cref="Dispose"/>. These tests assert what a given configuration produces, which needs
    /// every input known, and a CI job may set the variables for the whole job.
    /// </summary>
    public XpingServiceCollectionExtensionsTests()
    {
        foreach (System.Collections.DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name && name.StartsWith("XPING_", StringComparison.OrdinalIgnoreCase))
                _ambientVariables.Add(new KeyValuePair<string, string?>(name, entry.Value as string));
        }

        foreach (var variable in _ambientVariables)
            System.Environment.SetEnvironmentVariable(variable.Key, null);
    }

    public void Dispose()
    {
        foreach (var variable in _ambientVariables)
            System.Environment.SetEnvironmentVariable(variable.Key, variable.Value);
    }

    private static EnvRestorer WithEnv(string name, string? value)
    {
        var original = System.Environment.GetEnvironmentVariable(name);
        System.Environment.SetEnvironmentVariable(name, value);
        return new EnvRestorer(name, original);
    }

    private sealed class EnvRestorer(string name, string? original) : IDisposable
    {
        public void Dispose() => System.Environment.SetEnvironmentVariable(name, original);
    }

    private static IConfiguration Section(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? []).Build();

    private static XpingConfiguration Bound(IServiceCollection services) =>
        services.BuildServiceProvider().GetRequiredService<IOptions<XpingConfiguration>>().Value;

    // ---------------------------------------------------------------------------
    // Registrations
    // ---------------------------------------------------------------------------

    [Fact]
    public void AddXpingCollectors_RegistersOneCollectorAndTheProcessEnvironment()
    {
        var services = new ServiceCollection();
        services.Configure<XpingConfiguration>(_ => { });

        services.AddXpingCollectors();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Same(
            provider.GetRequiredService<ITestExecutionCollector>(),
            provider.GetRequiredService<ITestExecutionCollector>());
        Assert.IsType<SystemEnvironmentVariableProvider>(provider.GetRequiredService<IEnvironmentVariableProvider>());
    }

    [Fact]
    public void AddXping_RegistersTheLocalSessionStore()
    {
        var services = new ServiceCollection();

        services.AddXping(new XpingConfiguration());
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<LocalSessionStoreOpener>(provider.GetRequiredService<ISessionStoreOpener>());
    }

    // ---------------------------------------------------------------------------
    // Binding
    // ---------------------------------------------------------------------------

    [Fact]
    public void AddXpingConfigurationFromInstance_BindsEverySetting()
    {
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromInstance(new XpingConfiguration
        {
            Enabled = false,
            LogLevel = LogLevel.Debug,
            StrictMode = true,
            LocalStorePath = "/tmp/store",
        });
        XpingConfiguration bound = Bound(services);

        Assert.False(bound.Enabled);
        Assert.Equal(LogLevel.Debug, bound.LogLevel);
        Assert.True(bound.StrictMode);
        Assert.Equal("/tmp/store", bound.LocalStorePath);
    }

    [Fact]
    public void AddXpingConfigurationFromConfiguration_BindsTheXpingSection()
    {
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromConfiguration(Section(new()
        {
            ["Xping:Enabled"] = "false",
            ["Xping:LogLevel"] = "Warning",
            ["Xping:StrictMode"] = "true",
            ["Xping:LocalStorePath"] = " /tmp/store ",
        }));
        XpingConfiguration bound = Bound(services);

        Assert.False(bound.Enabled);
        Assert.Equal(LogLevel.Warning, bound.LogLevel);
        Assert.True(bound.StrictMode);
        Assert.Equal("/tmp/store", bound.LocalStorePath);
    }

    [Fact]
    public void ABlankStorePathInTheSectionIsUnset()
    {
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromConfiguration(Section(new() { ["Xping:LocalStorePath"] = "  " }));

        Assert.Null(Bound(services).LocalStorePath);
    }

    // ---------------------------------------------------------------------------
    // XPING_* variables, which win on every path
    // ---------------------------------------------------------------------------

    [Fact]
    public void TheVariablesOverrideTheSection()
    {
        using var _enabled = WithEnv("XPING_ENABLED", "false");
        using var _level = WithEnv("XPING_LOGLEVEL", "error");
        using var _strict = WithEnv("XPING_STRICTMODE", "true");
        using var _store = WithEnv(LocalSessionStore.StoreVariable, " /env/store ");
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromConfiguration(Section(new()
        {
            ["Xping:Enabled"] = "true",
            ["Xping:LogLevel"] = "Debug",
            ["Xping:StrictMode"] = "false",
            ["Xping:LocalStorePath"] = "/section/store",
        }));
        XpingConfiguration bound = Bound(services);

        Assert.False(bound.Enabled);
        Assert.Equal(LogLevel.Error, bound.LogLevel);
        Assert.True(bound.StrictMode);
        Assert.Equal("/env/store", bound.LocalStorePath);
    }

    [Fact]
    public void TheVariablesOverrideTheInstanceWithoutChangingIt()
    {
        using var _enabled = WithEnv("XPING_ENABLED", "false");
        using var _store = WithEnv(LocalSessionStore.StoreVariable, "/env/store");
        var original = new XpingConfiguration { LocalStorePath = "/code/store" };
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromInstance(original);
        XpingConfiguration bound = Bound(services);

        Assert.False(bound.Enabled);
        Assert.Equal("/env/store", bound.LocalStorePath);
        Assert.True(original.Enabled);
        Assert.Equal("/code/store", original.LocalStorePath);
    }

    [Theory]
    [InlineData("XPING_ENABLED", "")]
    [InlineData("XPING_ENABLED", "maybe")]
    [InlineData("XPING_LOGLEVEL", "loud")]
    [InlineData("XPING_LOGLEVEL", "42")]
    [InlineData("XPING_STRICTMODE", "  ")]
    public void AnUnreadableOrBlankVariableIsIgnored(string name, string value)
    {
        using var _ = WithEnv(name, value);
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromInstance(new XpingConfiguration());
        XpingConfiguration bound = Bound(services);

        Assert.True(bound.Enabled);
        Assert.Equal(LogLevel.Information, bound.LogLevel);
        Assert.False(bound.StrictMode);
    }

    [Fact]
    public void ABlankStoreVariableKeepsTheConfiguredStore()
    {
        using var _ = WithEnv(LocalSessionStore.StoreVariable, " ");
        var services = new ServiceCollection();

        services.AddXpingConfigurationFromInstance(new XpingConfiguration { LocalStorePath = "/code/store" });

        Assert.Equal("/code/store", Bound(services).LocalStorePath);
    }

    // ---------------------------------------------------------------------------
    // AddXping overloads
    // ---------------------------------------------------------------------------

    [Fact]
    public void AddXping_WithNullConfigInstance_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXping((XpingConfiguration)null!));
    }

    [Fact]
    public void AddXping_WithAnInstanceTheCallerMadeInvalid_ThrowsJoiningTheErrorsAsSentences()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddXping(new XpingConfiguration { LogLevel = (LogLevel)42 }));

        Assert.Equal(
            "Xping configuration invalid: LogLevel has an undefined value (42). " +
            "Valid values are Trace, Debug, Information, Warning, Error, Critical, and None.",
            ex.Message);
    }

    [Fact]
    public void AddXping_WithBuilder_ConfiguresFromTheBuilderAction()
    {
        var services = new ServiceCollection();

        services.AddXping(b => b.WithLocalStorePath("/builder/store").WithStrictMode(true));
        XpingConfiguration bound = Bound(services);

        Assert.Equal("/builder/store", bound.LocalStorePath);
        Assert.True(bound.StrictMode);
    }

    [Fact]
    public void AddXping_WithBuilder_InvalidConfig_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddXping(b => b.WithLogLevel((LogLevel)42)));
    }

    [Fact]
    public void AddXping_WithNullBuilderAction_Throws()
    {
        Assert.ThrowsAny<Exception>(() =>
            new ServiceCollection().AddXping((Action<XpingConfigurationBuilder>)null!));
    }

    [Fact]
    public void AddXping_WithBasePathAndEnvironmentName_RegistersTheCollector()
    {
        var services = new ServiceCollection();

        services.AddXping(Directory.GetCurrentDirectory(), "Test");

        Assert.NotNull(services.BuildServiceProvider().GetRequiredService<ITestExecutionCollector>());
    }

    [Fact]
    public void AddXping_WithNullBasePath_DefaultsToCurrentDirectory()
    {
        var services = new ServiceCollection();

        services.AddXping(null, "Test");

        Assert.NotNull(services.BuildServiceProvider().GetRequiredService<ITestExecutionCollector>());
    }

    // ---------------------------------------------------------------------------
    // LogLevel — reaches the console logger on every path
    // ---------------------------------------------------------------------------

    private static bool LogsAt(IServiceCollection services, LogLevel level, string category = "Xping.Tests")
    {
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<ILoggerFactory>().CreateLogger(category).IsEnabled(level);
    }

    [Fact]
    public void AConfiguredDebugLevelShowsDebugMessages()
    {
        var services = new ServiceCollection();
        services.AddXping(new XpingConfiguration { LogLevel = LogLevel.Debug });

        Assert.True(LogsAt(services, LogLevel.Debug));
    }

    [Fact]
    public void TheDefaultLevelShowsInformationButNotDebug()
    {
        var services = new ServiceCollection();
        services.AddXping(new XpingConfiguration());

        Assert.True(LogsAt(services, LogLevel.Information));
        Assert.False(LogsAt(services, LogLevel.Debug));
    }

    [Fact]
    public void NoneSilencesTheSdk()
    {
        var services = new ServiceCollection();
        services.AddXping(new XpingConfiguration { LogLevel = LogLevel.None });

        Assert.False(LogsAt(services, LogLevel.Critical));
    }

    [Fact]
    public void XpingLogLevelWinsOverTheInstance()
    {
        using var _ = WithEnv("XPING_LOGLEVEL", "debug");

        var services = new ServiceCollection();
        services.AddXping(new XpingConfiguration { LogLevel = LogLevel.Warning });

        Assert.True(LogsAt(services, LogLevel.Debug));
    }

    [Fact]
    public void XpingLogLevelWinsOverTheBuilder()
    {
        using var _ = WithEnv("XPING_LOGLEVEL", "Error");

        var services = new ServiceCollection();
        services.AddXping(builder => builder.WithLogLevel(LogLevel.Debug));

        Assert.True(LogsAt(services, LogLevel.Error));
        Assert.False(LogsAt(services, LogLevel.Warning));
    }

    [Fact]
    public void TheConfigurationSectionSetsTheLevel()
    {
        var services = new ServiceCollection();
        services.AddXping(Section(new() { ["Xping:LogLevel"] = "Debug" }));

        Assert.True(LogsAt(services, LogLevel.Debug));
    }

    [Fact]
    public void XpingLogLevelWinsOverTheConfigurationSection()
    {
        using var _ = WithEnv("XPING_LOGLEVEL", "Trace");

        var services = new ServiceCollection();
        services.AddXping(Section(new() { ["Xping:LogLevel"] = "Warning" }));

        Assert.True(LogsAt(services, LogLevel.Trace));
    }

    // The SDK runs inside Host.CreateDefaultBuilder, which binds the test project's "Logging"
    // section. Its rules configure the user's app, and any of them would win over the SDK's level.
    [Fact]
    public void TheTestProjectsLoggingSectionDoesNotCapTheSdk()
    {
        using IHost host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Warning" }))
            .ConfigureServices(services => services.AddXping(new XpingConfiguration { LogLevel = LogLevel.Debug }))
            .Build();

        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Xping.Tests");

        Assert.True(logger.IsEnabled(LogLevel.Debug));
    }

    // An undefined level disables the SDK through validation; the error that says so must still print,
    // so the filter falls back to Information rather than filtering on the undefined value.
    [Fact]
    public void AnUndefinedLevelInTheSectionStillShowsErrors()
    {
        var services = new ServiceCollection();
        services.AddXping(Section(new() { ["Xping:LogLevel"] = "42" }));

        Assert.True(LogsAt(services, LogLevel.Error));
        Assert.False(LogsAt(services, LogLevel.Debug));
    }

    [Fact]
    public void FrameworkNoiseStaysOutAtDebug()
    {
        var services = new ServiceCollection();
        services.AddXping(new XpingConfiguration { LogLevel = LogLevel.Debug });

        Assert.False(LogsAt(services, LogLevel.Debug, "Microsoft.Extensions.Hosting.Internal.Host"));
        Assert.True(LogsAt(services, LogLevel.Warning, "Microsoft.Extensions.Hosting.Internal.Host"));
    }

    // A section the binder cannot read must not stop the SDK from saying why: registration falls back
    // to the default level, and validation reports the rest.
    [Fact]
    public void AnUnreadableSectionRegistersAtTheDefaultLevel()
    {
        var services = new ServiceCollection();
        services.AddXping(Section(new() { ["Xping:Enabled"] = "lots" }));

        Assert.True(LogsAt(services, LogLevel.Information));
        Assert.False(LogsAt(services, LogLevel.Debug));
    }

    [Fact]
    public void OptionsValidation_NamesTheSettingThatFailed()
    {
        var services = new ServiceCollection();
        services.AddXping(Section(new() { ["Xping:LogLevel"] = "42" }));
        using ServiceProvider provider = services.BuildServiceProvider();

        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<XpingConfiguration>>().Value);

        Assert.Contains(ex.Failures, failure => failure.StartsWith("LogLevel has an undefined value (42).", StringComparison.Ordinal));
    }
}
