using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace MyApp.Host.Api.Extension.Configuration;

public static class ForwardedHeaderConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppForwardedHeaders()
        {
            builder.Services
                .AddOptions<ForwardedHeadersOptions>()
                .Configure<IOptions<ApiOption>>((options, apiOptions) =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                                               | ForwardedHeaders.XForwardedProto
                                               | ForwardedHeaders.XForwardedHost
                                               | ForwardedHeaders.XForwardedPrefix;

                    foreach (var network in apiOptions.Value.ForwardedHeaders.KnownNetworks)
                        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
                });

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppForwardedHeaders()
        {
            app.UseForwardedHeaders();

            return app;
        }
    }
}