using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using MyApp.Services.Abstractions;
using MyApp.Services.Caching;
using MyApp.Services.IO;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;

namespace MyApp.Services.Extensions;

public static class Extension
{
    extension(IServiceCollection services)
    {
        /// <summary>
        ///     Register the application services only.
        ///     Infrastructure (database, distributed cache) must be registered by the host,
        ///     e.g. with <c>AddMyAppPersistence</c> and <see cref="AddMyAppCache" />.
        /// </summary>
        /// <param name="options">Sets the <see cref="ServiceOption" />, read from the container when first needed</param>
        public IServiceCollection AddMyAppServices(Action<IServiceProvider, ServiceOption> options)
        {
            return services
                .AddServiceOption(options)
                .AddServices();
        }

        /// <summary>
        ///     Register FusionCache (memory L1 + Redis L2 + Redis backplane).
        ///     The backplane propagates removals to the L1 of every instance.
        /// </summary>
        /// <param name="redisConnectionString">Redis connection string, read when the cache is created</param>
        public IServiceCollection AddMyAppCache(Func<IServiceProvider, string> redisConnectionString)
        {
            services
                .AddOptions<RedisCacheOptions>()
                .Configure<IServiceProvider>((options, sp) => options.Configuration = redisConnectionString(sp));
            services
                .AddOptions<RedisBackplaneOptions>()
                .Configure<IServiceProvider>((options, sp) => options.Configuration = redisConnectionString(sp));

            services
                .AddStackExchangeRedisCache(_ => { })
                .AddFusionCacheStackExchangeRedisBackplane()
                .AddFusionCacheSystemTextJsonSerializer()
                .AddFusionCache()
                .WithCacheKeyPrefix("myApp:")
                .WithDefaultEntryOptions(options => { options.Duration = TimeSpan.FromMinutes(5); })
                .WithRegisteredSerializer()
                .WithRegisteredDistributedCache()
                .WithRegisteredBackplane();

            return services;
        }

        private IServiceCollection AddServiceOption(Action<IServiceProvider, ServiceOption> options)
        {
            services
                .AddOptions<ServiceOption>()
                .Configure<IServiceProvider>((option, sp) => options(sp, option));

            return services;
        }

        private IServiceCollection AddServices()
        {
            var definedServiceTypes = typeof(Extension).Assembly.DefinedTypes
                .Where(x => x is { IsClass: true, IsAbstract: false })
                .ToArray();

            var definedServiceInterfaces = typeof(ServiceResponse).Assembly.DefinedTypes
                .Where(x => x is { IsInterface: true, IsGenericTypeDefinition: false })
                .ToArray();

            foreach (var serviceInterface in definedServiceInterfaces)
            {
                var implementations = definedServiceTypes
                    .Where(x => x.ImplementedInterfaces.Contains(serviceInterface))
                    .ToArray();

                services.AddScoped(serviceInterface, implementations switch
                {
                    [var single] => single,
                    [] => throw new InvalidOperationException(
                        $"No implementation found for service '{serviceInterface.FullName}'."),
                    _ => throw new InvalidOperationException(
                        $"Multiple implementations found for service '{serviceInterface.FullName}': {string.Join(", ", implementations.Select(x => x.FullName))}."),
                });
            }

            services
                .AddSingleton<ICacheService, FusionCacheService>()
                .AddScoped<IFileStorageService, FileStorageService>();

            return services.AddHttpClient();
        }
    }
}