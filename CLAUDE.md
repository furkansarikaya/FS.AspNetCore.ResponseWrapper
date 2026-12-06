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

## Tests

- Framework: xUnit v3 + Shouldly + NSubstitute; integration tests use `Microsoft.AspNetCore.TestHost`.
- Every behaviour change starts with a failing test (red → green → refactor). Every bug fix ships with a regression test named after the bug.
- Test names: `Method_Scenario_ExpectedResult`. One behaviour per test; Arrange/Act/Assert separated by blank lines.
- Assert on the serialized JSON for anything a client sees (casing, omitted nulls, field presence) — object-level assertions miss serializer behaviour.
- Tests are deterministic: `FakeTimeProvider` for time, no `Thread.Sleep`, no network, no shared static state between tests.
- OpenAPI output is covered by snapshot tests (Verify); review `.received.` diffs before accepting.
- `dotnet test` must pass with zero failing and zero skipped tests before a commit.

## Commits

- One commit per plan phase on `release/11.0`; every commit builds and passes tests on its own.
- Conventional commit prefix (`feat:`, `fix:`, `chore:`, `test:`, `docs:`, `perf:`, `refactor:`) plus decision trailers (`Constraint:`, `Rejected:`, `Confidence:`, `Scope-risk:`, `Not-tested:`) when they add information.
