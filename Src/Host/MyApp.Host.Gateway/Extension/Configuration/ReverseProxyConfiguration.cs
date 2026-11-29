using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Rewrite;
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
                .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
                .AddTransforms<AccessTokenTransformProvider>();

            builder.Services.AddSingleton<IProxyConfigFilter, ClusterAddressConfigFilter>();

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppReverseProxy()
        {
            app.UseRewriter(new RewriteOptions().AddRedirect(
                regex: $"^{GatewayConstant.FrontHomePath.Trim('/')}$",
                replacement: GatewayConstant.FrontHomePath));
            
            app.MapReverseProxy(proxy =>
            {
                proxy.Use(async (context, next) =>
                {
                    var metadata = context.GetReverseProxyFeature().Route.Config.Metadata;

                    if (metadata?.ContainsKey(GatewayConstant.Metadata.RequireCsrf) is true
                        && !AuthenticationConfiguration.IsBearer(context.Request)
                        && !await context.RequestServices
                            .GetRequiredService<IAntiforgery>().IsRequestValidAsync(context))
                    {
                        await TypedResults.Problem(
                                statusCode: StatusCodes.Status403Forbidden,
                                extensions: new Dictionary<string, object?>
                                    { ["code"] = GatewayConstant.Csrf.InvalidCode })
                            .ExecuteAsync(context);

                        return;
                    }

                    await next();
                });

                proxy.Use((context, next) =>
                {
                    var attachesToken = context.GetReverseProxyFeature()
                        .Route.Config.Metadata?.ContainsKey(GatewayConstant.Metadata.AttachToken) is true;

                    // Expired token and Keycloak unreachable: temporary outage, the API is not called (addendum §4)
                    if (attachesToken && context.Items.ContainsKey(GatewayConstant.Items.TokenUnavailable))
                    {
                        context.Response.StatusCode = StatusCodes.Status502BadGateway;
                        return Task.CompletedTask;
                    }

                    return next();
                });

                proxy.UseSessionAffinity();
                proxy.UseLoadBalancing();
                proxy.UsePassiveHealthChecks();
            });

            return app;
        }
    }
}