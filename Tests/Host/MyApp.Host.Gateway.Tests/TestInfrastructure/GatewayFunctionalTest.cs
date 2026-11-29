using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using MyApp.Tests.Shared.Containers;

namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>
/// Base of the Gateway tests: the shared <see cref="GatewayFactory" /> host, fake backends and identity provider reset
/// before each test. Sessions are unique per test (<see cref="TestSession.Create" />), so Redis is not flushed: it also
/// holds the Data Protection keys of the host.
/// </summary>
/// <param name="containers">Containers of the assembly.</param>
/// <param name="factory">Gateway host shared by the classes of the Gateway collection.</param>
public abstract class GatewayFunctionalTest(ContainersFixture containers, GatewayFactory factory) : IAsyncLifetime
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected GatewayFactory Factory => factory;
    protected FakeIdentityProvider IdentityProvider => factory.IdentityProvider;
    protected FakeBackend Api => factory.Api;
    protected FakeBackend Front => factory.Front;

    private readonly List<HttpClient> _clients = [];

    public async ValueTask InitializeAsync()
    {
        await factory.EnsureStartedAsync(containers);

        IdentityProvider.Reset();
        Api.Reset();
        Front.Reset();
    }

    public ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
            client.Dispose();

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// New anonymous browser: own cookies, HTTPS (the <c>__Host-</c> cookies are <c>Secure</c>), redirects not followed.
    /// </summary>
    protected HttpClient CreateClient()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        _clients.Add(client);

        return client;
    }

    /// <summary>New browser signed in with <paramref name="session" />.</summary>
    protected Task<HttpClient> CreateClientAsync(TestSession session)
    {
        return CreateClient().WithSessionAsync(session, Ct);
    }

    protected static async Task<ProblemDetails> ReadProblemWithCodeAsync(HttpResponseMessage response, string code)
    {
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct)).ShouldNotBeNull();
        problem.Extensions.ShouldContainKey("code");
        problem.Extensions["code"].ShouldBeOfType<JsonElement>().GetString().ShouldBe(code);

        return problem;
    }
}
