# Xping.Sdk.XUnit.V3

**For xUnit v3 (the `xunit.v3` package, 4.0.2 or later).** Using xUnit v2 (`xunit` 2.x)? Use
[`Xping.Sdk.XUnit`](../Xping.Sdk.XUnit/README.md) instead. A build that pairs this package with
xUnit v2 stops with `XPING002`.

xUnit v3 adapter for the Xping SDK. It records each test execution, on Microsoft.Testing.Platform
and on vstest, to the local store, which the `xping` CLI reads. It makes no network calls. The test project
must target .NET Framework 4.7.2 or later, or .NET 8 or later.

## Installation

```bash
dotnet add package Xping.Sdk.XUnit.V3 --prerelease
```

All Xping packages are prereleases, so the command needs `--prerelease`.

## Quick start

Add one line to `AssemblyInfo.cs`, or to any file in the test project:

```csharp
[assembly: Xunit.TestFramework(typeof(Xping.Sdk.XUnit.V3.XpingTestFramework))]
```

Every test in the assembly is then recorded, and the session ends when the assembly finishes. Write
tests as usual: `[Fact]`, `[Theory]`, traits, fixtures and `Assert.Skip` all work.

`dotnet test` does not show the SDK's log lines for an xUnit v3 project. To see them, run the test
project itself with `dotnet run`.

The full guide is [Quick start: xUnit](https://docs.xping.io/sdk/getting-started/quickstart-xunit.html).

## Running

An xUnit v3 test project is an executable. Xping records it however it runs:

| How | Setup |
|-----|-------|
| `dotnet test` on Microsoft.Testing.Platform | `"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json` |
| `dotnet run` / the test executable | `<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>` |
| `dotnet test` on vstest | `xunit.runner.visualstudio`, and `xunit.v3.mtp-off` instead of `xunit.v3` on the .NET 10 SDK |

## What is recorded

- Outcome: passed, failed, skipped (including `Assert.Skip` at run time), and timeout for a test that
  overran its `[Fact(Timeout = …)]`, with the declared budget
- Duration and start time, from xUnit's own messages
- Failure message, exception type and stack trace, and where in the lifecycle the test failed: a
  fixture of any scope, the constructor, `InitializeAsync`, the body, or `Dispose`
- The test's name: the method's declaring class and name, with `+` between nested classes
- Each theory row as its own case of the test, told apart by its arguments. A row xUnit did not
  enumerate at discovery is told apart by its display name.
- The assembly, and the target framework from the build's output folder (`bin/Release/net8.0`)
- Source file and line relative to the repository root, and a fingerprint pinned with
  `[XpingFingerprint]`
- Retries by xRetry.v3: the attempt the test ended on, with its number

Explicit tests the run leaves out are not recorded.

## Configuration

The SDK writes every run to `.xping/` at the root of your repository and makes no network calls.
Read the history with the `xping` CLI ([xping-dev/xping](https://github.com/xping-dev/xping)).

Settings go in the `"Xping"` section of `appsettings.json`, or in `XPING_*` environment variables,
which win over the file: `Enabled`, `LogLevel`, `StrictMode` and `LocalStorePath`
(`XPING_LOCAL_STORE`). See the
[Configuration reference](https://docs.xping.io/sdk/configuration/configuration-reference.html).

To build the configuration in code, call `Initialize` from a module initializer (.NET 5 or later):

```csharp
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.XUnit.V3;

internal static class XpingModuleInitializer
{
    [ModuleInitializer]
    internal static void Initialize() =>
        XpingContext.Initialize(new XpingConfiguration { LogLevel = LogLevel.Debug });
}
```

`XPING_*` environment variables still win over the values you pass. With a configuration object,
the SDK reads no `appsettings.json` file. A later `XpingContext.Initialize()` in the same process
reuses this configuration, so a long-lived process, such as an IDE's test server, keeps it across
runs. `ShutdownAsync()` forgets it.

## Error handling

An SDK failure is logged and the tests run untracked. In `StrictMode` a configuration error ends the
process before any test runs. A session that can't be written never fails the run.

## Known limitations

- xRetry.v3 reports only the attempt a retried test ended on: the attempts before it are not
  recorded, and the duration covers all of them.
- On Microsoft.Testing.Platform with `--report-trx`, a timed-out test that passed
  `TestContext.Current.CancellationToken` to its hung call can crash the TRX report (exit 7). This is
  an xUnit v3 bug ([xunit/xunit#3669](https://github.com/xunit/xunit/issues/3669)).
- Two theory rows that xUnit did not enumerate at discovery, and whose arguments display the same
  way, share one identity.

See [Known Limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html#xunit-v3).

## Sample project

`samples/SampleApp.XUnitV3` runs on vstest by default and on Microsoft.Testing.Platform with
`-p:XpingTestRunner=MTP`.

## License

MIT License - Copyright (c) 2026 Xping.io
