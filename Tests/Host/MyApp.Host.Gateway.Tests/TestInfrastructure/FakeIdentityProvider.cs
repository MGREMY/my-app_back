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
/// Stands for Keycloak, without network: it is the OIDC configuration manager of the Gateway (metadata and signing
/// keys, for the OIDC and JWT bearer schemes) and the handler of its <c>keycloak</c> HTTP client (token endpoint).
/// It also signs the tokens the tests send (Bearer tokens, logout tokens).
/// </summary>
/// <remarks>
/// Shared by the tests of the collection: <see cref="Reset" /> restores the initial key and token endpoint.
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

    private readonly Lock _lock = new();
    private readonly List<TokenEndpointRequest> _tokenRequests = [];
    private Func<TokenEndpointRequest, Task<HttpResponseMessage>> _tokenEndpoint = null!;
    private SecurityKey _publishedKey = null!;
    private SecurityKey? _rotatedKey;
    private OpenIdConnectConfiguration _configuration = null!;

    public FakeIdentityProvider()
    {
        Reset();
    }

    /// <summary>The key of the published metadata: tokens signed with it are valid.</summary>
    public SecurityKey SigningKey => _publishedKey;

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
            _rotatedKey = null;
            Publish(CreateKey("key-1"));
            _tokenEndpoint = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotImplemented));
        }
    }

    /// <summary>
    /// Keycloak rotates its keys: the returned key signs the new tokens, but the Gateway only knows it once it
    /// refreshes its metadata (<see cref="RequestRefresh" />).
    /// </summary>
    public SecurityKey RotateKeys()
    {
        lock (_lock)
            return _rotatedKey = CreateKey("key-2");
    }

    /// <summary>A valid key of nobody: tokens signed with it are forged.</summary>
    public static SecurityKey CreateUnknownKey()
    {
        return CreateKey("unknown");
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

    public void RequestRefresh()
    {
        lock (_lock)
        {
            if (_rotatedKey is not null)
                Publish(_rotatedKey);
            _rotatedKey = null;
        }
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

    private void Publish(SecurityKey key)
    {
        _publishedKey = key;
        _configuration = new OpenIdConnectConfiguration
        {
            Issuer = Issuer,
            AuthorizationEndpoint = AuthorizationEndpoint,
            TokenEndpoint = TokenEndpoint,
            EndSessionEndpoint = EndSessionEndpoint,
        };
        _configuration.SigningKeys.Add(key);
    }

    private static SecurityKey CreateKey(string keyId)
    {
        return new RsaSecurityKey(RSA.Create(2048)) { KeyId = keyId };
    }

    private sealed class TokenEndpointHandler(FakeIdentityProvider provider) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.ToString() != TokenEndpoint)
                return new HttpResponseMessage(HttpStatusCode.NotFound);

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
