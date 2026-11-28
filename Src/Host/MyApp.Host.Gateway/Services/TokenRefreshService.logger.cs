using System.Net;

namespace MyApp.Host.Gateway.Services;

public sealed partial class TokenRefreshService
{
    [LoggerMessage(LogLevel.Information, "Token refresh rejected by the identity provider: {StatusCode}")]
    partial void LogTokenRefreshRejectedByTheIdentityProviderStatusCode(HttpStatusCode statusCode);

    [LoggerMessage(LogLevel.Error, "Token refresh failed: {StatusCode}")]
    partial void LogTokenRefreshFailedByTheIdentityProviderStatusCode(HttpStatusCode statusCode);

    [LoggerMessage(LogLevel.Error, "Identity provider unreachable during token refresh")]
    partial void LogTokenRefreshFailedByTheIdentityProviderUnreachable(Exception e);
}