# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

FS.AspNetCore.ResponseWrapper is a NuGet library family that wraps ASP.NET Core responses (MVC + Minimal APIs) in one
envelope: `ApiResponse<T> { success, data, message, statusCode, errors, validationErrors, metadata }`. The core package
is `src/FS.AspNetCore.ResponseWrapper`; every other `src/*` project is an optional add-on package built on the core's
public extension points.

The package major version tracks the target framework: 11.x targets `net11.0` only. Do not add other target
frameworks or `#if NET…` branches. ASP.NET Core comes from `<FrameworkReference Include="Microsoft.AspNetCore.App" />`;
do not add shared-framework assemblies back as `PackageReference`.

Layout: `src/` shipped packages (packaging metadata lives in `src/Directory.Build.props`; a csproj only carries
`Description`, `PackageTags` and references) · `tests/` one `<Package>.Tests` project per package plus
`FS.AspNetCore.ResponseWrapper.IntegrationTests` · `benchmarks/` (Release only) · `samples/` (must keep compiling).
Package versions live only in `Directory.Packages.props` (Central Package Management); never put `Version=` on a
`PackageReference`.

## Commands

SDK is pinned by `global.json`, which also opts `dotnet test` into Microsoft.Testing.Platform (required by xUnit v3).
`Directory.Build.props` sets `ArtifactsPath`, so output lands in `artifacts/`.

```bash
dotnet build -c Release
dotnet test -c Release
dotnet test --project tests/FS.AspNetCore.ResponseWrapper.IntegrationTests -- --filter-class "*ErrorPathTests"
dotnet test --project tests/FS.AspNetCore.ResponseWrapper.Tests -- --filter-method "*Some_scenario*"

# coverage + gates locally (one cobertura file per test project)
dotnet test -c Release -- --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml \
  --coverage-settings $PWD/tests/coverage.runsettings
python3 tests/coverage_report.py artifacts/test/*/release/coverage.cobertura.xml --files          # per file, worst first
python3 tests/coverage_report.py artifacts/test/*/release/coverage.cobertura.xml --min-line 90 --min-branch 85 \
  --diff-base main --min-diff-line 90                                                                # CI gates

dotnet run -c Release --project benchmarks/FS.AspNetCore.ResponseWrapper.Benchmarks -- --filter '*' --job short
for p in src/*/*.csproj; do dotnet pack "$p" -c Release -o nupkgs; done                              # pack every package
```

CI (`.github/workflows/build.yml`) runs restore → build → test with coverage → coverage gates → vulnerable-package
check → pack. `release.yml` publishes through NuGet Trusted Publishing when the release tag equals the package
version. Gates: line ≥ 90%, branch ≥ 85% (async state machines add unreachable compiler branches) and, on PRs, ≥ 90%
of changed coverable lines. Every shipped package is measured; a new package adds itself to `tests/coverage.runsettings`
and `SOURCE_ROOTS` in `tests/coverage_report.py`.

## Architecture

**The envelope contract.** `data` is the user's object serialized as-is by the host's `JsonOptions`. The wrapper never
rebuilds, strips or re-shapes user objects (no `ExpandoObject`, no name-based property removal): name-based stripping
silently deleted user fields in 10.x. Message, status code and metadata come from these sources, highest precedence
first: `Result<T>.With*()` → `IResponseContext` (scoped, success responses only) → `IHasMessage` / `IHasStatusCode` /
`IHasMetadata` on the **root** object (copied, not removed) → options defaults.

**Success path.** `ApiResponseWrapperFilter` (`Filters/`) is a global MVC resource + always-run result filter
(order `-3000`, before `[ApiController]`'s client-error filter). It mutates the `ObjectResult` in place (`Value`,
`DeclaredType`), so status, headers (`Location`) and content negotiation survive. `Internal/EnvelopeComposer` builds
every envelope: transformers → pagination (`PaginationResolver`) → metadata (`ResponseMetadataBuilder`) → typed
`ApiResponse<T>` → enrichers (ordered; `IsCritical` enrichers fail the request) → `ResponseContext.Complete()`.
`RequestTracking` (an `HttpContext` feature) fixes request id, timestamp, start time and correlation id once per request
so success and error envelopes agree. `RequestFilter.IsExcluded` (segment-wise `ExcludedPaths` through the public
`ResponseWrapperEndpoints.IsExcludedPath`, `[SkipApiResponseWrapper]`) is shared by both paths. Data keeps its runtime
type unless the declared type has a polymorphic JSON contract (`Internal/DeclaredTypeRule`), so `$type` survives.
An action returning an `IResult` (`TypedResults`, `Results<…>`) reaches the filter as `Internal/HttpResultActionResult`:
`Internal/HttpResultTypeMapper` decorates MVC's public `IActionResultTypeMapper`, and the filter applies the Minimal API
rules below to it (`Internal/HttpResultReader` reads status, value, declared type and `Location`).
Every composed envelope (and an `ApiResponse<T>` a wrapped endpoint returns) is reported through the public
`Context/IResponseEnvelopeFeature` before the body is written, so add-ons can tell an envelope from a look-alike body;
exception-handler envelopes only set a feature that is already installed.

