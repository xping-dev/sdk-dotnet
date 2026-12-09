/*
 * © 2025 Xping.io. All Rights Reserved.
 * This file is part of the Xping SDK.
 *
 * License: [MIT]
 */

using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Configuration;
using Xping.Sdk.Core.Configuration;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// Benchmarks for configuration loading and validation.
/// Measures configuration initialization overhead from various sources.
/// </summary>
[MemoryDiagnoser]
public class ConfigurationBenchmarks
{
    private IConfiguration? _jsonConfig;

    [GlobalSetup]
    public void Setup()
    {
        // Every setting the SDK reads from appsettings.json.
        var jsonData = new Dictionary<string, string?>
        {
            ["Xping:Enabled"] = "true",
            ["Xping:LogLevel"] = "Warning",
            ["Xping:StrictMode"] = "false",
            ["Xping:LocalStorePath"] = "/tmp/xping-store",
        };

        _jsonConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(jsonData)
            .Build();
    }

    /// <summary>
    /// Benchmark: Load configuration from JSON (IConfiguration).
    /// </summary>
    [Benchmark(Description = "Load configuration from JSON")]
    public XpingConfiguration LoadFromJson()
    {
        var config = new XpingConfiguration();
        _jsonConfig!.GetSection("Xping").Bind(config);
        return config;
    }

    /// <summary>
    /// Benchmark: Create configuration programmatically.
    /// </summary>
    [Benchmark(Description = "Create configuration programmatically")]
    public XpingConfiguration CreateProgrammatically()
    {
        return new XpingConfigurationBuilder()
            .WithEnabled(true)
            .WithLogLevel(Microsoft.Extensions.Logging.LogLevel.Warning)
            .WithLocalStorePath("/tmp/xping-store")
            .Build();
    }

    /// <summary>
    /// Benchmark: Validate configuration.
    /// </summary>
    [Benchmark(Description = "Validate configuration")]
    public bool ValidateConfiguration()
    {
        var config = new XpingConfiguration
        {
            LogLevel = Microsoft.Extensions.Logging.LogLevel.Warning,
            LocalStorePath = "/tmp/xping-store",
        };

        // Measure the real thing rather than a hand-rolled copy of it.
        return config.IsValid();
    }

    /// <summary>
    /// Benchmark: Options object instantiation.
    /// </summary>
    [Benchmark(Baseline = true, Description = "Instantiate default configuration")]
    public XpingConfiguration InstantiateDefault()
    {
        return new XpingConfiguration();
    }
}
