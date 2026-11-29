using Microsoft.Extensions.Options;
using MyApp.Host.Gateway.ReverseProxy;
using Yarp.ReverseProxy.Configuration;

namespace MyApp.Host.Gateway.Tests.ReverseProxy;

public sealed partial class ClusterAddressConfigFilterTests
{
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public sealed class Unit
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task ConfigureCluster_ConfiguredCluster_SetsItsAddressOnEveryDestination()
        {
            var filter = Filter(new Dictionary<string, string> { ["back"] = "http://api:8080" });
            var cluster = new ClusterConfig
            {
                ClusterId = "back",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["d1"] = new() { Address = "http://placeholder/" },
                    ["d2"] = new() { Address = "http://placeholder/" },
                },
            };

            var configured = await filter.ConfigureClusterAsync(cluster, Ct);

            configured.Destinations.ShouldNotBeNull().Values.ShouldAllBe(x => x.Address == "http://api:8080");
            configured.Destinations.Keys.ShouldBe(["d1", "d2"], ignoreOrder: true);
        }

        [Fact]
        public async Task ConfigureCluster_ClusterWithoutAddress_ThrowsWithTheMissingKey()
        {
            var filter = Filter(new Dictionary<string, string> { ["back"] = "http://api:8080" });

            var exception = await Should.ThrowAsync<InvalidOperationException>(
                () => filter.ConfigureClusterAsync(new ClusterConfig { ClusterId = "front" }, Ct).AsTask());

            exception.Message.ShouldContain("Gateway:Clusters:front");
        }

        private static ClusterAddressConfigFilter Filter(Dictionary<string, string> clusters)
        {
            return new ClusterAddressConfigFilter(Options.Create(new GatewayOption { Clusters = clusters }));
        }
    }
}
