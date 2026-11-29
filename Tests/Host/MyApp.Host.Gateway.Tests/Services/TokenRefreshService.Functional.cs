using System.Net;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.Services;

public sealed partial class TokenRefreshServiceTests
{
    [Trait(TestCategory.Name, TestCategory.Functional)]
    [Collection(GatewayCollection.Name)]
    public sealed class Functional(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        /// <summary>Within the refresh skew (60 seconds) but not expired yet.</summary>
        private static readonly TimeSpan AboutToExpire = TimeSpan.FromSeconds(30);

        [Fact]
        public async Task Request_TokenValidForLong_DoesNotRefresh()
        {
            var session = TestSession.Create();
            var client = await CreateClientAsync(session);

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            IdentityProvider.TokenRequests.ShouldBeEmpty();
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {session.AccessToken}");
        }

        [Fact]
        public async Task Request_TokenAboutToExpire_RefreshesItAndForwardsTheNewToken()
        {
            var session = TestSession.Create().ExpiringIn(AboutToExpire);
            var client = await CreateClientAsync(session);
            IdentityProvider.RefreshReturns("new-access-token", "new-refresh-token");

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe("Bearer new-access-token");
            var form = IdentityProvider.TokenRequests.ShouldHaveSingleItem().Form;
            form["grant_type"].ShouldBe("refresh_token");
            form["refresh_token"].ShouldBe(session.RefreshToken);
            form["client_id"].ShouldBe(FakeIdentityProvider.ClientId);
            form["client_secret"].ShouldBe(FakeIdentityProvider.ClientSecret);
        }

        [Fact]
        public async Task Request_AfterARefresh_UsesTheNewTokenWithoutRefreshingAgain()
        {
            var client = await CreateClientAsync(TestSession.Create().ExpiringIn(AboutToExpire));
            IdentityProvider.RefreshReturns("new-access-token", "new-refresh-token");
            using (await client.GetAsync("/api/users", Ct)) { }

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests[^1].Header("Authorization").ShouldBe("Bearer new-access-token");
            IdentityProvider.TokenRequests.Count.ShouldBe(1);
        }

        [Fact]
        public async Task Request_ConcurrentRequestsOfASession_RefreshOnce()
        {
            var client = await CreateClientAsync(TestSession.Create().ExpiringIn(AboutToExpire));
            IdentityProvider.RefreshReturns("new-access-token", "new-refresh-token", delay: TimeSpan.FromMilliseconds(500));

            var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.GetAsync("/api/users", Ct)));

            foreach (var response in responses)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                response.Dispose();
            }

            IdentityProvider.TokenRequests.Count.ShouldBe(1);
            Api.Requests.Count.ShouldBe(5);
            Api.Requests.ShouldAllBe(x => x.Header("Authorization") == "Bearer new-access-token");
        }

        [Fact]
        public async Task Request_RefreshTokenRejected_EndsTheSession()
        {
            var client = await CreateClientAsync(TestSession.Create().ExpiringIn(AboutToExpire));
            IdentityProvider.RefreshFails(HttpStatusCode.BadRequest, "invalid_grant");

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            Api.Requests.ShouldBeEmpty();
            IdentityProvider.RefreshReturns("new-access-token", "new-refresh-token");
            using var user = await client.GetAsync("/bff/user", Ct);
            user.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        [Theory]
        [InlineData(HttpStatusCode.BadRequest, "invalid_client")]
        [InlineData(HttpStatusCode.InternalServerError, "server_error")]
        [InlineData(HttpStatusCode.ServiceUnavailable, "temporarily_unavailable")]
        public async Task Request_RefreshFailsButTokenStillValid_KeepsTheSessionAndItsToken(
            HttpStatusCode status,
            string error)
        {
            var session = TestSession.Create().ExpiringIn(AboutToExpire);
            var client = await CreateClientAsync(session);
            IdentityProvider.RefreshFails(status, error);

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {session.AccessToken}");
        }

        [Fact]
        public async Task Request_IdentityProviderUnreachableButTokenStillValid_KeepsTheSessionAndItsToken()
        {
            var session = TestSession.Create().ExpiringIn(AboutToExpire);
            var client = await CreateClientAsync(session);
            IdentityProvider.RefreshUnreachable();

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Api.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {session.AccessToken}");
        }

        [Fact]
        public async Task Request_SessionWithoutRefreshToken_EndsTheSession()
        {
            var client = await CreateClientAsync(TestSession.Create() with { RefreshToken = null });

            using var response = await client.GetAsync("/api/users", Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            Api.Requests.ShouldBeEmpty();
        }
    }
}
