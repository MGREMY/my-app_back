namespace MyApp.Host.Gateway.Extension.Configuration;

public static class AuthorizationConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppAuthorization()
        {
            builder.Services.AddAuthorization();

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppAuthorization()
        {
            app.UseAuthorization();

            return app;
        }
    }
}