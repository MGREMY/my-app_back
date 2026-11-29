using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using MyApp.Host.Gateway.Services;
using NSubstitute;

namespace MyApp.Host.Gateway.Tests.Services;

/// <remarks>
/// Unit level: the synchronization runs inside the OIDC callback, which HTTP cannot reach without a real login on
/// Keycloak. The API and the end session endpoint are replaced; the decision on each API answer is what is tested.
/// </remarks>
public sealed partial class UserSyncServiceTests
{
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public sealed class Unit
    {
        private const string EndSessionEndpoint = "https://keycloak.test/realms/test/protocol/openid-connect/logout";

        private readonly List<HttpRequestMessage> _apiRequests = [];
        private Func<HttpResponseMessage> _apiResponse = () => new HttpResponseMessage(HttpStatusCode.NoContent);

        [Theory]
        [InlineData(HttpStatusCode.NoContent)]
        [InlineData(HttpStatusCode.Conflict)]
        public async Task OnTokenValidated_UserSynchronized_LetsTheLoginGoOn(HttpStatusCode status)
        {
            _apiResponse = () => new HttpResponseMessage(status);
            var context = Context();

            await Service().OnTokenValidatedAsync(context);

            context.Result.ShouldBeNull();
            var request = _apiRequests.ShouldHaveSingleItem();
            request.Method.ShouldBe(HttpMethod.Post);
            request.RequestUri.ShouldBe(new Uri("http://api.test/auth/sync-user"));
            request.Headers.Authorization?.ToString().ShouldBe("Bearer the-access-token");
        }

        [Theory]
        [InlineData(HttpStatusCode.Forbidden)]
        [InlineData(HttpStatusCode.BadRequest)]
        [InlineData(HttpStatusCode.Unauthorized)]
        [InlineData(HttpStatusCode.InternalServerError)]
        public async Task OnTokenValidated_UserRefused_EndsTheKeycloakSessionToTheAccountUnavailablePage(
            HttpStatusCode status)
        {
            _apiResponse = () => new HttpResponseMessage(status);
            var context = Context();

            await Service().OnTokenValidatedAsync(context);

            ShouldEndTheKeycloakSession(context);
        }

        [Fact]
        public async Task OnTokenValidated_ApiUnreachable_EndsTheKeycloakSession()
        {
            _apiResponse = () => throw new HttpRequestException("Connection refused (test)");
            var context = Context();

            await Service().OnTokenValidatedAsync(context);

            ShouldEndTheKeycloakSession(context);
        }

        [Fact]
        public async Task OnTokenValidated_NoAccessToken_EndsTheKeycloakSessionWithoutCallingTheApi()
        {
            var context = Context(accessToken: null);

            await Service().OnTokenValidatedAsync(context);

            ShouldEndTheKeycloakSession(context);
            _apiRequests.ShouldBeEmpty();
        }

        private static void ShouldEndTheKeycloakSession(TokenValidatedContext context)
        {
            context.Result.ShouldNotBeNull().Handled.ShouldBeTrue();
            var location = new Uri(context.Response.Headers.Location.ToString());
            location.GetLeftPart(UriPartial.Path).ShouldBe(EndSessionEndpoint);
            var query = QueryHelpers.ParseQuery(location.Query);
            query["id_token_hint"].ToString().ShouldBe("the-id-token");
            query["post_logout_redirect_uri"].ToString()
                .ShouldBe($"https://gateway.test{GatewayConstant.AccountUnavailablePath}");
        }

        private UserSyncService Service()
        {
            var httpClientFactory = Substitute.For<IHttpClientFactory>();
            httpClientFactory.CreateClient(GatewayConstant.HttpClients.Back).Returns(_ =>
                new HttpClient(new ApiHandler(this)) { BaseAddress = new Uri("http://api.test/") });

            return new UserSyncService(httpClientFactory, NullLogger<UserSyncService>.Instance);
        }

        private static TokenValidatedContext Context(string? accessToken = "the-access-token")
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("gateway.test");

            var options = new OpenIdConnectOptions
            {
                ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                    new OpenIdConnectConfiguration { EndSessionEndpoint = EndSessionEndpoint }),
            };
            var scheme = new AuthenticationScheme(
                OpenIdConnectDefaults.AuthenticationScheme, null, typeof(OpenIdConnectHandler));

            return new TokenValidatedContext(httpContext, scheme, options, new ClaimsPrincipal(),
                new AuthenticationProperties())
            {
                TokenEndpointResponse = new OpenIdConnectMessage { AccessToken = accessToken, IdToken = "the-id-token" },
            };
        }

        private sealed class ApiHandler(Unit test) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                test._apiRequests.Add(request);
                return Task.FromResult(test._apiResponse());
            }
        }
    }
}
