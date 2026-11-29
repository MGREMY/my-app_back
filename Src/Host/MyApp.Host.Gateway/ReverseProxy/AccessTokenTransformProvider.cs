using System.Net.Http.Headers;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace MyApp.Host.Gateway.ReverseProxy;

/// <summary>
/// Never forwards the session cookie to a backend; on the routes with <see cref="GatewayConstant.Metadata.AttachToken" />,
/// sends the session access token as Bearer. A client that sent its own Bearer keeps it (identities never mixed).
/// </summary>
public sealed class AccessTokenTransformProvider : ITransformProvider
{
    private readonly IOptionsMonitor<CookieAuthenticationOptions> _cookieOptions;
    private readonly IOptions<AntiforgeryOptions> _antiforgeryOptions;

    public AccessTokenTransformProvider(
        IOptionsMonitor<CookieAuthenticationOptions> cookieOptions,
        IOptions<AntiforgeryOptions> antiforgeryOptions)
    {
        _cookieOptions = cookieOptions;
        _antiforgeryOptions = antiforgeryOptions;
    }

    public void ValidateRoute(TransformRouteValidationContext context)
    {
    }

    public void ValidateCluster(TransformClusterValidationContext context)
    {
    }

    public void Apply(TransformBuilderContext context)
    {
        var sessionCookie = _cookieOptions.Get(CookieAuthenticationDefaults.AuthenticationScheme).Cookie.Name!;
        var antiforgeryCookie = _antiforgeryOptions.Value.Cookie.Name!;
        var removed = new HashSet<string>(StringComparer.Ordinal)
            { sessionCookie, antiforgeryCookie, GatewayConstant.Cookies.CsrfToken };

        context.AddRequestTransform(transform =>
        {
            RemoveCookie(transform.ProxyRequest, removed);
            transform.ProxyRequest.Headers.Remove(GatewayConstant.Csrf.HeaderName);
            return ValueTask.CompletedTask;
        });

        if (context.Route.Metadata?.ContainsKey(GatewayConstant.Metadata.AttachToken) is not true) return;

        context.AddRequestTransform(transform =>
        {
            if (transform.ProxyRequest.Headers.Authorization is { Scheme: var scheme }
                && scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.CompletedTask;
            }

            transform.ProxyRequest.Headers.Authorization = null;
            // Result of UserAuthentication, after OnValidatePrincipal: already the refresh token, no second authentication.
            var result = transform.HttpContext.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult;

            if (result?.Properties?.GetTokenValue(GatewayConstant.Tokens.AccessToken) is { } token)
                transform.ProxyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            return ValueTask.CompletedTask;
        });
    }

    private static void RemoveCookie(HttpRequestMessage request, HashSet<string> names)
    {
        if (!request.Headers.TryGetValues(HeaderNames.Cookie, out var values)) return;

        var kept = values.SelectMany(x => x.Split(
                separator: ';',
                options: StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(x => x.IndexOf('=') is var i and > 0 && !names.Contains(x[..i]))
            .ToArray();

        request.Headers.Remove(HeaderNames.Cookie);
        if (kept is not [])
            request.Headers.TryAddWithoutValidation(HeaderNames.Cookie, string.Join("; ", kept));
    }
}