/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Logging;

namespace Xping.Sdk.Core.Configuration;

/// <summary>
/// Configuration options for the Xping SDK.
/// </summary>
/// <remarks>
/// The SDK writes each run to the local session store and makes no network calls. Each option can
/// also be set with an <c>XPING_*</c> environment variable, which wins over every other source.
/// </remarks>
public sealed class XpingConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether the SDK records test runs. Defaults to
    /// <see langword="true"/>. Can also be set with the <c>XPING_ENABLED</c> environment variable.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the lowest level of SDK message written to the console. Defaults to
    /// <see cref="LogLevel.Information"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="LogLevel.Debug"/> shows the diagnostics that explain a quiet failure, such as a
    /// local store that could not be written. <see cref="LogLevel.None"/> silences the SDK. Can also
    /// be set with the <c>XPING_LOGLEVEL</c> environment variable.
    /// </remarks>
    public LogLevel LogLevel { get; set; } = LogLevel.Information;

    /// <summary>
    /// Gets or sets a value indicating whether a configuration error fails the run.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <see langword="true"/>, an invalid configuration makes the SDK throw
    /// <see cref="Exceptions.XpingConfigurationException"/> as it initializes, so a pipeline that relies
    /// on the recorded sessions finds out instead of running untracked. When <see langword="false"/>
    /// (default), the error is logged and the SDK records nothing.
    /// </para>
    /// <para>
    /// A session that can't be written never fails the run, strict or not: the local store is a side
    /// channel of the test run. Can also be set with the <c>XPING_STRICTMODE</c> environment variable.
    /// </para>
    /// </remarks>
    public bool StrictMode { get; set; }

    /// <summary>
    /// Gets or sets the directory the local session store is kept in. Optional.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When left unset, the store lives in <c>.xping/</c> at the root of the repository that holds
    /// the test project (the nearest <c>.git</c>, else the nearest <c>*.sln</c> or <c>*.slnx</c>), and
    /// falls back to a folder under the user's local application data when that root is not
    /// writable. The xping CLI finds it there.
    /// </para>
    /// <para>
    /// A relative path is read from that repository root. Set it to keep a session out of the shared
    /// history: a test host that drives the SDK as its subject points it at a scratch directory. Can
    /// also be set with the <c>XPING_LOCAL_STORE</c> environment variable, which the CLI reads too.
    /// The variable is read once, when the SDK initializes.
    /// </para>
    /// </remarks>
    public string? LocalStorePath { get; set; }

    /// <summary>
    /// Validates the configuration and returns a list of validation errors.
    /// </summary>
    /// <returns>A list of validation error messages, or an empty list if valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!IsDefinedLogLevel(LogLevel))
        {
            errors.Add(
                $"LogLevel has an undefined value ({(int)LogLevel}). " +
                "Valid values are Trace, Debug, Information, Warning, Error, Critical, and None.");
        }

        return errors;
    }

    /// <summary>
    /// Determines whether the configuration is valid.
    /// </summary>
    /// <returns><c>true</c> if the configuration is valid; otherwise, <c>false</c>.</returns>
    public bool IsValid() => Validate().Count == 0;

    internal static bool IsDefinedLogLevel(LogLevel level) =>
        Enum.IsDefined(typeof(LogLevel), level);
}
