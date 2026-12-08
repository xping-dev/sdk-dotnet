# Xping.Sdk.MSTest

MSTest adapter for the Xping SDK, for MSTest 4. It records each test execution to the
local store, which the `xping` CLI reads. It makes no network calls. The test project must target .NET
Framework 4.6.2 or later, or .NET 8 or later.

## Installation

```bash
dotnet add package Xping.Sdk.MSTest --prerelease
```

All Xping packages are prereleases, so the command needs `--prerelease`.

The adapter needs **MSTest 4** (`MSTest.TestFramework` and `MSTest.TestAdapter`). MSTest 4 moved
`TestContext` to another assembly, so an adapter built for one major version can't be used with the
other.

## Quick start

Add one class that starts and ends the session, and make each test class inherit from
`XpingTestBase`:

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
    public void Add_TwoNumbers_ReturnsSum() => Assert.AreEqual(5, 2 + 3);
}
```

- MSTest runs assembly hooks only from the test assembly itself, so `XpingSetup` must be in your
  test project.
- `FinalizeAndShutdownAsync` ends the session and writes it to the local store. It never throws:
  a session that can't be written is logged, and your run's result stands.
- `XpingTestBase` records each test in its `[TestInitialize]` and `[TestCleanup]` methods. The SDK
  records only the tests of classes that inherit from it, or every test with the hooks below.

### Without a base class

Instead of inheriting `XpingTestBase`, you can record every test in the assembly from MSTest's
global test hooks:

```csharp
[TestClass]
public static class XpingHooks
{
    [GlobalTestInitialize]
    public static void Start(TestContext context) => XpingTestHooks.TestStarting(context);

    [GlobalTestCleanup]
    public static void Finish(TestContext context) => XpingTestHooks.TestFinished(context);
}
```

Keep `XpingSetup` as well: it starts and ends the session. A class that inherits `XpingTestBase` is
left to the base class, so no test is recorded twice.

When you run `dotnet test` in a terminal, the SDK prints a line when the session starts, and one
when it writes the session:

```
[Xping 17:28:04 INF] Initialized. SessionId: "6bec32b0-922b-4b9b-bcb9-fb4e1056180f"
[Xping 17:28:07 INF] Recorded 12 executions (11 passed, 1 failed) in 2.9s. Session written to /repo/.xping.
```

When the output goes to a file or a pipe, for example in a CI log, `dotnet test` shows these lines
only with `--logger "console;verbosity=normal"`.

The full guide is [Quick start: MSTest](https://docs.xping.io/sdk/getting-started/quickstart-mstest.html).

## Running on Microsoft.Testing.Platform

The adapter hooks into MSTest, not the test runner, so it works on vstest and on
Microsoft.Testing.Platform (MTP) alike. To use MTP, enable MSTest's runner in the test project:

```xml
<PropertyGroup>
  <OutputType>Exe</OutputType>
  <EnableMSTestRunner>true</EnableMSTestRunner>
</PropertyGroup>
```

Run the test executable directly, or `dotnet test` in the .NET 10 SDK's MTP mode
(`global.json`: `{ "test": { "runner": "Microsoft.Testing.Platform" } }`). For TRX, reference
`Microsoft.Testing.Extensions.TrxReport` and pass `--report-trx`.

On MTP the [process-exit safety net](#session-written-by-the-process-exit-safety-net) always has
time to write the session.

## What is recorded

- The outcome, mapped from MSTest's outcome:

  | MSTest outcome | Xping outcome |
  |---|---|
  | Passed | Passed |
  | Failed | Failed |
  | Inconclusive | Inconclusive |
  | Stopped by `[Timeout]` | Timeout |
  | Aborted | Failed |
  | Any other outcome | NotExecuted |

  A test stopped by `[Timeout]` is recorded as `Timeout`, with the budget it declared. A test
  stopped by a run-wide `TestTimeout` is recorded as `Timeout` without a budget. With cooperative
  cancellation (`CooperativeCancellation = true`, or turned on for the whole run), a timed-out test
  is recorded as `Timeout` if it observes its token, or `Passed` if it ignores the token, as MSTest
  reports it. See
  [Known limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html#timeouts).
- The duration and start time, and for a failure the exception type, the error message, the stack
  trace and where it failed (test body, setup, cleanup or a fixture).
- The test's name: the method's declaring class and name, with `+` between nested classes. An
  inherited test is named on the class that declares it, and the class it ran on is kept too.
- Each `[DataRow]` as a separate case of the test, told apart by its arguments
- The assembly, and the target framework from the build's output folder (`bin/Release/net8.0`)
- The source file and line of the test method, relative to the repository root
- A fingerprint pinned with `[XpingFingerprint("...")]`, which keeps a test's history when you
  rename it

MSTest skips a test with `[Ignore]` before its `[TestInitialize]` method runs, so the SDK does not
record it.

## Configuration

The SDK writes every run to `.xping/` at the root of your repository and makes no network calls.
Read the history with the `xping` CLI ([xping-dev/xping](https://github.com/xping-dev/xping)).

Settings go in the `"Xping"` section of `appsettings.json`, or in `XPING_*` environment variables,
which win over the file: `Enabled`, `LogLevel`, `StrictMode` and `LocalStorePath`
(`XPING_LOCAL_STORE`). See the
[Configuration reference](https://docs.xping.io/sdk/configuration/configuration-reference.html).

To build the configuration in code, pass it to `Initialize` in the `[AssemblyInitialize]` method:

```csharp
using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;

[AssemblyInitialize]
public static void AssemblyInit(TestContext context) =>
    XpingContext.Initialize(new XpingConfiguration { LogLevel = LogLevel.Debug });
```

`XPING_*` environment variables still win over the values you pass. With a configuration object,
the SDK reads no `appsettings.json` file. A later `XpingContext.Initialize()` in the same process
reuses this configuration, so a long-lived process, such as an IDE's test server, keeps it across
runs. `ShutdownAsync()` forgets it.

## Error handling

An SDK failure is logged, and the tests run as usual. In `StrictMode`, an invalid configuration or
an SDK that can't start stops the run instead. A session that can't be written never fails the run.

## Troubleshooting

### Session written by the process-exit safety net

If the log shows `Process exiting with session ... still active`, no `[AssemblyCleanup]` method
ended the session, and the SDK ended it when the test process exited. It writes what was recorded as
a partial session, so the `xping` CLI still sees the run. Make sure your test project declares the
`XpingSetup` class from the [quick start](#quick-start), and that nothing in its
`[AssemblyCleanup]` method throws before the `FinalizeAndShutdownAsync` call.

## Known limitations

See [Known limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html#mstest).

## Sample project

`samples/SampleApp.MSTest`.

## License

MIT License - Copyright (c) 2025 Xping.io
