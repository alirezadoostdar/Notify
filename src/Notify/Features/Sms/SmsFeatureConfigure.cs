using Notify.Features.Sms.Services;

namespace Notify.Features.Sms
{
    public static class SmsFeatureConfigure
    {
        public static IServiceCollection ConfigureSmsFeature(this IServiceCollection services,IConfiguration configuration)
        {
            services.AddHostedService<InquirySmsBackgroundService>();
            services.AddScoped<SmsServices>();

            services.AddKeyedScoped<ISmsProvider, SmsIrProvider>("SmsIrProvider");
            services.AddKeyedScoped<ISmsProvider, KavehNegarProvider>("KavehNegarProvider");

            services.AddHttpClient(FarazSmsProvider.HttpClientName, client =>
            {
                client.BaseAddress = new Uri(FarazSmsProvider.BaseUrl);
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            });
            services.AddKeyedScoped<ISmsProvider>("FarazSmsProvider", (serviceProvider, _) =>
            {
                var httpClient = serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient(FarazSmsProvider.HttpClientName);
                return new FarazSmsProvider(httpClient, serviceProvider.GetRequiredService<IConfiguration>());
            });

            var appSetting = configuration.Get<AppSettings>();

            services.AddDbContext<SmsDbContext>(options =>
            {
                if (appSetting! is null)
                {
                    throw new ArgumentNullException(nameof(appSetting));
                }

                var svcDbContext = appSetting.SvcDbContext;
                options.UseMongoDB(svcDbContext.Host, svcDbContext.DatabaseName);
            });

            return services;
        }
    }
}
