using System.Net;

namespace MyApp.Host.Gateway.Services;

public sealed partial class UserSyncService
{
    [LoggerMessage(LogLevel.Error, "sync-user unreachable, login refused")]
    partial void LogSyncUserUnreachableLoginRefused(Exception httpRequestException);

    [LoggerMessage(LogLevel.Information, "sync-user refused the login: {StatusCode}")]
    partial void LogSyncUserRefusedTheLoginAsForbidden(HttpStatusCode statusCode);

    [LoggerMessage(LogLevel.Error, "sync-user refused the login: {StatusCode}")]
    partial void LogSyncUserRefusedTheLoginNotAsForbidden(HttpStatusCode statusCode);
}