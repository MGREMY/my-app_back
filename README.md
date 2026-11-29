# MyApp Backend

Backend API template built with ASP.NET Core Minimal API on .NET 11, behind a BFF gateway (YARP).

The Gateway is the only entry point: it serves the front under `/app`, proxies the API under `/api` and handles the
browser session under `/bff`. The browser only holds an opaque session cookie; the tokens stay on the server and the
API only receives Bearer tokens.

Architecture, conventions and step-by-step recipes (adding an entity, a service, an endpoint, a setting...) are
documented in [AGENTS.md](AGENTS.md) and, topic by topic, in [`docs/archi/`](docs/archi).

## Tech stack

- **Runtime**: .NET 11, C# 15
- **API**: ASP.NET Core Minimal API with API versioning
- **Database**: PostgreSQL through Entity Framework Core
- **Cache**: FusionCache (in-memory + Redis, with a Redis backplane for multi-instance invalidation)
- **Gateway**: YARP reverse proxy and BFF (OpenID Connect, server-side sessions in Redis, CSRF protection)
- **Authentication**: OpenID Connect at the Gateway, JWT bearer at the API (Keycloak in development)
- **Documentation**: OpenAPI with Scalar UI
- **Observability**: OpenTelemetry, Serilog, health checks
- **Local orchestration**: .NET Aspire
- **Tests**: xUnit v3 on Microsoft.Testing.Platform, Shouldly, NSubstitute, Testcontainers, coverlet

## Features

- BFF gateway: login, logout and back-channel logout, token refresh, CSRF protection, Bearer pass-through for
  non-browser clients
- JWT authentication and role-based authorization
- Generated pagination, filtering and sorting
- Reusable query specifications
- Soft deletion
- Stable error codes in RFC 9457 problem details
- Health checks and OpenTelemetry

## Prerequisites

- .NET SDK 11.0 (see `global.json`)
- Docker, to run the development dependencies through Aspire and the integration and functional tests

## Getting started

```bash
dotnet restore
dotnet build MyApp.slnx
```

### Run with Aspire (recommended)

Starts the Gateway and the API together with PostgreSQL, Redis, Keycloak and MailPit:

```bash
dotnet run --project Src/AppHost
```

Ports and settings of the dependencies are set in `Src/AppHost/appsettings.Development.json`, under the
`api_config` and `gateway_config` sections; secrets (passwords, client secret) are AppHost parameters. The Aspire
dashboard gives access to every resource. The Gateway (`http://localhost:5299`) links to the front (`/app`) and to
the Scalar UI (`/api/scalar`); the API itself is not exposed.

### Run the API alone

```bash
dotnet run --project Src/Host/MyApp.Host.Api
```

The API listens on `http://localhost:5230`. In `Development`, the `Api` settings come from
`appsettings.Development.json` and target the dependencies started by Aspire (same ports and credentials). In any
other environment, every required setting must be provided (see below), otherwise the application stops at startup
and lists the missing keys.

In the `Development` environment:

- pending migrations and SQL scripts are applied automatically at startup;
- the Scalar UI is available at `/scalar` (`/api/scalar` through the Gateway). Its *Authorize* button signs in on
  Keycloak with the public client `myApp-scalar`.

### The Gateway

```bash
dotnet run --project Src/Host/MyApp.Host.Gateway
```

The Gateway listens on `http://localhost:5299` and reads a `Gateway` section: cluster addresses (API, front), Redis,
the OIDC client and the session timeout. Its routes, authentication, sessions and logout flows are described in
[docs/archi/gateway.md](docs/archi/gateway.md).

## Configuration

The API reads a single `Api` section, from environment variables (`__` as separator, for example
`Api__Database__ConnectionString`) or from the `appsettings` files of `Src/Host/MyApp.Host.Api`:

- `appsettings.json` declares the schema with empty values, so a non-configured environment fails at startup;
- `appsettings.Development.json` contains the local development values.

