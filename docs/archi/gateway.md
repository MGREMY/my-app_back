# Gateway (BFF)

> **Read this when** you add or change a proxied route, touch the browser session, the token handling, the CSRF
> protection, the logout flows or the Gateway configuration.

`MyApp.Host.Gateway` is the only entry point of the system. It is a Backend For Frontend built on YARP: the browser
only holds an opaque session cookie, the Gateway keeps the tokens server-side and calls the API with a Bearer token.
The API is never exposed publicly and never sees a cookie.

```
Browser ──cookie──► Gateway ──Bearer──► API
Other client ──Bearer──► Gateway ──Bearer (unchanged)──► API
                            │
                            ├──► Keycloak (OIDC, refresh, end session)
                            └──► Redis (sessions, Data Protection keys)
```

The Gateway only references `ServiceDefaults`: it knows nothing of the API code, only its HTTP contract.

## Routes

The routes are declared in `Src/Host/MyApp.Host.Gateway/Config/reverse-proxy.json` (YARP format). The cluster
addresses in that file are placeholders: `ClusterAddressConfigFilter` replaces them with `Gateway:Clusters:{id}`, and
fails when a cluster has no address.

| Route | Path | Order | Policy | Metadata | Target |
|-------|------|-------|--------|----------|--------|
| `api-scalar` | `/api/scalar/{**}` | 0 | anonymous | none | `back`, `/api` prefix removed |
| `api-openapi` | `/api/openapi/{**}` | 0 | anonymous | none | `back`, `/api` prefix removed |
| `api` | `/api/{**}` | 1 | default (authenticated) | `Gateway.AttachToken`, `Gateway.RequireCsrf` | `back`, `/api` prefix removed |
| `front` | `/app/{**}` | 100 | anonymous | none | `front` |

Endpoints served by the Gateway itself (`Endpoints/BffEndpoints.cs`):

