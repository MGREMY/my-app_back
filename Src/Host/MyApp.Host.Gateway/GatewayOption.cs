namespace MyApp.Host.Gateway;

public sealed class GatewayOption
{
    public const string SectionKey = "Gateway";

    /// <summary>
    /// Address of each YARP cluster, by cluster id (<c>Gateway:Clusters:back</c>...).
    /// </summary>
    public Dictionary<string, string> Clusters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public GatewayHeaderOption ForwardedHeaders { get; set; } = new();
    public GatewayCacheOption Cache { get; set; } = new();
    public GatewayAuthOption Auth { get; set; } = new();
    public GatewaySessionOption Session { get; set; } = new();
}

public sealed class GatewayHeaderOption
{
    /// <summary>
    /// Networks of the proxies in front of the Gateway (load balancer), CIDR Loopback is always trusted.
    /// </summary>
    public string[] KnownNetworks { get; set; } = [];
}

public sealed class GatewayCacheOption
{
    /// <summary>
    /// Redis: sessions (L2 + backplane) and Data Protection keys.
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;
}

public sealed class GatewayAuthOption
{
    /// <summary>
    /// OIDC authority, e.g. <c>https://auth.example.com/realms/myApp</c>.
    /// </summary>
    public string Authority { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Secret of the confidential client: environment variable or docker secret only.
    /// </summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Never <c>offline_access</c>: offline tokens outlive the Keycloak session.
    /// </summary>
    public string[] Scopes { get; set; } = [];

    /// <summary>
    /// Audience required on the Bearer tokens of non-browsers clients (the API client, <c>myApp-back</c>.
    /// </summary>
    public string Audience { get; set; } = string.Empty;
}

public sealed class GatewaySessionOption
{
    /// <summary>
    /// Idle timeout of a session, aligned with the "SSO Session Idle" of Keycloak.
    /// </summary>
    public TimeSpan IdleTimeout { get; set; }
}