/*
 * © 2027 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Xping.Sdk.Core.Services.Retry;

namespace Xping.Sdk.Core.Tests.Services.Retry;

public sealed class RetryAttributeReaderTests
{
    private readonly RetryAttributeReader _reader = new(new SampleRetryAttribute());

    [Fact]
    public void TryReadInt_UsesTheFirstReadableNameIncludingReadonlyFields()
    {
        Assert.True(_reader.TryReadInt(out int count, "Missing", "MaxRetries", "Count"));
        Assert.Equal(3, count);
    }

    [Fact]
    public void TryReadInt_ContinuesAfterAThrowingGetter()
    {
        Assert.True(_reader.TryReadInt(out int count, "Throws", "Count"));
        Assert.Equal(7, count);
    }

    [Fact]
    public void TryReadInt_WrongTypeDoesNotSelectALaterName()
    {
        Assert.False(_reader.TryReadInt(out int count, "RetryReason", "Count"));
        Assert.Equal(0, count);
    }

    [Fact]
    public void TryReadMember_PresentNullIsDifferentFromAMissingMember()
    {
        Assert.True(_reader.TryReadMember(out object? value, "Reason", "Count"));
        Assert.Null(value);
        Assert.False(_reader.TryReadMember(out value, "Missing", "Throws"));
        Assert.Null(value);
    }

    [Fact]
    public void TryReadMember_OnlyTheXUnitAdaptersReadStaticSettings()
    {
        RetryAttributeReader instanceOnly = new(new SampleRetryAttribute(), BindingFlags.Public | BindingFlags.Instance);

        Assert.True(_reader.TryReadMember(out object? value, "Delay"));
        Assert.Equal(5, value);
        Assert.False(instanceOnly.TryReadMember(out _, "Delay"));
        Assert.True(instanceOnly.TryReadInt(out int count, "MaxRetries"));
        Assert.Equal(3, count);
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class SampleRetryAttribute : Attribute
    {
        public readonly int MaxRetries = 3;
        public int Count { get; } = 7;
        public string? Reason { get; }
        public string RetryReason { get; } = "transient";
        public int Throws => throw new InvalidOperationException(RetryReason);
        public static int Delay => 5;
    }
}
