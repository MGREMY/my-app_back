using Projects;

namespace AppHost.Extension;

public static class GatewayContainer
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IDistributedApplicationBuilder
    {
        public IResourceBuilder<ProjectResource> AddGatewayContainer(
            IResourceBuilder<ProjectResource> api,
            IResourceBuilder<RedisResource> redis,
            IResourceBuilder<ParameterResource> gatewaySecret)
        {
            var authDomain = builder.Configuration["gateway_config:auth:domain"];
            var authRealm = builder.Configuration["gateway_config:auth:realm"];
            var scopes = builder.Configuration.GetSection("gateway_config:auth:scopes").GetChildren()
                .Select(x => x.Value).OfType<string>().ToArray();

            var gateway = builder.AddProject<MyApp_Host_Gateway>("Gateway");

            return gateway
                .WithUrls(context =>
                {
                    var http = gateway.GetEndpoint("http").Url;

                    context.Urls.Clear();
                    context.Urls.Add(new ResourceUrlAnnotation
                    {
                        Url = $"{http}/api/scalar",
                        DisplayText = "Scalar documentation"
                    });
                    context.Urls.Add(new ResourceUrlAnnotation
                    {
                        Url = $"{http}/app",
                        DisplayText = "Application root"
                    });
                })
                .WithEnvironment("Gateway__Cache__ConnectionString", redis)
                .WithEnvironment("Gateway__Auth__Authority", $"{authDomain}/realms/{authRealm}")
                .WithEnvironment("Gateway__Auth__ClientId", builder.Configuration["gateway_config:auth:client_id"])
                .WithEnvironment("Gateway__Auth__ClientSecret", gatewaySecret)
                .WithEnvironment(context =>
                {
                    for (var i = 0; i < scopes.Length; i++)
                        context.EnvironmentVariables[$"Gateway__Auth__Scopes__{i}"] = scopes[i];
                })
                .WithEnvironment("Gateway__Auth__Audience", builder.Configuration["api_config:auth:audience"])
                .WithEnvironment("Gateway__Session__IdleTimeout",
                    builder.Configuration["gateway_config:session:idle_timeout"])
                .WithEnvironment("Gateway__Clusters__back", api.GetEndpoint("http"))
                .WithEnvironment("Gateway__Clusters__front", builder.Configuration["gateway_config:clusters:front"]);
        }
    }
}