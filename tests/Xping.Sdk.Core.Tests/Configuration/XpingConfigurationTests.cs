/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;

namespace Xping.Sdk.Core.Tests.Configuration;

public sealed class XpingConfigurationTests
{
    private const string UndefinedLogLevel =
        "LogLevel has an undefined value (42). " +
        "Valid values are Trace, Debug, Information, Warning, Error, Critical, and None.";

    [Fact]
    public void TheDefaultsRecordAtInformationIntoTheDefaultStore()
    {
        var config = new XpingConfiguration();

        Assert.True(config.Enabled);
        Assert.Equal(LogLevel.Information, config.LogLevel);
        Assert.False(config.StrictMode);
        Assert.Null(config.LocalStorePath);
        Assert.True(config.IsValid());
    }

    [Fact]
    public void ValidateRejectsAnUndefinedLogLevel()
    {
        var config = new XpingConfiguration { LogLevel = (LogLevel)42 };

        Assert.Equal([UndefinedLogLevel], config.Validate());
        Assert.False(config.IsValid());
    }

    [Theory]
    [InlineData(LogLevel.Trace)]
    [InlineData(LogLevel.None)]
    public void ValidateAcceptsEveryDefinedLogLevel(LogLevel level)
    {
        Assert.Empty(new XpingConfiguration { LogLevel = level }.Validate());
    }

    [Fact]
    public void BuilderSetsEverySetting()
    {
        XpingConfiguration config = new XpingConfigurationBuilder()
            .WithEnabled(false)
            .WithLogLevel(LogLevel.Debug)
            .WithStrictMode(true)
            .WithLocalStorePath("/tmp/xping-store")
            .Build();

        Assert.False(config.Enabled);
        Assert.Equal(LogLevel.Debug, config.LogLevel);
        Assert.True(config.StrictMode);
        Assert.Equal("/tmp/xping-store", config.LocalStorePath);
    }

    [Fact]
    public void BuilderReportsStrictModeBeforeBuilding()
    {
        var builder = new XpingConfigurationBuilder();
        Assert.False(builder.StrictMode);

        builder.WithStrictMode(true);
        Assert.True(builder.StrictMode);
    }

    [Fact]
    public void BuildJoinsTheErrorsAsSentences()
    {
        var builder = new XpingConfigurationBuilder().WithLogLevel((LogLevel)42);

        var exception = Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Equal("Invalid configuration: " + UndefinedLogLevel, exception.Message);
    }

    [Fact]
    public void TryBuildReturnsTheConfigurationWhenItIsValid()
    {
        Assert.True(new XpingConfigurationBuilder().TryBuild(out XpingConfiguration? config, out string[] errors));

        Assert.NotNull(config);
        Assert.Empty(errors);
    }

    [Fact]
    public void TryBuildReturnsTheErrorsWhenItIsInvalid()
    {
        Assert.False(new XpingConfigurationBuilder().WithLogLevel((LogLevel)42)
            .TryBuild(out XpingConfiguration? config, out string[] errors));

        Assert.Null(config);
        Assert.Equal([UndefinedLogLevel], errors);
    }
}
