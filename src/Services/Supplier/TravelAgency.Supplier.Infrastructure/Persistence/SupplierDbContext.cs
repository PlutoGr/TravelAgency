using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence;

public sealed class SupplierDbContext : DbContext
{
    public DbSet<MealType> MealTypes => Set<MealType>();
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<SourceSchedule> SourceSchedules => Set<SourceSchedule>();
    public DbSet<SourceBudgetDay> SourceBudgetDays => Set<SourceBudgetDay>();
    public DbSet<SourceRun> Runs => Set<SourceRun>();
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<Resort> Resorts => Set<Resort>();
    public DbSet<DepartureCity> DepartureCities => Set<DepartureCity>();
    public DbSet<Operator> Operators => Set<Operator>();
    public DbSet<Hotel> Hotels => Set<Hotel>();
    public DbSet<SourceDictionaryMap> SourceDictionaryMaps => Set<SourceDictionaryMap>();
    public DbSet<HotelMapping> HotelMappings => Set<HotelMapping>();
    public DbSet<HotelMappingPhoto> HotelMappingPhotos => Set<HotelMappingPhoto>();
    public DbSet<SearchSession> SearchSessions => Set<SearchSession>();
    public DbSet<SearchOffer> SearchOffers => Set<SearchOffer>();
    public DbSet<PriceFromSnapshot> PriceFromSnapshots => Set<PriceFromSnapshot>();
    public DbSet<ShowcaseDirection> ShowcaseDirections => Set<ShowcaseDirection>();
    public DbSet<ShowcaseDirectionDay> ShowcaseDirectionDays => Set<ShowcaseDirectionDay>();
    public DbSet<ShowcaseDirectionLog> ShowcaseDirectionLogs => Set<ShowcaseDirectionLog>();
    public DbSet<ShowcaseDirectionSuggestion> ShowcaseDirectionSuggestions => Set<ShowcaseDirectionSuggestion>();

    public SupplierDbContext(DbContextOptions<SupplierDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SupplierDbContext).Assembly);
    }
}
