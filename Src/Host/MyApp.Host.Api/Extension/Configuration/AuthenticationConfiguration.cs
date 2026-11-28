using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MyApp.Host.Api.Extension.Configuration;

public static class AuthenticationConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        public TBuilder AddAppAuthentication()
        {
            var isDevelopment = builder.Environment.IsDevelopment();

            builder.Services
                .AddAuthentication(options =>
                {
                    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                })
                .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.IncludeErrorDetails = true;
                    options.RequireHttpsMetadata = !isDevelopment;
                });

            builder.Services
                .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<ApiOption>>((options, apiOptions) =>
                {
                    var auth = apiOptions.Value.Auth;

                    options.Authority = auth.Domain;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidAudience = auth.Audience,
                        ValidIssuer = auth.Domain
                    };
                });

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseAppAuthentication()
        {
            app.UseAuthentication();

            return app;
        }
    }
}
