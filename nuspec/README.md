<!-- 
  This README is specifically designed for NuGet package display.
  It uses absolute URLs and formatting optimized for NuGet.org rendering.
  For the GitHub repository README, see /README.md in the root directory.
-->

# Xping SDK for .NET

The Xping SDK records every `dotnet test` run, including the runs on your own machine. With that
history, the `xping` CLI tells you which tests behave consistently and which are flaky or broken.
It is free, needs no account and makes no network calls.

## Features

- 🔍 **Test execution tracking**: records the outcome, duration and failure of each test, and the environment of the run
- 📊 **Local history**: each run is written to `.xping/` in your repository, for the `xping` CLI to read
- 🌐 **CI detection**: detects the CI provider, run, runner and job
- 🎯 **Frameworks**: NUnit, xUnit v2, xUnit v3 and MSTest

## Installation

All Xping packages are prereleases, so each install command needs `--prerelease`. Choose the
package for your test framework:

### NUnit

```bash
dotnet add package Xping.Sdk.NUnit --prerelease
```

### xUnit

Match the xUnit package that your project references:

```bash
dotnet add package Xping.Sdk.XUnit --prerelease      # xUnit v2: the project references xunit
dotnet add package Xping.Sdk.XUnit.V3 --prerelease   # xUnit v3: the project references xunit.v3
```

### MSTest

```bash
dotnet add package Xping.Sdk.MSTest --prerelease
```

To read the history, use the `xping` CLI from [xping-dev/xping](https://github.com/xping-dev/xping).

## Quick start

### NUnit

Add one file. It tracks every test in the assembly, and its setup fixture starts and ends the Xping
session. Without the `[OneTimeTearDown]` method, the session never ends and nothing is written.

```csharp
using System.Threading.Tasks;
using NUnit.Framework;
using Xping.Sdk.NUnit;

[assembly: XpingTrack]

[SetUpFixture]
public class XpingSetup
{
    [OneTimeSetUp]
    public void BeforeAllTests() => XpingContext.Initialize();

    [OneTimeTearDown]
    public async Task AfterAllTests() => await XpingContext.FinalizeAndShutdownAsync();
}
```

### xUnit

Add one line to `AssemblyInfo.cs`:

```csharp
[assembly: TestFramework("Xping.Sdk.XUnit.XpingTestFramework", "Xping.Sdk.XUnit")] // xUnit v2
// [assembly: TestFramework(typeof(Xping.Sdk.XUnit.V3.XpingTestFramework))]       // xUnit v3
```

### MSTest

Add one class that starts and ends the Xping session, and make your test classes inherit from
`XpingTestBase` (or record every test from MSTest's global test hooks with `XpingTestHooks`; see the
`Xping.Sdk.MSTest` README):

```csharp
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xping.Sdk.MSTest;

[TestClass]
public static class XpingSetup
{
    [AssemblyInitialize]
    public static void AssemblyInit(TestContext context) => XpingContext.Initialize();

    [AssemblyCleanup]
    public static async Task AssemblyCleanup() => await XpingContext.FinalizeAndShutdownAsync();
}

[TestClass]
public class CalculatorTests : XpingTestBase
{
    [TestMethod]
    public void Add_TwoNumbers_ReturnsSum()
    {
        Assert.AreEqual(5, 2 + 3);
    }
}
```

### Read the history

Run your tests several times, then read the history with the `xping` CLI from
[xping-dev/xping](https://github.com/xping-dev/xping).

## Configuration

The SDK writes the history to `.xping/` at the root of your repository and makes no network calls.
It has four settings, in an `Xping` section of `appsettings.json` or as environment variables.
`XPING_*` environment variables win over every other source:

| Setting | Default | Environment variable |
| ------- | ------- | -------------------- |
| `Enabled` | `true` | `XPING_ENABLED` |
| `LogLevel` | `Information` | `XPING_LOGLEVEL` |
| `StrictMode` | `false`: an invalid configuration is logged and the tests run untracked | `XPING_STRICTMODE` |
| `LocalStorePath` | `.xping/` at the repository root | `XPING_LOCAL_STORE` |

```json
{
  "Xping": {
    "Enabled": true,
    "LogLevel": "Information"
  }
}
```

## Requirements

- .NET Framework 4.6.2 or later, or .NET 8 or later (the packages target .NET Standard 2.0)
- NUnit 3.14 or later, xUnit 2.9.2 or later (`Xping.Sdk.XUnit`), xUnit v3 4.0.2 or later
  (`Xping.Sdk.XUnit.V3`), or MSTest 4
- The .NET 10 SDK or runtime, for the `xping` CLI

## Documentation

- **Documentation**: https://docs.xping.io
- **Get started**: https://docs.xping.io/sdk/index.html#quick-start
- **GitHub repository**: https://github.com/xping-dev/sdk-dotnet

## Support

- **Issues**: https://github.com/xping-dev/sdk-dotnet/issues
- **Discussions**: https://github.com/xping-dev/sdk-dotnet/discussions

## License

Distributed under the MIT License. See the `LICENSE` file for more information.
