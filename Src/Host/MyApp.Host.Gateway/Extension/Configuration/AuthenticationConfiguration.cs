using System.Net.Mime;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace MyApp.Host.Gateway.Extension.Configuration;

public static class AuthenticationConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppAuthentication()
        {
            var isDevelopment = builder.Environment.IsDevelopment();
            var securePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

            builder.Services
                .AddAuthentication(options =>
                {
                    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                    options.DefaultSignOutScheme = OpenIdConnectDefaults.AuthenticationScheme;
                })
                .AddCookie(options =>
                {
                    options.Cookie.Name = isDevelopment
                        ? GatewayConstant.Cookies.SessionDevelopment
                        : GatewayConstant.Cookies.Session;
                    options.Cookie.SecurePolicy = securePolicy;
                    options.Cookie.HttpOnly = true;
                    // not Strict: the cookie would be missing on the return from Keycloak
                    options.Cookie.SameSite = SameSiteMode.Lax;
                    options.SlidingExpiration = true;
                })
                .AddOpenIdConnect(options =>
                {
                    options.RequireHttpsMetadata = !isDevelopment;
                    options.ResponseType = OpenIdConnectResponseType.Code;
                    // GET callback: SameSite=Lax is enough over http
                    options.ResponseMode = OpenIdConnectResponseMode.Query;
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters.NameClaimType = GatewayConstant.Claims.Name;
                    options.TokenValidationParameters.RoleClaimType = GatewayConstant.Claims.Roles;
                    options.SignedOutRedirectUri = GatewayConstant.FrontHomePath;
                    options.CorrelationCookie.SameSite = options.NonceCookie.SameSite = SameSiteMode.Lax;
                    options.CorrelationCookie.SecurePolicy = options.NonceCookie.SecurePolicy = securePolicy;
                    options.SaveTokens = true;

                    // Browser navigation: redirect to keycloak. Anything else (fetch, XHR, JS chunks): 401.
                    options.Events.OnRedirectToIdentityProvider = context =>
                    {
                        if (context.Request.Path.StartsWithSegments(GatewayConstant.ApiPathPrefix)
                            || !IsNavigation(context.Request))
                        {
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                            context.HandleResponse();
                        }

                        return Task.CompletedTask;
                    };
                });

            builder.Services
                .AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
                .Configure<ITicketStore, IOptions<GatewayOption>>((options, store, gatewayOptions) =>
                {
                    options.SessionStore = store;
                    options.ExpireTimeSpan = gatewayOptions.Value.Session.IdleTimeout;
                });

            builder.Services
                .AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
                .Configure<IOptions<GatewayOption>>((options, gatewayOptions) =>
                {
                    var auth = gatewayOptions.Value.Auth;

                    options.Authority = auth.Authority;
                    options.ClientId = auth.ClientId;
                    options.ClientSecret = auth.ClientSecret;

                    options.Scope.Clear();
                    foreach (var scope in auth.Scopes)
                        options.Scope.Add(scope);
                });

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppAuthentication()
        {
            app.UseAuthentication();

            return app;
        }
    }

    private static bool IsNavigation(HttpRequest request) =>
        request.Headers["Sec-Fetch-Mode"] == "navigate"
        || (!request.Headers.ContainsKey("Sec-Fetch-Mode")
            && request.Headers.Accept.ToString().Contains(MediaTypeNames.Text.Html));
}