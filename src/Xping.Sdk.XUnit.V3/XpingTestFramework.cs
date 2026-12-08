/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Xping.Sdk.Core.Exceptions;
using Xunit;
using Xunit.v3;

namespace Xping.Sdk.XUnit.V3;

/// <summary>
/// xUnit v3 test framework that records every test execution with Xping. Register it once per test
/// assembly with <c>[assembly: TestFramework(typeof(XpingTestFramework))]</c>.
/// </summary>
/// <remarks>
/// The session ends when the test assembly finishes, in the message sink the executor installs. xUnit
/// creates this framework in every process it starts, including the ones that only discover tests,
/// so the SDK host is built only once an executor is asked for.
/// </remarks>
public sealed class XpingTestFramework : XunitTestFramework
{
    private readonly string? _configFileName;
    private readonly Func<XpingContext, XpingExecutorServices> _resolveServices;

    /// <summary>
    /// Initializes a new instance of the <see cref="XpingTestFramework"/> class.
    /// </summary>
    public XpingTestFramework()
        : this(configFileName: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XpingTestFramework"/> class.
    /// </summary>
    /// <param name="configFileName">The optional xUnit configuration file, as xUnit passes it.</param>
    public XpingTestFramework(string? configFileName)
        : this(configFileName, context => context.ResolveExecutorServices())
    {
    }

    internal XpingTestFramework(string? configFileName, Func<XpingContext, XpingExecutorServices> resolveServices)
        : base(configFileName)
    {
        _configFileName = configFileName;
        _resolveServices = resolveServices;
    }

    /// <inheritdoc/>
    protected override ITestFrameworkExecutor CreateExecutor(Assembly assembly)
    {
        XpingExecutorServices? services;
        try
        {
            // The session ends with each run, and a long-lived process, such as an IDE's test server,
            // may ask this framework for another. Starting initializes a context when none is open.
            services = XpingContext.StartExecutorServices(_resolveServices, ReportToRunner);
        }
        catch (XpingConfigurationException ex)
        {
            // Strict mode must fail the run visibly, and nothing has run yet, so no result is lost.
            // An exception would not do: the runner reports it and carries on without an executor's
            // worth of results, which a CI step can read as a pass.
            Environment.FailFast($"[Xping] Strict mode configuration error: {ex.Message}", ex);
            throw;
        }

        if (services is null)
            return base.CreateExecutor(assembly);

        return new XpingTestFrameworkExecutor(new XunitTestAssembly(assembly, _configFileName), services);
    }

    // Shown with diagnosticMessages enabled in xunit.runner.json.
    private static void ReportToRunner(string message) => TestContext.Current.SendDiagnosticMessage(message);
}
