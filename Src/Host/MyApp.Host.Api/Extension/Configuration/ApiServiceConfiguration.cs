using MyApp.Domain.Models.Extensions;
using MyApp.Services.Extensions;

namespace MyApp.Host.Api.Extension.Configuration;

public static class ApiServiceConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppServices()
        {
            builder.Services
                .AddMyAppPersistence(sp => sp.GetAppOption().Database.ConnectionString)
                .AddMyAppCache(sp => sp.GetAppOption().Cache.ConnectionString)
                .AddMyAppServices((sp, options) => { options.DataPath = sp.GetAppOption().Services.DataPath; });

            return builder;
        }
    }
}