| Endpoint | Role |
|----------|------|
| `GET /bff/login?returnUrl=` | Starts the OIDC login, then redirects to `returnUrl` (local URLs only, `/app/` otherwise). |
| `GET /bff/user` | `401` without session. Otherwise the user (`sub`, name, email, roles, `logoutUrl`), and issues the CSRF token. |
| `GET /bff/logout?sid=` | Ends the Gateway and Keycloak sessions. The `sid` must match the session (`400` otherwise): a link cannot log someone out. |
| `POST /bff/backchannel` | Back-channel logout called by Keycloak (see [Logout](#logout)). |
| `/alive`, `/health` | Health endpoints of the Gateway itself. |

`/app` without its trailing slash is redirected to `/app/` (`302`, query string kept) by a URL rewrite rule at the
start of `UseAppReverseProxy()`, before the proxy: the front is built with the base href `/app/`, and the Angular dev
server (like nginx) answers `404` outside of it. It is a redirect, not a rewrite, so that the browser resolves the
relative URLs of the front against `/app/`.

The `front` route is anonymous so that the front can serve public pages; private pages are protected by the front
(it calls `/bff/user` and redirects to `/bff/login`). The front must serve `/app/account-unavailable`, the page
shown when a login is refused (see [User synchronization](#user-synchronization)).

### Adding a route

1. Add the route in `reverse-proxy.json`, with an `Order` lower than the catch-all it must win against.
2. To reach the API with the user's identity, add the `Gateway.AttachToken` metadata. Add `Gateway.RequireCsrf` to
   any route reached by the browser with its cookie. Both are presence flags: only the key is read.
3. Keep the `X-Forwarded` and `X-Forwarded-Prefix` transforms of the API routes: the API builds its URLs (OpenAPI
   `servers`) from them.
4. A new cluster needs its `Gateway:Clusters:{id}` address, and `Gateway__Clusters__{id}` in the AppHost.

### Proxy pipeline

`UseAppReverseProxy()` replaces the default YARP pipeline. In order:

1. **CSRF check** on routes with `Gateway.RequireCsrf`, for cookie requests: `403` problem with
   `code: csrf_token_invalid` (see [CSRF](#csrf)).
2. **Token unavailable**: on routes with `Gateway.AttachToken`, when the access token is expired and Keycloak could
   not refresh it, `502` without calling the API.
3. Session affinity, load balancing, passive health checks (the YARP defaults).

Active health checks are configured but disabled on purpose: they poll the API every 15 seconds and flood the logs
and the Aspire dashboard. Enable them (`HealthCheck:Active:Enabled`) when several destinations exist. Passive health
checks (transport failures) are enabled on both clusters.

### Transforms

`AccessTokenTransformProvider` applies to every route:

- it removes the session, antiforgery and `XSRF-TOKEN` cookies and the `X-XSRF-TOKEN` header: a backend never
  receives the session;
- on routes with `Gateway.AttachToken`, it sets `Authorization: Bearer <access token of the session>`. A request
  that already has a Bearer keeps it: identities are never mixed.

The token comes from the authentication result of the request, after the refresh: no second authentication.

## Authentication

Configured in `Extension/Configuration/AuthenticationConfiguration.cs`.

| Scheme | Used for |
|--------|----------|
| `selector` (default) | Policy scheme: a request with `Authorization: Bearer` goes to JwtBearer, any other to the cookie. A browser never sends a Bearer by itself. |
| Cookies | The session cookie, also the sign-in scheme of OIDC. |
| OpenIdConnect | Challenge and sign-out: authorization code with PKCE, confidential client `Gateway:Auth:ClientId`. |
| JwtBearer | Non-browser clients (Scalar, scripts, other services). Audience `Gateway:Auth:Audience` (`myApp-back`). |

- **Challenge.** A browser navigation is redirected to Keycloak. Any other request (`/api/...`, fetch, XHR, scripts)
  gets `401`, so the front decides what to do instead of following a redirect it cannot use.
- **Claims.** `MapInboundClaims` is off on both schemes: the principal has the same raw claims (`sub`,
  `preferred_username`, `roles`, `sid`) whatever the scheme.
- **Scopes.** `Gateway:Auth:Scopes`, never `offline_access`: an offline token outlives the Keycloak session.

### Sessions

The cookie only holds a session key. `SessionTicketStore` (`Sessions/`) stores the ticket (claims and tokens),
encrypted with Data Protection, in the `gateway-sessions` FusionCache (L1 memory, L2 Redis, Redis backplane):

- the entry lasts until the ticket expires; the cookie is sliding, with `Gateway:Session:IdleTimeout`, aligned with
  the *SSO Session Idle* of Keycloak;
- a secondary `sid` → key index lets the back-channel logout find a session;
- fail-safe is disabled: an expired or removed session is never served (see [Cache](cache.md#rules));
- the Data Protection keys are stored in Redis (`gateway:dataprotection-keys`), so every instance reads every cookie
  and sessions survive a restart. Emptying Redis ends every session.

Cookies:

| Cookie | Development | Other environments | Attributes |
|--------|-------------|--------------------|------------|
| Session | `bff` | `__Host-bff` | HttpOnly, `SameSite=Lax` (Strict would lose the cookie on the return from Keycloak) |
| Antiforgery | `bff-af` | `__Host-bff-af` | HttpOnly, `SameSite=Strict` |
| CSRF token | `XSRF-TOKEN` | `XSRF-TOKEN` | readable by JavaScript, `SameSite=Strict`, `Path=/` |

`__Host-` cookies are dropped by the browser without `Secure`, so outside development the Gateway must be reached in
HTTPS (see [Production](#production)).

### Token refresh

ASP.NET Core stores the tokens (`SaveTokens`) but never renews them. `TokenRefreshService` runs on every request
authenticated by the cookie (`OnValidatePrincipal`), before the proxy:

- the access token is refreshed 60 seconds before it expires (`GatewayConstant.Tokens.RefreshSkew`);
- concurrent requests of the same session share one refresh call;
- `invalid_grant` (the Keycloak session is over): the principal is rejected and the user is signed out, `401`;
- Keycloak unreachable, `5xx` or any other error: the session is kept. If the token is still valid the request goes
  on; if it is expired, the proxy answers `502` (temporary outage, the user is not logged out);
- on success the new tokens are saved and the cookie is renewed.

### User synchronization

Right after the login (`OnTokenValidated`), `UserSyncService` calls `POST /auth/sync-user` on the API with the new
access token. `204` and `409` (a concurrent first sync won) let the login go on. Any other answer (`403` for a deleted
user, an error, an unreachable API) refuses the login: no session is created and the Keycloak session is ended too,
otherwise the next login would reconnect silently and fail again. The user lands on `/app/account-unavailable`.

A client calling the API in Bearer without the Gateway (Scalar, scripts) must call `POST /auth/sync-user` itself
after its first login.

## CSRF

The session cookie is sent by the browser on its own, so every state-changing request needs a proof that it comes
from our front. The Gateway uses ASP.NET Core antiforgery:

- `GET /bff/user` issues the tokens once the session exists: the antiforgery cookie (HttpOnly) and the `XSRF-TOKEN`
  cookie holding the request token;
- the front copies `XSRF-TOKEN` into the `X-XSRF-TOKEN` header of its requests (Angular does it natively);
- the proxy validates it on routes with `Gateway.RequireCsrf`, for cookie requests only: a Bearer request cannot be
  forged by a browser;
- safe methods are not checked: `GET`, `HEAD`, `OPTIONS`, `TRACE` and `QUERY`. A `QUERY` endpoint must therefore
  never change state (see [Endpoints](endpoints.md));
- the sign-out deletes both cookies.

## Logout

| Flow | Trigger | What happens |
|------|---------|--------------|
| Front logout | The front navigates to the `logoutUrl` of `/bff/user` | Session removed, Keycloak end session, back to `/app/`. |
| Back-channel logout | The Keycloak session ends elsewhere (admin console, account page, another application, expiry) | Keycloak posts a `logout_token` to `/bff/backchannel`. |
| Refresh refused | `invalid_grant` on refresh | The session is rejected (see [Token refresh](#token-refresh)). |

`BackChannelLogoutService` validates the logout token against the OIDC metadata of the Gateway client: signature,
issuer, audience (`Gateway:Auth:ClientId`), the `backchannel-logout` event, no `nonce`, a `sid`. It then removes the
session of that `sid` on every instance (backplane). The answer is `200` for a valid token, even when no session
matches, and `400` otherwise. The endpoint is anonymous and has no antiforgery: Keycloak calls it server to server.

In Keycloak, the `myApp-bff` client must have *Backchannel logout session required* on and its *Backchannel logout
URL* set. In development the realm import reads it from `MYAPP_BFF_BACKCHANNEL_URL`, set by the AppHost to the
Gateway endpoint as seen from the Keycloak container (`aspire.dev.internal`).

## Scalar

The API serves Scalar and its OpenAPI documents in development only; the Gateway exposes them, anonymously, at
`/api/scalar` and `/api/openapi`. The *Authorize* button runs an authorization code flow with PKCE on the public
Keycloak client `myApp-scalar`, and *Try it* calls `/api/...` with that Bearer: no CSRF, no session.

## Configuration

The Gateway reads a single `Gateway` section, validated at startup by `GatewayOptionValidator` (same pattern as the
API, see [Configuration](configuration.md)).

| Key | Required | Description |
|-----|----------|-------------|
| `Gateway:Clusters:back` | yes | Address of the API |
| `Gateway:Clusters:front` | yes | Address of the front |
| `Gateway:Cache:ConnectionString` | yes | Redis: sessions and Data Protection keys |
| `Gateway:Auth:Authority` | yes | OIDC authority (`https://auth.example.com/realms/myApp`) |
| `Gateway:Auth:ClientId` | yes | Confidential client of the Gateway (`myApp-bff`) |
| `Gateway:Auth:ClientSecret` | yes | Its secret: environment variable or secret store only |
| `Gateway:Auth:Scopes` | yes | OIDC scopes (array), never `offline_access` |
| `Gateway:Auth:Audience` | yes | Audience required on Bearer requests (`myApp-back`) |
| `Gateway:Session:IdleTimeout` | yes | Session idle timeout (`00:30:00`), aligned with Keycloak |
| `Gateway:ForwardedHeaders:KnownNetworks` | no | Networks of the proxies in front of the Gateway (CIDR array) |

In development, the AppHost injects them from its `gateway_config` section (`Src/AppHost/Extension/GatewayContainer.cs`).

## Production

- **HTTPS at the browser.** Outside development the cookies are `__Host-` and `Secure`. When a load balancer ends
  TLS, it must send `X-Forwarded-Proto` and its network must be in `Gateway:ForwardedHeaders:KnownNetworks`.
  Otherwise the Gateway believes it is in HTTP: the OIDC `redirect_uri` is `http://` (refused by Keycloak) and the
  cookies are not set.
- **The API stays private.** Only the Gateway publishes a port; `Gateway:Clusters:back` points to the API on the
  internal network, and the API trusts the Gateway network in `Api:ForwardedHeaders:KnownNetworks`.
- **Keycloak is configured by hand.** The realm of `Src/AppHost/Configuration/Keycloak` is a development realm. In
  production, the `myApp-bff` client needs its redirect URI (`https://<gateway>/signin-oidc`), its post-logout
  redirect URIs (`/signout-callback-oidc`, `/app/account-unavailable`), its back-channel logout URL (reachable from
  Keycloak), and the audience (`myApp-back`) and client roles mappers. `myApp-scalar` does not exist there.
- **Several instances** share the sessions and the keys through Redis: no sticky session needed.

## Tests

`Tests/Host/MyApp.Host.Gateway.Tests` covers every behaviour of this page against the real Gateway, with fake
clusters and a fake Keycloak (see [Tests](tests.md#gateway-tests)):

| Test class | Covers |
|------------|--------|
| `ReverseProxyConfigurationTests` | routes and prefixes, anonymous routes, `/app` redirect, CSRF check (methods, forged or foreign token, Bearer), `502` |
| `AccessTokenTransformProviderTests` | Bearer of the session, client Bearer kept, cookies and CSRF header never forwarded |
| `AuthenticationConfigurationTests` | redirect or `401` challenge, PKCE, Bearer validation (audience, expiry, signature) |
| `BffEndpointsTests` | `/bff/user` (CSRF cookies), `/bff/login` (local return URLs only), `/bff/logout` (`sid` check, end session) |
| `TokenRefreshServiceTests` | refresh near expiry, one refresh for concurrent requests, rejection, outages |
| `BackChannelLogoutServiceTests` | logout token validation, key rotation, session removal by `sid` |
| `SessionTicketStoreTests` | ticket store on Redis: round trip, renewal, expiry, unreadable entries, removal by `sid` |
| `UserSyncServiceTests` | user synchronization decisions (unit) |
| `ClusterAddressConfigFilterTests` | cluster addresses from the configuration (unit) |

## Pitfalls

- A route without `Gateway.RequireCsrf` reached by the browser with its cookie is open to CSRF.
- A `QUERY` endpoint that changes state escapes the CSRF check.
- Changing the realm file has no effect on an existing Keycloak data volume: the realm is only imported once.
  Delete the volume, or change the client in the admin console.
- The Keycloak container reaches the Gateway through the Aspire network, not `localhost`. A back-channel logout that
  never arrives shows `Failed to send backchannel logout request` in the Keycloak logs.
