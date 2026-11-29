namespace AppHost.Extension;

public static class KeycloakContainer
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IDistributedApplicationBuilder
    {
        public IResourceBuilder<KeycloakResource> AddKeycloakContainer(
            (string name, IResourceBuilder<ParameterResource> resource)[] resources)
        {
            var superUserName = builder.AddParameterFromConfiguration(
                "Z-PARAM-KEYCLOAK-ADMIN-USERNAME",
                "api_config:keycloak:admin_username",
                true);
            var superUserPassword = builder.AddParameterFromConfiguration(
                "Z-PARAM-KEYCLOAK-ADMIN-PASSWORD",
                "api_config:keycloak:admin_password",
                true);

            var kc = builder.AddKeycloak(
                name: "myAppKeycloak",
                adminUsername: superUserName,
                adminPassword: superUserPassword,
                port: int.TryParse(builder.Configuration["api_config:keycloak:port"], out var port)
                    ? port
                    : throw new InvalidOperationException(nameof(port))
            );

            foreach (var resource in resources)
                kc.WithEnvironment(resource.name, resource.resource);

            return kc
                .WithDataVolume()
                .WithRealmImport("./Configuration/Keycloak/Realm");
        }
    }
}