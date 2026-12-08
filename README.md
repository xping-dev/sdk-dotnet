<div id="top"></div>

<div align="center">
  <p align="center">
    <a href="https://www.nuget.org/packages/Xping.Sdk.Core/"><img src="https://img.shields.io/nuget/v/Xping.Sdk.Core?label=Xping.Sdk.Core" alt="NuGet"></a>
    <a href="https://github.com/xping-dev/sdk-dotnet/actions/workflows/ci.yml"><img src="https://github.com/xping-dev/sdk-dotnet/actions/workflows/ci.yml/badge.svg" alt="Build Status"></a>
    <a href="https://codecov.io/gh/xping-dev/sdk-dotnet"><img src="https://codecov.io/gh/xping-dev/sdk-dotnet/graph/badge.svg?token=VUOVI3YUTO" alt="codecov"></a>
    <a href="https://opensource.org/licenses/MIT"><img src="https://img.shields.io/badge/License-MIT-yellow.svg" alt="License: MIT"></a>
  </p>
  <img src="docs/media/logo.svg" width="50" alt="Xping Logo" />
  <h1>Xping for .NET</h1>
  <p align="center">
    <strong>Your coding agent can't tell a flaky test from a broken one.</strong>
    <br />
    Xping records every <code>dotnet test</code> run, including the runs on your own machine,
    so you can judge a test from its history instead of from one red run.
    <br />
    <sub>Free and open source. No account, and no network calls: the history stays in your repository.</sub>
  </p>
</div>

<div align="center">
  <p align="center">
    <a href="#quick-start"><strong>Quick start</strong></a> •
    <a href="#configuration"><strong>Configuration</strong></a> •
    <a href="#how-it-works"><strong>How it works</strong></a> •
    <a href="https://docs.xping.io"><strong>Documentation</strong></a> •
    <a href="https://docs.xping.io/sdk/troubleshooting/known-limitations.html"><strong>Known limitations</strong></a> •
    <a href="https://github.com/xping-dev/sdk-dotnet/issues"><strong>Report a bug</strong></a>
  </p>
</div>

<br />

---

## Why history matters

A single test run cannot tell a flaky test from a real failure. Both look the same: one red result.

When you, or a coding agent, fix a test from one red run, the usual fixes hide the problem:

| The fix | The result |
| ------- | ---------- |
| Loosen the assertion | The test runs, but it no longer checks the thing that broke. |
| Add a retry | A real failure that you can reproduce passes on the third attempt. |
| Increase the timeout | The race condition is still there. It happens less often, so it is harder to find in CI. |
| Move the test into its own `[Collection]` | The tests run one after another. The shared-state bug is still there, and every build is slower. |
| Mock the dependency that failed | The test always passes, because it no longer runs the code that broke. |

