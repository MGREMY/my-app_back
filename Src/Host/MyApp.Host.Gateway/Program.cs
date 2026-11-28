using MyApp.Host.Gateway.Endpoints;
using MyApp.Host.Gateway.Extension.Configuration;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder
    .AddServiceDefaults()
    .AddAppOptions()
    .AddAppForwardedHeaders()
    .AddAppSession()
    .AddAppAuthentication()
    .AddAppAuthorization()
    .AddAppReverseProxy();

var app = builder.Build();

app
    .UseAppForwardedHeaders()
    .UseAppAuthentication()
    .UseAppAuthorization()
    .MapDefaultEndpoint(ServiceDefaultConstant.HealthEndpointPath, ServiceDefaultConstant.AliveEndpointPath)
    .UseAppBffEndpoints()
    .UseAppReverseProxy();

app.Run();