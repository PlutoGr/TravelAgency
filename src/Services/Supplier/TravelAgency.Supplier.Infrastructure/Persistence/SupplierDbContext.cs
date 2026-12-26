using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence;

public sealed class SupplierDbContext : DbContext
{
    public DbSet<MealType> MealTypes => Set<MealType>();

    public SupplierDbContext(DbContextOptions<SupplierDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SupplierDbContext).Assembly);
    }
}
