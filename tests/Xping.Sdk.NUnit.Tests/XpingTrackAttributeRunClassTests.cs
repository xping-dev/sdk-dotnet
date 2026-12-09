/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

namespace Xping.Sdk.NUnit.Tests;

using System.Linq;
using global::NUnit.Framework;
using global::NUnit.Framework.Interfaces;
using global::NUnit.Framework.Internal;
using global::NUnit.Framework.Internal.Builders;
using Xunit;
using Assert = Xunit.Assert;

/// <summary>
/// The run class is the fixture NUnit ran the test on, named as NUnit names it in its reports, not
/// the class that declares the method (Spec 002 §4.2).
/// </summary>
public sealed class XpingTrackAttributeRunClassTests
{
    [Fact]
    public void AnInheritedTestRunsOnTheFixtureThatInheritsIt()
    {
        ITest test = OnlyTestOf(typeof(RunClassDerivedFixture));

        Assert.Equal(typeof(RunClassDerivedFixture).FullName, XpingTrackAttribute.RunClassOf(test));
    }

    [Fact]
    public void AGenericFixtureIsNamedAsNUnitNamesItNotAssemblyQualified()
    {
        ITest test = OnlyTestOf(typeof(RunClassGenericFixture<>));

        Assert.Equal("Xping.Sdk.NUnit.Tests.RunClassGenericFixture<Int32>", XpingTrackAttribute.RunClassOf(test));
    }

    [Fact]
    public void ATestCaseOfAParameterizedMethodRunsOnItsFixture()
    {
        ITest test = Tests(new DefaultSuiteBuilder().BuildFrom(new TypeWrapper(typeof(RunClassDerivedFixture))))
            .First(t => t.MethodName == nameof(RunClassBaseFixture.Rows));

        Assert.Equal(typeof(RunClassDerivedFixture).FullName, XpingTrackAttribute.RunClassOf(test));
    }

    [Fact]
    public void ATestWithoutAFixtureFallsBackToItsClassName()
    {
        var test = new TestMethod(new MethodWrapper(typeof(RunClassBaseFixture), typeof(RunClassBaseFixture).GetMethod(nameof(RunClassBaseFixture.Works))!));

        Assert.Equal(typeof(RunClassBaseFixture).FullName, XpingTrackAttribute.RunClassOf(test));
    }

    private static ITest OnlyTestOf(System.Type fixture) =>
        Tests(new DefaultSuiteBuilder().BuildFrom(new TypeWrapper(fixture)))
            .First(t => t.MethodName == nameof(RunClassBaseFixture.Works));

    private static System.Collections.Generic.IEnumerable<ITest> Tests(ITest suite) =>
        suite.HasChildren ? suite.Tests.SelectMany(Tests) : [suite];
}

#pragma warning disable CA1515, CA1822 // Public, as NUnit builds only public fixtures; read, never run.
public class RunClassBaseFixture
{
    [Test]
    public void Works()
    {
    }

    [TestCase(1)]
    [TestCase(2)]
    public void Rows(int value) => _ = value;
}

public sealed class RunClassDerivedFixture : RunClassBaseFixture
{
}

[TestFixture(typeof(int))]
public sealed class RunClassGenericFixture<T>
{
    [Test]
    public void Works()
    {
    }
}
#pragma warning restore CA1515, CA1822
