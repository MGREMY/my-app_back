using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols.Configuration;

namespace MyApp.Host.Gateway.Services;

/// <summary>
/// Creates the API user right after the login (addendum §8). On failure no session is created and the Keycloak
/// session is ended too, otherwise the next login would reconnect silently and fail the same way.
/// </summary>
public sealed partial class UserSyncService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<UserSyncService> _logger;

    public UserSyncService(
        IHttpClientFactory httpClientFactory,
        ILogger<UserSyncService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task OnTokenValidatedAsync(TokenValidatedContext context)
    {
        var ct = context.HttpContext.RequestAborted;

        if (context.TokenEndpointResponse?.AccessToken is { } accessToken && await SyncAsync(accessToken, ct))
            return;

        if (context.Options.ConfigurationManager is null)
            throw new InvalidConfigurationException(
                "OpenIdConnect configuration manager must not be null at this point.");

        var configuration = await context.Options.ConfigurationManager.GetConfigurationAsync(ct);
        var request = context.Request;

        context.Response.Redirect(QueryHelpers.AddQueryString(
            uri: configuration.EndSessionEndpoint,
            queryString: new Dictionary<string, string?>
            {
                ["id_token_hint"] = context.TokenEndpointResponse?.IdToken,
                ["post_logout_redirect_uri"] =
                    $"{request.Scheme}://{request.Host}{request.PathBase}{GatewayConstant.AccountUnavailablePath}",
            }));
        context.HandleResponse();
    }

    private async Task<bool> SyncAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, GatewayConstant.Api.SyncUserPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        try
        {
            var httpClient = _httpClientFactory.CreateClient(GatewayConstant.HttpClients.Back);
            using var response = await httpClient.SendAsync(request, ct);

            // 409: another first sync of the same user won the race, the user exists
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Conflict)
                return true;

            // 403 (user_already_deleted) is the expected refusal ; anything else is a bug or an outage
            if (response.StatusCode is HttpStatusCode.Forbidden)
                LogSyncUserRefusedTheLoginAsForbidden(response.StatusCode);
            else
                LogSyncUserRefusedTheLoginNotAsForbidden(response.StatusCode);

            return false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            LogSyncUserUnreachableLoginRefused(e);
            return false;
        }
    }
}