**Minimal APIs.** `.WithResponseWrapper()` / `.SkipResponseWrapper()` (`ResponseWrapperEndpointConventionBuilderExtensions`)
add `Internal/ResponseWrapperEndpointFilter`, which reuses the composer, registry and writer: typed results keep status
and `Location`, `Results<…>` unions are unwrapped, error results become error envelopes, files/streams/redirects pass
through. `Result`/`Result<T>` implement `IResult` (minimal endpoints without the filter), `IConvertToActionResult` (MVC
still sees an `ObjectResult`) and `IEndpointMetadataProvider` (marker + `200 → T`).
`Endpoints/ResponseWrapperEndpoints` is the public rule other packages must use instead of re-implementing it:
`IsWrapped(metadata, options)` (is this endpoint wrapped?), `IsExcludedPath(path, options)` and
`GetPageItemType(type, options)` (is this type reshaped into `data.items`?).

**Pagination** is detected only on the root object, in this order: a `MapPagination<TSource,TItem>` mapping,
`IPagedResult<T>`, `IPagedResult` (metadata only), then the strict duck-typed shape (exactly `Items` + the six paging
properties). Data becomes `{ items }`, paging goes to `metadata.pagination`.

**Error path.** `Internal/ErrorRegistry` is the single exception→status table (`options.MapException<T>`,
`MapErrorType`); built-in exceptions are registrations, not `catch` blocks, and the most-derived registered type wins.
`Result<T>` failures, `IExceptionHandler` (`ResponseWrapperExceptionHandler`, via `app.UseExceptionHandler()`), the
`[Obsolete]` `GlobalExceptionHandlingMiddleware` and ≥ 400 results (MVC and minimal) are described by the registry and
written as an envelope (`EnvelopeComposer.ComposeErrorAsync`; MVC results stay `ObjectResult`s) or as RFC 9457
ProblemDetails (`ErrorResponseWriter`, through `IProblemDetailsService`), per `options.ErrorFormat`. Exceptions from endpoints that are not wrapped
(minimal endpoints without the filter, non-API controllers, Razor pages) always get ProblemDetails, still with the
registry's status and code. 500s never echo exception text unless the exception opts in (`Data["ExposeMessage"]`).
Nothing is written once the response has started.

**Telemetry** (`Internal/ResponseTelemetry`, no package dependency): span tags `responsewrapper.success`, `error.type`,
`responsewrapper.error.code`; only a bounded `error.type` goes on the `http.server.request.duration` metric through
`IHttpMetricsTagsFeature`. `EnableTelemetryTags` turns it off.

**Registration (`DependencyInjection.cs`).** `AddResponseWrapper` is idempotent (marker service): repeated calls only
add configuration. Options use `IOptions<ResponseWrapperOptions>` with `ValidateOnStart`, so add-ons configure through
`services.Configure<ResponseWrapperOptions>` or an options extension (`options.MapFluentValidation()`), never
`BuildServiceProvider()`. It also registers `AddProblemDetails()` (`UseExceptionHandler()` needs it on .NET 11) and
`TryAddSingleton(TimeProvider.System)`.

**Hot path rules.** Per-type work (generic envelope construction, enricher dispatch, pagination plans, exception
mapping) is built once and cached in a `ConcurrentDictionary<Type, …>`; per-request reflection is a bug. Logging uses
`[LoggerMessage]` in `Internal/Log.cs` (event ids: 1xxx success, 2xxx error, 3xxx extensibility). Time comes from the
injected `TimeProvider` (`GetUtcNow`, `GetTimestamp`/`GetElapsedTime`); `DateTime.Now/UtcNow` and `Stopwatch` stay
out of library code.

**Privacy.** Response metadata is PII-free by default; client IP, user agent, user name, request size and echoed headers
are opt-in (`Include*`, `EchoedRequestHeaders`). Incoming correlation ids are validated (length, charset) before echo.

