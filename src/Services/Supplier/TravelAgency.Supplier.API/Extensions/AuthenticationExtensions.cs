using TravelAgency.Shared.Infrastructure.Extensions;

namespace TravelAgency.Supplier.API.Extensions;

public static class AuthenticationExtensions
{
    public static IServiceCollection AddSupplierAuthentication(this IServiceCollection services, IConfiguration configuration)
        => services.AddJwtAuthentication(configuration);

    public static IServiceCollection AddSupplierAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder().AddRoleHierarchyPolicies();
        return services;
    }
}
