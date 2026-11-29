using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>
/// Who calls the Gateway, and how: tests express an intent (a browser with a session, a Bearer client, a navigation)
/// and never build cookies or headers themselves.
/// </summary>
public static class GatewayClientExtensions
{
    public static readonly HttpMethod Query = new("QUERY");

    extension(HttpClient client)
    {
        /// <summary>The client becomes a browser signed in with <paramref name="session" /> (its cookie is kept).</summary>
        public async Task<HttpClient> WithSessionAsync(TestSession session, CancellationToken ct = default)
        {
            using var response = await client.PostAsJsonAsync(GatewayFactory.SignInPath, session, ct);
            response.EnsureSuccessStatusCode();

            return client;
        }

        /// <summary>
        /// Gets the CSRF token from <c>GET /bff/user</c> and sends it back like the front does: the readable
        /// <c>XSRF-TOKEN</c> cookie copied into the <c>X-XSRF-TOKEN</c> header.
        /// </summary>
        public async Task<HttpClient> WithCsrfTokenAsync(CancellationToken ct = default)
        {
            using var response = await client.GetAsync("/bff/user", ct);
            response.EnsureSuccessStatusCode();

            var token = SetCookie(response, GatewayConstant.Cookies.CsrfToken)
                        ?? throw new InvalidOperationException($"No {GatewayConstant.Cookies.CsrfToken} cookie issued.");

            return client.WithCsrfHeader(Uri.UnescapeDataString(token));
        }

        public HttpClient WithCsrfHeader(string token)
        {
            client.DefaultRequestHeaders.Remove(GatewayConstant.Csrf.HeaderName);
            client.DefaultRequestHeaders.Add(GatewayConstant.Csrf.HeaderName, token);

            return client;
        }

        /// <summary>A non-browser client sending its own token.</summary>
        public HttpClient WithBearer(string token)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            return client;
        }

        /// <summary>The requests are top-level browser navigations (address bar, link), not fetch calls.</summary>
        public HttpClient AsNavigation()
        {
            client.DefaultRequestHeaders.Remove("Sec-Fetch-Mode");
            client.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "navigate");

            return client;
        }
    }

    /// <summary>Value of the cookie <paramref name="name" /> set by <paramref name="response" />, if any.</summary>
    public static string? SetCookie(HttpResponseMessage response, string name)
    {
        return SetCookieHeader(response, name)?.Split(';')[0].Split('=', 2)[1];
    }

    /// <summary>The whole <c>Set-Cookie</c> header (attributes included) of the cookie <paramref name="name" />.</summary>
    public static string? SetCookieHeader(HttpResponseMessage response, string name)
    {
        return response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(x => x.StartsWith($"{name}=", StringComparison.Ordinal))
            : null;
    }
}
