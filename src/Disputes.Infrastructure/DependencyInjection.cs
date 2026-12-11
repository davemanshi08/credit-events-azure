using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Disputes.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Disputes.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddDisputesInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<DisputesDbContext>(o => o.UseSqlServer(config.GetConnectionString("Disputes"),
            sql => sql.EnableRetryOnFailure(5)));
        services.AddScoped<IDisputeRepository, DisputeRepository>();
        services.AddScoped<IOutbox, EfOutbox>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<DisputeCommands>();
        services.AddScoped<OutboxRelay>();

        // Managed identity in Azure, developer login locally — no connection-string secrets.
        var ns = config["ServiceBus:FullyQualifiedNamespace"];
        if (!string.IsNullOrEmpty(ns))
        {
            services.AddSingleton(_ => new ServiceBusClient(ns, new DefaultAzureCredential()));
            services.AddSingleton(sp => sp.GetRequiredService<ServiceBusClient>().CreateSender(config["ServiceBus:Topic"] ?? "dispute-events"));
            services.AddSingleton<IEventPublisher, ServiceBusEventPublisher>();
        }
        return services;
    }
}
