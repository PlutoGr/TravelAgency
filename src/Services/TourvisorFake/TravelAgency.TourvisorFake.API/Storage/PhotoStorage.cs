using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using TravelAgency.TourvisorFake.API.Catalog;
using TravelAgency.TourvisorFake.API.Options;

namespace TravelAgency.TourvisorFake.API.Storage;

internal interface IPhotoStorage
{
    Task EnsureReadyAsync(CancellationToken ct);
    Task<bool> AllPresentAsync(CancellationToken ct);
    Task<Stream?> OpenAsync(string fileName, CancellationToken ct);
    bool IsReady { get; }
}

internal sealed class PhotoStorage : IPhotoStorage
{
    private readonly IAmazonS3 _s3;
    private readonly StorageOptions _storage;
    private readonly TourvisorFakeOptions _options;
    private readonly PhotoIndex _photos;
    private readonly TimeProvider _clock;
    private readonly ILogger<PhotoStorage> _logger;
    private readonly string _prefix;
    private volatile bool _ready;

    public PhotoStorage(
        IAmazonS3 s3,
        IOptions<StorageOptions> storage,
        IOptions<TourvisorFakeOptions> options,
        PhotoIndex photos,
        TimeProvider clock,
        ILogger<PhotoStorage> logger)
    {
        _s3 = s3;
        _storage = storage.Value;
        _options = options.Value;
        _photos = photos;
        _clock = clock;
        _logger = logger;
        _prefix = NormalizePrefix(_storage.Prefix);
    }

    public bool IsReady => _ready;

    public async Task EnsureReadyAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.StartupUploadTimeoutSeconds));
        try
        {
            await UploadMissingAsync(timeout.Token);
            _ready = await AllPresentAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _ready = false;
            _logger.LogWarning(ex, "Набор фото не готов: хранилище недоступно или загрузка прервана.");
        }
    }

    public async Task<bool> AllPresentAsync(CancellationToken ct)
    {
        try
        {
            var keys = await ListPrefixAsync(ct);
            foreach (var entry in _photos.Entries)
            {
                if (!keys.Contains(_prefix + entry.FileName))
                {
                    _ready = false;
                    return false;
                }
            }

            _ready = true;
            return true;
        }
        catch
        {
            _ready = false;
            return false;
        }
    }

    public async Task<Stream?> OpenAsync(string fileName, CancellationToken ct)
    {
        if (!_photos.ByFileName.ContainsKey(fileName))
            return null;

        if (_options.TestPhotoReadDelayMs > 0)
            await Task.Delay(_options.TestPhotoReadDelayMs, ct);

        try
        {
            var response = await ExecuteAsync(
                token => _s3.GetObjectAsync(new GetObjectRequest
                {
                    BucketName = _storage.BucketName,
                    Key = _prefix + fileName
                }, token),
                ct);
            return new S3ResponseStream(response);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _ready = false;
            _ = RestoreMissingAsync();
            return null;
        }
        catch
        {
            _ready = false;
            return null;
        }
    }

    private async Task RestoreMissingAsync()
    {
        try
        {
            await EnsureReadyAsync(CancellationToken.None);
        }
        catch
        {
            _ready = false;
        }
    }

    private async Task UploadMissingAsync(CancellationToken ct)
    {
        var existing = await ListPrefixAsync(ct);
        foreach (var entry in _photos.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var key = _prefix + entry.FileName;
            if (existing.Contains(key))
                continue;

            var path = Path.Combine(_photos.SetDirectory, "files", entry.FileName);
            await ExecuteAsync(async token =>
            {
                await using var input = File.OpenRead(path);
                var request = new PutObjectRequest
                {
                    BucketName = _storage.BucketName,
                    Key = key,
                    InputStream = input,
                    ContentType = "image/jpeg",
                    AutoCloseStream = false,
                    DisablePayloadSigning = CanDisablePayloadSigning(_storage.ServiceUrl)
                };
                await _s3.PutObjectAsync(request, token);
                return true;
            }, ct);
        }
    }

    private async Task<HashSet<string>> ListPrefixAsync(CancellationToken ct)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string? token = null;
        do
        {
            var response = await ExecuteAsync(
                t => _s3.ListObjectsV2Async(new ListObjectsV2Request
                {
                    BucketName = _storage.BucketName,
                    Prefix = _prefix,
                    ContinuationToken = token
                }, t),
                ct);
            foreach (var obj in response.S3Objects ?? [])
            {
                if (obj.Key.StartsWith(_prefix, StringComparison.Ordinal))
                    keys.Add(obj.Key);
            }

            token = response.IsTruncated == true ? response.NextContinuationToken : null;
        } while (token is not null);

        return keys;
    }

    private async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= _options.MinioAttempts; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.MinioTimeoutSeconds));
            try
            {
                if (_options.TestMinioDelayMs > 0)
                    await Task.Delay(_options.TestMinioDelayMs, timeout.Token);
                return await action(timeout.Token);
            }
            catch (Exception ex) when (attempt < _options.MinioAttempts && !ct.IsCancellationRequested)
            {
                last = ex;
            }
        }

        throw last ?? new InvalidOperationException("Операция хранилища не выполнена.");
    }

    private static string NormalizePrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            prefix = "tourvisor-fake/";
        prefix = prefix.Replace('\\', '/').TrimStart('/');
        if (!prefix.EndsWith('/'))
            prefix += "/";
        if (prefix.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Префикс хранилища недопустим.");
        return prefix;
    }

    private static bool CanDisablePayloadSigning(string serviceUrl) =>
        serviceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}

internal sealed class PhotoStartupService(IPhotoStorage storage, ILogger<PhotoStartupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Загрузка недостающих фото в хранилище.");
        while (!stoppingToken.IsCancellationRequested)
        {
            await storage.EnsureReadyAsync(stoppingToken);
            if (storage.IsReady)
                return;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
