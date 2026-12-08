/*
 * © 2025 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Session.Models.Executions;

namespace Xping.Sdk.MSTest.Tests;

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Session.Models;
using Xunit;
using Assert = Xunit.Assert;

/// <summary>
/// Tests for XpingTestBase outcome mapping and metadata extraction.
/// </summary>
public class XpingTestBaseTests
{
    [Fact]
    public void MapOutcome_Passed_ReturnsPassed()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.Passed);

        Assert.Equal(TestOutcome.Passed, outcome);
    }

    [Fact]
    public void MapOutcome_Failed_ReturnsFailed()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.Failed);

        Assert.Equal(TestOutcome.Failed, outcome);
    }

    [Fact]
    public void MapOutcome_Inconclusive_ReturnsInconclusive()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.Inconclusive);

        Assert.Equal(TestOutcome.Inconclusive, outcome);
    }

    [Fact]
    public void MapOutcome_Timeout_ReturnsTimeout()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.Timeout);

        Assert.Equal(TestOutcome.Timeout, outcome);
    }

    [Fact]
    public void ResolveTimeoutBudget_MethodWithoutTimeoutAttribute_ReturnsNoBudget()
    {
        Assert.Null(InvokeResolveTimeoutBudget(nameof(BudgetSamples.NoTimeout)));
    }

    [Fact]
    public void ResolveTimeoutBudget_MethodWithTimeoutAttribute_ReturnsDeclaredBudget()
    {
        Assert.Equal(
            TimeoutBudget.Declared(TimeSpan.FromSeconds(5)),
            InvokeResolveTimeoutBudget(nameof(BudgetSamples.FiveSecondTimeout)));
    }

    /// <summary>
    /// An infinite timeout is a declaration, not the absence of one, so it must not look like a test
    /// that said nothing about how long it may run.
    /// </summary>
    [Fact]
    public void ResolveTimeoutBudget_MethodWithInfiniteTimeout_ReturnsInfinite()
    {
        Assert.Equal(TimeoutBudget.Infinite, InvokeResolveTimeoutBudget(nameof(BudgetSamples.InfiniteTimeout)));
    }

    [Fact]
    public void ResolveTimeoutBudget_NullMethod_ReturnsNoBudget()
    {
        Assert.Null(InvokeResolveTimeoutBudget(methodName: null));
    }

    /// <summary>
    /// Methods carrying the timeout declarations the budget reader is tested against. They are never
    /// executed; only their attributes are read.
    /// </summary>
    private static class BudgetSamples
    {
        public static void NoTimeout()
        {
        }

        [Timeout(5000)]
        public static void FiveSecondTimeout()
        {
        }

        [Timeout(TestTimeout.Infinite)]
        public static void InfiniteTimeout()
        {
        }
    }

    [Fact]
    public void MapOutcome_Aborted_ReturnsFailed()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.Aborted);

        Assert.Equal(TestOutcome.Failed, outcome);
    }

    [Fact]
    public void MapOutcome_Unknown_ReturnsNotExecuted()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.Unknown);

        Assert.Equal(TestOutcome.NotExecuted, outcome);
    }

    [Fact]
    public void MapOutcome_NotRunnable_ReturnsNotExecuted()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.NotRunnable);

        Assert.Equal(TestOutcome.NotExecuted, outcome);
    }

    /// <summary>
    /// MSTest runs cleanup with the outcome still InProgress when [Timeout] abandons a test body.
    /// It never reports Timeout, and it doesn't cancel the test's token before cleanup (#289).
    /// </summary>
    [Fact]
    public void MapOutcome_InProgress_ReturnsTimeout()
    {
        var outcome = InvokeMapOutcome(UnitTestOutcome.InProgress);

        Assert.Equal(TestOutcome.Timeout, outcome);
    }

    // Helper method to invoke private MapOutcome using reflection
    private static TestOutcome InvokeMapOutcome(UnitTestOutcome outcome)
    {
        var method = typeof(XpingTestBase).GetMethod(
            "MapOutcome",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        if (method == null)
        {
            throw new InvalidOperationException("MapOutcome method not found");
        }

        var result = method.Invoke(null, new object[] { outcome });
        return (TestOutcome)result!;
    }

    private static TimeoutBudget? InvokeResolveTimeoutBudget(string? methodName)
    {
        var method = typeof(XpingTestBase).GetMethod(
            "ResolveTimeoutBudget",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        if (method == null)
        {
            throw new InvalidOperationException("ResolveTimeoutBudget method not found");
        }

        var target = methodName == null
            ? null
            : typeof(BudgetSamples).GetMethod(methodName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

        return (TimeoutBudget?)method.Invoke(null, new object?[] { target });
    }

}
