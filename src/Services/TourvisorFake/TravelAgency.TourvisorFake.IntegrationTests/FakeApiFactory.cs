using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace TravelAgency.TourvisorFake.IntegrationTests;

public sealed class FakeApiFactory : WebApplicationFactory<Program>
{
    public const string TestToken = "tourvisor-fake-test-token";

    private readonly MinioFixture _minio;
    private readonly string _environment;
    private readonly string _profile;
    private readonly string? _token;
    private readonly string? _serviceUrl;
    private readonly Dictionary<string, string> _extra;

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));

    public FakeApiFactory(
        MinioFixture minio,
        string environment = "Testing",
        string profile = "Reduced",
        string? token = TestToken,
        string? serviceUrl = null,
        Dictionary<string, string>? extra = null)
    {
        _minio = minio;
        _environment = environment;
        _profile = profile;
        _token = token;
        _serviceUrl = serviceUrl;
        _extra = extra ?? [];
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.UseSetting("TourvisorFake:Token", _token ?? "");
        builder.UseSetting("TourvisorFake:Profile", _profile);
        builder.UseSetting("TourvisorFake:Seed", "596");
        builder.UseSetting("TourvisorFake:PhotoSetDirectory", PhotoSetDirectory());
        builder.UseSetting("Storage:ServiceUrl", _serviceUrl ?? _minio.ServiceUrl);
        builder.UseSetting("Storage:AccessKey", _minio.AccessKey);
        builder.UseSetting("Storage:SecretKey", _minio.SecretKey);
        builder.UseSetting("Storage:BucketName", MinioFixture.BucketName);
        builder.UseSetting("Storage:Prefix", "tourvisor-fake/");
        builder.UseSetting("Storage:ForcePathStyle", "true");
        foreach (var pair in _extra)
            builder.UseSetting(pair.Key, pair.Value);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public static string PhotoSetDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "hotel-photos");
            if (File.Exists(Path.Combine(candidate, "manifest.json")))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Набор фото не найден.");
    }
}

internal static class TestClientExtensions
{
    public static HttpClient CreateAuthorizedClient(this FakeApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", FakeApiFactory.TestToken);
        return client;
    }

    public static async Task WaitUntilReadyAsync(this HttpClient client, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));
        while (DateTime.UtcNow < until)
        {
            var response = await client.GetAsync("/health/ready");
            if (response.IsSuccessStatusCode)
                return;
            await Task.Delay(200);
        }

        throw new TimeoutException("Сервис не стал ready.");
    }
}
