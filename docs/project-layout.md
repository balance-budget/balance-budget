# Project layout

Where things live, and where new code should go.

## Top-level

```
balance-budget/
├── .config/dotnet-tools.json    Local tools (csharpier, dotnet-ef)
├── Balance.slnx                 Solution (XML format)
├── Directory.Build.props        Global MSBuild props (TFM, warnings-as-errors, nullable, …)
├── Directory.Packages.props     Centralized NuGet versions
├── global.json                  SDK pin + test runner
├── .editorconfig
├── README.md
├── CLAUDE.md                    AI-agent + human entry point (see also docs/)
├── docs/                        Long-form documentation
├── img/                         Logo assets
├── src/
│   ├── Balance.Configuration/
│   ├── Balance.Data/
│   ├── Balance.Data.PostgreSql/
│   ├── Balance.Data.Sqlite/
│   ├── Balance.Services/
│   ├── Balance.Integration/          Shared importer toolkit: PDF lines, statement guards and helpers
│   ├── Balance.Integration.Ing/     ING bank-statement importers
│   ├── Balance.Integration.Rabobank/ Rabobank bank-statement importers
│   ├── Balance.Integration.Stater/  Stater construction-deposit importer
│   ├── Balance.Web/                 ASP.NET host (API + SPA shell)
│   └── Balance.Web.Client/          React + Vite SPA (npm workspace)
├── tests/
│   └── Balance.Tests/
├── .github/                     Issue templates, workflows, dependabot, funding
└── artifacts/                   Build output (gitignored, UseArtifactsOutput=true)
```

## Where to put new code

| Adding…                                       | Where it goes                                                       |
|-----------------------------------------------|---------------------------------------------------------------------|
| Domain entity (`Account`, `Transaction`, …)   | `src/Balance.Data/Entities/`, derive from `BaseEntity<TId>`         |
| Typed ID                                      | `src/Balance.Data/Entities/Ids/`, plus one `HaveConversion` line in `BalanceDbContext.ConfigureConventions` |
| Entity configuration (`IEntityTypeConfiguration<T>`) | `src/Balance.Data/Configurations/`                           |
| `DbSet<T>` on the context                     | `src/Balance.Data/BalanceDbContext.cs`                              |
| Domain service / use case                     | `src/Balance.Services/<Feature>/`                                   |
| Service contract consumed by Web              | `src/Balance.Services/Contracts/`: `I<Feature>Service.cs` with its `*Input` records, `<Name>Output.cs` for responses |
| Background job (Quartz `IJob`)                | `src/Balance.Services/Jobs/<JobName>.cs`, scheduled in `AddBalanceJobs` |
| Bank-statement importer for a **new bank**    | New `src/Balance.Integration.<Bank>/` project referencing `Balance.Integration` and implementing `IBankTransactionExtractor`; wire one `AddBalanceIntegration<Bank>()` call at the host (ADR-0018) |
| Helper shared by several banks' importers     | `src/Balance.Integration/Importing/`                                |
| Bank-statement importer / parser for **ING**  | `src/Balance.Integration.Ing/` — `Importers/` (extractors), `Parsers/`, `Models/` |
| Bank-statement importer / parser for **Rabobank** | `src/Balance.Integration.Rabobank/` — `Importers/` (extractors), `Parsers/`, `Models/` |
| Construction-deposit (bouwdepot) importer     | `src/Balance.Integration.Stater/` — the Stater servicing-platform statement (ADR-0037) |
| Options class                                 | `src/Balance.Configuration/Options/`, implement `IOptionsSection`   |
| Minimal API endpoint (JSON)                   | `src/Balance.Web/Endpoints/<Feature>/` — a `Map<Feature>()` group, called on the `/api` route group in `Program.cs` |
| Request validation rule reused across requests | `src/Balance.Web/Validation/RuleBuilderExtensions.cs`              |
| Frontend route (URL and search params)        | `src/Balance.Web.Client/src/routes/` — a thin file route that parses search params and renders a screen; signed-in pages are `_app.*` files, login and setup `_auth.*` |
| Frontend screen, plus the sections, forms and `*.state.ts` modules that belong to it | `src/Balance.Web.Client/src/screens/` |
| Frontend component that doesn't depend on a screen (app shell, shared pieces, self-contained charts and panels) | `src/Balance.Web.Client/src/components/` — never imports from `screens/`; React Aria wrappers go in `components/ui/` |
| Frontend API call, query hook, or view model  | `src/Balance.Web.Client/src/api/<resource>.ts`; its root query key in `api/queryKeys.ts` |
| Frontend pure helper                          | `src/Balance.Web.Client/src/lib/`                                   |
| Display label for a domain enum value         | `src/Balance.Web.Client/src/i18n/labels.ts`                         |
| Public frontend asset (favicon, etc.)         | `src/Balance.Web.Client/public/`                                    |
| Provider-specific migration                   | `src/Balance.Data.Sqlite/Migrations/` or `…PostgreSql/Migrations/`   |
| Source-generated log message                  | `<Project>/Logging/LoggerExtensions.cs` partial class                |
| Unit / integration test                       | `tests/Balance.Tests/<Layer>/`; host-backed tests derive from `HostedTestsBase` |
| Wire DTO shared by several API tests          | `tests/Balance.Tests/Api/Helpers/WireDtos.cs`                       |

## Folder conventions inside a project

Each project follows the same shape where applicable:

```
<Project>/
├── <Project>.csproj
├── ServiceCollectionExtensions.cs   AddBalance<Project>(...) — the layer's DI entry point
├── Contracts/                       Public interfaces consumed by other layers
├── Options/                         IOptionsSection-implementing config classes  (Configuration only)
├── Entities/                        EF Core entities                              (Data only)
├── Configurations/                  IEntityTypeConfiguration<T>                   (Data only)
├── Helpers/                         Extension methods, internal utilities
├── Logging/
│   └── LoggerExtensions.cs          Source-generated [LoggerMessage] methods
├── Endpoints/                       Minimal-API endpoint groups                   (Web only)
├── Validation/                      Validation filter and shared rules            (Web only)
├── Jobs/                            Quartz IJob impls and helpers                 (Services only)
└── Properties/                      launchSettings.json                           (Web only)
```

## Files outside the solution folders

- `appsettings*.json` live in `src/Balance.Web/`, next to the host that reads them.
- `Directory.Build.props` and `Directory.Packages.props` are loaded by MSBuild from any ancestor directory. Don't duplicate them.
- `.github/` holds workflows (`build-and-test.yml`, `codeql.yml`), issue templates, dependabot config, and funding info.