**Add-on packages** depend on core public API only (never `InternalsVisibleTo` or reflection on core internals); the
application chooses exporters, cache stores and UI packages. Registration is an idempotent `AddResponseWrapper…()` or an
options extension; none calls `BuildServiceProvider()`.
- Transformation: `[Mask]` is a System.Text.Json contract modifier on the host's MVC and Minimal API `JsonOptions`;
  MVC output formatters that do not write with those options (XML, Newtonsoft, a JSON formatter with its own options)
  are wrapped in `MaskingOutputFormatter`, which declines any type with a `[Mask]` member in its graph.
  `?fields=` prunes the serialized data in an `AfterPagination` transformer (`IResponseTransformer.Stage`).
- Caching: on ASP.NET Core Output Caching; `UseResponseWrapperCaching()` replaces `UseOutputCache()` and rewrites only
  `metadata` fields on hits, and only of entries the core reported as envelopes (`IResponseEnvelopeFeature`, recorded
  with the stored headers); everything else is replayed as stored. Never caches errors or authenticated responses (unless `VaryByUser`).
- Extensions: presets (`Minimal`, `Standard`, `Full`) over core + Transformation + Caching only.
- OpenApi (Microsoft.AspNetCore.OpenApi), Swashbuckle, NSwag: one shared document shape (`ApiResponseOf{T}`,
  `ApiResponseOfPageOf{Item}`, `ApiErrorResponse`, ProblemDetails mode) decided by `IsWrapped`/`GetPageItemType`; a change
  to the shape is made in all three. Scalar sits on the OpenApi package.

## Tests

Rules from the maintainer:
- Tests finish as fast as possible and no test's duration varies between runs.
- A flaky test stops the process: never re-run a workflow hoping it passes; analyse and fix the root cause.
- Anything that would wait (delays, timeouts, expiry, schedules) uses a fake `TimeProvider` (`FakeTimeProvider`), so the
  run never waits in real time. No `Task.Delay`, `Thread.Sleep` or `CancelAfter` in tests.
- Every behaviour change starts with a failing test (red → green → refactor); every bug fix ships with a regression test
  named after the bug.

Style: xUnit v3 + Shouldly + NSubstitute. Names `Method_Scenario_ExpectedResult`; one behaviour per test;
Arrange/Act/Assert separated by blank lines. Assert on the serialized JSON for anything a client sees (casing, omitted
nulls, field presence); object-level assertions miss serializer behaviour. No network, no shared static state between
tests. `dotnet test` must pass with zero failing and zero skipped tests before a commit.

OpenAPI output is covered by Verify snapshot tests (`*.verified.json` committed next to the tests) plus a
runtime-agreement test per package that compares the document with real responses. Review every `.received.` diff
before accepting it. Verify's sponsorship/license check is ignored by maintainer decision
(`Verify_SponsorshipLicenseIgnored` in `tests/Directory.Build.props`), which is why builds show warning SC023.

Infrastructure (`tests/FS.AspNetCore.ResponseWrapper.IntegrationTests/Infrastructure/`):
- `TestApp.StartAsync(configureOptions, configureErrors, configureServices, errorPipeline, configurePipeline, endpoints)`
  starts a `TestServer` app with this assembly's controllers and `AddResponseWrapper`; `errorPipeline` picks
  `UseExceptionHandler()`, the obsolete middleware or none. `configurePipeline` runs before the exception handler,
  `endpoints` after it. Minimal API tests map only the endpoints they use: building minimal endpoints dominates host
  start-up time. `GetAsync`/`PostAsync` return a `TestResponse` (`StatusCode`, `Body`, `Headers`, `Json`, `Has()`).
- Controllers by concern: `TestControllers` (characterization of the original behaviour), `EnvelopeControllers`
  (success envelope, `IResponseContext`, pagination, skip), `ErrorPathControllers` (exceptions, ≥ 400 results,
  `Result<T>`). Add endpoints to the matching file.
- `TestExtensions` holds test enrichers, metadata providers and transformers. Register a `FakeTimeProvider` through
  `configureServices` when a test asserts on time.

## Conventions

- Branch `release/11.0`: one commit per plan phase; every commit builds and passes tests on its own.
- Commit messages: conventional prefix (`feat:`, `fix:`, `chore:`, `test:`, `docs:`, `perf:`, `refactor:`, `ci:`,
  `build:`) plus decision trailers (`Constraint:`, `Rejected:`, `Confidence:`, `Scope-risk:`, `Not-tested:`) when they
  add information. Stage files by explicit path.
- Public API members need XML docs (`GenerateDocumentationFile` is on).
- Public API changes go to `CHANGELOG.md` and `docs/`; breaking ones also get a line in the migration guide.
- Secrets stay out of the repo (`publish-nuget.*`, `.env*`, `*.snk` are gitignored); publishing goes through CI.
