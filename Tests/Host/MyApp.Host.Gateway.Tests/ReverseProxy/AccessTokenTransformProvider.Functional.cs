using System.Net;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.ReverseProxy;

public sealed partial class AccessTokenTransformProviderTests
{
    [Trait(TestCategory.Name, TestCategory.Functional)]
    [Collection(GatewayCollection.Name)]
    public sealed class Functional(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        [Fact]
        public async Task Api_WithSession_SendsTheSessionAccessTokenAsBearer()
        {
            var session = TestSession.Create();
            var client = await CreateClientAsync(session);

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {session.AccessToken}");
        }

        [Fact]
        public async Task Api_WithSession_NeverForwardsTheSessionNorTheCsrfCookiesAndHeader()
        {
            var client = await (await CreateClientAsync(TestSession.Create())).WithCsrfTokenAsync(Ct);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
            request.Headers.Add("Cookie", "theme=dark");

            using var response = await client.SendAsync(request, Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var received = Api.Requests.ShouldHaveSingleItem();
            received.Header("Cookie").ShouldBe("theme=dark");
            received.Header(GatewayConstant.Csrf.HeaderName).ShouldBeNull();
        }

        [Fact]
        public async Task Front_WithSession_ForwardsNeitherTheSessionCookieNorAToken()
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.GetAsync("/app/", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var received = Front.Requests.ShouldHaveSingleItem();
            received.Header("Cookie").ShouldBeNull();
            received.Header("Authorization").ShouldBeNull();
        }

        [Fact]
        public async Task Api_BearerClient_ForwardsItsOwnToken()
        {
            var token = IdentityProvider.CreateAccessToken("bearer-user");
            var client = CreateClient().WithBearer(token);

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {token}");
        }

        [Fact]
        public async Task Api_BearerClientWithASession_ForwardsItsOwnTokenNotTheSessionOne()
        {
            var token = IdentityProvider.CreateAccessToken("bearer-user");
            var client = (await CreateClientAsync(TestSession.Create())).WithBearer(token);

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {token}");
        }
    }
}
