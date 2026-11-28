namespace MyApp.Host.Gateway;

public static class GatewayConstant
{
    public const string ReverseProxyConfigPath = "Config/reverse-proxy.json";
    public const string FrontHomePath = "/app/";
    public const string ApiPathPrefix = "/api";

    public static class Cookies
    {
        // "__Host-" is dropped by the browser without Secure: name and policy change together
        public const string Session = "__Host-bff";
        public const string SessionDevelopment = "bff";
    }

    public static class Cache
    {
        public const string Sessions = "gateway-sessions";
        public const string SessionsKeyPrefix = "gateway:sessions";
        public const string DataProtectionKeys = "gateway:dataprotection-keys";
    }

    public static class Claims
    {
        public const string Subject = "sub";
        public const string SessionId = "sid";
        public const string Name = "preferred_username";
        public const string Email = "email";
        public const string Roles = "roles";
    }
}