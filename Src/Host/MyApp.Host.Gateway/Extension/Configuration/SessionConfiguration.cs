using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using MyApp.Host.Gateway.Services;
using MyApp.Host.Gateway.Sessions;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;

namespace MyApp.Host.Gateway.Extension.Configuration;

public static class SessionConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppSession()
        {
            builder.Services
                .AddOptions<RedisCacheOptions>()
                .Configure<IOptions<GatewayOption>>((o, gateway) =>
                    o.Configuration = gateway.Value.Cache.ConnectionString);
            builder.Services
                .AddOptions<RedisBackplaneOptions>()
                .Configure<IOptions<GatewayOption>>((o, gateway) =>
                    o.Configuration = gateway.Value.Cache.ConnectionString);

            builder.Services
                .AddStackExchangeRedisCache(_ => { })
                .AddFusionCacheStackExchangeRedisBackplane()
                .AddFusionCacheProtoBufNetSerializer()
                .AddFusionCache(GatewayConstant.Cache.Sessions)
                .WithCacheKeyPrefix(GatewayConstant.Cache.SessionsKeyPrefix)
                .WithDefaultEntryOptions(o =>
                {
                    o.AllowBackgroundDistributedCacheOperations = false;
                    // Never serve an expired session (fail-safe is already off by default, explicit on purpose)
                    o.IsFailSafeEnabled = false;
                    o.AllowStaleOnReadOnly = false;
                    // A revocation that does not reach Redis must fail, not be retried later in memory
                    o.ReThrowDistributedCacheExceptions = true;
                    o.ReThrowBackplaneExceptions = true;
                })
                .WithRegisteredSerializer()
                .WithRegisteredDistributedCache()
                .WithRegisteredBackplane();

            // Persisted keys: without them, a restart or a second instance cannot read the session cookies anymore.
            // Same as PersistKeysToStackExchangeRedis, with a connection opened on the first key read
            builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
                ConnectionMultiplexer.Connect(sp.GetRequiredService<IOptions<GatewayOption>>().Value.Cache
                    .ConnectionString));
            builder.Services.AddDataProtection().SetApplicationName("gateway");
            builder.Services
                .AddOptions<KeyManagementOptions>()
                .Configure<IServiceProvider>((o, sp) => o.XmlRepository = new RedisXmlRepository(
                    databaseFactory: () => sp.GetRequiredService<IConnectionMultiplexer>().GetDatabase(),
                    key: GatewayConstant.Cache.DataProtectionKeys));

            builder.Services.AddSingleton<SessionTicketStore>();
            builder.Services.AddSingleton<ITicketStore>(sp => sp.GetRequiredService<SessionTicketStore>());

            return builder;
        }
    }
}