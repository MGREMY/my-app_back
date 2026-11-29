using System.Net;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.Extension.Configuration;

public sealed partial class ReverseProxyConfigurationTests
{
    [Trait(TestCategory.Name, TestCategory.Functional)]
    [Collection(GatewayCollection.Name)]
    public sealed class Functional(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        // ---- Routes ---------------------------------------------------------------------------------------------

        [Fact]
        public async Task Api_Anonymous_Returns401WithoutCallingTheApi()
        {
            using var response = await CreateClient().GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task Api_WithSession_ForwardsWithoutTheApiPrefix()
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.GetAsync("/api/users/42?api-version=1.0", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var request = Api.Requests.ShouldHaveSingleItem();
            request.Path.ShouldBe("/users/42?api-version=1.0");
            request.Header("X-Forwarded-Prefix").ShouldBe("/api");
            request.Header("X-Forwarded-Proto").ShouldBe("https");
        }

        [Theory]
        [InlineData("/api/scalar/", "/scalar/")]
        [InlineData("/api/openapi/v1.json", "/openapi/v1.json")]
        public async Task ApiDocumentation_Anonymous_IsForwarded(string path, string expectedPath)
        {
            using var response = await CreateClient().GetAsync(path, Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var request = Api.Requests.ShouldHaveSingleItem();
            request.Path.ShouldBe(expectedPath);
            request.Header("X-Forwarded-Prefix").ShouldBe("/api");
            request.Header("Authorization").ShouldBeNull();
        }

        [Fact]
        public async Task Front_Anonymous_IsForwardedWithItsPath()
        {
            using var response = await CreateClient().GetAsync("/app/products/1", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Front.Requests.ShouldHaveSingleItem().Path.ShouldBe("/app/products/1");
            Api.Requests.ShouldBeEmpty();
        }
        
        [Fact]
        public async Task Front_WithoutTrailingSlash_RedirectsToTheFrontHome()
        {
            using var response = await CreateClient().GetAsync("/app?tab=1", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            response.Headers.Location.ShouldBe(new Uri("/app/?tab=1", UriKind.Relative));
            Front.Requests.ShouldBeEmpty();
        }

        // ---- CSRF -----------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task UnsafeMethod_SessionWithoutCsrfToken_Returns403WithoutCallingTheApi(string method)
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/users"), Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            await ReadProblemWithCodeAsync(response, GatewayConstant.Csrf.InvalidCode);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task UnsafeMethod_SessionWithInvalidCsrfToken_Returns403()
        {
            var client = (await CreateClientAsync(TestSession.Create())).WithCsrfHeader("forged-token");

            using var response = await client.DeleteAsync("/api/users/42", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            await ReadProblemWithCodeAsync(response, GatewayConstant.Csrf.InvalidCode);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task UnsafeMethod_CsrfTokenOfAnotherSession_Returns403()
        {
            var other = await (await CreateClientAsync(TestSession.Create())).WithCsrfTokenAsync(Ct);
            var token = other.DefaultRequestHeaders.GetValues(GatewayConstant.Csrf.HeaderName).Single();
            var client = (await CreateClientAsync(TestSession.Create())).WithCsrfHeader(token);

            using var response = await client.DeleteAsync("/api/users/42", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task UnsafeMethod_SessionWithCsrfToken_IsForwarded()
        {
            var client = await (await CreateClientAsync(TestSession.Create())).WithCsrfTokenAsync(Ct);

            using var response = await client.DeleteAsync("/api/users/42", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Method.ShouldBe("DELETE");
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("HEAD")]
        [InlineData("QUERY")]
        public async Task SafeMethod_SessionWithoutCsrfToken_IsForwarded(string method)
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/users"), Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Method.ShouldBe(method);
        }

        [Fact]
        public async Task UnsafeMethod_BearerWithoutCsrfToken_IsForwarded()
        {
            var token = IdentityProvider.CreateAccessToken("bearer-user");
            var client = CreateClient().WithBearer(token);

            using var response = await client.DeleteAsync("/api/users/42", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Method.ShouldBe("DELETE");
        }

        // ---- Token unavailable ----------------------------------------------------------------------------------

        [Fact]
        public async Task Api_ExpiredTokenAndIdentityProviderUnreachable_Returns502WithoutCallingTheApi()
        {
            var client = await CreateClientAsync(TestSession.Create().ExpiringIn(TimeSpan.FromMinutes(-1)));
            IdentityProvider.RefreshUnreachable();

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
            Api.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task Front_ExpiredTokenAndIdentityProviderUnreachable_IsForwarded()
        {
            var client = await CreateClientAsync(TestSession.Create().ExpiringIn(TimeSpan.FromMinutes(-1)));
            IdentityProvider.RefreshUnreachable();

            using var response = await client.GetAsync("/app/", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Front.Requests.ShouldHaveSingleItem();
        }
    }
}
