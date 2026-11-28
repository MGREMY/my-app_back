using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

namespace MyApp.Host.Api.Extension.Configuration;

public static class CorsConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppCors()
        {
            builder.Services.AddCors();
            builder.Services
                .AddOptions<CorsOptions>()
                .Configure<IOptions<ApiOption>>((options, apiOptions) =>
                {
                    options.AddDefaultPolicy(policy =>
                    {
                        policy
                            .WithOrigins(apiOptions.Value.Cors.Origins)
                            .AllowAnyMethod()
                            .AllowAnyHeader()
                            .AllowCredentials()
                            .WithExposedHeaders("Content-Disposition");
                    });
                });

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppCors()
        {
            app.UseCors();

            return app;
        }
    }
}
