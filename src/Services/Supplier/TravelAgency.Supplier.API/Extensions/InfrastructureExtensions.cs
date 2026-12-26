namespace TravelAgency.Supplier.API.Extensions;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddSupplierInfrastructure(this IServiceCollection services, IConfiguration configuration)
        => TravelAgency.Supplier.Infrastructure.DependencyInjection.AddSupplierInfrastructure(services, configuration);

    public static IApplicationBuilder UseSupplierMigrations(this IApplicationBuilder app)
        => TravelAgency.Supplier.Infrastructure.DependencyInjection.UseSupplierMigrations(app);
}
