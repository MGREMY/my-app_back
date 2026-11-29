using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace MyApp.Host.Api.Extension.OpenApi;

/// <summary>
/// Declares the Keycloak OAuth2 security scheme (authorization code + PKCE) used by Scalar's "Authorize" button.
/// Development only, like the rest of the OpenAPI documents.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class KeycloakSecuritySchemeTransformer : IOpenApiDocumentTransformer
{
    private readonly IOptions<ApiOption> _options;

    public KeycloakSecuritySchemeTransformer(IOptions<ApiOption> options)
    {
        _options = options;
    }

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken ct = default)
    {
        var authority = _options.Value.Auth.Domain.TrimEnd('/');

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[ApiConstant.OpenApi.SecurityScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.OAuth2,
            Flows = new OpenApiOAuthFlows
            {
                AuthorizationCode = new OpenApiOAuthFlow
                {
                    AuthorizationUrl = new Uri($"{authority}/protocol/openid-connect/auth"),
                    TokenUrl = new Uri($"{authority}/protocol/openid-connect/token"),
                    Scopes = new Dictionary<string, string>
                    {
                        ["openid"] = "",
                        ["profile"] = "",
                        ["email"] = ""
                    }
                }
            }
        };
        document.Security =
        [
            new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(ApiConstant.OpenApi.SecurityScheme, document)] = []
            }
        ];

        return Task.CompletedTask;
    }
}