/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using System.Reflection;
using Xping.Sdk.Core.Services.Retry;
using Xping.Session.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Sdk.Core.Services.Sessions;

/// <summary>
/// What an adapter observed about one test execution, in the framework's own terms.
/// </summary>
internal sealed record ObservedTest
{
    /// <summary>Gets the test binary the test ran from.</summary>
    public TestBinary Binary { get; init; } = null!;

    /// <summary>
    /// Gets the class the test ran on, exactly as the framework reports it (Spec 002 §4.2): xUnit
    /// <c>TestClass.Class.Name</c>, NUnit <c>ITest.ClassName</c>, MSTest
    /// <c>TestContext.FullyQualifiedTestClassName</c>. Never <c>Type.FullName</c>.
    /// </summary>
    public string RunClass { get; init; } = string.Empty;

    /// <summary>Gets the test method's name as the framework reports it.</summary>
    public string MethodName { get; init; } = string.Empty;

    /// <summary>Gets the test method, when the adapter could resolve it. Gives the declaring name, the fingerprint and the source.</summary>
    public MethodInfo? Method { get; init; }

    /// <summary>Gets the case's real arguments, or <see langword="null"/> for a test without parameters.</summary>
    public IReadOnlyList<object?>? Arguments { get; init; }

    /// <summary>Gets the display name as the framework gives it.</summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets whether the case comes from <see cref="DisplayName"/>: a parameterized test whose real
    /// arguments the framework did not hand over (an xUnit theory row it did not pre-enumerate).
    /// The case is then labelled as parsed from the display name, with that parser's checks for a
    /// shortened or type-name-only argument, never passed off as the producer's (Spec 061 §4).
    /// </summary>
    public bool CaseFromDisplayName { get; init; }

    /// <summary>Gets the source file the framework reported, if it reported one; preferred to the PDB.</summary>
    public string? ReportedSourceFile { get; init; }

    /// <summary>Gets the line that goes with <see cref="ReportedSourceFile"/>.</summary>
    public int? ReportedSourceLine { get; init; }

    /// <summary>Gets the outcome.</summary>
    public TestOutcome Outcome { get; init; }

    /// <summary>Gets when the test started, in UTC.</summary>
    public DateTime? StartedAt { get; init; }

    /// <summary>Gets how long the test ran.</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>Gets the timeout budget the test declared, if it declared one.</summary>
    public TimeoutBudget? TimeoutBudget { get; init; }

    /// <summary>Gets what retry detection found, if anything.</summary>
    public RetryMetadata? Retry { get; init; }

    /// <summary>Gets the exception type of a failure.</summary>
    public string? ExceptionType { get; init; }

    /// <summary>Gets the message of a failure.</summary>
    public string? Message { get; init; }

    /// <summary>Gets the stack trace of a failure.</summary>
    public string? StackTrace { get; init; }

    /// <summary>Gets where in the test's lifecycle a failure happened, when the adapter could tell.</summary>
    public FailureSite? FailureSite { get; init; }
}

/// <summary>
/// Builds the <see cref="TestExecution"/> Spec 061 §4 asks for from what an adapter observed.
/// </summary>
internal static class TestExecutions
{
    /// <summary>
    /// Builds the execution.
    /// </summary>
    /// <param name="test">What the adapter observed.</param>
    /// <returns>The execution.</returns>
    public static TestExecution Build(ObservedTest test)
    {
        if (test is null)
            throw new ArgumentNullException(nameof(test));
        if (test.Binary is null)
            throw new ArgumentException("An observed test names its test binary.", nameof(test));

        TestExecutionBuilder builder = new TestExecutionBuilder()
            .WithIdentity(Identity(test))
            .WithTarget(test.Binary.Target)
            .WithOutcome(test.Outcome)
            .WithStartedAt(test.StartedAt)
            .WithDuration(test.Duration)
            .WithTimeoutBudget(test.TimeoutBudget);

        (int number, AttemptOrigin origin, string? attribute) = Attempt(test.Retry);
        builder.WithAttempt(number, origin, attribute);

        if (test.Outcome.IsFailure())
        {
            builder
                .WithException(test.ExceptionType, test.Message, test.StackTrace)
                .WithFailureSite(test.FailureSite)
                .WithRepositoryRoot(test.Binary.RepositoryRoot);
        }

        return builder.Build();
    }

