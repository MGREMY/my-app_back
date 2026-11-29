using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.Extension.Configuration;

public sealed partial class AuthenticationConfigurationTests
{
    [Trait(TestCategory.Name, TestCategory.Functional)]
    [Collection(GatewayCollection.Name)]
    public sealed class Functional(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        // ---- Challenge ------------------------------------------------------------------------------------------

        [Fact]
        public async Task Challenge_BrowserNavigation_RedirectsToTheIdentityProviderWithPkce()
        {
            using var response = await CreateClient().AsNavigation().GetAsync("/bff/login", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            var location = response.Headers.Location.ShouldNotBeNull();
            location.GetLeftPart(UriPartial.Path).ShouldBe(FakeIdentityProvider.AuthorizationEndpoint);
            var query = QueryHelpers.ParseQuery(location.Query);
            query["client_id"].ToString().ShouldBe(FakeIdentityProvider.ClientId);
            query["response_type"].ToString().ShouldBe("code");
            query["code_challenge_method"].ToString().ShouldBe("S256");
        }

        [Fact]
        public async Task Challenge_NavigationOfABrowserWithoutFetchMetadata_RedirectsToTheIdentityProvider()
        {
            var client = CreateClient();
            client.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml");

            using var response = await client.GetAsync("/bff/login", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            response.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path)
                .ShouldBe(FakeIdentityProvider.AuthorizationEndpoint);
        }

        [Fact]
        public async Task Challenge_FetchRequest_Returns401()
        {
            using var response = await CreateClient().GetAsync("/bff/login", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task Challenge_NavigationToTheApi_Returns401()
        {
            using var response = await CreateClient().AsNavigation().GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // ---- Bearer ---------------------------------------------------------------------------------------------

        [Fact]
        public async Task Bearer_ValidToken_AuthenticatesTheClient()
        {
            var client = CreateClient().WithBearer(IdentityProvider.CreateAccessToken("bearer-user", roles: ["admin"]));

            using var response = await client.GetAsync("/bff/user", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var user = (await response.Content.ReadFromJsonAsync<UserBody>(Ct)).ShouldNotBeNull();
            user.Sub.ShouldBe("bearer-user");
            user.Roles.ShouldBe(["admin"]);
        }

        [Fact]
        public async Task Bearer_TokenForAnotherAudience_Returns401()
        {
            var token = IdentityProvider.CreateAccessToken("bearer-user", audience: "another-api");

            using var response = await CreateClient().WithBearer(token).GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task Bearer_ExpiredToken_Returns401()
        {
            var token = IdentityProvider.CreateAccessToken("bearer-user", expires: DateTime.UtcNow.AddMinutes(-6));

            using var response = await CreateClient().WithBearer(token).GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task Bearer_InvalidToken_Returns401EvenWithAValidSession()
        {
            var client = (await CreateClientAsync(TestSession.Create())).WithBearer("not-a-token");

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            Api.Requests.ShouldBeEmpty();
        }

        private sealed record UserBody(string Sub, string[] Roles);
    }
}
