using Microsoft.EntityFrameworkCore;
using MyApp.Domain.Models;
using MyApp.Host.Api.Extension.Configuration;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder
    .AddServiceDefaults()
    .AddAppOptions()
    .AddAppForwardedHeaders()
    .AddAppProblemDetails()
    .AddAppAuthorization()
    .AddAppAuthentication()
    .AddAppServices()
    .AddAppHealthChecks()
    .AddAppVersioning()
    .AddAppValidation();

var app = builder.Build();

app
    .UseAppForwardedHeaders()
    .UseAppDomainExceptionHandler()
    .UseAppProblemDetails()
    .UseAppAuthentication()
    .UseAppAuthorization()
    .UseAppOpenApi()
    .MapDefaultEndpoint(ServiceDefaultConstant.HealthEndpointPath, ServiceDefaultConstant.AliveEndpointPath)
    .UseAppEndpoints();

if (app.Environment.IsDevelopment())
    await using (var scope = app.Services.CreateAsyncScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Applies pending migrations, including their SQL scripts (see SqlScriptMigration)
        if (dbContext.Database.GetMigrations().Any())
            await dbContext.Database.MigrateAsync();
        else
            await dbContext.Database.EnsureCreatedAsync();
    }

app.Run();