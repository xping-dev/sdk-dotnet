/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Configuration;
using Xping.Sdk.XUnit;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// The per-test overhead of the xUnit v2 adapter (XpingTestFramework).
/// </summary>
public class RealXUnitAdapterBenchmarks : RealAdapterBenchmarks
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
            await XpingContext.FinalizeAsync().ConfigureAwait(false);
            await XpingContext.ShutdownAsync().ConfigureAwait(false);
        }
    }
}
