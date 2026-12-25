using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TravelAgency.Identity.Application;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.Features.Auth;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Identity.Infrastructure.Caching;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Identity.Infrastructure.Repositories;
using TravelAgency.Identity.Infrastructure.Seeding;
using TravelAgency.Contracts.Grpc.Booking;
using TravelAgency.Identity.Infrastructure.GrpcClients;
using TravelAgency.Identity.Infrastructure.Http;
using TravelAgency.Identity.Infrastructure.Services;
using TravelAgency.Shared.Infrastructure.Authorization;
using TravelAgency.Shared.Infrastructure.Extensions;

namespace TravelAgency.Identity.Infrastructure.Extensions;

public static class InfrastructureExtensions
{
    /// <summary>
    /// Applies pending EF Core migrations at startup when RunMigrations is enabled
    /// (e.g. in Docker or development) so the database is ready for real data.
    /// </summary>
    public static IApplicationBuilder UseIdentityMigrations(this IApplicationBuilder app)
    {
        var configuration = app.ApplicationServices.GetRequiredService<IConfiguration>();
        var runMigrations = string.Equals(
            configuration["ASPNETCORE_RUN_MIGRATIONS"],
            "true",
            StringComparison.OrdinalIgnoreCase);
        if (!runMigrations && !app.ApplicationServices.GetRequiredService<IHostEnvironment>().IsDevelopment())
            return app;

        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.Database.Migrate();
        return app;
    }

    public static IServiceCollection AddIdentityInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddApplication();
        services.AddSharedMediatRBehaviors();

        var connectionString = configuration.GetConnectionString("IdentityDb");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:IdentityDb is required. Set ConnectionStrings__IdentityDb environment variable or add it to configuration.");

        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<IdentityDbContext>());

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IManagerRightsStore, ManagerRightsStore>();
        services.AddScoped<IManagerTripPhotoStore, ManagerTripPhotoStore>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<ISiteSettingsRepository, SiteSettingsRepository>();
        services.AddScoped<IUserAdminAuditRepository, UserAdminAuditRepository>();
        services.AddScoped<IUserAdminLock, UserAdminLock>();
        services.AddScoped<IUserSessionLock, UserSessionLock>();
        services.AddScoped<IAccountLinkStore, AccountLinkStore>();
        services.AddSingleton<IAccountMailSender, NoOpAccountMailSender>();
        services.AddSingleton(TimeProvider.System);
        services.Configure<AccountLinkSettings>(configuration.GetSection(AccountLinkSettings.SectionName));
        services.AddSingleton<AccountMailComposer>();
        services.AddScoped<AccountSessionPublisher>();

        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IPasswordHasher, PasswordHasherService>();
        services.Configure<LockoutSettings>(configuration.GetSection(LockoutSettings.SectionName));

        var redisConnection = configuration.GetConnectionString("Redis")
            ?? configuration["Lockout:RedisConnection"];
        var useRedis = !string.IsNullOrWhiteSpace(redisConnection);

        if (useRedis)
        {
            services.AddSingleton<IConnectionMultiplexer>(_ =>
                ConnectionMultiplexer.Connect(redisConnection!));
            services.AddSingleton<ILockoutService, RedisLockoutService>();
            services.AddSingleton<IAccountMailQuota, RedisAccountMailQuota>();
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnection;
            });
            services.AddSingleton<ISiteSettingsPublicCache, DistributedSiteSettingsCache>();
        }
        else
        {
            services.AddSingleton<ILockoutService, InMemoryLockoutService>();
            services.AddSingleton<IAccountMailQuota, InMemoryAccountMailQuota>();
            services.AddMemoryCache();
            services.AddSingleton<ISiteSettingsPublicCache, MemorySiteSettingsCache>();
        }
        services.AddSessionRevocation(configuration);
        services.AddHttpContextAccessor();
        services.AddCurrentUserService();
        services.AddGrpcAuthCallOptionsFactory();

        var bookingGrpcAddress = configuration["GrpcClients:BookingServiceUrl"]
            ?? "http://booking-service:8081";
        services.AddGrpcClient<BookingService.BookingServiceClient>(o => o.Address = new Uri(bookingGrpcAddress));
        services.AddScoped<IBookingQueueClient, BookingQueueGrpcClient>();

        services.AddHostedService<IdentityDataSeeder>();

        services.Configure<MediaClientSettings>(configuration.GetSection(MediaClientSettings.SectionName));
        services.AddHttpClient<IAvatarMediaClient, AvatarMediaHttpClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MediaClientSettings>>().Value;
            var baseUrl = string.IsNullOrWhiteSpace(settings.BaseUrl)
                ? "http://media-service:8080"
                : settings.BaseUrl.TrimEnd('/');
            client.BaseAddress = new Uri(baseUrl + "/");
            client.Timeout = TimeSpan.FromSeconds(60);
        });
        services.AddHttpClient<ITripPhotoMediaClient, TripPhotoMediaHttpClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MediaClientSettings>>().Value;
            var baseUrl = string.IsNullOrWhiteSpace(settings.BaseUrl)
                ? "http://media-service:8080"
                : settings.BaseUrl.TrimEnd('/');
            client.BaseAddress = new Uri(baseUrl + "/");
            client.Timeout = TimeSpan.FromSeconds(60);
        });

        return services;
    }
}
