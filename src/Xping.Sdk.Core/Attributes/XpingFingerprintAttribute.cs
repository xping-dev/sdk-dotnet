/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Text.RegularExpressions;
using Xping.Sdk.Shared;

namespace Xping.Sdk.Core.Attributes;

/// <summary>
/// Pins a constant fingerprint to a test method, so its history survives renaming the method, its
/// class or its namespace.
/// </summary>
/// <remarks>
/// <para>
/// Without it, a test is known by its fully qualified name (Spec 002), which changes on any rename.
/// With it, the fingerprint is the test's identity key instead, and the name is only recorded.
/// </para>
/// <para>
/// The attribute is matched by name, not by type: <c>[XpingFingerprint]</c> and <c>[TestFingerprint]</c>,
/// from this package or declared in your own code, are read the same way, by the SDK and by the
/// <c>xping</c> CLI's source analysis alike.
/// </para>
/// <para>
/// <strong>Format:</strong> letters, digits, hyphens (<c>-</c>) and underscores (<c>_</c>) only, at
/// most 100 characters. For example <c>"login-happy-path-v1"</c> or <c>"checkout_smoke_42"</c>.
/// </para>
/// <para>
/// <strong>Parameterized tests:</strong> each row (NUnit <c>[TestCase]</c>, xUnit <c>[Theory]</c>,
/// MSTest <c>[DataRow]</c>) keeps its own case under the pinned fingerprint, so the rows stay apart.
/// </para>
/// </remarks>
/// <example>
/// Pin a fingerprint before renaming the test method:
/// <code>
/// [XpingFingerprint("checkout-happy-path-v1")]
/// [Test]
/// public void PlaceOrder_WithValidCart_Succeeds() { ... }
/// </code>
/// </example>
[AttributeUsage(
    AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = false)]
public sealed class XpingFingerprintAttribute : Attribute
{
    private const int MaxLength = 100;
    private static readonly Regex _validPattern =
        new(@"^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);

    /// <summary>
    /// Gets the constant fingerprint string that will be used as the test's stable identity.
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="XpingFingerprintAttribute"/>.
    /// </summary>
    /// <param name="fingerprint">
    /// A URL-safe slug that uniquely and stably identifies this test. Must contain only
    /// alphanumeric characters, hyphens (<c>-</c>), or underscores (<c>_</c>), and must
    /// not exceed 100 characters.
    /// Choose a value that is meaningful to your team and that you will not change
    /// once tests have been run (e.g., <c>"login-happy-path-v1"</c>).
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="fingerprint"/> is null, empty, whitespace, exceeds 100
    /// characters, or contains characters outside <c>[a-zA-Z0-9_-]</c>.
    /// </exception>
    public XpingFingerprintAttribute(string fingerprint)
    {
        Fingerprint = fingerprint.RequireNotNullOrWhiteSpace();

        if (Fingerprint.Length > MaxLength)
        {
            throw new ArgumentException(
                $"Fingerprint must not exceed {MaxLength} characters. " +
                $"Supplied value has {Fingerprint.Length} characters.",
                nameof(fingerprint));
        }

        if (!_validPattern.IsMatch(Fingerprint))
        {
            throw new ArgumentException(
                "Fingerprint must only contain alphanumeric characters, hyphens (-), or underscores (_). " +
                $"Invalid value: \"{fingerprint}\".",
                nameof(fingerprint));
        }
    }
}
