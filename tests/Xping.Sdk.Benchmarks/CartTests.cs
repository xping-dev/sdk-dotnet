/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Xping.Sdk.Core.Services.Sessions;

namespace Xping.Sdk.Benchmarks;

/// <summary>
/// The tests the per-test benchmarks record: real methods in this assembly, so building an execution
/// reads their attributes and their source from the PDB as it does for a real test. Never run.
/// </summary>
#pragma warning disable CA1812 // Read by reflection only.
internal sealed class CartTests
#pragma warning restore CA1812
{
    // This assembly sits in the repository, so the repository root is found and the PDB gives a
    // source the root makes relative, as for a test binary in a checkout.
    private static readonly TestBinary Binary = TestBinary.Of(typeof(CartTests).Assembly);

    public void TotalsIncludeTax()
    {
    }

    public void Adds(int a, int b, int expected) => _ = a + b == expected;

    /// <summary>What an adapter observes for <paramref name="method"/> of this class, before the outcome.</summary>
    public static ObservedTest Observed(string method)
    {
        MethodInfo info = typeof(CartTests).GetMethod(method)!;
        return new ObservedTest
        {
            Binary = Binary,
            RunClass = typeof(CartTests).FullName!,
            MethodName = info.Name,
            Method = info,
            DisplayName = info.Name,
            StartedAt = BenchmarkData.StartedAt,
            Duration = TimeSpan.FromMilliseconds(12),
        };
    }
}
