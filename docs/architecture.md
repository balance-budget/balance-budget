# Architecture

Balance Budget is a three-layer onion ASP.NET Core 11 application (Web → Services → Data) with a React + Vite single-page app shipped inside the same publish output. This document describes the skeleton that domain code plugs into.

## Solution

The solution file is `Balance.slnx` (the modern XML solution format — not `.sln`).

```
Balance.slnx
├── /solution/          Build & repo-level files (.editorconfig, props, README, …)
├── /src/
│   ├── Balance.Configuration
│   ├── Balance.Data
│   ├── Balance.Data.PostgreSql
│   ├── Balance.Data.Sqlite
│   ├── Balance.Services
│   ├── Balance.Integration
│   ├── Balance.Integration.Ing
│   ├── Balance.Integration.Rabobank
│   ├── Balance.Integration.Stater
│   ├── Balance.Web
│   └── Balance.Web.Client
└── /tests/
    └── Balance.Tests
```

## Project graph

```mermaid
graph TD
    Web["Balance.Web<br/>(Microsoft.NET.Sdk.Web, exe)"]
    Client["Balance.Web.Client<br/>(npm workspace, Vite)"]
    Sqlite[Balance.Data.Sqlite]
    Postgres[Balance.Data.PostgreSql]
    Services[Balance.Services]
    Data[Balance.Data]
    Configuration[Balance.Configuration]
    Integration[Balance.Integration]
    IntegrationIng[Balance.Integration.Ing]
    IntegrationRabobank[Balance.Integration.Rabobank]
    IntegrationStater[Balance.Integration.Stater]

    Web -->|serves Vite build output from wwwroot| Client
    Web --> Sqlite
    Web --> Services
    Web --> Postgres
    Web --> IntegrationIng
    Web --> IntegrationRabobank
    Web --> IntegrationStater

    Sqlite --> Data
    Services --> Data
    Postgres --> Data
    IntegrationIng --> Integration
    IntegrationRabobank --> Integration
    IntegrationStater --> Integration
    Integration --> Services

    Data --> Configuration
```

