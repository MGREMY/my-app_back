using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using ZiggyCreatures.Caching.Fusion;

namespace MyApp.Host.Gateway.Sessions;

/// <summary>
/// Server-side sessions: the cookie only holds a key, the ticket (claims and tokens) is protected and stored in the
/// sessions cache. A secondary <c>sid</c> index lets the back-channel logout find a session.
/// </summary>
public sealed class SessionTicketStore : ITicketStore
{
    private const string SessionPrefix = "session";
    private const string SidPrefix = "sid";

    private readonly IFusionCache _cache;
    private readonly IDataProtector _dataProtector;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _idleTimeout;

    public SessionTicketStore(
        IFusionCacheProvider cacheProvider,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        IOptions<GatewayOption> options)
    {
        _cache = cacheProvider.GetCache(GatewayConstant.Cache.Sessions);
        _dataProtector = dataProtectionProvider.CreateProtector("Gateway:SessionTicketStore");
        _timeProvider = timeProvider;
        _idleTimeout = options.Value.Session.IdleTimeout;
    }

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Guid.NewGuid().ToString("N");
        await RenewAsync(key, ticket);
        return key;
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var options = EntryOptions(ticket);
        await _cache.SetAsync($"{SessionPrefix}:{key}",
            _dataProtector.Protect(TicketSerializer.Default.Serialize(ticket)), options);

        if (ticket.Principal.FindFirst(GatewayConstant.Claims.SessionId)?.Value is { } sid)
            await _cache.SetAsync($"{SidPrefix}:{sid}", key, options);
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var bytes = await _cache.TryGetAsync<byte[]>($"{SessionPrefix}:{key}");
        if (!bytes.HasValue)
            return null;

        try
        {
            return TicketSerializer.Default.Deserialize(_dataProtector.Unprotect(bytes.Value));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public async Task RemoveAsync(string key)
    {
        if (await RetrieveAsync(key) is { } ticket
            && ticket.Principal.FindFirst(GatewayConstant.Claims.SessionId)?.Value is { } sid)
            await _cache.RemoveAsync($"{SidPrefix}:{sid}");

        await _cache.RemoveAsync($"{SessionPrefix}:{key}");
    }

    /// <summary>
    /// Removes the session of a Keycloak session id (back-channel logout, step 7).
    /// </summary>
    public async Task RemoveBySidAsync(string sid, CancellationToken ct = default)
    {
        var key = await _cache.TryGetAsync<string>($"{SidPrefix}:{sid}", token: ct);
        if (key.HasValue)
            await _cache.RemoveAsync($"{SessionPrefix}:{key.Value}", token: ct);

        await _cache.RemoveAsync($"{SidPrefix}:{sid}", token: ct);
    }

    private FusionCacheEntryOptions EntryOptions(AuthenticationTicket ticket)
    {
        var now = _timeProvider.GetUtcNow();
        var expiredAt = ticket.Properties.ExpiresUtc ?? now.Add(_idleTimeout);

        return new FusionCacheEntryOptions { Duration = expiredAt - now, IsFailSafeEnabled = false };
    }
}