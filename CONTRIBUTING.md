# Contributing to FS.AspNetCore.ResponseWrapper

Thanks for helping! Bug reports, documentation fixes and pull requests are all welcome.

## Before you start

- **Bugs:** open an issue with the bug report template; a minimal reproduction makes a fix much faster.
- **Features:** open an issue first so we can agree on the design before you write code. Optional features belong in an
  add-on package built on the core extensibility points, not in the core package.
- **Security problems:** do not open an issue; follow [SECURITY.md](SECURITY.md).

## Development setup

You need the .NET 11 SDK (the exact version is pinned in [`global.json`](global.json)) and, for the coverage report,
Python 3.

```bash
git clone https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper.git
cd FS.AspNetCore.ResponseWrapper
dotnet build -c Release
dotnet test -c Release
```

Layout: `src/` holds the packages (the core `FS.AspNetCore.ResponseWrapper` plus add-ons), `tests/` one test project per
package plus end-to-end `IntegrationTests`, `benchmarks/` BenchmarkDotNet (Release only) and `samples/` a runnable app.
Package versions live only in `Directory.Packages.props`.

Useful commands:

```bash
# one test class / test method (xunit v3 on Microsoft.Testing.Platform)
dotnet test --project tests/FS.AspNetCore.ResponseWrapper.Tests -- --filter-class "FS.AspNetCore.ResponseWrapper.Tests.SomeTests"
dotnet test --project tests/FS.AspNetCore.ResponseWrapper.Tests -- --filter-method "*Some_scenario*"

# coverage with the same gates as CI (one report per test project under artifacts/test/)
dotnet test -c Release -- --coverage --coverage-output-format cobertura \
  --coverage-output coverage.cobertura.xml --coverage-settings $PWD/tests/coverage.runsettings
python3 tests/coverage_report.py artifacts/test/*/release/coverage.cobertura.xml --files \
  --min-line 90 --min-branch 85 --diff-base main --min-diff-line 90

# packages
for p in src/*/*.csproj; do dotnet pack "$p" -c Release -o nupkgs; done
```

## Branches and versions

- All packages share one version, set in `src/Directory.Build.props`. Release tags are `vX.Y.Z` and must match it.
- The package's major version follows the .NET version it targets. Please do not add other target frameworks.

Create your branch from the current development branch and open the pull request against it.

## Code guidelines

- **No per-request reflection on the hot path** (filters, exception handler, composer). Per-type work is cached in a
  plan keyed by `Type`.
- **`data` is the user's object, serialized as-is.** The wrapper never rebuilds, strips or re-shapes it.
- **Time is injected.** In library code never call `DateTime.Now/UtcNow`; take a `TimeProvider`.
- **Logging uses `[LoggerMessage]`** source-generated methods.
- **Add-on packages depend on abstractions only.** The application chooses exporters, cache providers and UI packages.
- **Response metadata is PII-free by default;** client IP, user agent, user name and echoed headers are opt-in.
- **Public API needs XML documentation** (the build generates the documentation file).

## Tests

Every behaviour change starts with a failing test, and every bug fix ships with a regression test named after the bug.

The suite has to stay fast and stable, so the rules are strict:

- **No real waiting.** No `Task.Delay`, `Thread.Sleep`, `CancelAfter` or real-time timers. Anything that would wait
  (delays, timeouts, schedules) uses a fake `TimeProvider` (`FakeTimeProvider`) that the test advances.
- **Prefer signals over polling.** Complete a `TaskCompletionSource` from the code under test instead of polling.
- **A test's duration must not vary between runs,** and tests should finish as fast as possible.
- **A flaky test is a bug.** Find the root cause; do not re-run CI hoping it passes.
- Names are `Method_Scenario_ExpectedResult`, one behaviour per test, Arrange/Act/Assert separated by blank lines.
- Assert on the serialized JSON for anything a client sees (casing, omitted nulls, field presence).
- No network and no shared static state between tests.
- OpenAPI output is covered by snapshot tests (Verify); review `.received.` diffs before accepting.
- `dotnet test` must pass with zero failing and zero skipped tests.

CI fails a pull request when line or branch coverage drops below the gates in `.github/workflows/build.yml`, or when
less than 90% of the changed lines are covered. Every shipped package is measured; a new package adds itself to
`tests/coverage.runsettings` and to `SOURCE_ROOTS` in `tests/coverage_report.py`.

## Commits and pull requests

- Commit messages use a conventional prefix: `feat:`, `fix:`, `chore:`, `test:`, `docs:`, `perf:`, `refactor:`, `ci:`, `build:`.
  Explain the *why* in the body.
- Add decision trailers when they carry information a future maintainer needs: `Constraint:`, `Rejected:`,
  `Confidence:`, `Scope-risk:`, `Not-tested:`.
- Every commit builds and passes tests on its own.
- Public API changes go in [CHANGELOG.md](CHANGELOG.md); breaking ones also get a line in the migration guide. Update
  `docs/` and the README when behavior changes.
- Keep pull requests focused: one change per pull request is easier to review.

By contributing you agree that your contributions are licensed under the [MIT License](LICENSE).
