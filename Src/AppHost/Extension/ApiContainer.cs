using Projects;

namespace AppHost.Extension;

public static class ApiContainer
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IDistributedApplicationBuilder
    {
        public IResourceBuilder<ProjectResource> AddApiContainer(
            IResourceBuilder<PostgresDatabaseResource> postgres,
            IResourceBuilder<RedisResource> redis)
        {
            var authDomain = builder.Configuration["api_config:auth:domain"];
            var authRealm = builder.Configuration["api_config:auth:realm"];

            return builder.AddProject<MyApp_Host_Api>("MyApp")
                .WithEnvironment("Api__Database__ConnectionString", postgres)
                .WithEnvironment("Api__Cache__ConnectionString", redis)
                .WithEnvironment("Api__Auth__Domain", $"{authDomain}/realms/{authRealm}")
                .WithEnvironment("Api__Auth__Audience", builder.Configuration["api_config:auth:audience"])
                .WithEnvironment("Api__Services__DataPath", builder.Configuration["api_config:data_path"]);
        }
    }
}