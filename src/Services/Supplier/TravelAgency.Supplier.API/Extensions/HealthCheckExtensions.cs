using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.API.Extensions;

public static class HealthCheckExtensions
{
    public static IServiceCollection AddSupplierHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddDbContextCheck<SupplierDbContext>("supplier-db");

        return services;
    }

    public static IEndpointRouteBuilder MapSupplierHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        endpoints.MapHealthChecks("/health/ready");

        return endpoints;
    }
}
