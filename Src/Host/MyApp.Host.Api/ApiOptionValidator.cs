using Microsoft.Extensions.Options;

namespace MyApp.Host.Api;

/// <summary>
///     Checks the required settings of <see cref="ApiOption" />. Every missing key is reported in one failure, so they
///     can all be fixed in one go.
/// </summary>
internal sealed class ApiOptionValidator : IValidateOptions<ApiOption>
{
    public ValidateOptionsResult Validate(string? name, ApiOption options)
    {
        List<string> missingSettings = [];

        Require(options.Database.ConnectionString, "Database:ConnectionString");
        Require(options.Cache.ConnectionString, "Cache:ConnectionString");
        Require(options.Auth.Domain, "Auth:Domain");
        Require(options.Auth.Audience, "Auth:Audience");
        Require(options.Services.DataPath, "Services:DataPath");

        return missingSettings is []
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"Missing configuration: {string.Join(", ", missingSettings)}");

        void Require(string value, string path)
        {
            if (string.IsNullOrWhiteSpace(value))
                missingSettings.Add($"{ApiOption.SectionKey}:{path}");
        }
    }
}
