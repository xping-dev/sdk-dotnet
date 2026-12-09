/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Services.Retry;
using Xunit.v3;

namespace Xping.Sdk.XUnit.V3;

/// <summary>
/// Holds the resolved services required to construct <see cref="XpingTestFrameworkExecutor"/>.
/// Obtained once from the DI container when the framework creates its executor.
/// </summary>
internal sealed class XpingExecutorServices(IRetryDetector<IXunitTestCase> retryDetector)
{
    /// <summary>Gets the retry detector.</summary>
    public IRetryDetector<IXunitTestCase> RetryDetector { get; } = retryDetector;
}
