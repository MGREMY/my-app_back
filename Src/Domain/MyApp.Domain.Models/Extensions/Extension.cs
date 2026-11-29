using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MyApp.Domain.Models.Extensions;

public static class Extension
{
    extension(IServiceCollection services)
    {
        /// <summary>
        ///     Register the <see cref="AppDbContext" /> backed by PostgreSQL.
        /// </summary>
        /// <param name="postgresConnectionString">PostgreSQL connection string, read when the pool is created</param>
        public IServiceCollection AddMyAppPersistence(Func<IServiceProvider, string> postgresConnectionString)
        {
            services.AddDbContextPool<AppDbContext>((serviceProvider, options) =>
            {
                options.UseLazyLoadingProxies();
                options.UseNpgsql(postgresConnectionString(serviceProvider),
                    npgOptions => { npgOptions.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName); });
            });

            return services;
        }
    }
}