    /// <summary>
    /// The identity: the declaring name from <see cref="TestNames.Build"/> with the run class as
    /// <c>concreteClass</c> (the builder drops it when they agree), the fingerprint attribute matched
    /// by name, and the case from the real arguments (Spec 002 §4, §5.2, §6).
    /// </summary>
    internal static TestIdentity Identity(ObservedTest test)
    {
        MethodInfo? method = test.Method;
        string fullyQualifiedName = method?.DeclaringType is { } declaring
            ? TestNames.Build([declaring.Namespace ?? string.Empty], ContainingTypes(declaring), method.Name)
            : test.RunClass + "." + test.MethodName;

        (string? file, int? line) = Source(test);

        return new TestIdentityBuilder()
            .WithFullyQualifiedName(fullyQualifiedName)
            .WithConcreteClass(test.RunClass)
            .WithFingerprint(method is null ? null : FingerprintOf(method))
            .WithCaseArguments(test.Arguments is { Count: > 0 } ? test.Arguments : null)
            .WithDisplayNameCase(test.CaseFromDisplayName ? test.DisplayName : null)
            .WithDisplayName(test.DisplayName)
            .WithAssembly(test.Binary.Assembly)
            .WithSource(file, line)
            .Build();
    }

    /// <summary>
    /// The value of a fingerprint attribute on <paramref name="method"/>: one whose name
    /// <see cref="FingerprintAttributes.IsMatch"/> accepts, read from its first constructor argument.
    /// </summary>
    internal static string? FingerprintOf(MethodInfo method)
    {
        foreach (CustomAttributeData attribute in method.GetCustomAttributesData())
        {
            if (!FingerprintAttributes.IsMatch(attribute.AttributeType.Name))
                continue;

            if (attribute.ConstructorArguments.Count > 0 && attribute.ConstructorArguments[0].Value is string value)
                return value;
        }

        return null;
    }

    /// <summary>
    /// The type and the types it is nested in, outermost first, each with the generic parameters it
    /// declares itself (a nested type repeats its outer type's, which the name's arity suffix leaves out).
    /// </summary>
    internal static IReadOnlyList<ContainingType> ContainingTypes(Type type)
    {
        var types = new List<ContainingType>();
        for (Type? current = type; current is not null; current = current.DeclaringType)
        {
            string name = current.Name;
            int tick = name.IndexOf('`');
            int arity = 0;
            if (tick >= 0)
            {
                _ = int.TryParse(name.Substring(tick + 1), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out arity);
                name = name.Substring(0, tick);
            }

            types.Add(new ContainingType(name, arity));
        }

        types.Reverse();
        return types;
    }

    private static (string? File, int? Line) Source(ObservedTest test)
    {
        if (!string.IsNullOrWhiteSpace(test.ReportedSourceFile))
        {
            string? file = SourcePaths.RepoRelative(test.ReportedSourceFile, test.Binary.RepositoryRoot);
            return file is null ? (null, null) : (file, test.ReportedSourceLine);
        }

        return SourceLocationLookup.Of(test.Method, test.Binary.RepositoryRoot);
    }

    private static (int Number, AttemptOrigin Origin, string? Attribute) Attempt(RetryMetadata? retry) =>
        retry is { AttemptNumber: > 1 }
            ? (retry.AttemptNumber, AttemptOrigin.FrameworkRetry, string.IsNullOrEmpty(retry.RetryAttributeName) ? null : retry.RetryAttributeName)
            : (1, AttemptOrigin.Initial, null);
}