Notes:
- `Balance.Data` does **not** reference the provider-specific projects. It targets EF Core's relational abstractions and lets the host process load the right migrations assembly at runtime.
- `Balance.Web` references both provider-specific projects directly so their migration assemblies are loaded.
- `Balance.Integration` is the shared toolkit for the bank projects: PDF line reconstruction (`Pdf/`) and the statement guards, value conversions and `MetadataBuilder` every extractor uses (`Importing/`). It references `Balance.Services`.
- `Balance.Integration.Ing`, `Balance.Integration.Rabobank`, and `Balance.Integration.Stater` reference `Balance.Integration` and, through it, `Balance.Services` (their extractors implement the Services-owned `IBankTransactionExtractor` contract) and are therefore composed *beside* Services at the host, not nested under it — see [Startup composition](#startup-composition) and [ADR-0018](adr/0018-integration-layer-composed-at-host.md). `Balance.Integration.Stater` reads the construction-deposit (bouwdepot) statement produced by the Stater servicing platform (ADR-0037).
- `Balance.Web.Client` is a plain npm workspace package — not a .NET project. `npm run build` (Vite) outputs straight into `src/Balance.Web/wwwroot/` (gitignored), where the standard static-web-assets discovery pipeline picks it up at publish and packs it into the ASP.NET publish output (ADR-0023). `dotnet build` never invokes npm.
- `Balance.Tests` references `Balance.Web` and `Balance.Services` (transitively pulling in the rest). Every project except the two migrations assemblies and `Balance.Configuration` exposes internals via `InternalsVisibleTo("Balance.Tests")`.

## Layers

### Balance.Configuration

- `IOptionsSection` — a static-abstract contract requiring `static string Section`. All options classes implement it so the binding helper can locate their config section by type.
- `Options/DatabaseOptions` — `Provider` (`Sqlite` | `Postgres`) and `ConnectionString`.
- `Helpers/RuntimeEnvironment` — `IsContainer` (the `DOTNET_RUNNING_IN_CONTAINER` env var) and `IsDesignTime` (the build-time OpenAPI generator is running the app).
- `Helpers/ConfigurationExtensions` — `GetSection<T>()` typed lookup for options needed at composition time.
- `ServiceCollectionExtensions.AddBalanceConfiguration` registers all known options sections via `AddSettings<T>` (currently `DatabaseOptions` and `AuthOptions`). Options only needed at composition time (`JobsOptions`, `ReverseProxyOptions`) are read eagerly with `GetSection<T>()` in the relevant DI extension instead of bound through `AddSettings<T>`.

### Balance.Data

- `BalanceDbContext` — implements `IDataProtectionKeyContext` so ASP.NET Data Protection keys persist to the same database. Exposes `Provider` so consumers can branch on dialect when necessary. Enables `EnableDetailedErrors` / `EnableSensitiveDataLogging` in development only. Registers the typed-ID and UTC `DateTime` converters once in `ConfigureConventions`, and stamps `CreatedAt` / `UpdatedAt` on save (`Touch` marks a parent whose children changed).
- `Entities/BaseEntity` / `BaseEntity<TId>` — the timestamps, plus an `Id` of a strongly-typed ID struct (`where TId : struct`; see [ADR-0004](adr/0004-typed-ids-over-uuidv7.md)). All domain entities should derive from `BaseEntity<TId>`.
- `Configurations/` — one `IEntityTypeConfiguration<T>` per entity, picked up by `ApplyConfigurationsFromAssembly`.
- `Helpers/DbContextOptionsBuilderExtensions.UseProvider` — the provider switch: `UseSqlite(...)` or `UseNpgsql(...)`, wiring the appropriate migrations assembly.
- `Helpers/DbExceptionExtensions` — recognizes unique and foreign-key violations from either provider.
- `Helpers/DbFunction.CaseInsensitiveLike` + `LikePattern` — provider-neutral case-insensitive search (`lower(x) LIKE lower(p) ESCAPE '\'`) with user input matched literally.
- `Helpers/DbPathHelper` — picks the SQLite file path (`/data/balance.db` in containers, `%LOCALAPPDATA%/balance-budget/balance.db` otherwise) and proactively probes for write access.
- `Helpers/UtcDateTimeConverter` — ensures `DateTime` columns round-trip with `Kind = Utc`.
- `Helpers/HostExtensions.MigrateDatabaseAsync` — applies pending migrations at host startup and logs through the source-generated logger.
- `Helpers/DatabaseFacadeExtensions` — `VacuumAsync()` and `AnalyzeAsync()` raw-SQL helpers.
- `Logging/LoggerExtensions` — partial class for source-generated `[LoggerMessage]` methods.
- `ServiceCollectionExtensions.AddBalanceData` registers `BalanceDbContext` (and its factory) plus ASP.NET Data Protection persisted to the same context with application name `"Balance"`.

### Balance.Data.Sqlite / Balance.Data.PostgreSql

Empty class libraries that exist solely to host provider-specific EF Core migrations. They reference `Balance.Data` plus the relevant EF Core provider package. The runtime selects the matching assembly via `MigrationsAssembly("Balance.Data.Sqlite" | "Balance.Data.PostgreSql")`.

### Balance.Services

- One folder per feature (`Accounts/`, `BankTransactions/`, `Loans/`, `Users/`, `ApiTokens/`, …) implementing the `I*Service` contracts in `Contracts/`. Services return `Result<T>` with a `ServiceError` (a C# 15 `closed` hierarchy) for expected failures.
- `Jobs/JobsServiceCollectionExtensions.AddBalanceJobs` — registers Quartz with `SchedulerName = "Balance Scheduler"` and the hosted service that waits for application startup and job completion on shutdown.
- `Jobs/ServiceCollectionQuartzConfiguratorExtensions.ScheduleJobAt<TJob>` — schedules a job with a cron expression, immediate start, and `DisallowConcurrentExecution`.
- `Logging/LoggerExtensions` — partial class for source-generated `[LoggerMessage]` methods.
- `ServiceCollectionExtensions.AddBalanceServices` composes `Configuration` + `Data` + `Jobs` and registers the services. Jobs are registered unless the app runs at design time; tests replace Quartz with inline work in their factory.

### Balance.Integration.Ing

Bank-specific statement importers for ING. References `Balance.Services` and implements the Services-owned `IBankTransactionExtractor` contract; the import flow (`BankTransactionImportService`) consumes the registered extractors and dispatches by `ImporterKey` / `SupportedType`.

- `Importers/` — `IBankTransactionExtractor` implementations (current account, savings account, credit card). Each row maps to an immutable `BankTransaction` (ADR-0009), signing amounts at the parse boundary (ADR-0002). Row hashes come from `RowHasher` in `Balance.Services`.
- `Parsers/` — CsvHelper- and PDF-backed statement parsers and the ING note parser; `Models/` — `internal` row models and value types; `Helpers/` — anchors and patterns.
- `ServiceCollectionExtensions.AddBalanceIntegrationIng` — the layer's single `public` DI entry point; everything else is `internal`. Composed at the host *beside* `Balance.Services` (not nested under it) because nesting would invert the Services → Integration dependency into a cycle — see [ADR-0018](adr/0018-integration-layer-composed-at-host.md).

### Balance.Integration.Rabobank

Statement importers for Rabobank CSV exports. Same shape as `Balance.Integration.Ing`: references `Balance.Services`, implements `IBankTransactionExtractor`, composed beside Services at the host.

- `Importers/` — `Rabobank.CurrentAccount` and `Rabobank.SavingsAccount` share one abstract extractor because both account types export the same CSV layout; `Rabobank.CreditCard` reads the card export, which names the card's Funding account on every row (ADR-0038).
- `Parsers/` — CsvHelper-backed parsers for the two layouts (Latin-1, comma-separated); `Models/` — `internal` CSV row models; `Helpers/` — anchors, patterns, amount parsing, and metadata building.
- `ServiceCollectionExtensions.AddBalanceIntegrationRabobank` — the layer's single `public` DI entry point.

### Balance.Integration.Stater

Importer for the construction-deposit (bouwdepot) statement produced by the Stater mortgage-servicing platform, which many Dutch lenders run on (ADR-0037). Same shape as `Balance.Integration.Ing`: references `Balance.Services`, implements `IBankTransactionExtractor`, composed beside Services at the host.

- `Importers/StaterConstructionDepositTransactionExtractor` — `Key = "Stater.ConstructionDeposit"`, `SupportedType = Savings` (the only type whose CHECK permits a bare `AccountNumber`), anchored on the header account number (= the loan number, not an IBAN). Rows map money-in-positive so the settlement row's amount equals the loan payment's deposit settlement leg.
- `Parsers/StaterStatementParser` — parses the reconstructed PDF text lines into rows; split out so the (provisional) layout grammar is unit-tested over canned lines. `Balance.Integration`'s `PdfTextReader` reconstructs the text lines from the PDF.
- `ServiceCollectionExtensions.AddBalanceIntegrationStater` — the layer's single `public` DI entry point.

### Balance.Web

Built with `WebApplication.CreateSlimBuilder` for fast startup and minimal default services. Uses workstation GC (`<ServerGarbageCollection>false</ServerGarbageCollection>`) because the app is expected to run in resource-constrained containers. Hosts both the JSON API and the React SPA shell.

- `Program.cs` — startup order: configure logging → compose services → build → migrate the database → middleware → map the SPA (`MapStaticAssets()` + `MapFallbackToFile("index.html")`) → map all backend routes under `var api = app.MapGroup("/api")` (`/api/healthz/{live,ready}`, `/api/openapi/{document}.json`, `/api/docs/` for Scalar, and the feature endpoint groups) → middleware pipeline.
- `Logging/LoggingBuilderExtensions.AddBalanceConsole` — single-line console logger with timestamps in containers, default console logger otherwise.
- `ServiceCollectionExtensions.AddBalanceWeb` — OpenAPI, ProblemDetails, lowercase route options, forwarded headers (trusting only the networks in `ReverseProxy:KnownNetworks`), cookie and personal-access-token authentication, authorization, antiforgery, health checks, and the FluentValidation validators.
- `Endpoints/` — one `Map<Feature>()` group per feature, each handler calling an `I*Service` and mapping its `Result<T>` through `Mappers/ResultExtensions`. `Validation/` holds the validation endpoint filter, shared rule extensions and the paging rules every list request includes.
- The SPA shell is served at `/` and any non-`/api` URL via `MapFallbackToFile("index.html")`; the SPA's built assets live in `wwwroot/` (Vite `outDir`) and are picked up by `MapStaticAssets()` (ASP.NET Core 9+ static-web-assets pipeline). Unmatched `/api/*` URLs hit a fallback on the API group that returns a Problem Details 404, so they never fall through to the SPA shell.

### Balance.Web.Client

React 19 + TypeScript + Vite 8 SPA, organized as a plain npm workspace package (the former `.esproj` was removed — ADR-0023). `npm run build` emits to `src/Balance.Web/wwwroot/`; the SPA builds on publish only, never as part of `dotnet build`. Generated TypeScript (`src/lib/api-types.gen.ts` from the build-emitted OpenAPI document, `src/routeTree.gen.ts` from TanStack Router) is committed, with a CI drift gate proving freshness. During development, `npm run dev` runs the Vite dev server (default `http://localhost:5173`) with HMR; `vite.config.ts` proxies `/api` to the .NET host at `http://localhost:5248`, so the browser only ever talks to one origin and CORS stays out of the picture.

Routes sit under two pathless layouts. `_app` holds every signed-in page: its `beforeLoad` reads the current user through the shared `currentUserQuery` (the router context carries the `QueryClient`) and redirects to `/login` when there is none. `_auth` holds the login and first-run setup pages. A 401 from any request marks the user as signed out and invalidates the router, so the same guard sends them to the login page.

### Balance.Tests

TUnit-based test suite. `Microsoft.Testing.Platform` is the configured test runner (`global.json` → `"test": { "runner": "Microsoft.Testing.Platform" }`). CI emits cobertura coverage and a GitHub-flavoured Markdown summary that is posted back to the PR.

- Host-backed tests derive from `HostedTestsBase` (or `RealAuthEndpointsTestsBase` for the real cookie and token flows). Each test gets an in-memory SQLite copy of a template database that the real migrations build once per run, and the host swaps Quartz for inline work.
- Hosts on the TestAuth factory run on a `FakeTimeProvider` fixed at `TestClock.Now`; date-relative tests read `TestClock.Today`.
- API tests deserialize into their own wire DTOs (`Api/Helpers/WireDtos.cs`) rather than server types, so they pin the JSON contract.
- `Data/MigrationTests` fails when either provider has model changes without a migration.

## Startup composition

The web host follows this shape:

```
builder.Logging.AddBalanceConsole()
builder.Services.AddBalanceServices(builder.Configuration)
builder.Services.AddBalanceIntegrationIng()      // bank importers — beside Services (ADR-0018)
builder.Services.AddBalanceIntegrationRabobank()
builder.Services.AddBalanceIntegrationStater()   // construction-deposit importer (ADR-0037)
builder.Services.AddBalanceWeb(builder.Configuration, builder.Environment)
var app = builder.Build();
await app.MigrateDatabaseAsync(lifetime.ApplicationStopping);

// Middleware pipeline (see below)

// SPA shell — everything not under /api falls back here
app.MapStaticAssets();
app.MapFallbackToFile("index.html");

// API surface — all backend routes live under /api
var api = app.MapGroup("/api");
api.MapHealthChecks("/healthz/live",  ...);
api.MapHealthChecks("/healthz/ready", ...);
api.MapOpenApi();
api.MapScalarApiReference("/docs", o => o.WithOpenApiRoutePattern("/api/openapi/{documentName}.json"));
api.MapAuth(); api.MapCurrencies(); api.MapAccounts(); api.MapCounterparties();
api.MapBankAccounts(); api.MapBankTransactions(); api.MapJournalEntries(); // …

await app.RunAsync(lifetime.ApplicationStopping);
```

Middleware order in `Program.cs`:

```
ExceptionHandler → StatusCodePages → ForwardedHeaders → DefaultFiles → Routing → Authentication → Authorization → Antiforgery (skipped for personal access tokens)
```

## Build and CI

- `Directory.Build.props` (applies to every project):
  - `TargetFramework=net11.0` (C# 15), `Features=runtime-async=on`
  - `TreatWarningsAsErrors=true`
  - `Nullable=enable`, `ImplicitUsings=enable`
  - `EnableNETAnalyzers=true`, `AnalysisMode=All`, `AnalysisLevel=latest`, `EnforceCodeStyleInBuild=true`
  - `GenerateDocumentationFile=true` — makes the build enforce IDE0005 (unnecessary usings) and validate XML doc comments
  - `LangVersion=latest`
  - `UseArtifactsOutput=true` — all build output goes under `/artifacts/`, gitignored.
- `Directory.Packages.props` — centralized package versions (`ManagePackageVersionsCentrally=true`).
- `global.json` — pins SDK `11.0.101` with `rollForward=latestMinor`, registers `Microsoft.Testing.Platform` as the test runner.
- `.config/dotnet-tools.json` — local tools manifest (CSharpier, `dotnet-ef`). Lives under `.config/` so Dependabot's `nuget` ecosystem picks it up.
- `.editorconfig` — global rule adjustments only (e.g. no `ConfigureAwait` requirement in app code, IDE0005 as a warning, no missing-XML-comment warning); generated migrations are exempt from a few rules.
- CI (`.github/workflows/build-and-test.yml`):
  1. `dotnet tool restore`
  2. `dotnet restore`
  3. `dotnet csharpier check .`
  4. `npm ci`
  5. `dotnet build --no-restore` (server-only; emits `artifacts/openapi/Balance.Web.json`)
  6. `npm run codegen` (regenerates `api-types.gen.ts` from the OpenAPI document)
  7. `npm run lint`, `npm run format:check`, `npm run test` (ESLint, Prettier, vitest)
  8. `npm run build` (Vite → `src/Balance.Web/wwwroot/`, regenerates `routeTree.gen.ts`)
  9. `git diff --exit-code -- '*.gen.ts'` (committed generated files must match this build)
  10. CodeQL analyze (public repos only)
  11. `dotnet test` with cobertura coverage
  12. Sticky PR comments for test results and coverage
- A separate `codeql.yml` re-runs CodeQL on a weekly cron.