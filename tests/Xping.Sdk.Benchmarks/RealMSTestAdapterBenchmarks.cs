/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Configuration;
using Xping.Sdk.MSTest;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// The per-test overhead of the MSTest adapter (XpingTestBase).
/// </summary>
public class RealMSTestAdapterBenchmarks : RealAdapterBenchmarks
{
    /// <inheritdoc/>
    protected override void Initialize(XpingConfiguration configuration)
    {
        XpingContext.ShutdownAsync().AsTask().GetAwaiter().GetResult();
        XpingContext.Initialize(configuration);
    }

    /// <inheritdoc/>
    protected override void Record(TestExecution execution) => XpingContext.RecordTest(execution);

    /// <inheritdoc/>
    protected override async Task EndAsync()
    {
        if (XpingContext.IsInitialized)
        {
            await XpingContext.FinalizeAndShutdownAsync().ConfigureAwait(false);
        }
    }
}
