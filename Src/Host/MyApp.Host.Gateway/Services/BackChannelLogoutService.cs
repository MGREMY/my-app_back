using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.Configuration;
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
    private readonly IOptionsMonitor<OpenIdConnectOptions> _oidcOptions;
    private readonly SessionTicketStore _ticketStore;
    private readonly ILogger<BackChannelLogoutService> _logger;

    public BackChannelLogoutService(
        IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
        SessionTicketStore ticketStore,
        ILogger<BackChannelLogoutService> logger)
    {
        _oidcOptions = oidcOptions;
        _ticketStore = ticketStore;
        _logger = logger;
    }

    public async Task<bool> LogoutAsync(string logoutToken, CancellationToken ct = default)
    {
        var oidc = _oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);

        var result = await ValidateAsync(oidc, logoutToken, ct);
        if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Keys rotate since the metadata was cached: refresh once and retry (JwtBearer does the same)
            // oidc.ConfigurationManager can not be null (checked and thrown if so in ValidateAsync call)
            oidc.ConfigurationManager!.RequestRefresh();
            result = await ValidateAsync(oidc, logoutToken, ct);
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
        CancellationToken ct = default)
    {
        if (oidc.ConfigurationManager is null)
            throw new InvalidOperationException(
                "OpenIdConnect configuration manager must not be null at this point.");

        var configuration = await oidc.ConfigurationManager.GetConfigurationAsync(ct);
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
}