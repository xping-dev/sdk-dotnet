# Contributing

## Build and test

```sh
dotnet build -c Release                              # warnings are errors
dotnet test tests/Xping.Sdk.Core.Tests -c Release    # one project; see ci.yml for the full list
dotnet format --verify-no-changes                    # style check
```

Branch off `main`, one issue per PR, and use conventional commits with a scope:
`fix(sdk): …`, `feat(nunit): …`, `docs: …`.

## Dogfooding

The SDK records its own test runs into the `.xping/` store at the repository root, which the
`xping` CLI reads. Nothing leaves the machine, in CI or locally.

**What is tracked.** Every test project runs on xUnit, so the xUnit adapter does the recording,
registered in each project's `AssemblyInfo.cs`:

```csharp
[assembly: TestFramework("Xping.Sdk.XUnit.XpingTestFramework", "Xping.Sdk.XUnit")]
```

Core, NUnit adapter, MSTest adapter and Integration tests are tracked. `Xping.Sdk.XUnit.Tests`
and `Xping.Sdk.XUnit.V3.Tests` are not: their tests shut down and recreate the static `XpingContext` the framework records into,
which would split the run into fragments.

**CI.** `ci.yml` sets `XPING_ENABLED=true`. To turn Xping off locally, set `XPING_ENABLED=false`.

**Tests that create their own context.** Pass an explicit configuration with a scratch
`LocalStorePath`. Never build one from the ambient configuration: the test's synthetic session
would land in the real history next to the run's own.

## Releasing

Maintainers cut releases from an up-to-date `main`:

```sh
python scripts/release.py        # current version, commits since it, next candidates
python scripts/release.py rc     # v1.0.0-rc.7 -> v1.0.0-rc.8; also patch, minor, major or vX.Y.Z
```

The script checks that CI passed on `HEAD` and that the version is new on nuget.org. It then
packs the SDK, checks every package was packed, pushes the tag and opens a **draft**
GitHub release. Write the title and notes, then publish the draft. Publishing runs
`release.yml`, which waits for approval on the `nuget` environment, then pushes the packages to
nuget.org and deploys the docs. Nothing is pushed to nuget.org from a local machine.
