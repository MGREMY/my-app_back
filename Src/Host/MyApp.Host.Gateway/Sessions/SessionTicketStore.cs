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
    private const string RevokedSessionPrefix = "revoked:session";
    private const string RevokedSidPrefix = "revoked:sid";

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
        await WriteAsync(key, ticket);
        return key;
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        await WriteAsync(key, ticket);

        // Write, then verify: a concurrent revocation is either seen here, or deletes the ticket after this write
        if (await IsRevokedAsync(key, Sid(ticket)))
            await _cache.RemoveAsync($"{SessionPrefix}:{key}");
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
        // Marker first, then removal: the order is what closes the race with RenewAsync
        await MarkRevokedAsync($"{RevokedSessionPrefix}:{key}");
        await _cache.RemoveAsync($"{SessionPrefix}:{key}");
    }

    /// <summary>
    /// Removes the session of a Keycloak session id (back-channel logout, step 7).
    /// </summary>
    public async Task RemoveBySidAsync(string sid, CancellationToken ct = default)
    {
        await MarkRevokedAsync($"{RevokedSidPrefix}:{sid}", ct);
        await _cache.RemoveByTagAsync($"{SidPrefix}:{sid}", token: ct);
    }

    private async Task WriteAsync(string key, AuthenticationTicket ticket)
    {
        await _cache.SetAsync(
            key: $"{SessionPrefix}:{key}",
            value: _dataProtector.Protect(TicketSerializer.Default.Serialize(ticket)),
            options: EntryOptions(ticket),
            tags: Sid(ticket) is { } sid ? [$"{SidPrefix}:{sid}"] : []);
    }

    private ValueTask MarkRevokedAsync(string markerKey, CancellationToken ct = default)
        => _cache.SetAsync(key: markerKey,
            value: true,
            options: _cache.CreateEntryOptions(o => o.Duration = _idleTimeout),
            token: ct);

    private async Task<bool> IsRevokedAsync(string key, string? sid)
    {
        if ((await _cache.TryGetAsync<bool>($"{RevokedSessionPrefix}:{key}")).HasValue)
            return true;

        return sid is not null && (await _cache.TryGetAsync<bool>($"{RevokedSidPrefix}:{sid}")).HasValue;
    }

    private static string? Sid(AuthenticationTicket ticket)
        => ticket.Principal.FindFirst(GatewayConstant.Claims.SessionId)?.Value;

    private FusionCacheEntryOptions EntryOptions(AuthenticationTicket ticket)
    {
        var now = _timeProvider.GetUtcNow();
        var duration = (ticket.Properties.ExpiresUtc ?? now.Add(_idleTimeout)) - now;

        return _cache.CreateEntryOptions(o =>
        {
            o.Duration = duration;
            // The L1 copy is bounded (a lost backplane message), never longer than the ticket itself
            o.MemoryCacheDuration = duration < TimeSpan.FromMinutes(1) ? duration : TimeSpan.FromMinutes(1);
            o.DistributedCacheDuration = duration;
        });
    }
}