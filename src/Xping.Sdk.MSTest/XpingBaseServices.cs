/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.Core.Services.Retry;

namespace Xping.Sdk.MSTest;

/// <summary>
/// Holds the resolved services required by <see cref="XpingTestBase"/> to record test executions.
/// Obtained once from the DI container after <see cref="XpingContext.Initialize()"/> has been called.
/// </summary>
public sealed class XpingBaseServices
{
    /// <summary>Gets the MSTest-specific retry detector.</summary>
    public IRetryDetector<TestContext> RetryDetector { get; }

    internal XpingBaseServices(IRetryDetector<TestContext> retryDetector)
    {
        RetryDetector = retryDetector;
    }
}
