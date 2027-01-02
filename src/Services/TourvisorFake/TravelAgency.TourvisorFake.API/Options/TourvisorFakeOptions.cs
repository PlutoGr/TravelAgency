namespace TravelAgency.TourvisorFake.API.Options;

public sealed class TourvisorFakeOptions
{
    public const string SectionName = "TourvisorFake";

    public string Token { get; set; } = string.Empty;
    public string Profile { get; set; } = "Full";
    public int Seed { get; set; } = 596;
    public string PhotoSetDirectory { get; set; } = string.Empty;
    public int MaxActiveSearches { get; set; } = 200;
    public int ExpiredSearchRecords { get; set; } = 200;
    public int DictionaryRateLimitPerMinute { get; set; } = 120;
    public int SearchRateLimitPerMinute { get; set; } = 300;
    public int MaxRequestBodyBytes { get; set; } = 16 * 1024;
    public int RequestTimeoutSeconds { get; set; } = 30;
    public int MinioTimeoutSeconds { get; set; } = 15;
    public int MinioAttempts { get; set; } = 3;
    public int StartupUploadTimeoutSeconds { get; set; } = 120;
    public int SearchTtlMinutes { get; set; } = 20;
    public int ReducedFirstResultsMs { get; set; } = 100;
    public int ReducedCompletionMs { get; set; } = 500;
    public int FullFirstResultsMs { get; set; } = 2000;
    public int FullCompletionMs { get; set; } = 20000;

    /// <summary>Только для проверок: искусственная задержка обработчика.</summary>
    public int TestRequestDelayMs { get; set; }

    /// <summary>Только для проверок: задержка чтения фото из хранилища.</summary>
    public int TestPhotoReadDelayMs { get; set; }

    /// <summary>Только для проверок: задержка операции MinIO.</summary>
    public int TestMinioDelayMs { get; set; }

    public bool IsReduced => string.Equals(Profile, "Reduced", StringComparison.OrdinalIgnoreCase);

    public TimeSpan FirstResultsDelay => TimeSpan.FromMilliseconds(IsReduced ? ReducedFirstResultsMs : FullFirstResultsMs);

    public TimeSpan CompletionDelay => TimeSpan.FromMilliseconds(IsReduced ? ReducedCompletionMs : FullCompletionMs);
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string ServiceUrl { get; set; } = string.Empty;
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string Prefix { get; set; } = "tourvisor-fake/";
    public bool ForcePathStyle { get; set; } = true;
}
