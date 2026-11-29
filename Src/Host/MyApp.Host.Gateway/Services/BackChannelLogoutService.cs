using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.Configuration;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using MyApp.Host.Gateway.Sessions;

namespace MyApp.Host.Gateway.Services;

/// <summary>
/// OIDC back-channel logout: validates the logout token sent by Keycloak and removes the session of its sid.
/// </summary>
public sealed partial class BackChannelLogoutService
{
    private const string BackChannelLogoutEvent = "http://schemas.openid.net/event/backchannel-logout";

    private readonly JsonWebTokenHandler _jwtHandler = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly IOptionsMonitor<OpenIdConnectOptions> _oidcOptions;
    private readonly SessionTicketStore _ticketStore;
    private readonly TimeProvider _timeProvider;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<BackChannelLogoutService> _logger;

    private (OpenIdConnectConfiguration Configuration, DateTimeOffset FetchedAt)? _fresh;

    public BackChannelLogoutService(
        IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
        SessionTicketStore ticketStore,
        TimeProvider timeProvider,
        IHttpClientFactory httpClientFactory,
        ILogger<BackChannelLogoutService> logger)
    {
        _oidcOptions = oidcOptions;
        _ticketStore = ticketStore;
        _timeProvider = timeProvider;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<bool> LogoutAsync(string logoutToken, CancellationToken ct = default)
    {
        var oidc = _oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);

        if (oidc.ConfigurationManager is null)
            throw new InvalidOperationException(
                "OpenIdConnect configuration manager must not be null at this point.");

        var result = await ValidateAsync(oidc, logoutToken, await oidc.ConfigurationManager.GetConfigurationAsync(ct));
        if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Keys rotate since the metadata was cached: refresh once and retry (JwtBearer does the same)
            // oidc.ConfigurationManager can not be null (checked and thrown if so in ValidateAsync call)
            result = await ValidateAsync(oidc, logoutToken, await FetchFreshConfigurationAsync(oidc, ct));
        }

        if (!result.IsValid || result.SecurityToken is not JsonWebToken token)
        {
            LogInvalidTokenReceivedFromBackChannelLogout(result.Exception);
            return false;
        }

        if (!token.TryGetPayloadValue<JsonElement>("events", out var events)
            || events.ValueKind is not JsonValueKind.Object
            || !events.TryGetProperty(BackChannelLogoutEvent, out var _)
            || token.TryGetPayloadValue<string>("nonce", out _)
            || !token.TryGetPayloadValue<string>(GatewayConstant.Claims.SessionId, out var sid)
            || string.IsNullOrWhiteSpace(sid))
        {
            LogInvalidClaimsReceivedFromBackChannelLogout();
            return false;
        }

        await _ticketStore.RemoveBySidAsync(sid, ct);
        LogSessionRemovedFromBackChannelLogout(sid);

        return true;
    }

    private async Task<TokenValidationResult> ValidateAsync(
        OpenIdConnectOptions oidc,
        string logoutToken,
        OpenIdConnectConfiguration configuration)
    {
        return await _jwtHandler.ValidateTokenAsync(logoutToken, new TokenValidationParameters
        {
            ValidIssuer = configuration.Issuer,
            ValidAudience = oidc.ClientId,
            IssuerSigningKeys = configuration.SigningKeys,
            // A logout token may have no exp (spec): validated when present
            RequireExpirationTime = false,
            ClockSkew = TimeSpan.FromMinutes(1),
        });
    }

    private async Task<OpenIdConnectConfiguration> FetchFreshConfigurationAsync(
        OpenIdConnectOptions oidc,
        CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);

        try
        {
            // At most one direct fetch every 30 seconds: a forged kid must not hammer OIDC provider
            if (_fresh is { } fresh
                && _timeProvider.GetUtcNow() - fresh.FetchedAt < TimeSpan.FromSeconds(30))
                return fresh.Configuration;

            var httpClient = _httpClientFactory.CreateClient(GatewayConstant.HttpClients.Keycloak);
            var retriever = new HttpDocumentRetriever(httpClient) { RequireHttps = oidc.RequireHttpsMetadata };
            var configuration = await OpenIdConnectConfigurationRetriever.GetAsync(
                address: $"{oidc.Authority!.TrimEnd('/')}/.well-known/openid-configuration",
                retriever: retriever,
                cancel: ct);

            _fresh = (configuration, _timeProvider.GetUtcNow());
            // the shared cache catches up in the background
            oidc.ConfigurationManager!.RequestRefresh();

            return configuration;
        }
        finally
        {
            _refreshLock.Release();
        }
    }
}