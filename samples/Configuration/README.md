# Xping SDK Configuration

This directory contains a sample configuration file for the Xping SDK.

The SDK has four settings. It writes each run to the local store and makes no network calls, so
there is nothing to connect to and no key to keep secret.

## Configuration via appsettings.json

```json
{
  "Xping": {
    "Enabled": true,
    "LogLevel": "Information",
    "StrictMode": false,
    "LocalStorePath": ".xping"
  }
}
```

## Configuration via Environment Variables

Each setting has an `XPING_` variable:

```bash
export XPING_ENABLED="true"
export XPING_LOGLEVEL="Debug"
export XPING_STRICTMODE="true"
export XPING_LOCAL_STORE="/tmp/xping-scratch"
```

## Configuration via Code (Programmatic)

```csharp
using Microsoft.Extensions.Logging;
using Xping.Sdk.Core.Configuration;

// Using the builder pattern
var config = new XpingConfigurationBuilder()
    .WithLogLevel(LogLevel.Debug)
    .WithLocalStorePath("/tmp/xping-scratch")
    .Build();

// Direct instantiation
var config = new XpingConfiguration
{
    LogLevel = LogLevel.Debug,
    LocalStorePath = "/tmp/xping-scratch",
};
```

## Configuration Priority

Configuration sources are loaded in the following order (later sources override earlier ones):

1. Default values (lowest priority)
2. appsettings.json
3. appsettings.{Environment}.json
4. `Xping__*` environment variables
5. `XPING_*` environment variables (highest priority)

A configuration passed in code is also overridden by the `XPING_*` variables, so a pipeline can
change it without a code change.

## Configuration Reference

- **Enabled** (bool): Turns recording on or off.
  - Default: `true`
  - Variable: `XPING_ENABLED`

- **LogLevel** (LogLevel): The lowest level of SDK message written to the console. `Debug` shows
  why a session was not written; `None` silences the SDK.
  - Default: `Information`
  - Variable: `XPING_LOGLEVEL`

- **StrictMode** (bool): When `true`, an invalid configuration or an SDK that can't start fails the
  run. When `false`, the error is logged and the tests run untracked. A session that can't be
  written never fails the run, strict or not.
  - Default: `false`
  - Variable: `XPING_STRICTMODE`

- **LocalStorePath** (string): The directory sessions are written to. A relative path is read from
  the repository root. Set it to keep a run out of the shared history.
  - Default: `.xping/` at the repository root (the nearest `.git`, else the nearest `*.sln` or
    `*.slnx`), falling back to a folder under the user's local application data when that root is
    not writable.
  - Variable: `XPING_LOCAL_STORE`, which the `xping` CLI reads too.
