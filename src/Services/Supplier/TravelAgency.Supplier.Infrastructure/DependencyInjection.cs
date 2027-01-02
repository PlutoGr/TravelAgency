using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Globalization;
using TravelAgency.Supplier.Adapters.DemoAggregator;
using TravelAgency.Supplier.Adapters.DemoPricelist;
using TravelAgency.Supplier.Application;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.Matching;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Application.Hotels;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Hotels;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.Infrastructure.PriceFrom;
using TravelAgency.Supplier.Infrastructure.References;
using TravelAgency.Supplier.Infrastructure.Search;
using TravelAgency.Supplier.Infrastructure.Showcase;
using TravelAgency.Supplier.Application.Showcase;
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
        services.AddSingleton<ISourceAdapter>(sp => CreateDemoAggregator(configuration, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ISourceAdapter>(sp => CreateDemoPricelist(configuration, sp.GetRequiredService<TimeProvider>()));
        services.AddHttpContextAccessor();
        services.AddCurrentUserService();

        services.Configure<SourceHostOptions>(configuration.GetSection(SourceHostOptions.SectionName));
        services.Configure<HotelMatchOptions>(configuration.GetSection(HotelMatchOptions.SectionName));
        services.Configure<SearchOptions>(configuration.GetSection(SearchOptions.SectionName));
        services.AddSingleton<ISourceCredentialReader, SourceCredentialReader>();
        services.AddSingleton<ISourceRegistry, SourceRegistry>();
        services.AddSingleton<SupplierMetrics>();
        services.AddSingleton<ISourceHost, SourceHost>();
        services.AddScoped<ISourceAdminStore, SourceAdminStore>();
        services.AddScoped<IReferenceIngestor, ReferenceIngestor>();
        services.AddScoped<IDictionaryStore, DictionaryStore>();
        services.AddScoped<IMappingAdminStore, MappingAdminStore>();
        services.AddSingleton<HotSessionCache>();
        services.AddSingleton<SearchWorkQueue>();
        services.AddSingleton<ActualizeRateLimiter>();
        services.AddSingleton<SearchService>();
        services.AddSingleton<ISearchService>(sp => sp.GetRequiredService<SearchService>());
        services.AddSingleton<IPriceFromWriter, PriceFromWriter>();
        services.AddSingleton<IPriceFromCollector, PriceFromCollector>();
        services.AddSingleton<IHotelCatalog, HotelCatalog>();
        services.AddSingleton<IHotelDetailsStore, HotelDetailsStore>();
        services.AddSingleton<PriceFromCleanup>();
        services.AddScoped<IShowcaseStore, ShowcaseStore>();
        services.AddSingleton<ShowcaseExpiry>();
        services.AddHostedService<SourceCatalogSynchronizer>();
        services.AddHostedService<SourceSchedulerWorker>();
        services.AddHostedService<SearchWorker>();
        services.AddHostedService<SearchCleanupWorker>();
        services.AddHostedService<PriceFromCleanupWorker>();
        services.AddHostedService<ShowcaseExpiryWorker>();

        return services;
    }

    private static DemoAggregatorAdapter CreateDemoAggregator(IConfiguration configuration, TimeProvider clock)
    {
        var section = configuration.GetSection("Sources:demo-aggregator");
        var seed = int.TryParse(section["Seed"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeed)
            ? parsedSeed
            : DemoAggregatorOptions.DefaultSeed;
        var latency = int.TryParse(section["ResponseLatencyMs"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLatency)
            ? Math.Max(0, parsedLatency)
            : 0;
        var errorShare = double.TryParse(section["ErrorShare"], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedShare)
            ? Math.Clamp(parsedShare, 0, 1)
            : 0;
        return new DemoAggregatorAdapter(
            new DemoAggregatorOptions
            {
                Seed = seed,
                ResponseLatencyMs = latency,
                ErrorShare = errorShare
            },
            clock);
    }

    private static DemoPricelistAdapter CreateDemoPricelist(IConfiguration configuration, TimeProvider clock)
    {
        var section = configuration.GetSection("Sources:demo-pricelist");
        var seed = int.TryParse(section["Seed"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeed)
            ? parsedSeed
            : DemoPricelistOptions.DefaultSeed;
        var latency = int.TryParse(section["ResponseLatencyMs"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLatency)
            ? Math.Max(0, parsedLatency)
            : 0;
        var errorShare = double.TryParse(section["ErrorShare"], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedShare)
            ? Math.Clamp(parsedShare, 0, 1)
            : 0;
        return new DemoPricelistAdapter(
            new DemoPricelistOptions
            {
                Seed = seed,
                ResponseLatencyMs = latency,
                ErrorShare = errorShare
            },
            clock);
    }
}
