using TravelAgency.Shared.Infrastructure.Extensions;

namespace TravelAgency.Supplier.API.Extensions;

public static class CorsExtensions
{
    public static IServiceCollection AddSupplierCors(this IServiceCollection services, IConfiguration configuration)
        => services.AddSharedCors(configuration, ["http://localhost:3000", "http://localhost:5173"]);

    public static IApplicationBuilder UseSupplierCors(this IApplicationBuilder app)
        => app.UseSharedCors();
}
