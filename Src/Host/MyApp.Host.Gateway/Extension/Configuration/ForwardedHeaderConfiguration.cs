using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace MyApp.Host.Gateway.Extension.Configuration;

public static class ForwardedHeaderConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppForwardedHeaders()
        {
            builder.Services
                .AddOptions<ForwardedHeadersOptions>()
                .Configure<IOptions<GatewayOption>>((options, gatewayOptions) =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                                               | ForwardedHeaders.XForwardedProto
                                               | ForwardedHeaders.XForwardedHost;

                    foreach (var network in gatewayOptions.Value.ForwardedHeaders.KnownNetworks)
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