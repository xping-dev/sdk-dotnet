/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Diagnostics.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Xping.Sdk.MSTest.Tests;

/// <summary>
/// Assembly-level initialization and cleanup for Xping SDK self-hosted testing.
/// This class initializes Xping context before any tests run and writes the session after all tests complete.
/// </summary>
[TestClass]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal")]
public static class XpingTestSetup
{
    [AssemblyInitialize]
    public static void AssemblyInit(TestContext context)
    {
        // Runs before any test, so no test has installed a context or left a configuration behind yet:
        // configuration comes from environment variables.
        XpingContext.Initialize();
    }

    [AssemblyCleanup]
    public static async Task AssemblyCleanup()
    {
        await XpingContext.FinalizeAsync().ConfigureAwait(false);
        await XpingContext.ShutdownAsync().ConfigureAwait(false);
    }
}
