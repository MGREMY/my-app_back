using AppHost.Extension;

var builder = DistributedApplication.CreateBuilder(args);

var gatewaySecret = builder.AddParameterFromConfiguration(
    "Z-PARAM-GATEWAY-CLIENT-SECRET", "gateway_config:auth:client_secret", true);
var userPassword = builder.AddParameterFromConfiguration(
    "Z-PARAM-KEYCLOAK-USER-USER-PASSWORD", "api_config:keycloak:user_user_password", true);
var adminPassword = builder.AddParameterFromConfiguration(
    "Z-PARAM-KEYCLOAK-ADMIN-USER-PASSWORD", "api_config:keycloak:user_admin_password", true);

// Create containers required to start all the applications
var redis = builder.AddRedisContainer();
var postgres = builder.AddPostgresContainer();
var keycloak = builder.AddKeycloakContainer([
    ("MYAPP_BFF_CLIENT_SECRET", gatewaySecret),
    ("MYAPP_USER_PASSWORD", userPassword),
    ("MYAPP_ADMIN_PASSWORD", adminPassword)
]);
var mailPit = builder.AddMailPitContainer();

// Create "containers" (not really containers but act like it) for our applications
var api = builder.AddApiContainer(postgres, redis)
    .WaitFor(redis)
    .WaitFor(postgres)
    .WaitForStart(keycloak)
    .WaitForStart(mailPit)
    .WithReference(keycloak)
    .WithReference(mailPit);

var gateway = builder.AddGatewayContainer(api, redis, gatewaySecret)
    .WaitFor(api)
    .WaitFor(redis)
    .WaitForStart(keycloak);

// Configure post creation environment variables for needing containers
// Server-to-server call from the Keycloak container: resolved for the container network, not the browser
keycloak.WithEnvironment(
    name: "MYAPP_BFF_BACKCHANNEL_URL",
    value: ReferenceExpression.Create($"{gateway.GetEndpoint("http")}/bff/backchannel"));

builder.Build().Run();