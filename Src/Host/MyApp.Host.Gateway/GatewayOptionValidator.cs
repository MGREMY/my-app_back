using Microsoft.Extensions.Options;

namespace MyApp.Host.Gateway;

/// <summary>
///     Checks the required settings of <see cref="GatewayOption" />. Every missing key is reported in one failure, so
///     they can all be fixed in one go.
/// </summary>
internal sealed class GatewayOptionValidator : IValidateOptions<GatewayOption>
{
    public ValidateOptionsResult Validate(string? name, GatewayOption options)
    {
        List<string> missingSettings = [];

        foreach (var (clusterId, address) in options.Clusters)
            Require(address, $"Clusters:{clusterId}");
        Require(options.Cache.ConnectionString, "Cache:ConnectionString");
        Require(options.Auth.Authority, "Auth:Authority");
        Require(options.Auth.ClientId, "Auth:ClientId");
        Require(options.Auth.ClientSecret, "Auth:ClientSecret");
        if (options.Auth.Scopes is []
            || options.Auth.Scopes.Any(string.IsNullOrWhiteSpace)
            || !options.Auth.Scopes.Contains("openid"))
            AddMissing("Auth:Scopes");
        if (options.Session.IdleTimeout <= TimeSpan.Zero)
            AddMissing("Session:IdleTimeout");
        Require(options.Auth.Audience, "Auth:Audience");
        // Since we call the API to sync the user, the API cluster must be defined
        if (!options.Clusters.ContainsKey(GatewayConstant.Clusters.Back))
            AddMissing($"Clusters:{GatewayConstant.Clusters.Back}");
        if (!options.Clusters.ContainsKey(GatewayConstant.Clusters.Front))
            AddMissing($"Clusters:{GatewayConstant.Clusters.Front}");

        return missingSettings is []
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"Missing configuration: {string.Join(", ", missingSettings)}");

        void Require(string value, string path)
        {
            if (string.IsNullOrWhiteSpace(value))
                AddMissing(path);
        }

        void AddMissing(string path)
        {
            missingSettings.Add($"{GatewayOption.SectionKey}:{path}");
        }
    }
}