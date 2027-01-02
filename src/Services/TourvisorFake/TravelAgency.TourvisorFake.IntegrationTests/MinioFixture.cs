using Amazon.Runtime;
using Amazon.S3;
using Testcontainers.Minio;

namespace TravelAgency.TourvisorFake.IntegrationTests;

public sealed class MinioFixture : IAsyncLifetime
{
    public const string MinioImage =
        "coollabsio/minio:RELEASE.2025-10-15T17-29-55Z@sha256:4f75fd76598afa23919555d1363e1fb13c632d9bcd4ce8edcf21d3cca2ed0579";

    public const string BucketName = "tourvisor-fake-it";

    private readonly MinioContainer _minio = new MinioBuilder()
        .WithImage(MinioImage)
        .Build();

    public string ServiceUrl => _minio.GetConnectionString();
    public string AccessKey => _minio.GetAccessKey();
    public string SecretKey => _minio.GetSecretKey();

    public async Task InitializeAsync()
    {
        await _minio.StartAsync();
        using var s3 = CreateS3Client();
        await s3.PutBucketAsync(BucketName);
    }

    public AmazonS3Client CreateS3Client() =>
        new(
            new BasicAWSCredentials(AccessKey, SecretKey),
            new AmazonS3Config
            {
                ServiceURL = ServiceUrl,
                ForcePathStyle = true
            });

    public Task DisposeAsync() => _minio.DisposeAsync().AsTask();
}

[CollectionDefinition("minio")]
public sealed class MinioCollection : ICollectionFixture<MinioFixture>;
