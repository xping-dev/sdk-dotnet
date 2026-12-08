# Xping – One Pager

## Vision

Xping tells you when a pull request weakens a test, so a green build still means the code was tested. It runs fully in your own CI. No Xping service or external cloud is needed, and no data leaves your environment.

## Problem

- A test can be made to pass by weakening it: removing an assertion, loosening a timeout, skipping it, or mocking the class it tests. Review often misses this.
- Test frameworks (NUnit, xUnit, MSTest) report pass or fail, not whether a test still checks what it used to.
- Tools that track test history usually need a hosted service and send test data out of the build.

## Solution

The `xping` CLI plus the .NET SDK.

- CLI: open source (MIT), runs as a step in your CI.
  - Detects weakened tests in a pull request's diff.
  - Backs each finding with the test's execution history, stored in your own repository.
  - Reads results from TRX, JUnit and SDK session files.
  - Deterministic: the same input gives the same result.
- SDK: plug-and-play for .NET (NUnit, xUnit v2 and v3, MSTest 4).
  - Records each test's identity, outcome, duration, retries and failure.
  - Writes a session file locally (`.xping/` at the repository root) for the CLI to read. It makes no network calls.

## Differentiator

- Weakened-test detection, not just pass/fail or flakiness.
- Runs entirely in the customer's CI: no hosted service, no account, no data leaving the environment.
- Evidence from real execution history, kept next to the code.

## Target Users

- Teams that review pull requests and want to trust a green build.
- .NET teams using NUnit, xUnit or MSTest.
- DevOps and platform engineers who can't send test data to a third party.
