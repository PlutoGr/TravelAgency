using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TravelAgency.Supplier.Application;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Shared.Infrastructure.Extensions;

namespace TravelAgency.Supplier.Infrastructure;

public static class DependencyInjection
{
    public static IApplicationBuilder UseSupplierMigrations(this IApplicationBuilder app)
    {
        var configuration = app.ApplicationServices.GetRequiredService<IConfiguration>();
        var runMigrations = string.Equals(
            configuration["ASPNETCORE_RUN_MIGRATIONS"],
            "true", StringComparison.OrdinalIgnoreCase);

        if (!runMigrations && !app.ApplicationServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
            return app;

        var connectionString = configuration.GetConnectionString("SupplierDb");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:SupplierDb is required.");

        SupplierDatabase.EnsureCreated(connectionString);

        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        db.Database.Migrate();
        return app;
    }

    public static IServiceCollection AddSupplierInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSupplierApplication();
        services.AddSharedMediatRBehaviors();

        var connectionString = configuration.GetConnectionString("SupplierDb");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:SupplierDb is required. Set ConnectionStrings__SupplierDb environment variable or add it to configuration.");

        services.AddDbContext<SupplierDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddCurrentUserService();

        services.Configure<SourceHostOptions>(configuration.GetSection(SourceHostOptions.SectionName));
        services.AddSingleton<ISourceCredentialReader, SourceCredentialReader>();
        services.AddSingleton<ISourceRegistry, SourceRegistry>();
        services.AddSingleton<SupplierMetrics>();
        services.AddSingleton<ISourceHost, SourceHost>();
        services.AddScoped<ISourceAdminStore, SourceAdminStore>();
        services.AddHostedService<SourceCatalogSynchronizer>();
        services.AddHostedService<SourceSchedulerWorker>();

        return services;
    }
}
