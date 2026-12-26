using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace TravelAgency.Supplier.Infrastructure.Persistence;

/// <summary>
/// Фабрика контекста для команд dotnet ef.
/// </summary>
internal sealed class DesignTimeSupplierDbContextFactory : IDesignTimeDbContextFactory<SupplierDbContext>
{
    public SupplierDbContext CreateDbContext(string[] args)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(Path.Combine(Directory.GetCurrentDirectory(), "../TravelAgency.Supplier.API"))
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = config.GetConnectionString("SupplierDb");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                "Для миграций нужна строка ConnectionStrings:SupplierDb. Задайте ConnectionStrings__SupplierDb.");

        var options = new DbContextOptionsBuilder<SupplierDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new SupplierDbContext(options);
    }
}
