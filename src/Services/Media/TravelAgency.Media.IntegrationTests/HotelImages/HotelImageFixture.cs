using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Minio;
using Testcontainers.PostgreSql;
using TravelAgency.Media.API.Extensions;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Media.Infrastructure.Repositories;
using TravelAgency.Media.IntegrationTests.Storage;
using TravelAgency.Testing;

namespace TravelAgency.Media.IntegrationTests.HotelImages;

/// <summary>
/// Media на Kestrel с PostgreSQL и MinIO: потоковая загрузка hotel-image и публичная отдача.
/// </summary>
public sealed class HotelImageFixture : IAsyncLifetime
{
    public const string ServiceToken = "test-internal-token";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_media_hotel")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly MinioContainer _minio = new MinioBuilder()
        .WithImage(MinioStorageFixture.MinioImage)
        .Build();

    private KestrelLoopbackListeners? _listeners;

    private WebApplication? _app;
    private string _bucket = "hotel-media";

    public string Address { get; private set; } = string.Empty;
    public string GrpcAddress { get; private set; } = string.Empty;
    public IServiceProvider Services => _app!.Services;
    public Func<IMediaFileRepository, IMediaFileRepository>? RepositoryDecorator { get; set; }

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        await _minio.StartAsync();
        using (var s3 = CreateS3())
            await s3.PutBucketAsync(_bucket);

        await StartAppAsync();
    }

    public async Task RestartAppAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }

        // Сокет gRPC после остановки Kestrel нельзя слушать повторно: новый процесс получает новые порты.
        _listeners?.Dispose();
        _listeners = null;
        await StartAppAsync();
    }

    public AmazonS3Client CreateS3() =>
        new(
            new BasicAWSCredentials(_minio.GetAccessKey(), _minio.GetSecretKey()),
            new AmazonS3Config
            {
                ServiceURL = _minio.GetConnectionString(),
                ForcePathStyle = true
            });

    public async Task<int> CountStoredObjectsAsync()
    {
        using var s3 = CreateS3();
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = _bucket });
        return listed.S3Objects?.Count ?? 0;
    }

    public async Task<int> CountMediaFilesAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        return await db.MediaFiles.CountAsync();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _listeners?.Dispose();
        await _minio.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private async Task StartAppAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });

        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _listeners = new KestrelLoopbackListeners();
        _listeners.Configure(builder.WebHost);
        builder.Host.AddMediaSerilog();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MediaDb"] = _postgres.GetConnectionString(),
            ["JwtSettings:Issuer"] = "test-issuer",
            ["JwtSettings:Audience"] = "test-audience",
            ["JwtSettings:SigningKey"] = "test-signing-key-must-be-at-least-32-chars-long!",
            ["JwtSettings:ValidateLifetime"] = "false",
            ["GrpcSettings:InternalServiceToken"] = ServiceToken,
            ["Storage:ServiceUrl"] = _minio.GetConnectionString(),
            ["Storage:AccessKey"] = _minio.GetAccessKey(),
            ["Storage:SecretKey"] = _minio.GetSecretKey(),
            ["Storage:BucketName"] = _bucket,
            ["Storage:ForcePathStyle"] = "true",
            ["ASPNETCORE_RUN_MIGRATIONS"] = "true",
            ["QuarantineScan:Enabled"] = "false",
            ["UnsentChatAttachmentCleanup:Enabled"] = "false",
            ["HotelImageUpload:RejectedDrainMaxBytes"] = "33554432",
            ["HotelImageUpload:RejectedDrainTimeout"] = "00:00:02"
        });

        Program.ConfigureServices(builder.Services, builder.Configuration);

        if (RepositoryDecorator is not null)
        {
            builder.Services.RemoveAll<IMediaFileRepository>();
            builder.Services.AddScoped<MediaFileRepository>();
            builder.Services.AddScoped<IMediaFileRepository>(sp =>
                RepositoryDecorator(sp.GetRequiredService<MediaFileRepository>()));
        }

        _app = builder.Build();
        Program.ConfigurePipeline(_app);
        await _app.StartAsync();
        Address = _listeners.RestAddress;
        GrpcAddress = _listeners.GrpcAddress;
    }
}
