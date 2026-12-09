/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using Xping.Session.Diagnostics;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Services.Sessions;

/// <summary>
/// A test assembly's file in its build output folder, and what the session takes from it: the
/// <c>assembly</c> and <c>target</c> of every execution, the repository root for source paths and
/// failure signatures, and where the store is looked for (Spec 061 §2, §6, §7).
/// </summary>
internal sealed class TestBinary
{
    private static readonly ConcurrentDictionary<(Assembly, string?), TestBinary> Cache = new();

    private static readonly bool IsNetFramework =
        RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal);

    internal TestBinary(string assemblyName, string? path)
    {
        BinaryPath = path;
        Folder = DirectoryOf(path);
        RepositoryRoot = Folder is null ? null : Xping.Session.Diagnostics.RepositoryRoot.Find(Folder);

        DotNetOutput output = DotNetOutputs.Parse(path);
        Assembly = output.Assembly ?? assemblyName;
        Target = output.Target;
    }

    /// <summary>Gets the test binary's path, or <see langword="null"/> when no path is known.</summary>
    public string? BinaryPath { get; }

    /// <summary>Gets the folder the test binary is in: where the root and store walks start.</summary>
    public string? Folder { get; }

    /// <summary>Gets the repository root found from <see cref="Folder"/>.</summary>
    public string? RepositoryRoot { get; }

    /// <summary>Gets the assembly name every execution records.</summary>
    public string Assembly { get; }

    /// <summary>Gets the target framework the output folder names, if it names one.</summary>
    public string? Target { get; }

    /// <summary>
    /// Gets the test binary of <paramref name="assembly"/>, computed once per assembly and reported path.
    /// </summary>
    /// <param name="assembly">The test assembly.</param>
    /// <param name="reportedPath">The path the framework reports for it, if it reports one.</param>
    /// <returns>The test binary.</returns>
    public static TestBinary Of(Assembly assembly, string? reportedPath = null)
    {
        if (assembly is null)
            throw new ArgumentNullException(nameof(assembly));

        string? reported = string.IsNullOrWhiteSpace(reportedPath) ? null : reportedPath;
        return Cache.GetOrAdd((assembly, reported), key => new TestBinary(SimpleName(key.Item1), PathOf(key.Item1, key.Item2)));
    }

    /// <summary>
    /// The framework-reported path, else on .NET Framework the code base (the original file before a
    /// shadow copy), else the load location. <see langword="null"/> for an in-memory or single-file host.
    /// </summary>
    internal static string? PathOf(Assembly assembly, string? reportedPath)
    {
        if (!string.IsNullOrWhiteSpace(reportedPath))
            return reportedPath;

        try
        {
            if (IsNetFramework && CodeBasePath(assembly) is { } codeBase)
                return codeBase;

            return string.IsNullOrEmpty(assembly.Location) ? null : assembly.Location;
        }
        catch (NotSupportedException)
        {
            // A dynamic assembly has neither.
            return null;
        }
    }

    // CodeBase is a URI and leaves '#' and '%' unescaped; EscapedCodeBase does not.
#pragma warning disable SYSLIB0012 // Read on .NET Framework only, where shadow copying makes it the one that names the original.
    private static string? CodeBasePath(Assembly assembly) =>
        Uri.TryCreate(assembly.EscapedCodeBase, UriKind.Absolute, out Uri? uri) && uri.IsFile ? uri.LocalPath : null;
#pragma warning restore SYSLIB0012

    private static string SimpleName(Assembly assembly) => assembly.GetName().Name ?? string.Empty;

    private static string? DirectoryOf(string? path)
    {
        if (path is null)
            return null;

        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
