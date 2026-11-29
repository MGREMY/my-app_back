using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>
/// A browser session as the OIDC login leaves it: the claims of the ID token and the tokens saved by the handler.
/// Created through <see cref="GatewayFactory.SignInPath" />, so tests do not depend on the login round trip with
/// Keycloak (covered by its own tests).
/// </summary>
/// <param name="Sub">User id (<c>sub</c>).</param>
/// <param name="Sid">Keycloak session id (<c>sid</c>), used by the back-channel logout.</param>
/// <param name="UserName">The <c>preferred_username</c> claim.</param>
/// <param name="Email">The <c>email</c> claim.</param>
/// <param name="Roles">The <c>roles</c> claims.</param>
/// <param name="AccessToken">Access token sent to the API.</param>
/// <param name="RefreshToken">Refresh token, <c>null</c> for a session without one.</param>
/// <param name="ExpiresAt">Expiry of the access token.</param>
public sealed record TestSession(
    string Sub,
    string Sid,
    string UserName,
    string Email,
    string[] Roles,
    string AccessToken,
    string? RefreshToken,
    DateTimeOffset ExpiresAt)
{
    /// <summary>A new session, unique sub and sid, whose access token is valid for one hour.</summary>
    public static TestSession Create(string[]? roles = null)
    {
        var id = Guid.NewGuid().ToString("N");

        return new TestSession(
            Sub: $"sub-{id}",
            Sid: $"sid-{id}",
            UserName: $"user-{id[..8]}",
            Email: $"{id[..8]}@example.test",
            Roles: roles ?? ["user"],
            AccessToken: $"access-{id}",
            RefreshToken: $"refresh-{id}",
            ExpiresAt: DateTimeOffset.UtcNow.AddHours(1));
    }

    /// <summary>The same session, whose access token expires in <paramref name="delay" /> (negative: expired).</summary>
    public TestSession ExpiringIn(TimeSpan delay)
    {
        return this with { ExpiresAt = DateTimeOffset.UtcNow.Add(delay) };
    }

    internal async Task SignInAsync(HttpContext context)
    {
        Claim[] claims =
        [
            new(GatewayConstant.Claims.Subject, Sub),
            new(GatewayConstant.Claims.SessionId, Sid),
            new(GatewayConstant.Claims.Name, UserName),
            new(GatewayConstant.Claims.Email, Email),
            .. Roles.Select(x => new Claim(GatewayConstant.Claims.Roles, x)),
        ];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            claims, "test", GatewayConstant.Claims.Name, GatewayConstant.Claims.Roles));

        var properties = new AuthenticationProperties();
        properties.StoreTokens([
            new AuthenticationToken { Name = GatewayConstant.Tokens.AccessToken, Value = AccessToken },
            new AuthenticationToken { Name = GatewayConstant.Tokens.IdToken, Value = $"id-token-of-{Sub}" },
            new AuthenticationToken
            {
                Name = GatewayConstant.Tokens.ExpiresAt,
                Value = ExpiresAt.ToString("o", CultureInfo.InvariantCulture)
            },
            .. RefreshToken is null
                ? Array.Empty<AuthenticationToken>()
                : [new AuthenticationToken { Name = GatewayConstant.Tokens.RefreshToken, Value = RefreshToken }],
        ]);

        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, properties);
    }
}
