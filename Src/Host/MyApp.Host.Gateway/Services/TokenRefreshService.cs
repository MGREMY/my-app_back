using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.Configuration;

namespace MyApp.Host.Gateway.Services;

internal sealed record RefreshedTokens(
    string AccessToken,
    string RefreshToken,
    string? IdToken,
    DateTimeOffset ExpiresAt);

internal sealed record RefreshRejected;

internal sealed record RefreshUnavailable;

internal union RefreshResult(RefreshedTokens, RefreshRejected, RefreshUnavailable);

/// <summary>
/// Refreshes the access token of a cookie session when it is about to expire, on any request authenticated by
/// the cookie, before the proxy. ASP.NET Core stores the tokens (<c>SaveTokens</c>) but never renews them.
/// </summary>
public sealed partial class TokenRefreshService
{
    private readonly ConcurrentDictionary<string, Lazy<Task<RefreshResult>>> _inFlight = new();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<OpenIdConnectOptions> _oidcOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TokenRefreshService> _logger;

    public TokenRefreshService(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
        TimeProvider timeProvider,
        ILogger<TokenRefreshService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _oidcOptions = oidcOptions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var properties = context.Properties;
        var now = _timeProvider.GetUtcNow();

        if (!DateTimeOffset.TryParse(
                input: properties.GetTokenValue(GatewayConstant.Tokens.ExpiresAt),
                formatProvider: CultureInfo.InvariantCulture,
                styles: DateTimeStyles.RoundtripKind,
                result: out var expiresAt)
            || properties.GetTokenValue(GatewayConstant.Tokens.RefreshToken) is not { } refreshToken)
        {
            // a session without tokens cannot call the API
            await RejectAsync(context);
            return;
        }

        if (expiresAt - now > GatewayConstant.Tokens.RefreshSkew) return;

        switch (await RefreshOnceAsync(refreshToken))
        {
            case RefreshedTokens tokens:
                properties.UpdateTokenValue(GatewayConstant.Tokens.AccessToken, tokens.AccessToken);
                properties.UpdateTokenValue(GatewayConstant.Tokens.RefreshToken, tokens.RefreshToken);
                properties.UpdateTokenValue(
                    tokenName: GatewayConstant.Tokens.ExpiresAt,
                    tokenValue: tokens.ExpiresAt.ToString("o", CultureInfo.InvariantCulture));

                if (tokens.IdToken is { } idToken)
                    properties.UpdateTokenValue(
                        tokenName: GatewayConstant.Tokens.IdToken,
                        tokenValue: idToken);

                context.ShouldRenew = true;
                break;
            case RefreshRejected:
                await RejectAsync(context);
                break;
            case RefreshUnavailable when expiresAt <= _timeProvider.GetUtcNow():
                context.HttpContext.Items[GatewayConstant.Items.TokenUnavailable] = true;
                break;
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private async Task<RefreshResult> RefreshOnceAsync(string refreshToken)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
        var refresh = _inFlight.GetOrAdd(key, _ => new Lazy<Task<RefreshResult>>(() => RefreshAsync(refreshToken)));

        try
        {
            return await refresh.Value;
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<RefreshResult>>>(key, refresh));
        }
    }

    private async Task<RefreshResult> RefreshAsync(string refreshToken)
    {
        var oidc = _oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);

        if (oidc.ConfigurationManager is null)
            throw new InvalidConfigurationException(
                "OpenIdConnect configuration manager must not be null at this point.");

        try
        {
            var configuration = await oidc.ConfigurationManager.GetConfigurationAsync(CancellationToken.None);
            var httpClient = _httpClientFactory.CreateClient(GatewayConstant.HttpClients.Keycloak);

            using var response = await httpClient.PostAsync(
                requestUri: configuration.TokenEndpoint,
                content: new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refreshToken,
                    ["client_id"] = oidc.ClientId!,
                    ["client_secret"] = oidc.ClientSecret!,
                }));

            if (response.IsSuccessStatusCode
                && await response.Content.ReadFromJsonAsync<TokenResponse>() is { AccessToken: { } accessToken } body)
            {
                return new RefreshedTokens(
                    AccessToken: accessToken,
                    RefreshToken: body.RefreshToken ?? refreshToken,
                    IdToken: body.IdToken,
                    ExpiresAt: ExpiresIn(body.ExpiresIn, accessToken));
            }

            if (response.StatusCode is HttpStatusCode.BadRequest
                && await response.Content.ReadFromJsonAsync<TokenError>() is { Error: "invalid_grant" })
            {
                LogTokenRefreshRejectedByTheIdentityProviderStatusCode(response.StatusCode);
                return new RefreshRejected();
            }

            LogTokenRefreshFailedByTheIdentityProviderStatusCode(response.StatusCode);
            return new RefreshUnavailable();
        }
        catch (Exception e) when (e is HttpRequestException
                                      or TaskCanceledException
                                      or InvalidOperationException
                                      or JsonException)
        {
            LogTokenRefreshFailedByTheIdentityProviderUnreachable(e);
            return new RefreshUnavailable();
        }
    }

    private DateTimeOffset ExpiresIn(int expiresIn, string accessToken)
    {
        if (expiresIn > 0) return _timeProvider.GetUtcNow().AddSeconds(expiresIn);

        try
        {
            return new DateTimeOffset(new JsonWebToken(accessToken).ValidTo, TimeSpan.Zero);
        }
        catch (ArgumentException)
        {
            return _timeProvider.GetUtcNow();
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")]
        string? AccessToken,
        [property: JsonPropertyName("refresh_token")]
        string? RefreshToken,
        [property: JsonPropertyName("id_token")]
        string? IdToken,
        [property: JsonPropertyName("expires_in")]
        int ExpiresIn);

    private sealed record TokenError([property: JsonPropertyName("error")] string? Error);
}