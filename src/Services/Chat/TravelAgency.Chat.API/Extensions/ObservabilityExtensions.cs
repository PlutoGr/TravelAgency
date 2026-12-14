using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Core;

namespace TravelAgency.Chat.API.Extensions;

public static class ObservabilityExtensions
{
    public static void AddChatSerilog(this ConfigureHostBuilder host)
    {
        host.UseSerilog((context, services, configuration) =>
        {
            configuration
                .ReadFrom.Configuration(context.Configuration)
                .Enrich.WithMachineName()
                .Enrich.FromLogContext();

            foreach (var sink in services.GetServices<ILogEventSink>())
                configuration.WriteTo.Sink(sink);
        });
    }

    public static IServiceCollection AddChatTracing(this IServiceCollection services)
    {
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("chat-service")));

        return services;
    }
}
