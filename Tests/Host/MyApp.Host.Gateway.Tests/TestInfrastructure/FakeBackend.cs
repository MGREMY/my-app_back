using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>What a backend received from the Gateway.</summary>
/// <param name="Method">HTTP method.</param>
/// <param name="Path">Path, query string included.</param>
/// <param name="Headers">Request headers (names case-insensitive).</param>
public sealed record BackendRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name)
    {
        return Headers.TryGetValue(name, out var value) ? value : null;
    }
}

/// <summary>
/// A real HTTP server on a loopback port, standing for a YARP cluster (the API or the front): YARP forwards over the
/// network, never in memory. It answers <c>200</c> to everything and records what it received.
/// </summary>
public sealed class FakeBackend : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<BackendRequest> _requests = new();

    private FakeBackend(WebApplication app)
    {
        _app = app;
        _app.Run(async context =>
        {
            var headers = context.Request.Headers.ToDictionary(
                x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            _requests.Enqueue(new BackendRequest(
                context.Request.Method,
                $"{context.Request.Path}{context.Request.QueryString}",
                headers));

            await context.Response.WriteAsync("backend", context.RequestAborted);
        });
    }

    public string Address { get; private set; } = string.Empty;

    /// <summary>Requests received since the last <see cref="Reset" />, in order.</summary>
    public IReadOnlyList<BackendRequest> Requests => [.. _requests];

    public static async Task<FakeBackend> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();

        var backend = new FakeBackend(builder.Build());
        await backend._app.StartAsync();
        backend.Address = backend._app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();

        return backend;
    }

    public void Reset()
    {
        _requests.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
    }
}