Each of these fixes makes sense when you have only one run. Xping keeps the history of every run.
The SDK records each test execution with its outcome, duration and environment. The `xping` CLI
([xping-dev/xping](https://github.com/xping-dev/xping)) reads that history. Your test code does not change.

---

## Quick start

### 1. Install the SDK

```bash
dotnet add package Xping.Sdk.XUnit --prerelease    # xUnit v2. Or Xping.Sdk.XUnit.V3, Xping.Sdk.NUnit, Xping.Sdk.MSTest
```

All Xping packages are prereleases, so each install command needs `--prerelease`. For xUnit, pick
the adapter that matches your xUnit package: `xunit` (v2) takes `Xping.Sdk.XUnit`, and `xunit.v3`
takes `Xping.Sdk.XUnit.V3`.

The SDK records each run. The `xping` CLI that reads them lives in [xping-dev/xping](https://github.com/xping-dev/xping).

> Your test projects can target .NET Framework 4.6.2 or later, or .NET 8 or later. The MSTest adapter needs MSTest 4.

### 2. Turn on tracking

**xUnit**: add one line to `AssemblyInfo.cs`:

```csharp
[assembly: TestFramework("Xping.Sdk.XUnit.XpingTestFramework", "Xping.Sdk.XUnit")] // xUnit v2
// [assembly: TestFramework(typeof(Xping.Sdk.XUnit.V3.XpingTestFramework))]       // xUnit v3
```

**NUnit**: add one file. It tracks every test in the assembly, and its setup fixture starts and
ends the Xping session:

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

Keep the `[OneTimeTearDown]` method. The SDK writes the run when the session ends, and without
this method the session never ends.

**MSTest**: add one class that starts and ends the Xping session, and make your test classes
inherit from `XpingTestBase` (or record every test from MSTest's global test hooks with
`XpingTestHooks`; see the `Xping.Sdk.MSTest` README):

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
public class MyTests : XpingTestBase { }
```

### 3. Run your tests several times

```bash
dotnet test
```

Each run adds to the history. One run says nothing about reliability. Run your tests as you
normally do. The runs on your own machine count too.

### 4. Read the history

The `xping` CLI reads the history. See [xping-dev/xping](https://github.com/xping-dev/xping).

No account and no network calls. The history stays in `.xping/` in your repository.

### Guides for each framework

- [Quick start: NUnit](https://docs.xping.io/sdk/getting-started/quickstart-nunit.html): attributes, filtering and configuration
- [Quick start: xUnit](https://docs.xping.io/sdk/getting-started/quickstart-xunit.html): the test framework setup for xUnit v2 and v3
- [Quick start: MSTest](https://docs.xping.io/sdk/getting-started/quickstart-mstest.html): the base class and the assembly setup

---

## How it works

<img src="docs/media/architecture-consumers.svg" width="820" alt="Xping architecture" />

Each adapter connects to the execution pipeline of its framework and passes the results to
`Xping.Sdk.Core`. Core records the results and, when the run ends, writes one session to the local
store: `.xping/sessions/` at the root of your repository. The session is a gzipped JSON file in the
`Xping.Session` format, written by the same `Xping.Session` package the CLI reads it with.

- **Only the CLI reads the local store.** Use the `xping` CLI ([xping-dev/xping](https://github.com/xping-dev/xping)) to read it, not the
  files in `.xping/`.
- **A test keeps its name across runs.** Each test is named by its declaring method, with `+`
  between nested classes. A parameterized test gets a case per set of arguments, taken from the
  real arguments rather than the display name. `[XpingFingerprint("…")]` pins a test's identity
  through a rename.
- **A failed write never fails your run.** If the session can't be written, the SDK logs why and
  your tests' result stands.

---

## Configuration

The SDK has four settings. You can set them with **environment variables**, **appsettings.json**
(an `Xping` section) or **code**.

| Setting | Default | Environment variable | What it does |
| ------- | ------- | -------------------- | ------------ |
| `Enabled` | `true` | `XPING_ENABLED` | Turns recording on or off. |
| `LogLevel` | `Information` | `XPING_LOGLEVEL` | The lowest level of SDK message written to the console. `Debug` explains a session that was not written; `None` silences the SDK. |
| `StrictMode` | `false` | `XPING_STRICTMODE` | Fails the run when the configuration is invalid or the SDK can't start, instead of running the tests untracked. A session that can't be written never fails the run. |
| `LocalStorePath` | `.xping/` at the repository root | `XPING_LOCAL_STORE` | Where sessions are written. A relative path is read from the repository root. The CLI reads `XPING_LOCAL_STORE` too. |

The repository root is the folder of the nearest `.git` above the test binary, else of the nearest
`.sln` or `.slnx`. If that folder can't be written, the store falls back to a folder under your
local application data.

The order, highest first: `XPING_*` variables, `Xping__*` variables, `appsettings.{Environment}.json`,
`appsettings.json`, then the defaults. A value set in code is also overridden by the `XPING_*`
variables, so a pipeline can change it without a code change.

```json
{
  "Xping": {
    "Enabled": true,
    "LogLevel": "Information"
  }
}
```

---

## Your data

### What Xping records

For each test execution, the SDK records the test's name, case and assembly, the target framework
of the build, its source file and line (relative to the repository root), its outcome, attempt,
duration and start time, its timeout, and for a failure the exception type, the error message, the
stack trace and where it failed. For each run, it records the operating system and architecture, the
processor count, and in CI the provider, the run id and attempt, and the runner, image and job.

**Error text**: the SDK stores the error message word for word. It contains whatever your test or
your code put in it. Xping does not read your source code.

### Where it goes

Nowhere. The SDK makes no network calls. The history stays in `.xping/` in your repository. The
folder contains its own `.gitignore`, so git ignores it. To delete the history, delete the `.xping/`
folder. The SDK is open source under the MIT license, so you can
[read exactly what it does](https://github.com/xping-dev/sdk-dotnet).

---

## What Xping helps you find

Patterns that show up in the run history:

- **Intermittent failures**: the test passes and fails with no code change between runs.
- **Parallel runs**: the test fails only when it runs at the same time as other tests.
- **Shared state**: tests that fail together because they share a fixture or a resource.
- **Time-based failures**: failures at one time of day, or around a date.
- **Random data**: random inputs that sometimes hit an edge case.


---

## Repository layout

| Path | Contents |
| ---- | -------- |
| `src/Xping.Sdk.Core` | Collection, configuration, and the session written at the end of the run |
| `src/Xping.Sdk.XUnit` · `.XUnit.V3` · `.NUnit` · `.MSTest` | Framework adapters (xUnit v2, xUnit v3, NUnit, MSTest) |
| `samples/` | A runnable example for each framework |
| `docs/internals/` | Design notes. The site source for [docs.xping.io](https://docs.xping.io) is in [xping-dev/docs](https://github.com/xping-dev/docs) |

---

## Documentation

- [Get started](https://docs.xping.io/sdk/index.html#quick-start)
- [Known limitations](https://docs.xping.io/sdk/troubleshooting/known-limitations.html)
- [Troubleshooting](https://docs.xping.io/sdk/troubleshooting/common-issues.html)

The full documentation is at [docs.xping.io](https://docs.xping.io).

---

## Contributing

Bug reports, feature requests, documentation fixes and code contributions are welcome.

```bash
git clone https://github.com/xping-dev/sdk-dotnet.git
cd sdk-dotnet
dotnet restore
dotnet build
dotnet test
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for the guidelines.

---

## Roadmap

Planned work is tracked in [Milestones](https://github.com/xping-dev/sdk-dotnet/milestones):
[Working Set](https://github.com/xping-dev/sdk-dotnet/milestone/1) ·
[Backlog](https://github.com/xping-dev/sdk-dotnet/milestone/2)

It includes:

- Quarantine: mark known flaky tests so that CI does not fail on them

---

## Support

- [GitHub Discussions](https://github.com/xping-dev/sdk-dotnet/discussions): questions and ideas
- [Issue tracker](https://github.com/xping-dev/sdk-dotnet/issues): bugs and feature requests
- [support@xping.io](mailto:support@xping.io): direct support

---

## License

MIT. See [LICENSE](LICENSE).

---

<div align="center">
  <p><strong>Built by developers who hate flaky tests</strong></p>
  <p><sub>Made by <a href="https://xping.io">Xping</a> • Follow us on <a href="https://github.com/xping-dev">GitHub</a></sub></p>
  <br />
  <p>If Xping helps you, give us a ⭐ on GitHub!</p>
</div>

<p align="right">(<a href="#top">back to top</a>)</p>
