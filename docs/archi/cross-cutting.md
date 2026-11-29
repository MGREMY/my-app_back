# Cross-cutting concerns

> **Read this when** you work on authentication, users, authorization, error responses, soft deletion, versioning,
> OpenAPI, health checks, file storage or logging.

Each section below describes how one concern behaves in the whole API, and where it is configured. The browser
session, the CSRF protection and the logout flows belong to the Gateway: see [Gateway](gateway.md).

## Authentication

JWT bearer only, with the authority and audience from `Api:Auth` (Keycloak in development). HTTPS metadata is only
disabled in development.

The API is never called by a browser directly: it sits behind the [Gateway](gateway.md), which turns the session
cookie into a Bearer token. Other clients (Scalar, scripts, services) send their own Bearer through the Gateway. A
token is accepted when its audience is `Api:Auth:Audience` (`myApp-back`): every Keycloak client calling the API
needs the audience mapper. The API therefore has no CORS policy and no antiforgery: there is no cookie to protect.

Current user data is read through `ClaimsPrincipalExtension`: `user.CurrentId`, `user.CurrentUserName` (from the
`preferred_username` claim), `user.CurrentEmail`. A token missing one of them is an invalid request (`400`).

## Forwarded headers

`UseAppForwardedHeaders()` runs first and reads `X-Forwarded-For`, `-Proto`, `-Host` and `-Prefix`, set by the
Gateway. They are only trusted from loopback and from the networks of `Api:ForwardedHeaders:KnownNetworks` (the
Gateway network in production).

## User synchronization

`POST /auth/sync-user` is called at each sign-in: by the Gateway right after the OIDC login (see
[Gateway](gateway.md#user-synchronization)), or by a Bearer client itself after its first login.

- it only inserts the user the first time, and never updates an existing one;
- two concurrent first syncs: the loser gets `409`;
- a soft-deleted user gets `403`: the Gateway refuses the login and ends the Keycloak session. `sync-user` is the
  only route returning it for now.

## Users

Rights are deliberately minimal, so that projects built on the template add their own:

- every authenticated user can list users and read any of them;
- admins delete users, never their own account (`400`);
- a soft-deleted user is hidden like an unknown one: reading or deleting it returns `404` (`user_not_found`).

## Authorization

Policies are declared in `AuthorizationConfiguration`; policy names and roles are in `ApiConstant`.

## Errors

Every error response is an RFC 9457 problem (`application/problem+json`).

- `AddAppProblemDetails()` adds `instance` (the request path) and `traceId` to every problem.
- `UseAppProblemDetails()` (`UseStatusCodePages`) gives a problem to the responses sent without body: `401` / `403`
  from authentication, unknown routes.
- Problems are always JSON: `JsonProblemDetailsWriter`, registered after the default writer, writes the ones it
  declines (an `Accept` header without JSON, such as `application/xml`) with the same content.
- Problems keep the default `title` of their status: the `code` identifies the error.

Where each error comes from:

| Source | Response |
|--------|----------|
| Unhandled exception | Logged, `500` |
| Unparsable route value (a non-GUID `id`) | `400` problem |
| Invalid input | `400` validation problem, code `validation_failed` (see [Endpoints](endpoints.md#validation)) |
| `InvalidPaginationRequestException` | `400` problem, code `invalid_pagination_request` (see [Pagination generator](pagination-generator.md)) |
| Business error (`ServiceErrorResponse`) | `EndpointHelper.FormatErrorResponse` (see [Services](services.md#errors)) |

## Culture

The API is not localized. Values are parsed and formatted with the invariant culture, and messages (validation
messages included) are not meant to be displayed: clients rely on error codes.

## Soft deletion

Entities implementing `ISoftDeletable` are filtered by the named query filter `ModelConstant.SoftDeletionFilter`. To
read deleted rows, use `.IgnoreQueryFilters([ModelConstant.SoftDeletionFilter])` and explain why in a comment.

## Versioning

The version is read from the query string or the `X-Api-Version` header. Default: `1.0`.

## OpenAPI and Scalar

Mapped in development only, with one document per API version, and reached through the Gateway at `/api/scalar`
(`/scalar` on the API port). `KeycloakSecuritySchemeTransformer` (`Extension/OpenApi/`) adds the `Keycloak` OAuth2
scheme (authorization code, from `Api:Auth:Domain`) to every document. Scalar pre-fills it with the public client
`myApp-scalar` and PKCE (`ApiConstant.OpenApi`): *Authorize* signs in on Keycloak and *Try it* sends the Bearer.

The `servers` URL of the documents comes from the `X-Forwarded-Prefix` header sent by the Gateway (`/api`).

## Health checks

Mapped in every environment by `MapDefaultEndpoint`:

- `/health` runs every check (disk storage, PostgreSQL, Redis) and returns a detailed JSON report;
- `/alive` only runs the checks tagged `ServiceDefaultConstant.LiveTag` (the `self` check), for liveness probes.

## File storage

`IFileStorageService` (`MyApp.Services.IO`) works with file names relative to `Api:Services:DataPath`: every method
takes and returns such names. Names resolving outside of that folder (absolute paths, `..`) are rejected with an
`ArgumentException`.

## Logging and telemetry

Serilog (console, file, OpenTelemetry sink). OTLP export is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
