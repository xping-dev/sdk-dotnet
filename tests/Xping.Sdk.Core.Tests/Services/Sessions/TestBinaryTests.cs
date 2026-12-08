/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.Core.Services.Sessions;

namespace Xping.Sdk.Core.Tests.Services.Sessions;

public sealed class TestBinaryTests : IDisposable
{
    private readonly string _repository =
        Path.Combine(Path.GetTempPath(), "xping-tests", Guid.NewGuid().ToString("N"), "shop");

    public void Dispose()
    {
        string scratch = Path.GetDirectoryName(_repository)!;
        if (Directory.Exists(scratch))
            Directory.Delete(scratch, recursive: true);
    }

    // shop/.git, and a solution below the root: shop/src/Shop.sln. The test project builds to
    // shop/src/Shop.Tests/bin/Debug/net8.0.
    private string NestedSolutionCheckout()
    {
        Directory.CreateDirectory(Path.Combine(_repository, ".git"));
        Directory.CreateDirectory(Path.Combine(_repository, "src"));
        File.WriteAllText(Path.Combine(_repository, "src", "Shop.sln"), string.Empty);

        string output = Path.Combine(_repository, "src", "Shop.Tests", "bin", "Debug", "net8.0");
        Directory.CreateDirectory(output);
        return Path.Combine(output, "Shop.Tests.dll");
    }

    [Fact]
    public void TheRepositoryRootIsTheCheckoutNotTheSolutionFolder()
    {
        var binary = new TestBinary("Shop.Tests", NestedSolutionCheckout());

        Assert.Equal(Path.GetFullPath(_repository), binary.RepositoryRoot);
    }

    [Fact]
    public void TheStoreLandsAtTheRepositoryRootUnderANestedSolution()
    {
        var binary = new TestBinary("Shop.Tests", NestedSolutionCheckout());
        var opener = new LocalSessionStoreOpener(Options.Create(new XpingConfiguration()), NullLoggerFactory.Instance);

        ISessionStore store = opener.Open(binary.Folder);

        Assert.Equal(Path.Combine(Path.GetFullPath(_repository), ".xping"), store.StorePath);
    }

    [Fact]
    public void AConfiguredStoreWinsOverTheRepositoryRoot()
    {
        var binary = new TestBinary("Shop.Tests", NestedSolutionCheckout());
        string configured = Path.Combine(Path.GetDirectoryName(_repository)!, "elsewhere");
        var opener = new LocalSessionStoreOpener(
            Options.Create(new XpingConfiguration { LocalStorePath = configured }), NullLoggerFactory.Instance);

        ISessionStore store = opener.Open(binary.Folder);

        Assert.Equal(configured, store.StorePath);
    }

    [Fact]
    public void TheFolderIsTheOneTheBinaryIsIn()
    {
        string path = NestedSolutionCheckout();

        Assert.Equal(Path.GetDirectoryName(path), new TestBinary("Shop.Tests", path).Folder);
    }

    [Fact]
    public void AReportedPathWinsOverTheAssemblysLocation()
    {
        string reported = NestedSolutionCheckout();

        Assert.Equal(reported, TestBinary.PathOf(typeof(TestBinaryTests).Assembly, reported));
    }

    [Fact]
    public void WithoutAReportedPathTheAssemblysOwnLocationIsUsed()
    {
        Assert.Equal(typeof(TestBinaryTests).Assembly.Location, TestBinary.PathOf(typeof(TestBinaryTests).Assembly, null));
    }

    [Fact]
    public void ABinaryIsComputedOncePerAssemblyAndPath()
    {
        Assert.Same(
            TestBinary.Of(typeof(TestBinaryTests).Assembly),
            TestBinary.Of(typeof(TestBinaryTests).Assembly, "  "));
    }

    [Fact]
    public void WithoutAPathThereIsNoFolderAndNoRoot()
    {
        var binary = new TestBinary("Shop.Tests", null);

        Assert.Null(binary.Folder);
        Assert.Null(binary.RepositoryRoot);
        Assert.Equal("Shop.Tests", binary.Assembly);
    }
}
