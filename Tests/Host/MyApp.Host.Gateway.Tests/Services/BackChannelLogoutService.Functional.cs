using System.Net;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.Services;

public sealed partial class BackChannelLogoutServiceTests
{
    [Trait(TestCategory.Name, TestCategory.Functional)]
    [Collection(GatewayCollection.Name)]
    public sealed class Functional(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        public enum InvalidPart
        {
            Audience,
            Signature,
            Event,
            Nonce,
            Sid,
        }

        [Fact]
        public async Task Logout_ValidToken_EndsTheSessionOfItsSidOnly()
        {
            var session = TestSession.Create();
            var browser = await CreateClientAsync(session);
            var otherBrowser = await CreateClientAsync(TestSession.Create());

            using var response = await PostLogoutTokenAsync(IdentityProvider.CreateLogoutToken(session.Sid));

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
            (await UserStatusAsync(browser)).ShouldBe(HttpStatusCode.Unauthorized);
            (await UserStatusAsync(otherBrowser)).ShouldBe(HttpStatusCode.OK);
        }

        [Fact]
        public async Task Logout_ValidTokenOfAnUnknownSession_Returns200()
        {
            using var response = await PostLogoutTokenAsync(IdentityProvider.CreateLogoutToken("unknown-sid"));

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        [Fact]
        public async Task Logout_TokenSignedWithRotatedKeys_RefreshesTheKeysAndEndsTheSession()
        {
            var session = TestSession.Create();
            var browser = await CreateClientAsync(session);
            var newKey = IdentityProvider.RotateKeys();

            using var response = await PostLogoutTokenAsync(IdentityProvider.CreateLogoutToken(session.Sid, key: newKey));

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await UserStatusAsync(browser)).ShouldBe(HttpStatusCode.Unauthorized);
        }

        [Theory]
        [InlineData(InvalidPart.Audience)]
        [InlineData(InvalidPart.Signature)]
        [InlineData(InvalidPart.Event)]
        [InlineData(InvalidPart.Nonce)]
        [InlineData(InvalidPart.Sid)]
        public async Task Logout_InvalidToken_Returns400AndKeepsTheSession(InvalidPart invalidPart)
        {
            var session = TestSession.Create();
            var browser = await CreateClientAsync(session);
            var token = invalidPart switch
            {
                InvalidPart.Audience => IdentityProvider.CreateLogoutToken(session.Sid,
                    audience: FakeIdentityProvider.ApiAudience),
                InvalidPart.Signature => IdentityProvider.CreateLogoutToken(session.Sid,
                    key: FakeIdentityProvider.CreateUnknownKey()),
                InvalidPart.Event => IdentityProvider.CreateLogoutToken(session.Sid, withEvent: false),
                InvalidPart.Nonce => IdentityProvider.CreateLogoutToken(session.Sid, nonce: "a-nonce"),
                InvalidPart.Sid => IdentityProvider.CreateLogoutToken(sid: null),
                _ => throw new ArgumentOutOfRangeException(nameof(invalidPart)),
            };

            using var response = await PostLogoutTokenAsync(token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await UserStatusAsync(browser)).ShouldBe(HttpStatusCode.OK);
        }

        [Fact]
        public async Task Logout_NotAToken_Returns400()
        {
            using var response = await PostLogoutTokenAsync("not-a-token");

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Logout_NoToken_Returns400()
        {
            using var response = await CreateClient().PostAsync("/bff/backchannel",
                new FormUrlEncodedContent(new Dictionary<string, string>()), Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        /// <summary>Posts the logout token like Keycloak: form-encoded, server to server, without any cookie.</summary>
        private async Task<HttpResponseMessage> PostLogoutTokenAsync(string logoutToken)
        {
            return await CreateClient().PostAsync("/bff/backchannel",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["logout_token"] = logoutToken }), Ct);
        }

        private static async Task<HttpStatusCode> UserStatusAsync(HttpClient browser)
        {
            using var response = await browser.GetAsync("/bff/user", Ct);

            return response.StatusCode;
        }
    }
}
