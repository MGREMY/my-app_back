using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using MyApp.Host.Gateway.Sessions;
using MyApp.Host.Gateway.Tests.TestInfrastructure;
using MyApp.Tests.Shared.Containers;
using ZiggyCreatures.Caching.Fusion;

namespace MyApp.Host.Gateway.Tests.Sessions;

public sealed partial class SessionTicketStoreTests
{
    [Trait(TestCategory.Name, TestCategory.Integration)]
    [Collection(GatewayCollection.Name)]
    public sealed class Integration(ContainersFixture containers, GatewayFactory factory)
        : GatewayFunctionalTest(containers, factory)
    {
        private SessionTicketStore Store => Factory.Services.GetRequiredService<SessionTicketStore>();

        [Fact]
        public async Task Retrieve_StoredTicket_ReturnsItsClaimsAndTokens()
        {
            var key = await Store.StoreAsync(Ticket("sid-1", "access-1"));

            var ticket = await Store.RetrieveAsync(key);

            ticket.ShouldNotBeNull();
            ticket.Principal.FindFirstValue(GatewayConstant.Claims.SessionId).ShouldBe("sid-1");
            ticket.Properties.GetTokenValue(GatewayConstant.Tokens.AccessToken).ShouldBe("access-1");
        }

        [Fact]
        public async Task Retrieve_UnknownKey_ReturnsNull()
        {
            (await Store.RetrieveAsync("unknown-key")).ShouldBeNull();
        }

        [Fact]
        public async Task Retrieve_RenewedTicket_ReturnsTheNewVersion()
        {
            var key = await Store.StoreAsync(Ticket("sid-1", "access-1"));

            await Store.RenewAsync(key, Ticket("sid-1", "access-2"));

            var ticket = (await Store.RetrieveAsync(key)).ShouldNotBeNull();
            ticket.Properties.GetTokenValue(GatewayConstant.Tokens.AccessToken).ShouldBe("access-2");
        }

        [Fact]
        public async Task Retrieve_EntryThatCannotBeDecrypted_ReturnsNull()
        {
            var key = await Store.StoreAsync(Ticket("sid-1", "access-1"));
            // What a lost Data Protection key ring leaves: an entry the current keys cannot read
            await Factory.Services.GetRequiredService<IFusionCacheProvider>()
                .GetCache(GatewayConstant.Cache.Sessions)
                .SetAsync($"session:{key}", "not protected"u8.ToArray(), token: Ct);

            (await Store.RetrieveAsync(key)).ShouldBeNull();
        }

        [Fact]
        public async Task Retrieve_ExpiredTicket_ReturnsNull()
        {
            var ticket = Ticket("sid-1", "access-1");
            ticket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(1);
            var key = await Store.StoreAsync(ticket);

            await Task.Delay(TimeSpan.FromSeconds(2), Ct);

            (await Store.RetrieveAsync(key)).ShouldBeNull();
        }

        [Fact]
        public async Task Remove_StoredTicket_RemovesIt()
        {
            var key = await Store.StoreAsync(Ticket("sid-1", "access-1"));

            await Store.RemoveAsync(key);

            (await Store.RetrieveAsync(key)).ShouldBeNull();
        }

        [Fact]
        public async Task RemoveBySid_RemovesTheTicketOfThatSidOnly()
        {
            var sid = $"sid-{Guid.NewGuid():N}";
            var key = await Store.StoreAsync(Ticket(sid, "access-1"));
            var otherKey = await Store.StoreAsync(Ticket($"other-{sid}", "access-2"));

            await Store.RemoveBySidAsync(sid, Ct);

            (await Store.RetrieveAsync(key)).ShouldBeNull();
            (await Store.RetrieveAsync(otherKey)).ShouldNotBeNull();
        }

        [Fact]
        public async Task RemoveBySid_UnknownSid_RemovesNothing()
        {
            var key = await Store.StoreAsync(Ticket($"sid-{Guid.NewGuid():N}", "access-1"));

            await Store.RemoveBySidAsync("unknown-sid", Ct);

            (await Store.RetrieveAsync(key)).ShouldNotBeNull();
        }

        private static AuthenticationTicket Ticket(string sid, string accessToken)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(GatewayConstant.Claims.Subject, "user"), new Claim(GatewayConstant.Claims.SessionId, sid)],
                "test"));
            var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(30) };
            properties.StoreTokens([new AuthenticationToken { Name = GatewayConstant.Tokens.AccessToken, Value = accessToken }]);

            return new AuthenticationTicket(principal, properties, CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}
