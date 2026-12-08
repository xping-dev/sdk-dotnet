/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Services.Collector;

/// <summary>
/// Defines a contract for collecting and managing test execution data.
/// </summary>
public interface ITestExecutionCollector : IDisposable
{
    /// <summary>
    /// Records a test execution until the session is written.
    /// </summary>
    /// <param name="execution">The test execution data to record.</param>
    void RecordTest(TestExecution execution);

    /// <summary>
    /// Removes and returns every buffered test execution.
    /// </summary>
    IReadOnlyList<TestExecution> Drain();

    /// <summary>
    /// Retrieves statistics about the collector's current state.
    /// </summary>
    /// <returns>A task containing the collector statistics.</returns>
    Task<CollectorStats> GetStatsAsync();
}
