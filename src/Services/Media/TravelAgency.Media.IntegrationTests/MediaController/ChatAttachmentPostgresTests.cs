using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Testcontainers.PostgreSql;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Media.Infrastructure.Repositories;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.IntegrationTests.MediaController;

/// <summary>
/// Параллельные загрузки вложений чата на PostgreSQL: SQLite в памяти не держит Serializable и общее соединение.
/// </summary>
public class ChatAttachmentPostgresTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("media_chat_parallel")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private ChatAttachmentPostgresFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new ChatAttachmentPostgresFactory(_postgres.GetConnectionString());
        _client = _factory.CreateClient();
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 4, 2, 9, 0, 0, TimeSpan.Zero);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Tk07_ConcurrentUploads_WithinLimitAreCreated_AndHourlyLimitHolds()
    {
        var withinLimit = Guid.NewGuid();
        var created = await Task.WhenAll(
            UploadAsync(withinLimit, "p0.pdf"),
            UploadAsync(withinLimit, "p1.pdf"),
            UploadAsync(withinLimit, "p2.pdf"));
        created.Select(response => response.StatusCode).Should().OnlyContain(code => code == HttpStatusCode.Created);
        (await CountOwnerAsync(withinLimit)).Should().Be(3);

        var limited = Guid.NewGuid();
        for (var i = 0; i < 28; i++)
        {
            var ok = await UploadAsync(limited, $"c{i}.pdf");
            ok.StatusCode.Should().Be(HttpStatusCode.Created, $"seed {i}");
        }

        var racing = await Task.WhenAll(
            UploadAsync(limited, "r0.pdf"),
            UploadAsync(limited, "r1.pdf"),
            UploadAsync(limited, "r2.pdf"),
            UploadAsync(limited, "r3.pdf"),
            UploadAsync(limited, "r4.pdf"));
        racing.Count(response => response.StatusCode == HttpStatusCode.Created).Should().Be(2);
        racing.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(3);
        racing.Should().OnlyContain(response =>
            response.StatusCode == HttpStatusCode.Created
            || response.StatusCode == HttpStatusCode.TooManyRequests);
        (await CountOwnerAsync(limited)).Should().Be(30);
    }

    private async Task<HttpResponseMessage> UploadAsync(Guid userId, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/media/upload?purpose=chat-attachment");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(userId.ToString(), AppRoles.Client));
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent([0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34]);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(file, "file", name);
        request.Content = content;
        return await _client.SendAsync(request);
    }

    private async Task<int> CountOwnerAsync(Guid ownerId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        var owner = ownerId.ToString();
        return await db.MediaFiles.CountAsync(file =>
            file.OwnerId == owner && file.Purpose == MediaPurposes.ChatAttachment);
    }
}

public sealed class ChatAttachmentPostgresFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public IStorageService StorageService { get; } = Substitute.For<IStorageService>();
    public IImageProcessingService ImageProcessingService { get; } = Substitute.For<IImageProcessingService>();
    public IAntivirusScanner Antivirus { get; } = Substitute.For<IAntivirusScanner>();
    public IUserAccountLookup Accounts { get; } = Substitute.For<IUserAccountLookup>();
    public IChatAttachmentLookup ChatAttachments { get; } = Substitute.For<IChatAttachmentLookup>();
    public IChatAccessLookup ChatAccess { get; } = Substitute.For<IChatAccessLookup>();
    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 4, 2, 9, 0, 0, TimeSpan.Zero));

    public ChatAttachmentPostgresFactory(string connectionString)
    {
        _connectionString = connectionString;

        StorageService
            .UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("storage-key"));
        ImageProcessingService.IsImage(Arg.Any<string>()).Returns(false);
        Antivirus
            .ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new AntivirusScanResult(AntivirusVerdict.Clean, null));
        Accounts
            .FindAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => new UserAccount(call.Arg<Guid>(), AppRoles.Client));
        ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
        ChatAccess
            .CanAccessAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:MediaDb", _connectionString);
        builder.UseSetting("JwtSettings:SigningKey", "test-signing-key-must-be-at-least-32-chars-long!");
        builder.UseSetting("ASPNETCORE_RUN_MIGRATIONS", "false");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MediaDb"] = _connectionString,
                ["JwtSettings:Issuer"] = "test-issuer",
                ["JwtSettings:Audience"] = "test-audience",
                ["JwtSettings:SigningKey"] = "test-signing-key-must-be-at-least-32-chars-long!",
                ["JwtSettings:ValidateLifetime"] = "false",
                ["Storage:ServiceUrl"] = "http://localhost:9000",
                ["Storage:AccessKey"] = "test",
                ["Storage:SecretKey"] = "test",
                ["Storage:BucketName"] = "test",
                ["Storage:PresignTtlMinutes"] = "60",
                ["Upload:MaxFileSizeBytes"] = "10485760",
                ["Upload:ChatAttachmentUploadsPerHour"] = "30",
                ["QuarantineScan:Enabled"] = "false",
                ["QuarantineScan:RetryDelay"] = "00:01:00",
                ["UnsentChatAttachmentCleanup:Enabled"] = "false",
                ["ASPNETCORE_RUN_MIGRATIONS"] = "false",
            });
        });

        builder.ConfigureServices(services =>
        {
            var s3Mock = Substitute.For<IAmazonS3>();
            s3Mock.ListBucketsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ListBucketsResponse
                {
                    Buckets = [new S3Bucket { BucketName = "test" }]
                }));
            services.RemoveAll<IAmazonS3>();
            services.AddSingleton(s3Mock);

            services.RemoveAll<IStorageService>();
            services.AddScoped(_ => StorageService);
            services.RemoveAll<IImageProcessingService>();
            services.AddScoped(_ => ImageProcessingService);

            services.RemoveAll<DbContextOptions<MediaDbContext>>();
            services.RemoveAll<MediaDbContext>();
            var npgsql = new DbContextOptionsBuilder<MediaDbContext>()
                .UseNpgsql(_connectionString)
                .Options;
            services.AddScoped<MediaDbContext>(_ => new MediaDbContext(npgsql));
            services.AddScoped<DbContextOptions<MediaDbContext>>(_ => npgsql);
            services.AddScoped<IMediaFileRepository, MediaFileRepository>();

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<IAntivirusScanner>();
            services.AddSingleton(Antivirus);
            services.RemoveAll<IUserAccountLookup>();
            services.AddSingleton(Accounts);
            services.RemoveAll<IChatAttachmentLookup>();
            services.AddSingleton(ChatAttachments);
            services.RemoveAll<IChatAccessLookup>();
            services.AddSingleton(ChatAccess);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = false,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = "test-issuer",
                    ValidAudience = "test-audience",
                    IssuerSigningKey = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes("test-signing-key-must-be-at-least-32-chars-long!")),
                    ClockSkew = TimeSpan.Zero,
                    RoleClaimType = System.Security.Claims.ClaimTypes.Role
                };
            });
        });
    }

    public new HttpClient CreateClient()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        db.Database.Migrate();
        return base.CreateClient();
    }
}
