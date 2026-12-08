# Xping.Sdk.XUnit

**For xUnit v2 (the `xunit` package, 2.9.2 or later).** Using xUnit v3 (`xunit.v3`)? Use
[`Xping.Sdk.XUnit.V3`](../Xping.Sdk.XUnit.V3/README.md) instead. A build that pairs this package with
xUnit v3 stops with `XPING001`.

xUnit v2 adapter for the Xping SDK. It records each test execution to the local store, which the
`xping` CLI reads. It makes no network calls. The test project must target .NET Framework 4.6.2 or later, or
.NET 8 or later.

## Installation

```bash
dotnet add package Xping.Sdk.XUnit --prerelease
```

All Xping packages are prereleases, so the command needs `--prerelease`.

## Quick start

Add one line to `AssemblyInfo.cs`, or to any file in the test project:

```csharp
[assembly: Xunit.TestFramework("Xping.Sdk.XUnit.XpingTestFramework", "Xping.Sdk.XUnit")]
```

xUnit then runs your tests through the Xping test framework, which records every test in the
assembly. You do not add attributes to your tests, and you do not write a setup class: the
framework starts the session before the first test and ends it after the last one.

When you run `dotnet test` in a terminal, the SDK prints a line when the session starts, and one
when it writes the session:

```
[Xping 17:28:04 INF] Initialized. SessionId: "6bec32b0-922b-4b9b-bcb9-fb4e1056180f"
[Xping 17:28:07 INF] Recorded 12 executions (11 passed, 1 failed) in 2.9s. Session written to /repo/.xping.
```

When the output goes to a file or a pipe, for example in a CI log, `dotnet test` shows these lines
only with `--logger "console;verbosity=normal"`.

The full guide is [Quick start: xUnit](https://docs.xping.io/sdk/getting-started/quickstart-xunit.html).

## What is recorded

- The outcome: passed, failed or skipped, and timeout for a test that ran past its
  `[Fact(Timeout = ...)]`, with the declared budget
- The duration and start time, and for a failure the exception type, the error message, the stack
  trace and where it failed: a fixture, the constructor, the body, or `Dispose`
- The test's name: the method's declaring class and name, with `+` between nested classes
- Each theory row as a separate case of the test, told apart by its arguments. xUnit v2 doesn't
  hand over the arguments of a row it did not enumerate at discovery (data it can't serialize, or
  pre-enumeration turned off); that row's case comes from its display name, and the session says so.
- The assembly, and the target framework from the build's output folder (`bin/Release/net8.0`)
- The source file and line of the test, relative to the repository root
- Retries by xRetry: each attempt, with its number
- A fingerprint pinned with `[XpingFingerprint("...")]`, which keeps a test's history when you
  rename it

## Configuration

The SDK writes every run to `.xping/` at the root of your repository and makes no network calls.
Read the history with the `xping` CLI ([xping-dev/xping](https://github.com/xping-dev/xping)).

Settings go in the `"Xping"` section of `appsettings.json`, or in `XPING_*` environment variables,
which win over the file: `Enabled`, `LogLevel`, `StrictMode` and `LocalStorePath`
(`XPING_LOCAL_STORE`). See the
[Configuration reference](https://docs.xping.io/sdk/configuration/configuration-reference.html).

To build the configuration in code, call `Initialize` from a module initializer (.NET 5 or later).
The Xping test framework runs the test assembly's module initializers before it starts the session:

```csharp
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;
using Xping.Sdk.XUnit;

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

An SDK failure is logged, and the tests run untracked. In `StrictMode`, a configuration error ends
the process before any test runs. A session that can't be written never fails the run.

## Known limitations

See [Known limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html#xunit).

## Sample project

`samples/SampleApp.XUnit`.

## License

MIT License - Copyright (c) 2025 Xping.io
