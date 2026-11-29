using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>
/// The real Gateway (<c>Program</c>) in the <see cref="EnvironmentName" /> environment (not Development: production
/// cookie names and policies), on the Redis container. Its clusters are two <see cref="FakeBackend" />s and Keycloak
/// is the <see cref="FakeIdentityProvider" />. Every required <c>Gateway:*</c> setting is given explicitly.
/// </summary>
/// <remarks>
/// Shared by the <see cref="GatewayCollection" /> and started lazily by <see cref="EnsureStartedAsync" />, so a
/// unit-only run never starts Docker nor the host.
/// </remarks>
public sealed class GatewayFactory : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";

    /// <summary>Test-only endpoint creating the session posted as a <see cref="TestSession" />.</summary>
    public const string SignInPath = "/__tests/sign-in";

    private readonly Lock _lock = new();
    private ContainersFixture? _containers;
    private Task? _start;

    public FakeIdentityProvider IdentityProvider { get; } = new();

    /// <summary>The <c>back</c> cluster (the API).</summary>
    public FakeBackend Api { get; private set; } = null!;

    /// <summary>The <c>front</c> cluster.</summary>
    public FakeBackend Front { get; private set; } = null!;

    public Task EnsureStartedAsync(ContainersFixture containers)
    {
        lock (_lock)
            return _start ??= StartAsync(containers);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        if (Api is not null)
            await Api.DisposeAsync();
        if (Front is not null)
            await Front.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var containers = _containers
                         ?? throw new InvalidOperationException($"Call {nameof(EnsureStartedAsync)} first.");

        builder
            .UseEnvironment(EnvironmentName)
            .UseSetting("Gateway:Clusters:back", Api.Address)
            .UseSetting("Gateway:Clusters:front", Front.Address)
            .UseSetting("Gateway:Cache:ConnectionString", containers.CacheConnectionString)
            .UseSetting("Gateway:Auth:Authority", FakeIdentityProvider.Issuer)
            .UseSetting("Gateway:Auth:ClientId", FakeIdentityProvider.ClientId)
            .UseSetting("Gateway:Auth:ClientSecret", FakeIdentityProvider.ClientSecret)
            .UseSetting("Gateway:Auth:Scopes:0", "openid")
            .UseSetting("Gateway:Auth:Audience", FakeIdentityProvider.ApiAudience)
            .UseSetting("Gateway:Session:IdleTimeout", "00:30:00")
            .ConfigureTestServices(services =>
            {
                // Set before the post-configuration of the handlers, which then keep it instead of fetching metadata
                services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme,
                    options => options.ConfigurationManager = IdentityProvider);
                services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                    options => options.ConfigurationManager = IdentityProvider);

                services.AddHttpClient(GatewayConstant.HttpClients.Keycloak)
                    .ConfigurePrimaryHttpMessageHandler(IdentityProvider.CreateHandler);

                services.AddTransient<IStartupFilter, SignInStartupFilter>();
            });
    }

    private async Task StartAsync(ContainersFixture containers)
    {
        await containers.EnsureStartedAsync();
        Api = await FakeBackend.StartAsync();
        Front = await FakeBackend.StartAsync();
        _containers = containers;

        // Builds and starts the host
        _ = Services;
    }

    /// <summary>
    /// Maps <see cref="SignInPath" /> before the pipeline of <c>Program</c>: the session is written by the real cookie
    /// handler and ticket store, as at the end of an OIDC login.
    /// </summary>
    private sealed class SignInStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                // Not app.Map: it moves the path to PathBase, and the cookie handler scopes the cookie to PathBase
                app.Use(async (context, nextMiddleware) =>
                {
                    if (!context.Request.Path.Equals(SignInPath))
                    {
                        await nextMiddleware(context);
                        return;
                    }

                    var session = await context.Request.ReadFromJsonAsync<TestSession>(context.RequestAborted)
                                  ?? throw new InvalidOperationException("No session posted.");
                    await session.SignInAsync(context);
                });

                next(app);
            };
        }
    }
}
