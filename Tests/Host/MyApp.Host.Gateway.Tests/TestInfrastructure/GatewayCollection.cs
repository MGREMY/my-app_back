namespace MyApp.Host.Gateway.Tests.TestInfrastructure;

/// <summary>
/// Functional and integration classes share one Gateway host, its fake backends and its fake identity provider, reset
/// before each test: they must not run in parallel. Unit classes stay outside of this collection.
/// </summary>
[CollectionDefinition(Name)]
public sealed class GatewayCollection : ICollectionFixture<GatewayFactory>
{
    public const string Name = "Gateway";
}
