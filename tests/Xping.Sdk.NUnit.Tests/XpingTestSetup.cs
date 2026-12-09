/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Diagnostics.CodeAnalysis;
using NUnit.Framework;
using Xping.Sdk.NUnit;

// Apply XpingTrack to all tests in this assembly
[assembly: XpingTrack]

namespace Xping.Sdk.NUnit.Tests;

/// <summary>
/// Global setup fixture for Xping SDK self-hosted testing.
/// This fixture initializes Xping context before any tests run and writes the session after all tests complete.
/// </summary>
/// <remarks>
/// This records the NUnit adapter tests' own executions to the local store, so the adapter is
/// exercised on a real run.
/// </remarks>
[SetUpFixture]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal")]
public class XpingTestSetup
{
    [OneTimeSetUp]
    public void BeforeAllTests()
    {
        // Loads configuration from environment variables, unless a test in this process already
        // installed a context or left a configuration behind (see docs/internals/nunit-tests-shared-context-race.md)
        XpingContext.Initialize();
    }

    [OneTimeTearDown]
    public async Task AfterAllTests()
    {
        // xUnit tests in this project share the static context, and this teardown can run while one of
        // theirs is live (see docs/internals/nunit-tests-shared-context-race.md), so it finalizes and
        // shuts down in two steps rather than through FinalizeAndShutdownAsync().
        try
        {
            await XpingContext.FinalizeAsync().ConfigureAwait(true);
        }
        finally
        {
            await XpingContext.ShutdownAsync().ConfigureAwait(true);
        }
    }
}
