using Microsoft.Extensions.Options;

namespace MyApp.Host.Api.Extension.Configuration;

public static class ApiOptionConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        /// <summary>
        ///     Bind <see cref="ApiOption" /> to the <see cref="ApiOption.SectionKey" /> section, validated by
        ///     <see cref="ApiOptionValidator" /> at startup (and on first read). Every configuration that needs a
        ///     setting reads it through <see cref="IOptions{TOptions}" />: call this first.
        /// </summary>
        public TBuilder AddAppOptions()
        {
            builder.Services.AddSingleton<IValidateOptions<ApiOption>, ApiOptionValidator>();
            builder.Services
                .AddOptions<ApiOption>()
                .BindConfiguration(ApiOption.SectionKey)
                .ValidateOnStart();

            return builder;
        }
    }

    extension(IServiceProvider serviceProvider)
    {
        /// <summary>
        ///     The validated <see cref="ApiOption" />, for the registrations that take a factory instead of options.
        /// </summary>
        public ApiOption GetAppOption()
        {
            return serviceProvider.GetRequiredService<IOptions<ApiOption>>().Value;
        }
    }
}
