namespace MyApp.Host.Gateway;

public static class GatewayConstant
{
    public const string ReverseProxyConfigPath = "Config/reverse-proxy.json";
    public const string FrontHomePath = "/app/";
    public const string AccountUnavailablePath = "/app/account-unavailable";
    public const string ApiPathPrefix = "/api";

    public static class Cookies
    {
        // "__Host-" is dropped by the browser without Secure: name and policy change together
        public const string Session = "__Host-bff";
        public const string SessionDevelopment = "bff";

        public const string CsrfToken = "XSRF-TOKEN";
        public const string Antiforgery = "__Host-bff-af";
        public const string AntiforgeryDevelopment = "bff-af";
    }

    public static class Cache
    {
        public const string Sessions = "gateway-sessions";
        public const string SessionsKeyPrefix = "gateway:sessions:";
        public const string DataProtectionKeys = "gateway:dataprotection-keys";
    }

    public static class Claims
    {
        public const string Subject = "sub";
        public const string SessionId = "sid";
        public const string Name = "preferred_username";
        public const string Email = "email";
        public const string Roles = "roles";
    }

    public static class Schemes
    {
        /// <summary>
        /// Default scheme: Bearer header present → JwtBearer, otherwise → session cookie.
        /// </summary>
        public const string Selector = "selector";
    }

    public static class Clusters
    {
        public const string Back = "back";
        public const string Front = "front";
    }

    public static class HttpClients
    {
        public const string Back = "back";
        public const string Keycloak = "keycloak";
    }

    public static class Api
    {
        public const string SyncUserPath = "auth/sync-user";
    }

    public static class Tokens
    {
        public const string AccessToken = "access_token";
        public const string RefreshToken = "refresh_token";
        public const string IdToken = "id_token";
        public const string ExpiresAt = "expires_at";

        /// <summary>
        /// Refresh this long before expiry, so a token never expires on its way to the API.
        /// </summary>
        public static readonly TimeSpan RefreshSkew = TimeSpan.FromSeconds(60);
    }

    public static class Metadata
    {
        /// <summary>
        /// YARP route metadata: attach the session access token to the proxied request.
        /// </summary>
        public const string AttachToken = "Gateway.AttachToken";

        /// <summary>
        /// YARP route metadata: unsafe methods require a valid antiforgery token (cookie sessions only).
        /// </summary>
        public const string RequireCsrf = "Gateway.RequireCsrf";
    }

    public static class Items
    {
        /// <summary>
        /// Set when the token is expired and Keycloak could not refresh it: the proxy answers 502.
        /// </summary>
        public const string TokenUnavailable = "Gateway.TokenUnavailable";
    }

    public static class Csrf
    {
        public const string HeaderName = "X-XSRF-TOKEN";
        public const string InvalidCode = "csrf_token_invalid";
    }
}