using Microsoft.Extensions.Options;

namespace MyApp.Host.Gateway.Extension.Configuration;

public static class GatewayOptionConfiguration
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        /// <summary>
        ///     Bind <see cref="GatewayOption" /> to the <see cref="GatewayOption.SectionKey" /> section, validated by
        ///     <see cref="GatewayOptionValidator" /> at startup (and on first read). Every configuration that needs a
        ///     setting reads it through <see cref="IOptions{TOptions}" />: call this first.
        /// </summary>
        public TBuilder AddAppOptions()
        {
            builder.Services.AddSingleton<IValidateOptions<GatewayOption>, GatewayOptionValidator>();
            builder.Services
                .AddOptions<GatewayOption>()
                .BindConfiguration(GatewayOption.SectionKey)
                // The binder does not keep the comparer of the initial dictionary: cluster ids are case-insensitive
                .PostConfigure(options =>
                    options.Clusters = new Dictionary<string, string>(options.Clusters, StringComparer.OrdinalIgnoreCase))
                .ValidateOnStart();

            return builder;
        }
    }
}
