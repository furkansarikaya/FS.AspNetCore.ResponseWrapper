# FS.AspNetCore.ResponseWrapper

NuGet library family that wraps ASP.NET Core responses (MVC + Minimal APIs) in one envelope: `ApiResponse<T> { success, data, message, statusCode, errors, metadata }`. Core package is `src/FS.AspNetCore.ResponseWrapper`; every other `src/*` project is an optional add-on package built on its extensibility points.

## Layout

- `src/` — shipped packages. Packaging metadata is centralized in `src/Directory.Build.props`; a csproj only carries `Description`, `PackageTags` and references.
- `tests/` — one test project per package (`<Package>.Tests`) plus `FS.AspNetCore.ResponseWrapper.IntegrationTests` for end-to-end behaviour through `TestServer`.
- `benchmarks/` — BenchmarkDotNet; run in Release only.
- `samples/` — runnable example app; keep it compiling against the current API.
- Package versions: only in `Directory.Packages.props` (Central Package Management). Never put `Version=` on a `PackageReference`.

## Envelope design (the core contract)

- `data` is the user's object serialized as-is by the host's `JsonOptions`. The wrapper never rebuilds, strips or re-shapes user objects (no `ExpandoObject`, no name-based property removal). This rule exists because name-based stripping silently deleted user fields in 10.x.
- Envelope fields come from these sources, highest precedence first: `Result<T>.With*()` → `IResponseContext` (scoped, per request) → `IHasStatusCode` / `IHasMessage` / `IHasMetadata` on the **root** object (copied, not removed) → options defaults.
- Pagination is detected only on the root object: `IPagedResult<T>`, a registered `MapPagination` mapping, or the strict duck-typed shape (Items + the six paging properties and nothing else).
- Errors: one exception→status registry shared by the exception handler and `Result<T>` failures. Built-in exceptions are registrations in that table, not `catch` blocks.

## Rules

- Hot path (filters, exception handler, composer): per-type work is cached in a `ConcurrentDictionary<Type, …>` plan; per-request reflection is a bug.
- Logging uses `[LoggerMessage]` source-generated methods.
- Time comes from `TimeProvider`; inject it, keep `DateTime.Now/UtcNow` out of library code.
- Add-on packages depend on abstractions only. The application chooses exporters, cache providers and UI packages.
- Response metadata is PII-free by default; client IP, user agent, user name and echoed headers are opt-in.
- Secrets stay out of the repo (`publish-nuget.*` and `.env*` are gitignored); publishing goes through CI.
- Public API changes go to `CHANGELOG.md`; breaking ones also get a line in the migration guide.

## Commands

SDK is pinned by `global.json`, which also opts `dotnet test` into Microsoft.Testing.Platform (required by xUnit v3). `Directory.Build.props` sets `ArtifactsPath`, so output lands in `artifacts/`.

```bash
dotnet build -c Release
dotnet test -c Release
dotnet test --project tests/FS.AspNetCore.ResponseWrapper.Tests -- --filter-method "*Some_scenario*"   # also --filter-class

# coverage + gates locally (one cobertura file per test project)
dotnet test -c Release -- --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml \
  --coverage-settings $PWD/tests/coverage.runsettings
python3 tests/coverage_report.py artifacts/test/*/release/coverage.cobertura.xml --files          # per file, worst first
python3 tests/coverage_report.py artifacts/test/*/release/coverage.cobertura.xml --min-line 79 --min-branch 69 \
  --diff-base main --min-diff-line 90

for p in src/*/*.csproj; do dotnet pack "$p" -c Release -o nupkgs; done                              # pack every package
```

CI (`.github/workflows/build.yml`) runs restore → build → test with coverage → coverage gates → vulnerable-package check → pack; `release.yml` publishes via NuGet Trusted Publishing when the release tag equals the package version. Gates: line ≥ 79%, branch ≥ 69% (measured floor, to be raised toward 90/85), and on PRs ≥ 90% of changed coverable lines. Only packages with a test project are measured; each add-on joins `tests/coverage.runsettings` and `SOURCE_ROOTS` in `tests/coverage_report.py` when its tests land.

## Tests

- Framework: xUnit v3 + Shouldly + NSubstitute; integration tests use `Microsoft.AspNetCore.TestHost`.
- Every behaviour change starts with a failing test (red → green → refactor). Every bug fix ships with a regression test named after the bug.
- Test names: `Method_Scenario_ExpectedResult`. One behaviour per test; Arrange/Act/Assert separated by blank lines.
- Assert on the serialized JSON for anything a client sees (casing, omitted nulls, field presence) — object-level assertions miss serializer behaviour.
- Tests finish as fast as possible and no test's duration varies between runs.
- A flaky test stops the process: never re-run a workflow hoping it passes; analyse and fix the root cause.
- Anything that would wait (delays, timeouts, schedules) uses a fake `TimeProvider` (`FakeTimeProvider`), so the run never waits in real time. No `Task.Delay`, `Thread.Sleep` or `CancelAfter` in tests.
- Deterministic otherwise too: no network, no shared static state between tests.
- OpenAPI output is covered by snapshot tests (Verify); review `.received.` diffs before accepting.
- `dotnet test` must pass with zero failing and zero skipped tests before a commit.

## Commits

- One commit per plan phase on `release/11.0`; every commit builds and passes tests on its own.
- Conventional commit prefix (`feat:`, `fix:`, `chore:`, `test:`, `docs:`, `perf:`, `refactor:`) plus decision trailers (`Constraint:`, `Rejected:`, `Confidence:`, `Scope-risk:`, `Not-tested:`) when they add information.
