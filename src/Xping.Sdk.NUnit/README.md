# Xping.Sdk.NUnit

NUnit adapter for the Xping SDK, for NUnit 3.14 or later. It records each test execution to the
local store, which the `xping` CLI reads. It makes no network calls. The test project must target .NET
Framework 4.6.2 or later, or .NET 8 or later.

## Installation

```bash
dotnet add package Xping.Sdk.NUnit --prerelease
```

All Xping packages are prereleases, so the command needs `--prerelease`.

## Quick start

Add one file to the root of your test project:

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

- `[assembly: XpingTrack]` tracks every test in the assembly. To track less, put `[XpingTrack]` on
  a test class or a test method instead.
- The setup fixture has no namespace, so it runs once for the whole assembly.
- `FinalizeAndShutdownAsync` ends the session and writes it to the local store. Without the
  `[OneTimeTearDown]` method, the session never ends and nothing is written. It never throws: a
  session that can't be written is logged, and your run's result stands.

When you run `dotnet test` in a terminal, the SDK prints a line when the session starts, and one
when it writes the session:

```
[Xping 17:28:04 INF] Initialized. SessionId: "6bec32b0-922b-4b9b-bcb9-fb4e1056180f"
[Xping 17:28:07 INF] Recorded 12 executions (11 passed, 1 failed) in 2.9s. Session written to /repo/.xping.
```

When the output goes to a file or a pipe, for example in a CI log, `dotnet test` shows these lines
only with `--logger "console;verbosity=normal"`.

The full guide is [Quick start: NUnit](https://docs.xping.io/sdk/getting-started/quickstart-nunit.html).

## Running on Microsoft.Testing.Platform

The adapter hooks into NUnit, not into the test runner, so it works on vstest and on
Microsoft.Testing.Platform. To use Microsoft.Testing.Platform, turn on NUnit's runner
(NUnit3TestAdapter 5.0 or later) in the test project:

```xml
<PropertyGroup>
  <OutputType>Exe</OutputType>
  <EnableNUnitRunner>true</EnableNUnitRunner>
</PropertyGroup>
```

Run the test executable, or run `dotnet test` with `{ "test": { "runner": "Microsoft.Testing.Platform" } }`
in `global.json` (.NET 10 SDK). For a TRX report, reference `Microsoft.Testing.Extensions.TrxReport`
and pass `--report-trx`.

## What is recorded

- The outcome, mapped from NUnit's result state:

  | NUnit result state | Xping outcome |
  |---|---|
  | Success | Passed |
  | Failure, Error, SetUpFailure, SetUpError, TearDownError, ChildFailure | Failed |
  | Failure from a `[CancelAfter]` budget, or from `[Timeout]` on an async test; Cancelled | Timeout |
  | Skipped, Ignored, Explicit | Skipped |
  | Inconclusive | Inconclusive |
  | Any other state | NotExecuted |

  NUnit's `[Timeout]` on a synchronous test abandons the test thread, and the SDK records nothing
  for that test. Use `[CancelAfter]` instead. See
  [Known limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html#nunits-blocking-timeout-is-not-tracked).

- The duration and start time, and for a failure the exception type, the error message, the stack
  trace and where it failed (test body, setup, teardown or a fixture).
- The test's name: the method's declaring class and name, with `+` between nested classes. An
  inherited test is named on the class that declares it, and the class it ran on is kept too.
- Each `[TestCase]` as a separate case of the test, told apart by its arguments
- The assembly, and the target framework from the build's output folder (`bin/Release/net8.0`)
- The source file and line of the test method, relative to the repository root
- A `[CancelAfter]` or `[Timeout]` budget
- A fingerprint pinned with `[XpingFingerprint("...")]`, which keeps a test's history when you
  rename it

NUnit skips a test with `[Ignore]` before it runs, so the SDK does not record it.

## Configuration

The SDK writes every run to `.xping/` at the root of your repository and makes no network calls.
Read the history with the `xping` CLI ([xping-dev/xping](https://github.com/xping-dev/xping)).

Settings go in the `"Xping"` section of `appsettings.json`, or in `XPING_*` environment variables,
which win over the file: `Enabled`, `LogLevel`, `StrictMode` and `LocalStorePath`
(`XPING_LOCAL_STORE`). See the
[Configuration reference](https://docs.xping.io/sdk/configuration/configuration-reference.html).

To build the configuration in code, pass it to `Initialize` in the setup fixture:

```csharp
using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;

[OneTimeSetUp]
public void BeforeAllTests() => XpingContext.Initialize(new XpingConfiguration { LogLevel = LogLevel.Debug });
```

`XPING_*` environment variables still win over the values you pass. With a configuration object,
the SDK reads no `appsettings.json` file. A later `XpingContext.Initialize()` in the same process
reuses this configuration, so a long-lived process, such as an IDE's test server, keeps it across
runs. `ShutdownAsync()` forgets it.

## Error handling

An SDK failure is logged, and the tests run as usual. In `StrictMode`, an invalid configuration or
an SDK that can't start stops the run instead. A session that can't be written never fails the run.

## Known limitations

See [Known limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html#nunit).

## Sample project

`samples/SampleApp.NUnit`.

## License

MIT License - Copyright (c) 2025 Xping.io
