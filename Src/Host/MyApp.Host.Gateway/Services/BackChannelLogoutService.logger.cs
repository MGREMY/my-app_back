namespace MyApp.Host.Gateway.Services;

public sealed partial class BackChannelLogoutService
{
    [LoggerMessage(LogLevel.Warning, Message = "Invalid token received from back channel logout")]
    private partial void LogInvalidTokenReceivedFromBackChannelLogout(Exception e);

    [LoggerMessage(LogLevel.Warning, Message = "Invalid claims received from back channel logout")]
    private partial void LogInvalidClaimsReceivedFromBackChannelLogout();

    [LoggerMessage(LogLevel.Information, Message = "Session removed from back channel logout: {Sid}")]
    private partial void LogSessionRemovedFromBackChannelLogout(string sid);
}