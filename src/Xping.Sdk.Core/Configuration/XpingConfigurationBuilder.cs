/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Services.Diagnostics;

namespace Xping.Sdk.Core.Configuration;

/// <summary>
/// Provides a fluent API for building <see cref="XpingConfiguration"/> instances.
/// </summary>
public sealed class XpingConfigurationBuilder
{
    private readonly XpingConfiguration _configuration = new();

    /// <summary>
    /// Gets the configuration as configured so far, without validating it.
    /// </summary>
    /// <remarks>
    /// <see cref="Build"/> and <see cref="TryBuild"/> validate before handing the instance back,
    /// which is right for a caller that is finished. Registration paths are not: they still have to
    /// layer the <c>XPING_*</c> environment variables on top, and a missing value those variables
    /// supply must not be reported as an error before they have been applied.
    /// </remarks>
    internal XpingConfiguration Configuration => _configuration;

    /// <summary>
    /// Sets whether the SDK is enabled.
    /// </summary>
    /// <param name="enabled">Whether the SDK is enabled.</param>
    /// <returns>The builder instance for method chaining.</returns>
    public XpingConfigurationBuilder WithEnabled(bool enabled)
    {
        _configuration.Enabled = enabled;
        return this;
    }

    /// <summary>
    /// Sets the lowest level of SDK message written to the console.
    /// </summary>
    /// <param name="level">The minimum level. <see cref="LogLevel.None"/> silences the SDK.</param>
    /// <returns>The builder instance for method chaining.</returns>
    /// <seealso cref="XpingConfiguration.LogLevel"/>
    public XpingConfigurationBuilder WithLogLevel(LogLevel level)
    {
        _configuration.LogLevel = level;
        return this;
    }

    /// <summary>
    /// Sets the directory the local session store is kept in.
    /// </summary>
    /// <param name="localStorePath">The store directory.</param>
    /// <returns>The builder instance for method chaining.</returns>
    /// <seealso cref="XpingConfiguration.LocalStorePath"/>
    public XpingConfigurationBuilder WithLocalStorePath(string localStorePath)
    {
        _configuration.LocalStorePath = localStorePath;
        return this;
    }

    /// <summary>
    /// Gets a value indicating whether strict mode is currently enabled on this builder.
    /// </summary>
    /// <value>
    /// <see langword="true"/> if strict mode is enabled; otherwise, <see langword="false"/>.
    /// </value>
    public bool StrictMode => _configuration.StrictMode;

    /// <summary>
    /// Sets whether strict mode is enabled.
    /// </summary>
    /// <remarks>
    /// This method only configures the <see cref="XpingConfiguration.StrictMode"/> flag and does not
    /// change how <see cref="Build"/> reports validation errors; <see cref="Build"/> always throws an
    /// <see cref="InvalidOperationException"/> when the configuration is invalid.
    /// Downstream components that consume <see cref="XpingConfiguration"/> (such as
    /// <c>AddXping(Action&lt;XpingConfigurationBuilder&gt;)</c>) use this flag to decide whether
    /// configuration problems should be treated as fatal or only logged.
    /// </remarks>
    /// <param name="strictMode">Whether to enable strict mode.</param>
    /// <returns>The builder instance for method chaining.</returns>
    public XpingConfigurationBuilder WithStrictMode(bool strictMode)
    {
        _configuration.StrictMode = strictMode;
        return this;
    }

    /// <summary>
    /// Builds the configuration instance.
    /// </summary>
    /// <returns>The configured <see cref="XpingConfiguration"/> instance.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the configuration is invalid.</exception>
    public XpingConfiguration Build()
    {
        var errors = _configuration.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Invalid configuration: {Sentences.Join(errors)}");
        }

        return _configuration;
    }

    /// <summary>
    /// Attempts to build the configuration instance without throwing exceptions.
    /// </summary>
    /// <param name="configuration">The built configuration if successful.</param>
    /// <param name="errors">The validation errors if unsuccessful.</param>
    /// <returns><c>true</c> if the configuration is valid; otherwise, <c>false</c>.</returns>
    public bool TryBuild(out XpingConfiguration? configuration, out string[] errors)
    {
        var validationErrors = _configuration.Validate();
        if (validationErrors.Count > 0)
        {
            configuration = null;
            errors = new string[validationErrors.Count];
            for (int i = 0; i < validationErrors.Count; i++)
            {
                errors[i] = validationErrors[i];
            }
            return false;
        }

        configuration = _configuration;
        errors = [];
        return true;
    }
}
