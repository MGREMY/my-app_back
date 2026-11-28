using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MyApp.Host.Gateway.Extension.Configuration;
using MyApp.Host.Gateway.Responses;
using MyApp.Host.Gateway.Services;

namespace MyApp.Host.Gateway.Endpoints;

public static class BffEndpoints
{
    extension(WebApplication app)
    {
        public WebApplication UseAppBffEndpoints()
        {
            var bff = app.MapGroup("bff");

            bff.MapGet("login", Login).AllowAnonymous();
            bff.MapGet("user", User).AllowAnonymous();
            bff.MapGet("logout", Logout).AllowAnonymous();
            bff.MapPost("backchannel", BackChannel).AllowAnonymous().DisableAntiforgery();

            return app;
        }

        private static Results<RedirectHttpResult, ChallengeHttpResult> Login(HttpContext context, string? returnUrl)
        {
            var target = IsLocalUrl(returnUrl) ? returnUrl : GatewayConstant.FrontHomePath;

            if (context.User.Identity?.IsAuthenticated is true)
            {
                return TypedResults.LocalRedirect(target);
            }

            return TypedResults.Challenge(
                properties: new AuthenticationProperties { RedirectUri = target },
                authenticationSchemes: [OpenIdConnectDefaults.AuthenticationScheme]);
        }

        private static Results<UnauthorizedHttpResult, Ok<BffUserResponse>> User(
            HttpContext context,
            IAntiforgery antiforgery,
            IHostEnvironment hostEnvironment)
        {
            if (context.User.Identity?.IsAuthenticated is not true)
                return TypedResults.Unauthorized();

            if (!AuthenticationConfiguration.IsBearer(context.Request))
            {
                // Bound to the current user: issued once the session exists, never at sign-in (HttpContext.User still anonymous there)
                var tokens = antiforgery.GetAndStoreTokens(context);
                context.Response.Cookies.Append(GatewayConstant.Cookies.CsrfToken, tokens.RequestToken!,
                    new CookieOptions
                    {
                        HttpOnly = false,
                        SameSite = SameSiteMode.Strict,
                        Path = "/",
                        Secure = !hostEnvironment.IsDevelopment() || context.Request.IsHttps,
                    });
            }

            var user = context.User;
            var sid = user.FindFirstValue(GatewayConstant.Claims.SessionId);

            return TypedResults.Ok(new BffUserResponse(
                Sub: user.FindFirstValue(GatewayConstant.Claims.Subject)!,
                Name: user.FindFirstValue(GatewayConstant.Claims.Name),
                Email: user.FindFirstValue(GatewayConstant.Claims.Email),
                Roles: [.. user.FindAll(GatewayConstant.Claims.Roles).Select(x => x.Value)],
                LogoutUrl: $"/bff/logout?sid={Uri.EscapeDataString(sid ?? string.Empty)}"));
        }

        private static Results<RedirectHttpResult, BadRequest, SignOutHttpResult> Logout(
            HttpContext context,
            string? sid)
        {
            if (context.User.Identity?.IsAuthenticated is not true)
                return TypedResults.LocalRedirect(GatewayConstant.FrontHomePath);

            if (sid is null || sid != context.User.FindFirstValue(GatewayConstant.Claims.SessionId))
                return TypedResults.BadRequest();

            return TypedResults.SignOut(
                properties: new AuthenticationProperties { RedirectUri = GatewayConstant.FrontHomePath },
                authenticationSchemes:
                [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
        }

        private static async Task<Results<Ok, BadRequest>> BackChannel(
            [FromForm(Name = "logout_token")] string logoutToken,
            BackChannelLogoutService logoutService,
            HttpContext context,
            CancellationToken ct = default)
        {
            context.Response.Headers.CacheControl = "no-cache, no-store";

            return await logoutService.LogoutAsync(logoutToken, ct)
                ? TypedResults.Ok()
                : TypedResults.BadRequest();
        }
    }

    private static bool IsLocalUrl([NotNullWhen(true)] string? url) =>
        url is ['/', ..] && !url.StartsWith("//") && !url.StartsWith("/\\");
}