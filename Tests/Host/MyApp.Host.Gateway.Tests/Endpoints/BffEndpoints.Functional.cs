using System.Net;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.Endpoints;

public sealed partial class BffEndpointsTests
{
    [Trait(TestCategory.Name, TestCategory.Functional)]
    [Collection(GatewayCollection.Name)]
    public sealed class Functional(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        // ---- /bff/user ------------------------------------------------------------------------------------------

        [Fact]
        public async Task User_Anonymous_Returns401()
        {
            using var response = await CreateClient().GetAsync("/bff/user", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task User_WithSession_ReturnsTheUserAndItsLogoutUrl()
        {
            var session = TestSession.Create(roles: ["user", "admin"]);
            var client = await CreateClientAsync(session);

            using var response = await client.GetAsync("/bff/user", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var user = (await response.Content.ReadFromJsonAsync<UserBody>(Ct)).ShouldNotBeNull();
            user.ShouldBe(new UserBody(session.Sub, session.UserName, session.Email, user.Roles,
                $"/bff/logout?sid={session.Sid}"));
            user.Roles.ShouldBe(["user", "admin"], ignoreOrder: true);
        }

        [Fact]
        public async Task User_WithSession_IssuesTheCsrfTokenReadableByTheFront()
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.GetAsync("/bff/user", Ct);

            var csrf = GatewayClientExtensions.SetCookieHeader(response, GatewayConstant.Cookies.CsrfToken)
                .ShouldNotBeNull().ToLowerInvariant();
            csrf.ShouldNotContain("httponly");
            csrf.ShouldContain("samesite=strict");
            csrf.ShouldContain("secure");
            csrf.ShouldContain("path=/");
            GatewayClientExtensions.SetCookieHeader(response, GatewayConstant.Cookies.Antiforgery)
                .ShouldNotBeNull().ToLowerInvariant().ShouldContain("httponly");
        }

        [Fact]
        public async Task User_BearerClient_IssuesNoCsrfToken()
        {
            var client = CreateClient().WithBearer(IdentityProvider.CreateAccessToken("bearer-user"));

            using var response = await client.GetAsync("/bff/user", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            GatewayClientExtensions.SetCookie(response, GatewayConstant.Cookies.CsrfToken).ShouldBeNull();
            GatewayClientExtensions.SetCookie(response, GatewayConstant.Cookies.Antiforgery).ShouldBeNull();
        }

        // ---- /bff/login -----------------------------------------------------------------------------------------

        [Fact]
        public async Task Login_AlreadySignedIn_RedirectsToTheReturnUrl()
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.GetAsync("/bff/login?returnUrl=%2Fapp%2Forders%3Fpage%3D2", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            response.Headers.Location.ShouldBe(new Uri("/app/orders?page=2", UriKind.Relative));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("https://evil.test/app/")]
        [InlineData("//evil.test/app/")]
        [InlineData("/\\evil.test/app/")]
        [InlineData("app/orders")]
        public async Task Login_ReturnUrlNotLocal_RedirectsToTheFrontHome(string? returnUrl)
        {
            var client = await CreateClientAsync(TestSession.Create());
            var query = returnUrl is null ? string.Empty : $"?returnUrl={Uri.EscapeDataString(returnUrl)}";

            using var response = await client.GetAsync($"/bff/login{query}", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            response.Headers.Location.ShouldBe(new Uri(GatewayConstant.FrontHomePath, UriKind.Relative));
        }

        // ---- /bff/logout ----------------------------------------------------------------------------------------

        [Fact]
        public async Task Logout_Anonymous_RedirectsToTheFrontHome()
        {
            using var response = await CreateClient().GetAsync("/bff/logout?sid=any", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            response.Headers.Location.ShouldBe(new Uri(GatewayConstant.FrontHomePath, UriKind.Relative));
        }

        [Theory]
        [InlineData("")]
        [InlineData("?sid=another-session")]
        public async Task Logout_SidNotOfTheSession_Returns400AndKeepsTheSession(string query)
        {
            var client = await CreateClientAsync(TestSession.Create());

            using var response = await client.GetAsync($"/bff/logout{query}", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var user = await client.GetAsync("/bff/user", Ct);
            user.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        [Fact]
        public async Task Logout_SidOfTheSession_EndsTheSessionAndRedirectsToTheIdentityProvider()
        {
            var session = TestSession.Create();
            var client = await (await CreateClientAsync(session)).WithCsrfTokenAsync(Ct);

            using var response = await client.GetAsync($"/bff/logout?sid={session.Sid}", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            response.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path)
                .ShouldBe(FakeIdentityProvider.EndSessionEndpoint);
            GatewayClientExtensions.SetCookieHeader(response, GatewayConstant.Cookies.CsrfToken)
                .ShouldNotBeNull().ShouldContain("expires=Thu, 01 Jan 1970");
            using var user = await client.GetAsync("/bff/user", Ct);
            user.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        private sealed record UserBody(string Sub, string? Name, string? Email, string[] Roles, string LogoutUrl);
    }
}
