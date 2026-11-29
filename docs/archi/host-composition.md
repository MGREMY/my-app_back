# Host composition and dependency injection

> **Read this when** you touch `Program.cs`, add a host concern (a middleware, a framework feature) or wonder why a
> new service is registered without any `AddScoped`.

`MyApp.Host.Api` is the composition root: it is the only place that decides which infrastructure is used. It stays
readable because `Program.cs` is a single fluent chain of `AddAppXxx()` / `UseAppXxx()` calls, each concern living in
its own file.

## Host configuration extensions

Each concern lives in `Src/Host/MyApp.Host.Api/Extension/Configuration/<Concern>Configuration.cs` and exposes C# 14+
`extension` blocks:

- `AddAppXxx()` on `TBuilder where TBuilder : IHostApplicationBuilder`, returning `TBuilder`;
- `UseAppXxx()` on `WebApplication`, returning `WebApplication`.

Both return the type they extend, so the chain stays typed. A framework method that returns `IApplicationBuilder`
(for example `UseStatusCodePages`) must be wrapped in a `UseAppXxx()` extension for the same reason.

**Settings.** An extension that needs settings reads `IOptions<ApiOption>` itself, when the framework builds its own
options, never while registering (see [Configuration](configuration.md)):

```csharp
builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<ApiOption>>((options, apiOptions) => options.Authority = apiOptions.Value.Auth.Domain);
```

A registration that takes a factory instead of options (health checks, `AddMyAppPersistence`...) reads
`serviceProvider.GetAppOption()`. Do not create per-extension option classes, and do not pass settings from
`Program.cs`: every setting belongs to `ApiOption`. When a `UseAppXxx()` needs a setting,
resolve it during `AddAppXxx()` instead. For example, `AddAppForwardedHeaders()` configures the trusted networks,
and `UseAppForwardedHeaders()` only calls `UseForwardedHeaders()`.

**Middleware order** in `Program.cs` matters:

1. forwarded headers
2. exception handler
3. problem details
4. authentication
5. authorization
6. OpenAPI
7. health endpoints
8. endpoints

Forwarded headers come first, so that everything after sees the scheme, host and prefix of the Gateway.

Problem details run before authentication so that the `401` / `403` it produces get a body (see
[Cross-cutting concerns](cross-cutting.md#errors)).

## Layer registration

Each layer exposes its own registration extension, and the host composes them:

```csharp
builder.Services
    .AddMyAppPersistence(sp => sp.GetAppOption().Database.ConnectionString)   // Domain.Models: DbContext pool, Npgsql
    .AddMyAppCache(sp => sp.GetAppOption().Cache.ConnectionString)            // Services: FusionCache + Redis L2 + backplane
    .AddMyAppServices((sp, options) => { ... });                              // Services: use cases, ICacheService, file storage
```

A layer never registers infrastructure that belongs to another layer.

## Automatic service registration

You never register a use case by hand. `AddMyAppServices()` scans the assemblies:

- every non-generic interface of `MyApp.Services.Abstractions` is registered as **scoped**;
- it must have **exactly one** implementing class in `MyApp.Services`, otherwise startup fails with an
  `InvalidOperationException` (none found, or several found);
- open generic interfaces (`IService<>`, `IServiceAsync<,>`...) are excluded.

The consequence: only put an interface in `Services.Abstractions` if it is a service implemented in `Services`.

Infrastructure used by the services is not a use case. Its interface lives in `MyApp.Services`, next to its
implementation and out of the scan, and `AddMyAppServices()` registers it explicitly with the lifetime it needs:
`Caching/ICacheService` as a singleton, `IO/IFileStorageService` as scoped.

## The Gateway

`MyApp.Host.Gateway` follows the same rules (`Extension/Configuration/<Concern>Configuration.cs`, settings read
through `IOptions<GatewayOption>`). It has no service layer: its own services (`Services/`, `Sessions/`) are
registered explicitly by the extension that uses them. Its pipeline:

1. forwarded headers
2. authentication (the refresh runs here, in the cookie validation)
3. authorization
4. health endpoints
5. BFF endpoints (`/bff/...`)
6. `/app` to `/app/` redirect (URL rewrite), then the reverse proxy, with its own pipeline (CSRF, token unavailable,
   YARP middlewares)

See [Gateway](gateway.md) for each step.
