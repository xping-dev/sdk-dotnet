/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Integration.Tests;

using System;
using System.Threading.Tasks;
using FluentAssertions;
using Xping.Sdk.Integration.Tests.Infrastructure;
using Xping.Session.Models.Executions;
using Xunit;

/// <summary>
/// Runs a failing test in each sample and checks the stored session keeps its stack trace and the
/// failure signature the CLI groups failures by.
/// </summary>
[Collection(SampleRunner.Collection)]
public sealed class StackTraceRunTests : IDisposable
{
    private const string Throwing = "ThrowingTestIsTracked";

    private readonly SampleRunner _runner = new();

    public void Dispose() => _runner.Dispose();

    [Theory]
    [InlineData("SampleApp.NUnit")]
    [InlineData("SampleApp.MSTest")]
    [InlineData("SampleApp.XUnit")]
    [InlineData("SampleApp.XUnitV3")]
    public async Task AFailedTestKeepsItsStackTraceAndSignatureInTheStore(string sample)
    {
        (int exitCode, string output) = await _runner
            .RunAsync(sample, TestRunner.VsTest, $"FullyQualifiedName~.{Throwing}", SampleRunner.Defaults)
            .ConfigureAwait(true);

        // dotnet test's exit code for a run with a failed test: the sample's own failure.
        exitCode.Should().Be(1, "Output:\n{0}", output);

        Failure failure = _runner.ReadStoredExecutions()[Throwing].Failure!;

        failure.StackTrace.Should().Contain(Throwing);
        failure.Signature.Should().NotBeNull();
        failure.Signature!.Hash.Should().NotBeNullOrEmpty();
    }
}
