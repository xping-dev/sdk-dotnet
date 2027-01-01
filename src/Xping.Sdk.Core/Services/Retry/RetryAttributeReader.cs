/*
 * © 2027 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;

namespace Xping.Sdk.Core.Services.Retry;

/// <summary>
/// Reads retry settings without taking a dependency on the attribute's library. The xUnit adapters
/// also accept static members, while MSTest limits the search to the attribute instance.
/// </summary>
internal readonly struct RetryAttributeReader(
    Attribute attribute,
    BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
{
    public bool TryReadInt(out int value, params string[] memberNames)
    {
        if (TryReadMember(out object? raw, memberNames) && raw is int number)
        {
            value = number;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Returns the first readable member, even when its value is null. xRetry exposes its settings
    /// as public readonly fields, so each candidate name is checked for both a property and a field.
    /// </summary>
    public bool TryReadMember(out object? value, params string[] memberNames)
    {
        Type type = attribute.GetType();
        foreach (string name in memberNames)
        {
            try
            {
                PropertyInfo? property = type.GetProperty(name, flags);
                if (property is { CanRead: true })
                {
                    value = property.GetValue(attribute);
                    return true;
                }

                FieldInfo? field = type.GetField(name, flags);
                if (field != null)
                {
                    value = field.GetValue(attribute);
                    return true;
                }
            }
            catch
            {
                // An attribute getter can throw. Try the next spelling without disrupting the test.
            }
        }

        value = null;
        return false;
    }
}
