using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EVMTracker.Notification.Infrastructure.Hyperliquid;

public static class HyperliquidRegistration
{
    public static IServiceCollection AddHyperliquidMonitoring(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HyperliquidMonitoringOptions>()
            .Bind(configuration.GetSection("HyperliquidMonitoring"))
            .Validate(options => options.PollInterval >= TimeSpan.FromSeconds(2) && options.InitialLookback >= TimeSpan.Zero && options.InitialLookback <= TimeSpan.FromDays(1) && options.MaximumPagesPerPoll > 0,
                "Hyperliquid monitoring options are invalid.")
            .ValidateOnStart();
        services.AddHttpClient<HyperliquidClient>(client =>
        {
            client.BaseAddress = new Uri("https://api.hyperliquid.xyz/");
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddHostedService<HyperliquidMonitoringWorker>();
        return services;
    }
}
