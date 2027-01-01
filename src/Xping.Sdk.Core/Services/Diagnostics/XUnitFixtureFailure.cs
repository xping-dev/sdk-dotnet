/*
 * © 2027 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Services.Diagnostics;

/// <summary>Reads the fixture named by an xUnit exception after the adapter has checked its type.</summary>
internal static class XUnitFixtureFailure
{
    private const string Marker = "fixture type '";

    public static (FailureSite Site, string Member)? Read(string? message)
    {
        if (message == null)
            return null;

        int marker = message.IndexOf(Marker, StringComparison.Ordinal);
        if (marker < 0)
            return null;

        int start = marker + Marker.Length;
        int end = message.IndexOf('\'', start);
        if (end <= start)
            return null;

        string type = message.Substring(start, end - start);
        int lineEnd = message.IndexOf('\n', end);
        string step = message.Substring(end + 1, (lineEnd < 0 ? message.Length : lineEnd) - end - 1).Trim();

        // Version 2 names constructor failures. Version 3 also wraps initialization and disposal.
        // Unresolved arguments and other constructor diagnostics keep the constructor as the site.
        return step switch
        {
            "threw in InitializeAsync" => (FailureSite.FixtureSetup, StackFrameLookup.Shorten(type + ".InitializeAsync")),
            "threw in DisposeAsync" => (FailureSite.FixtureTeardown, StackFrameLookup.Shorten(type + ".DisposeAsync")),
            "threw in Dispose" => (FailureSite.FixtureTeardown, StackFrameLookup.Shorten(type + ".Dispose")),
            _ => (FailureSite.FixtureSetup, StackFrameLookup.Shorten(type + "..ctor")),
        };
    }
}
