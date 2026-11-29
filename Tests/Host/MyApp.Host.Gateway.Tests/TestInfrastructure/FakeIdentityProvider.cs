using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>A request received by the token endpoint of <see cref="FakeIdentityProvider" />.</summary>
/// <param name="Form">Form fields of the request.</param>
public sealed record TokenEndpointRequest(IReadOnlyDictionary<string, string> Form);

/// <summary>
/// Stands for Keycloak, without network: it is the OIDC configuration manager of the Gateway (the cached metadata and
/// signing keys, for the OIDC and JWT bearer schemes) and the handler of its <c>keycloak</c> HTTP client (discovery
/// document, JWKS and token endpoints). It also signs the tokens the tests send (Bearer tokens, logout tokens).
/// </summary>
/// <remarks>
/// Like the IdentityModel configuration manager since 8.x, <see cref="RequestRefresh" /> does not update the cached
/// metadata before the next read: only a direct fetch of the discovery document sees rotated keys.
/// Shared by the tests of the collection: <see cref="Reset" /> restores the initial key and token endpoint. The keys
/// are created once, so metadata fetched by an earlier test stays consistent.
/// </remarks>
public sealed class FakeIdentityProvider : IConfigurationManager<OpenIdConnectConfiguration>
{
    public const string Issuer = "https://keycloak.test/realms/test";
    public const string ClientId = "myApp-bff";
    public const string ClientSecret = "test-client-secret";
    public const string ApiAudience = "myApp-back";
    public const string AuthorizationEndpoint = $"{Issuer}/protocol/openid-connect/auth";
    public const string TokenEndpoint = $"{Issuer}/protocol/openid-connect/token";
    public const string EndSessionEndpoint = $"{Issuer}/protocol/openid-connect/logout";
    public const string DiscoveryEndpoint = $"{Issuer}/.well-known/openid-configuration";
    public const string JwksEndpoint = $"{Issuer}/protocol/openid-connect/certs";

    private readonly Lock _lock = new();
    private readonly List<TokenEndpointRequest> _tokenRequests = [];
    private Func<TokenEndpointRequest, Task<HttpResponseMessage>> _tokenEndpoint = null!;
    private readonly RsaSecurityKey _initialKey = CreateKey("key-1");
    private readonly RsaSecurityKey _rotatedKey = CreateKey("key-2");
    private RsaSecurityKey _currentKey = null!;
    private OpenIdConnectConfiguration _configuration = null!;

    public FakeIdentityProvider()
    {
        Reset();
    }

    /// <summary>The key Keycloak currently signs with.</summary>
    public SecurityKey SigningKey => _currentKey;

