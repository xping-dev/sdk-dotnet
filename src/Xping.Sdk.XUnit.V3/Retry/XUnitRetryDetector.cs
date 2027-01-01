/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Xping.Sdk.Core.Services.Retry;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xunit.v3;

namespace Xping.Sdk.XUnit.V3.Retry;

/// <summary>
/// Detects retry attributes on xUnit v3 test methods, such as xRetry.v3's <c>[RetryFact]</c> and
/// <c>[RetryTheory]</c>.
/// </summary>
/// <remarks>
/// xUnit has no native retry support, so the attribute is found by name through
/// <see cref="RetryAttributeRegistry"/> and read by reflection, without a dependency on any library.
/// </remarks>
[SuppressMessage("Performance", "CA1812", Justification = "Instantiated by the DI container.")]
internal sealed class XUnitRetryDetector : IXUnitRetryDetector
{
    // Keyed by method: every row and every attempt of a test asks about the same one, and the
    // attributes a method declares cannot change.
    private readonly ConcurrentDictionary<MethodInfo, Attribute?> _retryAttributes = new();

    /// <inheritdoc/>
    RetryMetadata? IRetryDetector<IXunitTestCase>.DetectRetryMetadata(IXunitTestCase test, TestOutcome testOutcome) =>
        Detect(test, testOutcome, attemptNumber: 1);

    /// <inheritdoc/>
    RetryMetadata? IXUnitRetryDetector.DetectRetryMetadata(IXunitTestCase testCase, TestOutcome testOutcome, int attemptNumber) =>
        Detect(testCase, testOutcome, attemptNumber);

    private RetryMetadata? Detect(IXunitTestCase testCase, TestOutcome testOutcome, int attemptNumber)
    {
        MethodInfo? method = testCase?.TestMethod?.Method;
        if (method == null)
            return null;

        Attribute? retryAttribute = _retryAttributes.GetOrAdd(method, FindRetryAttribute);
        if (retryAttribute == null)
            return null;

        RetryMetadataBuilder builder = new();
        RetryAttributeReader reader = new(retryAttribute);

        // Recorded exactly as the attribute declares it: libraries disagree on whether it counts total
        // attempts (xRetry's MaxRetries) or retries after the first, and guessing would corrupt it.
        if (reader.TryReadInt(out int max, "MaxRetries", "Count"))
            builder.WithMaxRetries(max);

        if (reader.TryReadInt(out int delayMs, "DelayBetweenRetriesMs", "DelayMilliseconds", "Delay"))
            builder.WithDelayBetweenRetries(TimeSpan.FromMilliseconds(delayMs));

        if (reader.TryReadMember(out object? reasonValue, "Reason", "RetryReason") &&
            reasonValue is string reason &&
            !string.IsNullOrWhiteSpace(reason))
        {
            builder.WithRetryReason(reason);
        }

        return builder
            .WithRetryAttributeName(retryAttribute.GetType().Name.Replace("Attribute", ""))
            .WithAttemptNumber(attemptNumber)
            .WithPassedOnRetry(attemptNumber > 1 && testOutcome == TestOutcome.Passed)
            .Build();
    }

    private static Attribute? FindRetryAttribute(MethodInfo method)
    {
        try
        {
            foreach (Attribute attribute in method.GetCustomAttributes(inherit: true).OfType<Attribute>())
            {
                // The raw type name is passed through: the registry treats the "Attribute" suffix as
                // optional, so stripping it here would make suffixed entries unreachable.
                if (RetryAttributeRegistry.IsRegisteredForFramework("xunit", attribute.GetType().Name))
                    return attribute;
            }
        }
        catch
        {
            // An attribute that cannot be constructed is not one to read retry settings from.
        }

        return null;
    }
}
