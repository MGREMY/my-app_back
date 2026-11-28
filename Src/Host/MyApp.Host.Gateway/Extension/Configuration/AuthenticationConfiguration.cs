using System.Net.Mime;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using MyApp.Host.Gateway.Services;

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
                    options.DefaultScheme = GatewayConstant.Schemes.Selector;
                    // The OIDC sign-in (signin-oidc) writes the session cookie, never resolved through the selector
                    options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                    options.DefaultSignOutScheme = OpenIdConnectDefaults.AuthenticationScheme;
                })
                // A browser never sens Authorization by itself: a Bearer means a non browser client, no cookie, no CSRF
                .AddPolicyScheme(GatewayConstant.Schemes.Selector, null, options =>
                {
                    options.ForwardDefaultSelector = context => IsBearer(context.Request)
                        ? JwtBearerDefaults.AuthenticationScheme
                        : CookieAuthenticationDefaults.AuthenticationScheme;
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

                    options.Events.OnValidatePrincipal = context =>
                        context.HttpContext.RequestServices
                            .GetRequiredService<TokenRefreshService>().ValidateAsync(context);

                    options.Events.OnSigningOut = context =>
                    {
                        var http = context.HttpContext;
                        var antiforgeryCookie = http.RequestServices.GetRequiredService<IOptions<AntiforgeryOptions>>()
                            .Value.Cookie.Name!;

                        // Same attribute as when written : "__Host-" cookie is only deleted with Secure and Path = /
                        var cookieOptions = new CookieOptions
                        {
                            Path = "/",
                            Secure = !isDevelopment || http.Request.IsHttps,
                            SameSite = SameSiteMode.Strict
                        };
                        http.Response.Cookies.Delete(GatewayConstant.Cookies.CsrfToken, cookieOptions);
                        http.Response.Cookies.Delete(antiforgeryCookie, cookieOptions);

                        return Task.CompletedTask;
                    };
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

                    options.Events.OnTokenValidated = context =>
                        context.HttpContext.RequestServices
                            .GetRequiredService<UserSyncService>().OnTokenValidatedAsync(context);
                })
                .AddJwtBearer(options =>
                {
                    options.RequireHttpsMetadata = !isDevelopment;
                    // same claims as the cookie principal (sub, roles...)
                    options.MapInboundClaims = false;
                });

            builder.Services
                .AddAntiforgery(options =>
                {
                    options.HeaderName = GatewayConstant.Csrf.HeaderName;
                    options.Cookie.Name = isDevelopment
                        ? GatewayConstant.Cookies.AntiforgeryDevelopment
                        : GatewayConstant.Cookies.Antiforgery;
                    options.Cookie.SecurePolicy = securePolicy;
                    options.Cookie.SameSite = SameSiteMode.Strict;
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

            builder.Services
                .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<GatewayOption>>((options, gatewayOptions) =>
                {
                    var auth = gatewayOptions.Value.Auth;

                    options.Authority = auth.Authority;
                    options.Audience = auth.Audience;
                    options.TokenValidationParameters.NameClaimType = GatewayConstant.Claims.Name;
                    options.TokenValidationParameters.RoleClaimType = GatewayConstant.Claims.Roles;
                });

            builder.Services
                .AddSingleton<TokenRefreshService>()
                .AddSingleton<UserSyncService>()
                .AddSingleton<BackChannelLogoutService>();

            builder.Services.AddHttpClient(
                name: GatewayConstant.HttpClients.Keycloak,
                configureClient: options => { options.Timeout = TimeSpan.FromSeconds(10); });
            builder.Services.AddHttpClient(GatewayConstant.HttpClients.Back)
                .ConfigureHttpClient((sp, client) =>
                {
                    var address = sp.GetRequiredService<IOptions<GatewayOption>>()
                        .Value.Clusters[GatewayConstant.Clusters.Back];

                    client.BaseAddress = new Uri(address.EndsWith('/') ? address : $"{address}/");
                    client.Timeout = TimeSpan.FromSeconds(10);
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

    public static bool IsBearer(HttpRequest request) =>
        request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    private static bool IsNavigation(HttpRequest request) =>
        request.Headers["Sec-Fetch-Mode"] == "navigate"
        || (!request.Headers.ContainsKey("Sec-Fetch-Mode")
            && request.Headers.Accept.ToString().Contains(MediaTypeNames.Text.Html));
}