    public IReadOnlyList<TokenEndpointRequest> TokenRequests
    {
        get
        {
            lock (_lock)
                return [.. _tokenRequests];
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _tokenRequests.Clear();
            _currentKey = _initialKey;
            _configuration = Configuration(_initialKey);
            _tokenEndpoint = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotImplemented));
        }
    }

    /// <summary>
    /// Keycloak rotates its keys: the returned key signs the new tokens and is served by the JWKS endpoint, while the
    /// cached metadata of the Gateway still holds the old key.
    /// </summary>
    public SecurityKey RotateKeys()
    {
        lock (_lock)
            return _currentKey = _rotatedKey;
    }

    /// <summary>
    /// A key of nobody, with the id of the published key: tokens signed with it are forged. Same id on purpose: the
    /// signature is invalid, the key is not missing, so the Gateway does not fetch the metadata again.
    /// </summary>
    public SecurityKey CreateForgedKey()
    {
        return CreateKey(_initialKey.KeyId);
    }

    // ---- Token endpoint -------------------------------------------------------------------------------------------

    /// <summary>The refresh succeeds with new tokens, after <paramref name="delay" /> if given.</summary>
    public void RefreshReturns(string accessToken, string refreshToken, int expiresIn = 300, TimeSpan delay = default)
    {
        _tokenEndpoint = async _ =>
        {
            await Task.Delay(delay);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new Dictionary<string, object>
                {
                    ["access_token"] = accessToken,
                    ["refresh_token"] = refreshToken,
                    ["expires_in"] = expiresIn,
                    ["token_type"] = "Bearer",
                })
            };
        };
    }

    /// <summary>The token endpoint answers <paramref name="status" /> with an OAuth error.</summary>
    public void RefreshFails(HttpStatusCode status, string error)
    {
        _tokenEndpoint = _ => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = JsonContent.Create(new Dictionary<string, string> { ["error"] = error })
        });
    }

    /// <summary>Keycloak cannot be reached.</summary>
    public void RefreshUnreachable()
    {
        _tokenEndpoint = _ => throw new HttpRequestException("Connection refused (test)");
    }

    public HttpMessageHandler CreateHandler()
    {
        return new TokenEndpointHandler(this);
    }

    // ---- Tokens ---------------------------------------------------------------------------------------------------

    /// <summary>An access token for the API, as Keycloak issues them to the Bearer clients.</summary>
    public string CreateAccessToken(
        string sub,
        string userName = "user",
        string[]? roles = null,
        string audience = ApiAudience,
        DateTime? expires = null)
    {
        return CreateToken(audience, new Dictionary<string, object>
        {
            ["sub"] = sub,
            ["preferred_username"] = userName,
            ["roles"] = roles ?? [],
        }, expires: expires);
    }

    /// <summary>A back-channel logout token for the Gateway client. Every part can be changed to make it invalid.</summary>
    public string CreateLogoutToken(
        string? sid,
        string audience = ClientId,
        SecurityKey? key = null,
        bool withEvent = true,
        string? nonce = null)
    {
        var claims = new Dictionary<string, object> { ["sub"] = "user", ["jti"] = Guid.NewGuid().ToString() };
        if (sid is not null)
            claims["sid"] = sid;
        if (withEvent)
            claims["events"] = new Dictionary<string, object>
                { ["http://schemas.openid.net/event/backchannel-logout"] = new Dictionary<string, object>() };
        if (nonce is not null)
            claims["nonce"] = nonce;

        return CreateToken(audience, claims, key);
    }

    // ---- IConfigurationManager ------------------------------------------------------------------------------------

    public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
    {
        lock (_lock)
            return Task.FromResult(_configuration);
    }

    /// <summary>Non-blocking, like the real manager: the metadata returned next is still the cached one.</summary>
    public void RequestRefresh()
    {
    }

    private string CreateToken(
        string audience,
        Dictionary<string, object> claims,
        SecurityKey? key = null,
        DateTime? expires = null)
    {
        var now = DateTime.UtcNow;

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = now.AddMinutes(-10),
            NotBefore = now.AddMinutes(-10),
            Expires = expires ?? now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    private static OpenIdConnectConfiguration Configuration(SecurityKey key)
    {
        var configuration = new OpenIdConnectConfiguration
        {
            Issuer = Issuer,
            AuthorizationEndpoint = AuthorizationEndpoint,
            TokenEndpoint = TokenEndpoint,
            EndSessionEndpoint = EndSessionEndpoint,
        };
        configuration.SigningKeys.Add(key);

        return configuration;
    }

    private static RsaSecurityKey CreateKey(string keyId)
    {
        return new RsaSecurityKey(RSA.Create(2048)) { KeyId = keyId };
    }

    private HttpResponseMessage Discovery()
    {
        return Json(new Dictionary<string, object>
        {
            ["issuer"] = Issuer,
            ["authorization_endpoint"] = AuthorizationEndpoint,
            ["token_endpoint"] = TokenEndpoint,
            ["end_session_endpoint"] = EndSessionEndpoint,
            ["jwks_uri"] = JwksEndpoint,
        });
    }

    private HttpResponseMessage Jwks()
    {
        RsaSecurityKey key;
        lock (_lock)
            key = _currentKey;
        var parameters = key.Rsa.ExportParameters(includePrivateParameters: false);

        return Json(new Dictionary<string, object>
        {
            ["keys"] = new[]
            {
                new Dictionary<string, string>
                {
                    ["kty"] = "RSA",
                    ["use"] = "sig",
                    ["alg"] = "RS256",
                    ["kid"] = key.KeyId,
                    ["n"] = Base64UrlEncoder.Encode(parameters.Modulus),
                    ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
                },
            },
        });
    }

    private static HttpResponseMessage Json(object body)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }

    private sealed class TokenEndpointHandler(FakeIdentityProvider provider) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            switch (request.RequestUri?.ToString())
            {
                case DiscoveryEndpoint:
                    return provider.Discovery();
                case JwksEndpoint:
                    return provider.Jwks();
                case not TokenEndpoint:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            var form = await request.Content!.ReadAsStringAsync(ct);
            var received = new TokenEndpointRequest(form
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=', 2))
                .ToDictionary(x => Uri.UnescapeDataString(x[0]), x => Uri.UnescapeDataString(x[1].Replace('+', ' '))));

            Func<TokenEndpointRequest, Task<HttpResponseMessage>> respond;
            lock (provider._lock)
            {
                provider._tokenRequests.Add(received);
                respond = provider._tokenEndpoint;
            }

            return await respond(received);
        }
    }
}
