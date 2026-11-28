namespace MyApp.Host.Api.Extension.Configuration;

public static class HealthCheckConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppHealthChecks()
        {
            builder.Services
                .AddHealthChecks()
                .AddDiskStorageHealthCheck(options => { options.CheckAllDrives = true; }, "system:diskStorage")
                .AddNpgSql(sp => sp.GetAppOption().Database.ConnectionString, name: "services:PostgreSQL")
                .AddRedis(sp => sp.GetAppOption().Cache.ConnectionString, "services:Redis");

            return builder;
        }
    }
}