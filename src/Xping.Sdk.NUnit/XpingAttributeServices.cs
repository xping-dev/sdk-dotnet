/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using NUnit.Framework.Interfaces;
using Xping.Sdk.Core.Services.Retry;

namespace Xping.Sdk.NUnit;

/// <summary>
/// Holds the resolved services required by <see cref="XpingTrackAttribute"/> to record test executions.
/// Obtained once from the DI container after <see cref="XpingContext.Initialize()"/> has been called.
/// </summary>
public sealed class XpingAttributeServices
{
    /// <summary>Gets the NUnit-specific retry detector.</summary>
    public IRetryDetector<ITest> RetryDetector { get; }

    internal XpingAttributeServices(IRetryDetector<ITest> retryDetector)
    {
        RetryDetector = retryDetector;
    }
}
