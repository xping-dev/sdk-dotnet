/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Services.Retry;
using Xunit.Abstractions;

namespace Xping.Sdk.XUnit;

/// <summary>
/// Holds the resolved services required to construct <see cref="XpingTestFrameworkExecutor"/>.
/// Obtained once from the DI container during framework initialization.
/// </summary>
internal sealed class XpingExecutorServices(IRetryDetector<ITest> retryDetector)
{
    /// <summary>Gets the retry detector.</summary>
    public IRetryDetector<ITest> RetryDetector { get; } = retryDetector;
}
