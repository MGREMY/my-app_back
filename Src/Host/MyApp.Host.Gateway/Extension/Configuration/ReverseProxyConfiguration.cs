using MyApp.Host.Gateway.ReverseProxy;
using Yarp.ReverseProxy.Configuration;

namespace MyApp.Host.Gateway.Extension.Configuration;

public static class ReverseProxyConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppReverseProxy()
        {
            builder.Configuration
                .AddJsonFile(GatewayConstant.ReverseProxyConfigPath, optional: false, reloadOnChange: false);

            builder.Services.AddReverseProxy()
                .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

            builder.Services.AddSingleton<IProxyConfigFilter, ClusterAddressConfigFilter>();

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppReverseProxy()
        {
            app.MapReverseProxy();

            return app;
        }
    }
}