| Key                            | Required | Description                         |
|--------------------------------|----------|-------------------------------------|
| `Api:Database:ConnectionString`| yes      | PostgreSQL connection string        |
| `Api:Cache:ConnectionString`   | yes      | Redis connection string             |
| `Api:Auth:Domain`              | yes      | JWT authority (issuer)              |
| `Api:Auth:Audience`            | yes      | JWT audience                        |
| `Api:ForwardedHeaders:KnownNetworks` | no | Networks of the trusted proxies, the Gateway (CIDR array) |
| `Api:Services:DataPath`        | yes      | Folder used for file storage        |

When running through Aspire, these values are injected by the AppHost (`Src/AppHost/Extension/`). The Gateway
settings are listed in [docs/archi/gateway.md](docs/archi/gateway.md#configuration).

## Database migrations

The repository ships without any migration: each project forked from this template creates its own.

### Commands

The EF Core tools start the API in the `Development` environment, so they use `appsettings.Development.json`. To
target another database (`database update`), override the connection string with
`Api__Database__ConnectionString`.

Create a migration:

```bash
dotnet ef migrations add <MigrationName> --project Src/Domain/MyApp.Domain.Models --startup-project Src/Host/MyApp.Host.Api --output-dir Migrations
```

Apply pending migrations to a database:

```bash
dotnet ef database update --project Src/Domain/MyApp.Domain.Models --startup-project Src/Host/MyApp.Host.Api
```

Generate an idempotent SQL script, for example to apply migrations in production:

```bash
dotnet ef migrations script --idempotent --project Src/Domain/MyApp.Domain.Models --startup-project Src/Host/MyApp.Host.Api --output migrations.sql
```

In the `Development` environment, pending migrations are also applied at startup.

### SQL scripts around a migration

A migration can run custom SQL scripts before and after the operations generated by EF Core (seed data, indexes,
functions...). Place them in a folder named after the migration file, without extension:

```
Src/Domain/MyApp.Domain.Models/SqlScripts/
└── 20261118093000_AddProduct/
    ├── Before/                                   executed before the migration operations
    │   └── 01_cleanup.sql
    └── After/                                    executed after the migration operations
        ├── 01_product/
        │   ├── 01_seed.sql
        │   └── 02_ix_product_name.no-transaction.sql
        └── 02_user/
            └── seed.sql
```

Rules:

- `Before` and `After` can contain any hierarchy of sub-folders.
- Scripts run in ordinal order of their relative path. Use numeric prefixes (`01_`, `02_`) to control the order.
- A script named `*.no-transaction.sql` runs outside of the migration transaction, for statements that cannot run
  inside one (`CREATE INDEX CONCURRENTLY`, `VACUUM`...).
- Batch separators are handled by the database provider (SQL Server's `GO`); PostgreSQL has none.
- A folder whose name does not match a migration file exactly is ignored.
- Scripts are not reverted when a migration is rolled back.

Scripts are part of the migration itself, so they are executed by every way of applying migrations: startup in
development, `dotnet ef database update`, the generated SQL script and migration bundles.

### How it works

| Piece                                            | When                         | Role                                                                                         |
|--------------------------------------------------|------------------------------|----------------------------------------------------------------------------------------------|
| `SqlScripts/**/*.sql`                            | build                        | Embedded in the `MyApp.Domain.Models` assembly (see its `.csproj`).                          |
| `SqlScriptMigration`                             | runtime                      | Base class of every migration. Adds the scripts as EF Core SQL operations before and after the generated ones; EF Core then runs them and manages transactions. |
| `SqlScriptMigrationsGenerator`                   | `dotnet ef migrations add`   | Generates migrations inheriting `SqlScriptMigration` instead of `Migration`.                 |
| `DesignTimeServicesReference` attribute          | `dotnet ef` commands         | Declared in `MyApp.Host.Api.csproj`: the EF Core tools only look for design-time services in the startup project, the attribute points them to the generator. |

The classes live in `Src/Domain/MyApp.Domain.Models/SqlScriptMigrations/`. Generated migration files never need to be
edited by hand.

## Pagination, filtering and sorting

List endpoints use the `QUERY` HTTP method with the pagination request in the body. Filtering, sorting and paging are
generated at build time from the entity, including its navigation properties: there is nothing to write per property.

```http
QUERY /users
Content-Type: application/json

{
  "pageNumber": 1,
  "pageSize": 15,
  "sortRequests": [
    { "propertyName": "role.name", "isDescending": true },
    { "propertyName": "id", "isDescending": false }
  ],
  "filterRequests": [
    { "propertyName": "posts.likes", "filterOperator": 4, "value": "10", "filterLogic": 0 },
    {
      "propertyName": "userName", "filterOperator": 6, "value": "ali", "filterLogic": 0,
      "filters": [
        { "propertyName": "updatedAtUtc", "filterOperator": 0, "value": null, "filterLogic": 1 }
      ]
    }
  ]
}
```

The paths of this example (`role`, `posts`) are illustrations: use the properties of your own entities.

### Property names

- Case-insensitive, `_` ignored: `userName`, `UserName` and `user_name` are the same property. A property named after
  a C# keyword keeps its `@`: `@event`.
- Dotted paths follow navigation properties: `role.name` (reference), `posts.likes` (collection: at least one post
  matches), `posts.tags.label` (nested collections). At most 4 navigations per filter path; going through a
  collection counts as one.
- `$count` after a collection filters on its number of items, with the numeric operators: `posts.$count` equal to
  `0` returns rows without any post, `posts.$count` greater than `2` rows with at least 3 posts.
- By default, a filter through a collection matches when **at least one** item matches. A quantifier right after the
  collection changes that:

  | Path                    | Meaning                                                           |
  |-------------------------|-------------------------------------------------------------------|
  | `posts.title`           | at least one post matches                                         |
  | `posts.$none.title`     | no post matches                                                   |
  | `posts.$all.likes`      | every post matches (also true when there is no post)              |

  Quantifiers can be nested (`posts.$all.tags.$none.label`) and followed by references
  (`posts.$none.author.role.name`). Note that inverting the operator is not the same as `$none`: `posts.title` not
  equal to `x` means "at least one post whose title is not x". To require at least one post with `$all`, add a
  `posts.$count` greater than `0` filter.
- Collections of values (a list of tags, of numbers...) are filtered on the collection itself, the item being the
  value: `tags` equal to `ef` (at least one tag is `ef`), `tags.$none` contains `x`, `tags.$all` starts with `a`,
  `tags.$count` greater than `2`.
- `$` segments are only valid right after a collection.
- Sorting accepts the properties of the supported types (see Values), through references up to 3 levels
  (`role.name`, `manager.manager.name`), never through collections.

### Operators and logic

| `filterOperator` | Name                 | Types                       |
|------------------|----------------------|-----------------------------|
| `0`              | `Equal`              | all                         |
| `1`              | `NotEqual`           | all                         |
| `2`              | `LessThan`           | numbers, dates              |
| `3`              | `LessThanOrEqual`    | numbers, dates              |
| `4`              | `GreaterThan`        | numbers, dates              |
| `5`              | `GreaterThanOrEqual` | numbers, dates              |
| `6`              | `Contains`           | strings (case-insensitive)  |
| `7`              | `NotContains`        | strings (case-insensitive)  |
| `8`              | `StartWith`          | strings (case-insensitive)  |
| `9`              | `EndWith`            | strings (case-insensitive)  |

`filterLogic` is `0` (`And`) or `1` (`Or`): it tells how a filter is combined with the previous one. Nested `filters`
are grouped together and combined with their parent, which allows expressions such as `A AND (B OR C)`.

`NotEqual` and `NotContains` with a value only match rows where the property has a value: a `null` property does
not match (like SQL `<>`), including inside `$all` and `$none`.

### Values

- Supported types: strings, `bool`, `int`, `long`, `decimal`, `double`, enums (by member name, case-sensitive), `Guid`, `DateTime`,
  `DateTimeOffset`, `DateOnly` (ISO 8601) and their nullable versions, and collections of these types.
- Only a JSON `null` (`"value": null`) targets null values: with `Equal` it matches rows where the property is null,
  with `NotEqual` rows where it is not null. Other operators need a value.
- `""` and `"null"` are ordinary values: on a string property they match the empty string and the text `null`; on
  other types they cannot be parsed and return `400`.
- Numbers and dates use the invariant culture (`12.5`, `2026-11-18T09:30:00Z`); dates are compared in UTC.

### Errors

An unknown property, an operator not supported by the property type, a missing or unparsable value, or a path too
deep returns `400 Bad Request` with the reason in the problem `detail`.

### Stable pages

Without `sortRequests`, rows come in database order. With a sort, rows having the same values for every sort key
have no guaranteed order either, so they can move between pages. End the sort with a unique key, such as `id`, to
get stable pages.

## Tests

Tests are in `Tests/`, which mirrors `Src/` (one test project per tested source project). Each test is a unit,
integration or functional test:

| Level       | What runs                                                                        | Needs Docker |
|-------------|----------------------------------------------------------------------------------|--------------|
| Unit        | One class in memory                                                              | no           |
| Integration | Services, generated pagination and migrations on PostgreSQL and Redis containers | yes          |
| Functional  | The whole API over HTTP, on the containers, with a test authentication           | yes          |
| Functional  | The whole Gateway over HTTP, on Redis, with fake clusters and a fake Keycloak    | yes          |

The containers are started by Testcontainers, once per test project, only when a test needs them.

```bash
dotnet test                                     # every test
dotnet test --filter-trait "Category=Unit"      # unit tests only, without Docker
dotnet test --coverlet --report-trx             # with code coverage and TRX results
```

Results are written to `TestResults/` at the repository root: TRX files and coverage reports in Cobertura and OpenCover
formats (`coverage.cobertura.<timestamp>.xml`, `coverage.opencover.<timestamp>.xml`). Coverage settings are in
`Tests/testconfig.json`.

Conventions and recipes for writing tests are in [docs/archi/tests.md](docs/archi/tests.md).

### Continuous integration

`.github/workflows/pull_request.yml` runs on every pull request and every push to `main`: it builds the solution, runs
every test with coverage, and uploads two artifacts, `test-results` (TRX) and `coverage` (Cobertura and OpenCover),
even when tests fail. The job status is the result; nothing is posted on the pull request by default.

### Codecov (optional)

Coverage can be sent to [Codecov](https://codecov.io), which then comments pull requests and adds status checks:

1. Sign in to Codecov with GitHub and activate the repository (Codecov GitHub app).
2. In the repository, set the variable `CODECOV_ENABLED` to `true` (Settings > Secrets and variables > Actions >
   Variables).

No token is needed: the upload (`.github/workflows/reusable_codecov.yml`) authenticates with OIDC. Remove the variable
to disable it again.

## Project structure

```
Src/
├── AppHost/                          Aspire orchestration (development only)
├── ServiceDefaults/                  Logging, OpenTelemetry, health endpoints
├── Host/
│   ├── MyApp.Host.Api/               Endpoints, API contracts, host configuration
│   └── MyApp.Host.Gateway/           BFF gateway: reverse proxy, sessions, OIDC, CSRF
├── Domain/
│   ├── MyApp.Domain.Models/          Entities, DbContext, migrations, SQL scripts
│   └── MyApp.Domain.Specifications/  Reusable query predicates
└── Services/
    ├── MyApp.Services.Abstractions/  Service contracts
    ├── MyApp.Services/               Service implementations
    └── MyApp.Services.Generators/    Pagination source generator
Tests/
├── MyApp.Tests.Shared/               Shared test infrastructure (containers, database reset, categories)
├── Host/
│   ├── MyApp.Host.Api.Tests/         API unit and functional tests
│   └── MyApp.Host.Gateway.Tests/     Gateway unit, integration and functional tests
├── Domain/
│   ├── MyApp.Domain.Models.Tests/
│   └── MyApp.Domain.Specifications.Tests/
└── Services/
    ├── MyApp.Services.Tests/
    └── MyApp.Services.Generators.Tests/
```

## Docker

Two images, both listening on port `8080`:

| Image   | Dockerfile                  | Published as                     |
|---------|-----------------------------|----------------------------------|
| API     | `docker/myApp/Dockerfile`   | `ghcr.io/<owner>/<repo>`         |
| Gateway | `docker/gateway/Dockerfile` | `ghcr.io/<owner>/<repo>-gateway` |

```bash
docker build -f docker/myApp/Dockerfile -t myapp .
docker build -f docker/gateway/Dockerfile -t myapp-gateway .
```

Multi-architecture images (`linux/amd64`, `linux/arm64`) are pushed to `ghcr.io` on every published GitHub release.

### Running the images

The containers run in the `Production` environment: `appsettings.Development.json` is not loaded, so every required
`Api` and `Gateway` setting must be provided, usually as environment variables (`__` as separator). Arrays use one
variable per item, with its index: `Gateway__Auth__Scopes__0`, `Gateway__Auth__Scopes__1`...

Only the Gateway publishes a port; the API stays on the internal network:

```yaml
services:
  gateway:
    image: myapp-gateway
    ports:
      - "8080:8080"
    environment:
      Gateway__Clusters__back: "http://api:8080"
      Gateway__Clusters__front: "http://front:80"
      Gateway__Cache__ConnectionString: "redis:6379,password=secret"
      Gateway__Auth__Authority: "https://auth.example.com/realms/myApp"
      Gateway__Auth__ClientId: "myApp-bff"
      Gateway__Auth__ClientSecret: "<from your secret store>"
      Gateway__Auth__Scopes__0: "openid"
      Gateway__Auth__Scopes__1: "profile"
      Gateway__Auth__Scopes__2: "email"
      Gateway__Auth__Audience: "myApp-back"
      Gateway__Session__IdleTimeout: "00:30:00"
      Gateway__ForwardedHeaders__KnownNetworks__0: "10.0.0.0/8"

  api:
    image: myapp
    environment:
      Api__Database__ConnectionString: "Host=db;Port=5432;Username=app;Password=secret;Database=myApp"
      Api__Cache__ConnectionString: "redis:6379,password=secret"
      Api__Auth__Domain: "https://auth.example.com/realms/myApp"
      Api__Auth__Audience: "myApp-back"
      Api__ForwardedHeaders__KnownNetworks__0: "172.16.0.0/12"
      Api__Services__DataPath: "/app/data"
    volumes:
      - myapp-data:/app/data

volumes:
  myapp-data:
```

Use your own networks for the `KnownNetworks` values: the proxies in front of the Gateway for the Gateway, the
network of the Gateway for the API.

For a long configuration, a JSON file can be mounted instead. It is loaded for the `Production` environment and
supports real arrays; keep secrets in environment variables, which override it:

```yaml
    volumes:
      - ./appsettings.Production.json:/app/appsettings.Production.json:ro
```

Notes:

- The HTTP port is set to `8080` by the `entrypoint.sh` of each image.
- The browser must reach the Gateway in HTTPS: outside development its cookies are `__Host-` and `Secure`. When a
  load balancer ends TLS, it must send `X-Forwarded-Proto` and be listed in `Gateway:ForwardedHeaders:KnownNetworks`,
  otherwise the login fails (see [docs/archi/gateway.md](docs/archi/gateway.md#production)).
- The Keycloak realm of `Src/AppHost` is for development only: in production, configure the Gateway client (redirect
  URIs, back-channel logout URL, audience and roles mappers) as described in the same page.
- Health endpoints are available in every environment on both images: `/alive` for liveness probes (the process
  responds) and `/health` for readiness (the API also checks PostgreSQL, Redis and the disk, with a detailed JSON
  report).
- Use an absolute `DataPath` backed by a volume, otherwise stored files are lost when the container is recreated.
  The containers run as the `app` user, which owns `/app`.
- Migrations are not applied at startup outside `Development`: apply them beforehand (see
  [Database migrations](#database-migrations)).
- Environment variables are visible with `docker inspect`. In production, inject secrets (the Gateway client secret,
  the connection strings) with the orchestrator's secret management (Docker secrets, Kubernetes secrets...).

## Renaming the project

To rename the template, run `setup.sh` from the repository root with the camelCase replacement of `myApp` and the
PascalCase replacement of `MyApp`:

```bash
./setup.sh mywiki MyWiki
```

The script updates file contents and renames files and directories. Try it on a copy first, then commit the result.
