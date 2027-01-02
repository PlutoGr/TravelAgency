using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Options;
using Serilog;
using TravelAgency.TourvisorFake.API.Catalog;
using TravelAgency.TourvisorFake.API.Http;
using TravelAgency.TourvisorFake.API.Options;
using TravelAgency.TourvisorFake.API.Search;
using TravelAgency.TourvisorFake.API.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.WithMachineName()
        .Enrich.FromLogContext();
});

Program.ConfigureServices(builder);

var app = builder.Build();
Program.ConfigurePipeline(app);
app.Run();

public partial class Program
{
    private static readonly HashSet<string> AllowedEnvironments = new(StringComparer.OrdinalIgnoreCase)
    {
        "Staging",
        "Development",
        "Testing"
    };

    public static void ConfigureServices(WebApplicationBuilder builder)
    {
        if (!AllowedEnvironments.Contains(builder.Environment.EnvironmentName))
        {
            throw new InvalidOperationException(
                "Имитация Tourvisor запускается только в окружениях Staging, Development и Testing.");
        }

        builder.Services.Configure<TourvisorFakeOptions>(builder.Configuration.GetSection(TourvisorFakeOptions.SectionName));
        builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.SectionName));

        var fake = builder.Configuration.GetSection(TourvisorFakeOptions.SectionName).Get<TourvisorFakeOptions>()
            ?? new TourvisorFakeOptions();
        if (string.IsNullOrWhiteSpace(fake.Token))
        {
            throw new InvalidOperationException(
                "TourvisorFake:Token обязателен. Без токена сервис не запускается.");
        }

        var storage = builder.Configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>()
            ?? new StorageOptions();
        if (string.IsNullOrWhiteSpace(storage.ServiceUrl)
            || string.IsNullOrWhiteSpace(storage.AccessKey)
            || string.IsNullOrWhiteSpace(storage.SecretKey)
            || string.IsNullOrWhiteSpace(storage.BucketName))
        {
            throw new InvalidOperationException("Настройки Storage для MinIO обязательны.");
        }

        builder.Services.AddSingleton(sp =>
            sp.GetRequiredService<IOptions<TourvisorFakeOptions>>().Value);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<TourvisorFakeOptions>();
            var directory = PhotoSet.ResolveDirectory(options.PhotoSetDirectory);
            return PhotoSet.Load(directory);
        });
        builder.Services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<TourvisorFakeOptions>();
            var photos = sp.GetRequiredService<PhotoIndex>();
            return CatalogBuilder.Build(options, photos);
        });
        builder.Services.AddSingleton<TourIdMap>();
        builder.Services.AddSingleton<OfferGenerator>();
        builder.Services.AddSingleton<SearchStore>();
        builder.Services.AddSingleton<RateLimitState>();
        builder.Services.AddSingleton<IAmazonS3>(_ =>
        {
            var credentials = new BasicAWSCredentials(storage.AccessKey, storage.SecretKey);
            var config = new AmazonS3Config
            {
                ServiceURL = storage.ServiceUrl,
                ForcePathStyle = storage.ForcePathStyle
            };
            return new AmazonS3Client(credentials, config);
        });
        builder.Services.AddSingleton<IPhotoStorage, PhotoStorage>();
        builder.Services.AddHostedService<PhotoStartupService>();
    }

    public static void ConfigurePipeline(WebApplication app)
    {
        app.UseMiddleware<RequestGuardMiddleware>();

        app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
        app.MapGet("/health/ready", async (CatalogSnapshot catalog, IPhotoStorage storage) =>
        {
            if (catalog.Hotels.Count == 0)
                return Results.Json(new { status = "not-ready" }, statusCode: 503);
            var photosReady = storage.IsReady || await storage.AllPresentAsync(CancellationToken.None);
            return photosReady
                ? Results.Ok(new { status = "ready" })
                : Results.Json(new { status = "not-ready" }, statusCode: 503);
        });

        app.MapTourvisorApi();
    }
}
